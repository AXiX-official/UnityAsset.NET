using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using UnityAsset.NET.TypeTreeHelper.Compiler.IR;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace UnityAsset.NET.TypeTreeHelper.Compiler;

public partial class RoslynTypeBuilder
{
    public NamespaceDeclarationSyntax? NamespaceDeclaration;

    public void Build(IEnumerable<ClassTypeInfo> types)
    {
        foreach (var type in types)
        {
            BuildClass(type);
        }
    }
    
    public ClassDeclarationSyntax BuildClass(ClassTypeInfo typeInfo)
    {
        if (NamespaceDeclaration == null)
            throw new NullReferenceException("NamespaceDeclaration is null. Set NamespaceDeclaration before building classes.");

        var classDeclaration = ClassDeclaration(typeInfo.GeneratedClassName)
            .AddModifiers(Token(SyntaxKind.PublicKeyword))
            .AddBaseListTypes(SimpleBaseType(ParseTypeName(typeInfo.InterfaceName)));
        
        if (typeInfo.DeclaresNamedObject)
        {
            classDeclaration = classDeclaration.AddBaseListTypes(
                SimpleBaseType(ParseTypeName("INamedObject")));
        }

        var classNameProperty = PropertyDeclaration(ParseTypeName("string"), "ClassName")
            .AddModifiers(Token(SyntaxKind.PublicKeyword))
            .WithExpressionBody(ArrowExpressionClause(LiteralExpression(SyntaxKind.StringLiteralExpression, Literal(typeInfo.Name))))
            .WithSemicolonToken(Token(SyntaxKind.SemicolonToken));
        
        var members = new List<MemberDeclarationSyntax> { classNameProperty };

        foreach (var fieldInfo in typeInfo.Fields)
        {
            var propertyDeclaration = PropertyDeclaration(
                    fieldInfo.DeclaredTypeSyntax,
                    fieldInfo.Name)
                .AddModifiers(Token(SyntaxKind.PublicKeyword))
                .AddAccessorListAccessors(
                    AccessorDeclaration(SyntaxKind.GetAccessorDeclaration).WithSemicolonToken(Token(SyntaxKind.SemicolonToken)),
                    AccessorDeclaration(SyntaxKind.SetAccessorDeclaration).WithSemicolonToken(Token(SyntaxKind.SemicolonToken))
                );
            members.Add(propertyDeclaration);
        }
        
        members.Add(BuildConstructor(typeInfo));
        members.Add(BuildWriteMethod(typeInfo));
        members.Add(BuildToAssetNodeMethod(typeInfo));

        classDeclaration = classDeclaration.AddMembers(members.ToArray());
        
        NamespaceDeclaration = NamespaceDeclaration.AddMembers(classDeclaration);

        return classDeclaration;
    }
    
    /// <summary>
    /// Accesses a member of the given target expression with the specified name.
    /// </summary>
    /// <param name="target">The target expression to access the member from.</param>
    /// <param name="name">The name of the member to access.</param>
    private static ExpressionSyntax Member(ExpressionSyntax target, string name) =>
        MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, target, IdentifierName(name));

    /// <summary>
    /// Call a method on the given target expression with the specified method name and arguments.
    /// </summary>
    /// <param name="target">The target expression to call the method on.</param>
    /// <param name="method">The name of the method to call.</param>
    /// <param name="arguments">The arguments to pass to the method.</param>
    private static InvocationExpressionSyntax Call(ExpressionSyntax target, SimpleNameSyntax method,
        params ExpressionSyntax[] arguments) =>
        InvocationExpression(MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, target, method))
            .AddArgumentListArguments(arguments.Select(Argument).ToArray());

    /// <summary>
    /// Returns a GenericNameSyntax for the given name and type arguments.
    /// </summary>
    /// <param name="name">The name of the generic type.</param>
    /// <param name="arguments">The type arguments for the generic type.</param>
    private static GenericNameSyntax Generic(string name, params IUnityTypeInfo[] arguments) =>
        GenericName(name).AddTypeArgumentListArguments(arguments.Select(type => type.ToTypeSyntax()).ToArray());

    /// <summary>
    /// Creates a new LiteralExpressionSyntax for the given boolean value.
    /// </summary>
    /// <param name="value">The boolean value to create a literal expression for.</param>
    private static LiteralExpressionSyntax Bool(bool value) =>
        LiteralExpression(value ? SyntaxKind.TrueLiteralExpression : SyntaxKind.FalseLiteralExpression);

    /// <summary>
    /// Creates a new LiteralExpressionSyntax for the given string value.
    /// </summary>
    /// <param name="value">The string value to create a literal expression for.</param>
    /// <returns></returns>
    private static LiteralExpressionSyntax Text(string value) =>
        LiteralExpression(SyntaxKind.StringLiteralExpression, Literal(value));

    /// <summary>
    /// Creates a new ExpressionStatementSyntax that calls the Align method on the given expression with an alignment of 4.
    /// </summary>
    /// <param name="io">The expression to call the Align method on.</param>
    /// <returns></returns>
    private static StatementSyntax Align(ExpressionSyntax io) =>
        ExpressionStatement(Call(io, IdentifierName("Align"), LiteralExpression(SyntaxKind.NumericLiteralExpression, Literal(4))));

    private static bool IsString(IUnityTypeInfo type) => type.TypeTreeRepr.Kind == NodeKind.String;

    private static bool IsStringKeyedMap(MapTypeInfo map) =>
        IsString(map.PairType.Item1Type) && !map.PairType.Item1RequireAlign;

    // For primitive types, a vector without alignment can be read as a single block of memory,
    // than cast to T[]. Will be constructed by IReader.ReadArrayBlock<T>
    private static bool CanCopyScalars(VectorTypeInfo vector) =>
        vector is {ElementRequireAlign: false, ElementType: PrimitiveTypeInfo primitive} && !IsString(primitive);

    // For struct types, similar to scalars, will be constructed by ReadStructArray<T>.
    private static bool CanCopyStructs(VectorTypeInfo vector) =>
        vector is {ElementRequireAlign: false, ElementType: PredefinedTypeInfo predefined} 
        && Helper.PreDefinedStructs.Contains(predefined.TypeTreeRepr.TypeName);

    // For cross Unity version compatibility,
    // a property's public type can cast into
    // a) Nullable<T> representing optional fields, witch means the field is not present in some Unity versions
    // b) RefSum<T1, T2, ...> representing union types, which means the field's type can be different in some Unity versions
    // this method generates the expression to cast the field's value into the public type.
    private static ExpressionSyntax WireValue(UnityFieldInfo field)
    {
        var value = Member(ThisExpression(), field.Name);
        var declared = field.DeclaredTypeSyntax;
        var wire = field.TypeInfo.ToTypeSyntax();
        var nullable = declared as NullableTypeSyntax;
        declared = nullable?.ElementType ?? declared;
        var union = declared is GenericNameSyntax { Identifier.Text: "RefSum" };
        var valueType = field.TypeInfo switch
        {
            PrimitiveTypeInfo => !IsString(field.TypeInfo),
            PairTypeInfo => true,
            PredefinedTypeInfo => Helper.PreDefinedStructs.Contains(field.TypeInfo.TypeTreeRepr.TypeName),
            _ => false,
        };
        if (nullable != null && (union || valueType))
            value = Member(value, "Value");
        if (union)
            value = Member(value, "Value");

        return union || declared.ToString() != wire.ToString()
            ? ParenthesizedExpression(CastExpression(wire, value))
            : value;
    }
}
using Microsoft.CodeAnalysis.CSharp;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using UnityAsset.NET.TypeTreeHelper.Compiler.IR;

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

    // The emitters compose syntax for calls, identifiers and literals so schema strings never become executable code.
    private static ExpressionSyntax Member(ExpressionSyntax target, string name) =>
        MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, target, IdentifierName(name));

    private static InvocationExpressionSyntax Call(ExpressionSyntax target, SimpleNameSyntax method,
        params ExpressionSyntax[] arguments) =>
        InvocationExpression(MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, target, method))
            .AddArgumentListArguments(arguments.Select(Argument).ToArray());

    private static GenericNameSyntax Generic(string name, params IUnityTypeInfo[] arguments) =>
        GenericName(name).AddTypeArgumentListArguments(arguments.Select(type => type.ToTypeSyntax()).ToArray());

    private static LiteralExpressionSyntax Bool(bool value) =>
        LiteralExpression(value ? SyntaxKind.TrueLiteralExpression : SyntaxKind.FalseLiteralExpression);

    private static LiteralExpressionSyntax Text(string value) =>
        LiteralExpression(SyntaxKind.StringLiteralExpression, Literal(value));

    private static StatementSyntax Align(ExpressionSyntax io) =>
        ExpressionStatement(Call(io, IdentifierName("Align"), LiteralExpression(SyntaxKind.NumericLiteralExpression, Literal(4))));

    private static bool IsString(IUnityTypeInfo type) => type.TypeTreeRepr.Kind == NodeKind.String;

    private static bool IsStringKeyedMap(MapTypeInfo map) =>
        IsString(map.PairType.Item1Type) && !map.PairType.Item1RequireAlign;

    // Padding breaks contiguity. Each known plain struct can use a native-order block;
    // its constructor/writer handles the component order on foreign-endian data.
    private static bool CanCopyScalars(VectorTypeInfo vector) =>
        !vector.ElementRequireAlign && vector.ElementType is PrimitiveTypeInfo && !IsString(vector.ElementType);

    private static bool CanCopyStructs(VectorTypeInfo vector) =>
        !vector.ElementRequireAlign && vector.ElementType is PredefinedTypeInfo &&
        vector.ElementType.TypeTreeRepr.TypeName is "ChannelInfo" or "GUID" or "Quaternionf" or "Rectf" or "Vector2f" or "Vector3f" or "Vector4f";

    // A property's public type can span several Unity versions. Recover this version's wire value
    // for both the encoder and text projection. Only Nullable<T> (as opposed to T? on a reference) needs .Value.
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

using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using UnityAsset.NET.TypeTreeHelper.Compiler.IR;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace UnityAsset.NET.TypeTreeHelper.Compiler;

public partial class RoslynTypeBuilder
{
    private static ConstructorDeclarationSyntax BuildConstructor(ClassTypeInfo type)
    {
        var reader = IdentifierName("reader");
        var statements = new List<StatementSyntax>();
        foreach (var field in type.Fields)
        {
            var value = ReadValue(field.TypeInfo, reader);
            // Interfaces may unify signed/unsigned fields or expose an implicit RefSum conversion.
            if (field.TypeInfo is PrimitiveTypeInfo)
                value = CastExpression(field.DeclaredTypeSyntax, value);
            statements.Add(ExpressionStatement(AssignmentExpression(SyntaxKind.SimpleAssignmentExpression,
                Member(ThisExpression(), field.Name), value)));
            if (field.RequireAlign)
                statements.Add(Align(reader));
        }

        return ConstructorDeclaration(type.GeneratedClassName)
            .AddModifiers(Token(SyntaxKind.PublicKeyword))
            .AddParameterListParameters(Parameter(Identifier("reader")).WithType(IdentifierName("IReader")))
            .WithBody(Block(statements));
    }

    // Each recursive reader consumes exactly one value. Container helpers own their count prefix
    // and the padding after each element/key/value; the constructor handles padding after the field.
    private static ExpressionSyntax ReadValue(IUnityTypeInfo type, ExpressionSyntax reader)
    {
        SimpleLambdaExpressionSyntax ReadElement(IUnityTypeInfo element) =>
            SimpleLambdaExpression(Parameter(Identifier("r")), ReadValue(element, IdentifierName("r")));

        switch (type)
        {
            case PrimitiveTypeInfo:
                return Call(reader, IdentifierName(Helper.GetReaderMethodName(type.TypeTreeRepr.Kind)));
            case PairTypeInfo pair:
                return Call(reader, Generic("ReadPairWithAlign", pair.Item1Type, pair.Item2Type),
                    ReadElement(pair.Item1Type), ReadElement(pair.Item2Type), Bool(pair.Item1RequireAlign), Bool(pair.Item2RequireAlign));
            case MapTypeInfo map:
                // A string key has a dedicated inner loop. Keep the general form when key padding is requested.
                var entry = map.PairType;
                if (IsStringKeyedMap(map))
                    return Call(reader, Generic("ReadStringKeyedPairArrayWithAlign", entry.Item2Type),
                        ReadElement(entry.Item2Type), Bool(entry.Item2RequireAlign), Bool(map.PairRequireAlign));
                return Call(reader, Generic("ReadPairArrayWithAlign", entry.Item1Type, entry.Item2Type),
                    ReadElement(entry.Item1Type), ReadElement(entry.Item2Type),
                    Bool(entry.Item1RequireAlign), Bool(entry.Item2RequireAlign), Bool(map.PairRequireAlign));
            case VectorTypeInfo vector:
                var element = vector.ElementType;
                if (IsString(element))
                    return Call(reader, IdentifierName("ReadSizedStringArray"), Bool(vector.ElementRequireAlign));
                if (CanCopyScalars(vector))
                    return Call(reader, Generic("ReadArrayBlock", element));
                if (CanCopyStructs(vector))
                    return Call(reader, Generic("ReadStructArray", element), ReadElement(element));
                return Call(reader, Generic("ReadArrayWithAlign", element), ReadElement(element), Bool(vector.ElementRequireAlign));
            default:
                // A nested generated class is exposed as an interface but constructed by concrete name.
                // Hand-written stand-ins and PPtr<T> expose their own reader constructors.
                var concrete = type is ClassTypeInfo nested ? nested.ToConcreteTypeSyntax() : type.ToTypeSyntax();
                return ObjectCreationExpression(concrete).AddArgumentListArguments(Argument(reader));
        }
    }
}

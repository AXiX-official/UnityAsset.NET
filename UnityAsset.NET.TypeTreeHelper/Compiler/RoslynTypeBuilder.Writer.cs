using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using UnityAsset.NET.TypeTreeHelper.Compiler.IR;
using UnityAsset.NET.TypeTreeHelper.Model;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace UnityAsset.NET.TypeTreeHelper.Compiler;

public partial class RoslynTypeBuilder
{
    private static MethodDeclarationSyntax BuildWriteMethod(ClassTypeInfo type)
    {
        var writer = IdentifierName("writer");
        var statements = new List<StatementSyntax>();
        foreach (var field in type.Fields)
        {
            statements.Add(ExpressionStatement(WriteValue(field.TypeInfo, writer, WireValue(field))));
            if (field.RequireAlign)
                statements.Add(Align(writer));
        }

        return MethodDeclaration(PredefinedType(Token(SyntaxKind.VoidKeyword)), "Write")
            .AddModifiers(Token(SyntaxKind.PublicKeyword))
            .AddParameterListParameters(Parameter(Identifier("writer")).WithType(IdentifierName("IWriter")))
            .WithBody(Block(statements));
    }

    // Mirror the reader's count, element order and padding. The concrete wire type drives the IO call,
    // even when the public interface declares a wider type or a version-dependent union.
    private static ExpressionSyntax WriteValue(IUnityTypeInfo type, ExpressionSyntax writer, ExpressionSyntax value)
    {
        ParenthesizedLambdaExpressionSyntax WriteElement(IUnityTypeInfo element) =>
            ParenthesizedLambdaExpression(ParameterList(SeparatedList(new[] { Parameter(Identifier("w")), Parameter(Identifier("v")) })),
                WriteValue(element, IdentifierName("w"), IdentifierName("v")));

        switch (type)
        {
            case PrimitiveTypeInfo:
                return Call(writer, IdentifierName(PrimitiveTypeMapping.GetWriterMethodName(type.TypeTreeRepr.Type)), value);
            case PairTypeInfo pair:
                return Call(writer, Generic("WritePairWithAlign", pair.Item1Type, pair.Item2Type), value,
                    WriteElement(pair.Item1Type), WriteElement(pair.Item2Type), Bool(pair.Item1RequireAlign), Bool(pair.Item2RequireAlign));
            case MapTypeInfo map:
                var entry = map.PairType;
                if (IsStringKeyedMap(map))
                    return Call(writer, Generic("WriteStringKeyedPairArrayWithAlign", entry.Item2Type), value,
                        WriteElement(entry.Item2Type), Bool(entry.Item2RequireAlign), Bool(map.PairRequireAlign));
                return Call(writer, Generic("WritePairArrayWithAlign", entry.Item1Type, entry.Item2Type), value,
                    WriteElement(entry.Item1Type), WriteElement(entry.Item2Type),
                    Bool(entry.Item1RequireAlign), Bool(entry.Item2RequireAlign), Bool(map.PairRequireAlign));
            case ArrayTypeInfo array:
                var element = array.ElementType;
                if (IsString(element))
                    return Call(writer, IdentifierName("WriteSizedStringArray"), value, Bool(array.ElementRequireAlign));
                if (CanCopyScalars(array))
                    return Call(writer, Generic("WriteArrayBlock", element), value);
                if (CanCopyStructs(array))
                    return Call(writer, Generic("WriteStructArray", element), value);
                return Call(writer, Generic("WriteArrayWithAlign", element), value, WriteElement(element), Bool(array.ElementRequireAlign));
            default:
                // Generated classes, hand-written stand-ins and generic pointers all implement Write.
                return Call(value, IdentifierName("Write"), writer);
        }
    }
}
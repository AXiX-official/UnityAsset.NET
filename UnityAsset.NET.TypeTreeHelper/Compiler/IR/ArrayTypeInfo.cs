using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace UnityAsset.NET.TypeTreeHelper.Compiler.IR;

public readonly struct ArrayTypeInfo : IUnityTypeInfo
{
    public required TypeTreeRepr TypeTreeRepr { get; init; }
    public IUnityTypeInfo ElementType { get; init; }
    public bool ElementRequireAlign { get; init; }

    public TypeSyntax ToTypeSyntax()
    {
        var element = ElementType.ToTypeSyntax();
        var rank = SyntaxFactory.ArrayRankSpecifier(
            SyntaxFactory.SingletonSeparatedList<ExpressionSyntax>(SyntaxFactory.OmittedArraySizeExpression()));

        // Match parsed contracts: T[][] has one array type with two rank specifiers.
        var array = element as ArrayTypeSyntax ?? SyntaxFactory.ArrayType(element);
        return array.AddRankSpecifiers(rank);
    }
}
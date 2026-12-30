using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using UnityAsset.NET.TypeTreeHelper.Model;

namespace UnityAsset.NET.TypeTreeHelper.Compiler.IR;

internal enum FieldNullability
{
    None,
    NullableValue,
    NullableReference
}

internal enum FieldConversionKind
{
    Identity,
    SignedToUnsigned,
    Union,
    MissingUnionArm,
    AmbiguousUnionArm,
    Unsupported
}

/// <summary>Conversion from a layout value to its property. Union indices are zero-based.</summary>
internal readonly record struct FieldConversion(
    FieldConversionKind Kind, FieldNullability Nullability, int? UnionArmIndex = null)
{
    public static FieldConversion Classify(TypeSyntax wire, TypeSyntax property)
    {
        var nullability = FieldNullability.None;
        if (property is NullableTypeSyntax nullable)
        {
            property = nullable.ElementType;
            nullability = IsValueType(property) ? FieldNullability.NullableValue : FieldNullability.NullableReference;
        }

        if (property is GenericNameSyntax { Identifier.ValueText: "RefSum" } union)
        {
            var arms = union.TypeArgumentList.Arguments;
            int? match = null;
            for (var i = 0; i < arms.Count; i++)
            {
                if (!SyntaxFactory.AreEquivalent(wire, arms[i]))
                    continue;
                if (match.HasValue)
                    return new(FieldConversionKind.AmbiguousUnionArm, nullability);
                match = i;
            }

            return match.HasValue
                ? new(FieldConversionKind.Union, nullability, match)
                : new(FieldConversionKind.MissingUnionArm, nullability);
        }

        if (SyntaxFactory.AreEquivalent(wire, property))
            return new(FieldConversionKind.Identity, nullability);

        var kind = (wire, property) switch
        {
            (PredefinedTypeSyntax from, PredefinedTypeSyntax to) when (from.Keyword.Kind(), to.Keyword.Kind()) is
                (SyntaxKind.SByteKeyword, SyntaxKind.ByteKeyword) or
                (SyntaxKind.ShortKeyword, SyntaxKind.UShortKeyword) or
                (SyntaxKind.IntKeyword, SyntaxKind.UIntKeyword) or
                (SyntaxKind.LongKeyword, SyntaxKind.ULongKeyword) => FieldConversionKind.SignedToUnsigned,
            _ => FieldConversionKind.Unsupported
        };
        return new(kind, nullability);
    }

    // Only the closed type forms produced by the interface generator and hand-written contracts.
    private static bool IsValueType(TypeSyntax type) => type switch
    {
        PredefinedTypeSyntax primitive => primitive.Keyword.Kind() is not (SyntaxKind.StringKeyword or SyntaxKind.ObjectKeyword),
        IdentifierNameSyntax name => PredefinedTypeCatalog.IsStruct(name.Identifier.ValueText),
        GenericNameSyntax generic => generic.Identifier.ValueText is "ValueTuple" or "RefSum",
        _ => false
    };
}
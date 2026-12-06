using UnityAsset.NET.TypeTreeHelper.Compiler;

namespace UnityAsset.NET.TypeTreeHelper.Model;

/// <summary>
/// The rules that turn a type tree into the C# type a generated interface declares for it, and the rule that merges
/// the types one member has across versions.
/// </summary>
public static class UnityTypeResolver
{
    private static readonly Dictionary<(string, string), string> NumericUnifyMap = new()
    {
        { ("sbyte", "byte"), "byte" },
        { ("byte", "sbyte"), "byte" },
        { ("short", "ushort"), "ushort" },
        { ("ushort", "short"), "ushort" },
        { ("int", "uint"), "uint" },
        { ("uint", "int"), "uint" },
        { ("long", "ulong"), "ulong" },
        { ("ulong", "long"), "ulong" },
    };

    /// <summary>The C# type one member node is generated as.</summary>
    public static string GetTypeName(TypeTreeRepr node)
    {
        if (Helper.IsPrimitive(node))
            return Helper.GetCSharpPrimitiveType(node.Kind);

        if (node.Kind == NodeKind.PPtr)
            return $"PPtr<{Helper.GetGenericPPtrInterfaceName(node.TypeName[5..^1])}>";

        if (node.Kind == NodeKind.Pair)
            return $"ValueTuple<{GetTypeName(node.SubNodes[0])}, {GetTypeName(node.SubNodes[1])}>";

        if (node.Kind is NodeKind.Array or NodeKind.Map)
            return $"{GetTypeName(node.Element)}[]";

        if (Helper.PreDefinedTypes.Contains(node.TypeName))
            return node.TypeName;

        var genericTypeName = GetGenericTypeName(node);
        return genericTypeName.Length == 0 ? $"I{node.TypeName}" : $"I{node.TypeName}<{genericTypeName}>";
    }

    /// <summary>
    /// The one type a member has across versions: itself when every version agrees, the wider of two same-width
    /// numeric types, and a RefSum when they genuinely differ.
    /// </summary>
    public static string GetUnionType(IReadOnlyList<string> types)
    {
        var uniqueTypes = types.Distinct().ToList();

        if (uniqueTypes.Count == 1)
            return types[0];

        if (uniqueTypes.Count == 2 && NumericUnifyMap.TryGetValue((uniqueTypes[0], uniqueTypes[1]), out var unified))
            return unified;

        return $"RefSum<{string.Join(", ", uniqueTypes)}>";
    }

    /// <summary>The type argument of a generic Unity type, empty when the type does not spread a generic one.</summary>
    internal static string GetGenericTypeName(TypeTreeRepr node)
    {
        if (node.TypeName == "Keyframe")
            return node.SubNodes[1].TypeName;

        if (node.TypeName == "AnimationCurve")
            return GetGenericTypeName(node.SubNodes[0].Element); // keyframe<T> m_Curve

        // assert we can cut generic type spreading here
        return string.Empty;
    }
}

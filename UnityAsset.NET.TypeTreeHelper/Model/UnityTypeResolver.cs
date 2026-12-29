using UnityAsset.NET.TypeTreeHelper.Compiler;

namespace UnityAsset.NET.TypeTreeHelper.Model;

public static class UnityTypeResolver
{
    /// <summary>Get C# type name for a TypeTree node.</summary>
    public static string GetTypeName(TypeTreeRepr node)
    {
        if (node.IsPrimitive)
            return Helper.GetCSharpPrimitiveType(node.Type);

        if (node.IsGenericPPtr)
            return $"PPtr<{Helper.GetGenericPPtrInterfaceName(node.TypeName[5..^1])}>";

        if (node.IsPair)
            return $"ValueTuple<{GetTypeName(node.SubNodes[0])}, {GetTypeName(node.SubNodes[1])}>";

        if (node.IsSequence || node.IsMap)
            return $"{GetTypeName(node.Element)}[]";

        if (Helper.PreDefinedTypes.Contains(node.TypeName))
            return node.TypeName;

        var genericTypeName = GetGenericTypeName(node);
        return genericTypeName.Length == 0 ? $"I{node.ResolvedTypeName}" : $"I{node.ResolvedTypeName}<{genericTypeName}>";
    }

    /// <summary>The type argument of a generic Unity type, empty when the type does not spread a generic one.</summary>
    internal static string GetGenericTypeName(TypeTreeRepr node)
    {
        if (node.TypeName == "Keyframe")
            return node.SubNodes[1].TypeName;

        if (node.TypeName == "AnimationCurve")
            return GetGenericTypeName(node.SubNodes[0].Element); // 

        // assert we can cut generic type spreading here
        return string.Empty;
    }
}
using UnityAsset.NET.TypeTreeHelper.Compiler;

namespace UnityAsset.NET.TypeTreeHelper.Model;

public static class UnityTypeResolver
{
    /// <summary>Get C# type name for a TypeTree node.</summary>
    public static string GetTypeName(TypeTreeRepr node)
    {
        if (node.IsPrimitive)
            return PrimitiveTypeMapping.GetCSharpPrimitiveType(node.Type);

        if (node.IsGenericPPtr)
            return $"PPtr<{PPtrTargetResolver.Resolve(node)}>";

        if (node.IsPair)
            return $"ValueTuple<{GetTypeName(node.SubNodes[0])}, {GetTypeName(node.SubNodes[1])}>";

        if (node.IsSequence || node.IsMap)
            return $"{GetTypeName(node.Element)}[]";

        if (PredefinedTypeCatalog.IsPredefined(node.TypeName))
            return node.TypeName;

        var (name, _, _) = InterfaceResolver.GetInterfaceName(node.ResolvedTypeName, node, false);
        return name;
    }

    public static bool ShouldGenerateRootClass(string className) =>
        className != "MonoBehaviour" && !PredefinedTypeCatalog.IsPredefined(className);
}
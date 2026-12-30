using System.Collections.Frozen;
using UnityAsset.NET.TypeTreeHelper;
using UnityAsset.NET.TypeTreeHelper.Model;
using UnityAsset.NET.TypeTreeHelper.Schema;

namespace UnityAsset.NET.UnityTypeGen;

/// <summary>Which public interfaces to emit from the TPK, and which contracts already exist.</summary>
internal static class InterfaceGenerationPolicy
{
    // Public roots requested independently of typed PPtr references.
    private static readonly FrozenSet<string> AdditionalRoots =
    [
        "Animation", "Animator", "AssetBundle", "TextAsset", "MeshFilter", "ResourceManager"
    ];

    // Reference validation uses the unqualified name, including for generic interfaces.
    private static readonly FrozenSet<string> HandWrittenInterfaces = HandWrittenInterfaceSchema.Entries.Keys
        .Select(key => key.Split('`')[0])
        .ToFrozenSet(StringComparer.Ordinal);

    public static bool IsHandWritten(string interfaceName) =>
        interfaceName is "INamedObject" or "IUnityAsset" or "IUnityObject" or "IPreDefinedInterface" or "IPreDefinedObject"
        || HandWrittenInterfaces.Contains(interfaceName);

    public static bool ShouldGenerateRootInterface(string className) =>
        (AdditionalRoots.Contains(className) || PPtrTargetResolver.UsesInterface(className))
        && !PredefinedTypeCatalog.IsPredefined(className)
        && !InterfaceResolver.IsInterfaceReservedForNestedType(className)
        && !IsHandWritten(InterfaceResolver.GetName(className));

    public static string? GetNestedInterfaceType(TypeTreeRepr node)
    {
        // All PPtr<T> share IPPtr. Container nodes only contribute their child types.
        if (node.IsGenericPPtr)
            return "PPtr";
        if (node.Type != NodeType.Class)
            return null;

        var name = node.ResolvedTypeName;
        return InterfaceResolver.NoSpecificInterface(name) || IsHandWritten(InterfaceResolver.GetName(name))
            ? null
            : name;
    }

    // Additional inheritance supplied by the public API, absent from the serialized layout.
    public static IReadOnlyList<string> GetAdditionalBases(string interfaceName) => interfaceName switch
    {
        "IAnimation" or "IAnimator" or "IMeshFilter" or "ITransform" => ["IComponent"],
        "IMeshRenderer" or "ISkinnedMeshRenderer" => ["IComponent", "Renderer"],
        _ => []
    };
}
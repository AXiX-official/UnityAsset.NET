using System.Collections.Frozen;
using static UnityAsset.NET.TypeTreeHelper.Model.PredefinedTypeDefinition;

namespace UnityAsset.NET.TypeTreeHelper.Model;

internal enum PredefinedTypeKind
{
    Class,
    Struct
}

internal readonly record struct PredefinedTypeDefinition(
    PredefinedTypeKind Kind,
    bool GenerateInterface = false
)
{
    public static PredefinedTypeDefinition Class(bool generateInterface = false) => new(PredefinedTypeKind.Class, generateInterface);
    public static PredefinedTypeDefinition Struct(bool generateInterface = false) => new(PredefinedTypeKind.Struct, generateInterface);
}

/// <summary>Hand-written types that have an ordinary reader constructor in the runtime library.</summary>
public static class PredefinedTypeCatalog
{
    private static readonly FrozenDictionary<string, PredefinedTypeDefinition>
        Definitions = new Dictionary<string, PredefinedTypeDefinition>
        {
            ["StreamingInfo"]        = Class(),
            ["TypelessData"]         = Class(),
            ["GameObject"]           = Class(),
            ["SpriteAtlas"]          = Class(),
            ["SpriteAtlasData"]      = Class(),
            ["BoneWeights4"]         = Class(),

            ["SecondarySpriteTexture"] = Class(generateInterface: true),

            ["GUID"]                 = Struct(),
            ["Vector2f"]             = Struct(),
            ["Vector3f"]             = Struct(),
            ["Vector4f"]             = Struct(),
            ["Quaternionf"]          = Struct(),
            ["Rectf"]                = Struct(),
            ["ChannelInfo"]          = Struct(),
        }.ToFrozenDictionary(StringComparer.Ordinal);

    internal static IEnumerable<string> Names => Definitions.Keys;

    internal static bool TryGet(string typeName, out PredefinedTypeDefinition definition) =>
        Definitions.TryGetValue(typeName, out definition);

    public static bool IsPredefined(string typeName) => Definitions.ContainsKey(typeName);

    public static bool IsStruct(string typeName) =>
        TryGet(typeName, out var definition) && definition.Kind == PredefinedTypeKind.Struct;
}

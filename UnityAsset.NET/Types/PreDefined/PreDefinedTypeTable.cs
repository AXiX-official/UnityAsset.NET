using UnityAsset.NET.IO;
using UnityAsset.NET.Types.PreDefined.Types;
using UnityAsset.NET.TypeTreeHelper;

namespace UnityAsset.NET.Types.PreDefined;

internal sealed record PreDefinedType(Type Type, Func<IReader, object> Create, Action<IWriter, object> Write,
    Func<object, TypeTreeRepr, Array>? StructArray = null);

internal static class PreDefinedTypeTable
{
    public static readonly IReadOnlyDictionary<string, PreDefinedType> ByUnityTypeName = Build(StringComparer.OrdinalIgnoreCase);

    public static readonly IReadOnlyDictionary<string, PreDefinedType> ByExactName = Build(StringComparer.Ordinal);

    private static Dictionary<string, PreDefinedType> Build(StringComparer comparer) => new(comparer)
    {
        ["BoneWeights4"] = new(typeof(BoneWeights4), r => new BoneWeights4(r), (w, v) => ((BoneWeights4)v).Write(w)),
        ["ChannelInfo"] = Struct(r => new ChannelInfo(r)),
        ["GameObject"] = new(typeof(GameObject), r => new GameObject(r), (w, v) => ((GameObject)v).Write(w)),
        ["GUID"] = Struct(r => new GUID(r)),
        ["Quaternionf"] = Struct(r => new Quaternionf(r)),
        ["Rectf"] = Struct(r => new Rectf(r)),
        ["SecondarySpriteTexture"] = new(typeof(SecondarySpriteTexture), r => new SecondarySpriteTexture(r), (w, v) => ((SecondarySpriteTexture)v).Write(w)),
        ["SpriteAtlas"] = new(typeof(SpriteAtlas), r => new SpriteAtlas(r), (w, v) => ((SpriteAtlas)v).Write(w)),
        ["SpriteAtlasData"] = new(typeof(SpriteAtlasData), r => new SpriteAtlasData(r), (w, v) => ((SpriteAtlasData)v).Write(w)),
        ["StreamingInfo"] = new(typeof(StreamingInfo), r => new StreamingInfo(r), (w, v) => ((StreamingInfo)v).Write(w)),
        ["TypelessData"] = new(typeof(TypelessData), r => new TypelessData(r), (w, v) => ((TypelessData)v).Write(w)),
        ["Vector2f"] = Struct(r => new Vector2f(r)),
        ["Vector3f"] = Struct(r => new Vector3f(r)),
        ["Vector4f"] = Struct(r => new Vector4f(r)),
    };
    
    private static PreDefinedType Struct<T>(Func<IReader, T> read) where T : unmanaged, IUnityObject =>
        new(typeof(T), r => read(r), (w, v) => ((T)v).Write(w), NodeData.StructArray<T>);

    public static bool TryCreate(string typeName, IReader reader, out object value)
    {
        if (ByExactName.TryGetValue(typeName, out var predefined))
        {
            value = predefined.Create(reader);
            return true;
        }

        value = null!;
        return false;
    }

    public static bool TryWrite(string typeName, IWriter writer, object value)
    {
        if (!ByExactName.TryGetValue(typeName, out var predefined) || !predefined.Type.IsInstanceOfType(value))
            return false;

        predefined.Write(writer, value);
        return true;
    }
}

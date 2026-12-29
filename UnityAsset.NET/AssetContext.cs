using UnityAsset.NET.Files.SerializedFiles;
using UnityAsset.NET.IO;
using UnityAsset.NET.TypeTreeHelper;
using UnityAsset.NET.Types.PreDefined;

namespace UnityAsset.NET;

public sealed class AssetContext
{
    internal IReadOnlyDictionary<SerializedType, UnityTypeSource>? Types { get; init; }

    public required Func<SerializedType, IReader, SerializedFile, IUnityAsset> Factory { get; init; }

    public Action<Asset>? OnParsed { get; init; }

    public Func<Asset, Exception, AssetUnavailableException?>? OnFailed { get; init; }
}

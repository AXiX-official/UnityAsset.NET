using System.Diagnostics.CodeAnalysis;
using UnityAsset.NET.Enums;
using UnityAsset.NET.Files;
using UnityAsset.NET.Files.SerializedFiles;
using UnityAsset.NET.FileSystem;
using UnityAsset.NET.TypeTreeHelper;
using UnityAsset.NET.Types.PreDefined.Types;

namespace UnityAsset.NET;

public interface IUnitySession
{
    UnityRevision? Version { get; }

    BuildTarget? BuildTarget { get; }

    bool TryGetLoadedFile(string name, [NotNullWhen(true)] out IFile? file);

    byte[]? LoadStreamingData(StreamingInfo streamingInfo, IVirtualFileInfo? src)
        => LoadStreamingData(streamingInfo, src, 0, checked((int)streamingInfo.size));
    
    byte[]? LoadStreamingData(StreamingInfo streamingInfo, IVirtualFileInfo? src, long offset, int size);

    IReadOnlyDictionary<Hash128, UnityTypeSource> LoadedTypes { get; }
}

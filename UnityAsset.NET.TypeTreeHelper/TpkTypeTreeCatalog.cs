using System.Collections.Concurrent;
using AssetRipper.Primitives;
using AssetRipper.Tpk;
using AssetRipper.Tpk.TypeTrees;

namespace UnityAsset.NET.TypeTreeHelper;

public sealed class TpkTypeTreeCatalog
{
    private readonly TpkTypeTreeBlob _blob;
    private readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, TypeTreeRepr>> _rootsByVersion;

    private TpkTypeTreeCatalog(TpkTypeTreeBlob blob)
    {
        _blob = blob;
        _rootsByVersion = new ConcurrentDictionary<string, IReadOnlyDictionary<string, TypeTreeRepr>>();
    }

    /// <summary>
    /// Opens tpk file form disk and reads the type tree blob from it.
    /// </summary>
    public static TpkTypeTreeCatalog Open(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        var fullPath = Path.GetFullPath(path);

        var dataBlob = TpkFile.FromFile(fullPath).GetDataBlob();
        if (dataBlob is not TpkTypeTreeBlob blob)
        {
            throw new Exception(
                $"Unsupported blob type: {dataBlob.GetType().FullName ?? "null"}, expected TpkTypeTreeBlob.");
        }
        
        return new TpkTypeTreeCatalog(blob);
    }

    /// <summary>
    /// Get the root type trees of one Unity version, keyed by class name.
    /// </summary>
    public IReadOnlyDictionary<string, TypeTreeRepr> GetRootTypeNodes(string unityVersion)
    {
        ArgumentException.ThrowIfNullOrEmpty(unityVersion);

        return _rootsByVersion.GetOrAdd(unityVersion, BuildRootTypeNodes);
    }

    private IReadOnlyDictionary<string, TypeTreeRepr> BuildRootTypeNodes(string unityVersion)
    {
        UnityVersion.TryParse(unityVersion, out var version, out _);

        var rootTypeNodesMap = new Dictionary<string, ushort>(StringComparer.Ordinal);

        foreach (var info in _blob.ClassInformation)
        {
            var isSupportedVersion = false;

            // Classes are sorted by version.
            for (var i = 0; i < info.Classes.Count; i++)
            {
                var (_, unityClass) = info.Classes[i];
                if (!isSupportedVersion && i < info.Classes.Count - 1)
                {
                    var (nextVersion, _) = info.Classes[i + 1];
                    if (version < nextVersion)
                        isSupportedVersion = true;
                    else
                        continue;
                }

                if (unityClass is null)
                    continue;

                var name = _blob.StringBuffer[unityClass.Name];
                if ((unityClass.Flags & TpkUnityClassFlags.HasReleaseRootNode) == 0)
                    continue;

                rootTypeNodesMap[name] = unityClass.ReleaseRootNode;

                if (isSupportedVersion)
                    break;
            }
        }

        var cacheNodes = new TypeTreeRepr?[_blob.NodeBuffer.Count];
        
        return rootTypeNodesMap.ToDictionary(
            pair => pair.Key,
            pair => TypeTreeRepr.Create(_blob, pair.Value, cacheNodes),
            StringComparer.Ordinal);
    }
}
using AssetRipper.Primitives;
using AssetRipper.Tpk.TypeTrees;

namespace UnityAsset.NET.TypeTreeHelper;

public static class TpkUnityTreeNodeFactory
{
    private static TypeTreeRepr?[] _cache = [];
    private static TpkTypeTreeBlob? _blob;

    public static void Init(TpkTypeTreeBlob blob)
    {
        _blob = blob;
        _cache = new TypeTreeRepr[blob.NodeBuffer.Count];
    }

    public static Dictionary<string, List<(UnityVersion, TypeTreeRepr)>> GetRootTypeNodesAfterVersion(string minimalVersionStr)
    {
        if (_blob is null)
            throw new InvalidOperationException("TpkUnityTreeNodeFactory is not initialized.");

        UnityVersion.TryParse(minimalVersionStr, out var minimalVersion, out _);

        Dictionary<string, HashSet<(UnityVersion version, ushort index)>> rootTypeNodesMap = new();
        foreach (var info in _blob.ClassInformation)
        {
            bool isSupportedVersion = false;
            // versions are sorted
            for (int i = 0; i < info.Classes.Count; i++)
            {
                var (currentVersion, @class) = info.Classes[i];
                if (!isSupportedVersion && i < info.Classes.Count - 1)
                {
                    var (nextVersion, _) = info.Classes[i + 1];
                    if (minimalVersion < nextVersion)
                    {
                        isSupportedVersion = true;
                    }
                    else
                    {
                        continue;
                    }
                }

                if (@class is null)
                    continue;

                var name = _blob.StringBuffer[@class.Name];

                if ((@class.Flags & TpkUnityClassFlags.HasReleaseRootNode) == 0)
                    continue;

                if (!rootTypeNodesMap.ContainsKey(name))
                    rootTypeNodesMap[name] = new();

                rootTypeNodesMap[name].Add((currentVersion, @class.ReleaseRootNode));
            }
        }

        return rootTypeNodesMap.ToDictionary(
            kvp => kvp.Key,
            kvp => kvp.Value.Select(v => (v.version, TypeTreeRepr.Create(_blob, v.index, _cache))).ToList()
        );
    }
}
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Immutable;
using AssetRipper.Primitives;
using AssetRipper.Tpk;
using AssetRipper.Tpk.TypeTrees;

namespace UnityAsset.NET.TypeTreeHelper;

/// <summary>Release type trees for one TPK, shared across version queries.</summary>
public sealed class TpkTypeTreeCatalog
{
    private readonly TpkTypeTreeBlob _blob;
    private readonly TypeTreeRepr?[] _nodes;
    private readonly ConcurrentDictionary<UnityVersion, IReadOnlyDictionary<string, TypeTreeRepr>> _rootsByVersion = new();

    /// <summary>The catalog borrows the blob. Its buffers and class histories must stay unchanged.</summary>
    public TpkTypeTreeCatalog(TpkTypeTreeBlob blob)
    {
        ArgumentNullException.ThrowIfNull(blob);
        _blob = blob;
        _nodes = new TypeTreeRepr?[blob.NodeBuffer.Count];
    }

    public static TpkTypeTreeCatalog Open(string path)
    {
        var data = TpkFile.FromFile(Path.GetFullPath(path)).GetDataBlob();
        if (data is not TpkTypeTreeBlob blob)
            throw new InvalidDataException($"Expected a type tree TPK, got {data.GetType().Name}.");

        return new TpkTypeTreeCatalog(blob);
    }

    public IReadOnlyDictionary<string, TypeTreeRepr> GetRootTypeNodes(string unityVersion) =>
        GetRootTypeNodes(ParseVersion(unityVersion));

    /// <summary>Returns only classes with a release root in the interval containing the requested version.</summary>
    public IReadOnlyDictionary<string, TypeTreeRepr> GetRootTypeNodes(UnityVersion version) =>
        _rootsByVersion.GetOrAdd(version, BuildRootTypeNodes);

    private IReadOnlyDictionary<string, TypeTreeRepr> BuildRootTypeNodes(UnityVersion version)
    {
        var roots = new Dictionary<string, TypeTreeRepr>(StringComparer.Ordinal);
        foreach (var info in _blob.ClassInformation)
        {
            var index = FindActiveIndex(info, version);
            if (index < 0)
                continue;

            var entry = info.Classes[index].Value;
            if (entry is not null && entry.Flags.HasReleaseRootNode())
                roots[_blob.StringBuffer[entry.Name]] = GetNode(entry.ReleaseRootNode);
        }

        return roots.ToFrozenDictionary(StringComparer.Ordinal);
    }

    public IReadOnlyDictionary<string, IReadOnlyList<(UnityVersion Version, TypeTreeRepr Node)>>
        GetRootTypeHistory(string minimumVersion) => GetRootTypeHistory(ParseVersion(minimumVersion));

    /// <summary>Includes the layout active at the minimum and all later release layouts, with original start versions.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<(UnityVersion Version, TypeTreeRepr Node)>>
        GetRootTypeHistory(UnityVersion minimumVersion)
    {
        var history = new Dictionary<string, HashSet<(UnityVersion Version, ushort Index)>>(StringComparer.Ordinal);
        foreach (var info in _blob.ClassInformation)
        {
            var start = Math.Max(0, FindActiveIndex(info, minimumVersion));
            for (var i = start; i < info.Classes.Count; i++)
            {
                var (version, entry) = info.Classes[i];
                if (entry is null || !entry.Flags.HasReleaseRootNode())
                    continue;

                var name = _blob.StringBuffer[entry.Name];
                if (!history.TryGetValue(name, out var entries))
                    history.Add(name, entries = []);
                entries.Add((version, entry.ReleaseRootNode));
            }
        }

        return history.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<(UnityVersion, TypeTreeRepr)>)pair.Value
                .OrderBy(item => item.Version)
                .Select(item => (item.Version, GetNode(item.Index))).ToImmutableArray(),
            StringComparer.Ordinal).AsReadOnly();
    }

    // Each record covers [start, next start), including records where the class is absent.
    // The insertion point after all starts <= version is one past the active record.
    private static int FindActiveIndex(TpkClassInformation info, UnityVersion version)
    {
        int low = 0, high = info.Classes.Count;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (version < info.Classes[middle].Key)
                high = middle;
            else
                low = middle + 1;
        }

        return low - 1;
    }

    private TypeTreeRepr GetNode(ushort index)
    {
        ref var slot = ref _nodes[index];
        if (Volatile.Read(ref slot) is { } cached)
            return cached;

        var node = _blob.NodeBuffer[index];
        var data = new TypeTreeNodeData(
            node.Version, (TypeTreeNodeFlags)node.TypeFlags, node.ByteSize, (TransferMetaFlags)node.MetaFlag,
            RefTypeHash: 0, // TPK nodes have no RefTypeHash.
            TypeName: _blob.StringBuffer[node.TypeName],
            Name: _blob.StringBuffer[node.Name]);
        var children = ImmutableArray.CreateBuilder<TypeTreeRepr>(node.SubNodes.Length);
        foreach (var child in node.SubNodes)
            children.Add(GetNode(child));

        var result = TypeTreeRepr.Intern(data, children.MoveToImmutable());
        return Interlocked.CompareExchange(ref slot, result, null) ?? result;
    }

    private static UnityVersion ParseVersion(string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(value);
        if (!UnityVersion.TryParse(value, out var version, out _))
            throw new FormatException($"Invalid Unity version '{value}'.");
        return version;
    }
}
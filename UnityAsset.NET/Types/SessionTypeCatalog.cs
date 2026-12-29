using System.Collections.Frozen;
using UnityAsset.NET.Diagnostics;
using UnityAsset.NET.Enums;
using UnityAsset.NET.Extensions;
using UnityAsset.NET.Files.SerializedFiles;
using UnityAsset.NET.TypeTreeHelper;

namespace UnityAsset.NET.Types;

/// <summary>One compilation entry per hash, with provenance for individual declarations in this session.</summary>
internal sealed record SessionTypeCatalog(
    FrozenDictionary<Hash128, UnityTypeSource> ByHash,
    FrozenDictionary<SerializedType, UnityTypeSource> ByDeclaration,
    FrozenDictionary<SerializedType, string> Missing)
{
    public static SessionTypeCatalog Collect(
        IEnumerable<SerializedFile> files,
        Func<TpkTypeTreeCatalog> openCatalog,
        ErrorPolicy missingType,
        LoadDiagnosticBag diagnostics)
    {
        var sources = new Dictionary<Hash128, UnityTypeSource>();
        var bindings = new Dictionary<SerializedType, UnityTypeSource>();
        var pending = new List<(SerializedType Type, UnityTypeSourceResolver Resolver)>();
        var byVersion = new Dictionary<(Hash128 Hash, string Version), UnityTypeSource>();
        var unreadable = new Dictionary<SerializedType, string>();

        // Collect file trees first so a stripped file cannot shadow a complete declaration loaded later.
        foreach (var file in files)
        {
            var metadata = file.Metadata;
            var resolver = new UnityTypeSourceResolver(metadata.UnityVersion, openCatalog);
            foreach (var type in metadata.Types)
            {
                var tree = GetFileTree(metadata, type);
                if (tree is null)
                {
                    pending.Add((type, resolver));
                    continue;
                }

                Bind(type, resolver.ResolveFileTree(type.TypeID, tree, isExtracted: !type.HasEmbeddedTypeTree));
            }
        }

        var missing = new HashSet<(int ClassID, string Version)>();
        foreach (var (type, resolver) in pending)
        {
            var version = resolver.Version;
            if (byVersion.TryGetValue((type.TypeHash, version), out var known) && known.ClassID == type.TypeID)
            {
                bindings[type] = known;
                continue;
            }

            if (resolver.ResolveFromTpk(type.TypeID) is { } source)
            {
                Bind(type, source);
                continue;
            }

            var name = ((AssetClassID)type.TypeID).ToString();
            var reason = $"No release type tree for class ID {type.TypeID} in Unity {version}.";
            unreadable[type] = reason;
            if (missing.Add((type.TypeID, version)) && missingType == ErrorPolicy.SkipAndReport)
                diagnostics.Report(LoadProblem.MissingType, reason, new LoadLocation(TypeName: name));
        }

        if (missing.Count > 0 && missingType == ErrorPolicy.Throw)
            throw new NotSupportedException("Missing type trees: " + string.Join(", ",
                missing.Select(item => $"{(AssetClassID)item.ClassID} ({item.ClassID}, Unity {item.Version})")));

        return new SessionTypeCatalog(sources.ToFrozenDictionary(), bindings.ToFrozenDictionary(), unreadable.ToFrozenDictionary());

        void Bind(SerializedType type, UnityTypeSource source)
        {
            if (!sources.TryAdd(type.TypeHash, source))
            {
                var prior = sources[type.TypeHash];
                if (prior.ClassID != source.ClassID || prior.ClassName != source.ClassName ||
                    !prior.TypeTree.Equals(source.TypeTree))
                    throw new InvalidDataException($"Conflicting declarations for type hash {type.TypeHash}: " +
                        $"{prior.ClassName} ({prior.ClassID}, {prior.UnityVersion}) and " +
                        $"{source.ClassName} ({source.ClassID}, {source.UnityVersion}).");
            }

            byVersion.TryAdd((type.TypeHash, source.UnityVersion), source);
            bindings[type] = source;
        }
    }

    private static TypeTreeRepr? GetFileTree(SerializedFileMetadata metadata, SerializedType type)
    {
        if (!metadata.TypeTreeEnabled || type.Nodes.Length == 0)
            return null;

        if (TypeTreeIntern.TryGet(type.TypeHash, out var entry) &&
            ReferenceEquals(entry.Nodes, type.Nodes) && entry.Repr is { } interned)
            return interned;

        return type.Nodes[0].ToTypeTreeRepr(type.Nodes);
    }
}
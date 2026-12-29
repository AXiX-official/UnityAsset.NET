using AssetRipper.Primitives;

namespace UnityAsset.NET.TypeTreeHelper;

/// <summary>Resolves declarations for one file version. A file with its own trees never needs a TPK.</summary>
public sealed class UnityTypeSourceResolver(string unityVersion, Func<TpkTypeTreeCatalog> openCatalog)
{
    private UnityVersion? _version;
    private TpkTypeTreeCatalog? _catalog;

    public string Version => unityVersion;

    public UnityTypeSource ResolveFileTree(int classId, TypeTreeRepr tree, bool isExtracted) =>
        new(classId, tree.TypeName, unityVersion, tree,
            isExtracted ? UnityTypeSourceKind.Extracted : UnityTypeSourceKind.Embedded);

    public UnityTypeSource? ResolveFromTpk(int classId)
    {
        var version = _version ??= TpkTypeTreeCatalog.ParseVersion(unityVersion);
        var catalog = _catalog ??= openCatalog();
        return catalog.TryGetRootType(version, classId, out var root)
            ? new UnityTypeSource(classId, root.ClassName, unityVersion, root.TypeTree, UnityTypeSourceKind.Tpk)
            : null;
    }
}
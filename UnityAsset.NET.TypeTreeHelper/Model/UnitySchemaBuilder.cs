using AssetRipper.Primitives;

namespace UnityAsset.NET.TypeTreeHelper.Model;

public static class UnitySchemaBuilder
{
    public static UnityTypeSchema Build(string name, IReadOnlyList<(UnityVersion version, TypeTreeRepr node)> trees)
    {
        var versions = new List<UnityClassVersion>(trees.Count);
        foreach (var (version, tree) in trees)
            versions.Add(new UnityClassVersion(version.ToString(), tree, Members(tree)));

        return new UnityTypeSchema(name, versions);
    }

    public static UnityTypeSchema Build(string name, string version, TypeTreeRepr tree)
        => new(name, [new UnityClassVersion(version, tree, Members(tree))]);

    public static UnityTypeSchema Build(string name, TypeTreeRepr tree) => Build(name, string.Empty, tree);

    private static List<UnityMember> Members(TypeTreeRepr tree)
    {
        var members = new List<UnityMember>(tree.SubNodes.Length);
        foreach (var node in tree.SubNodes)
            members.Add(new UnityMember(
                node.Name,
                node.TypeName,
                UnityTypeResolver.GetTypeName(node),
                node.RequiresAlign,
                node));

        return members;
    }
}
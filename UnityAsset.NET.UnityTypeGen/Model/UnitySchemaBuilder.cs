using AssetRipper.Primitives;
using UnityAsset.NET.TypeTreeHelper;
using UnityAsset.NET.TypeTreeHelper.Model;

namespace UnityAsset.NET.UnityTypeGen.Model;

internal static class UnitySchemaBuilder
{
    public static UnityTypeSchema Build(string name, IReadOnlyList<(UnityVersion version, TypeTreeRepr node)> trees)
    {
        var versions = new List<UnityClassVersion>(trees.Count);
        foreach (var (version, tree) in trees)
        {
            var members = new List<UnityMember>(tree.SubNodes.Length);
            foreach (var node in tree.SubNodes)
                members.Add(new UnityMember(node.Name, UnityTypeResolver.GetTypeName(node)));

            versions.Add(new UnityClassVersion(version.ToString(), tree.IsNamed, members));
        }

        return new UnityTypeSchema(name, versions);
    }
}
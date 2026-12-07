using UnityAsset.NET.TypeTreeHelper.Compiler;

namespace UnityAsset.NET.TypeTreeHelper.Model;

public sealed record UnityClassVersion(string UnityVersion, TypeTreeRepr Tree, IReadOnlyList<UnityMember> Members);

public sealed record UnityMemberProjection(string Name, string ResolvedType, bool IsVersionOptional);

public sealed record UnityTypeSchema(string Name, IReadOnlyList<UnityClassVersion> Versions)
{
    public bool IsNamedAsset => Versions.All(version => Helper.IsNamedAsset(version.Tree));
    
    public IReadOnlyList<UnityMemberProjection> Members()
    {
        var isNamedAsset = IsNamedAsset;
        var order = new List<string>();
        var types = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (var version in Versions)
        foreach (var member in version.Members)
        {
            if (isNamedAsset && member.Name == "m_Name")
                continue;

            if (!types.TryGetValue(member.Name, out var seen))
            {
                seen = [];
                types[member.Name] = seen;
                order.Add(member.Name);
            }

            seen.Add(member.ResolvedType);
        }

        var members = new List<UnityMemberProjection>(order.Count);
        foreach (var name in order)
        {
            var seen = types[name];
            members.Add(new UnityMemberProjection(
                name,
                UnityTypeResolver.GetUnionType(seen),
                seen.Count != Versions.Count));
        }

        return members;
    }
}
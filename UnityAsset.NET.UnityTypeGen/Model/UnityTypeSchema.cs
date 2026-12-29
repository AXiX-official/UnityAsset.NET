namespace UnityAsset.NET.UnityTypeGen.Model;

internal sealed record UnityClassVersion(string UnityVersion, bool IsNamed, IReadOnlyList<UnityMember> Members);

internal sealed record UnityMemberProjection(string Name, string ResolvedType, bool IsVersionOptional);

internal sealed record UnityTypeSchema(string Name, IReadOnlyList<UnityClassVersion> Versions)
{
    private static readonly Dictionary<(string, string), string> NumericUnifyMap = new()
    {
        { ("sbyte", "byte"), "byte" },
        { ("byte", "sbyte"), "byte" },
        { ("short", "ushort"), "ushort" },
        { ("ushort", "short"), "ushort" },
        { ("int", "uint"), "uint" },
        { ("uint", "int"), "uint" },
        { ("long", "ulong"), "ulong" },
        { ("ulong", "long"), "ulong" },
    };

    public bool IsNamedAsset => Versions.All(version => version.IsNamed);
    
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
                GetUnionType(seen),
                seen.Count != Versions.Count));
        }

        return members;
    }

    private static string GetUnionType(IReadOnlyList<string> types)
    {
        var uniqueTypes = types.Distinct().ToList();

        if (uniqueTypes.Count == 1)
            return types[0];

        if (uniqueTypes.Count == 2 && NumericUnifyMap.TryGetValue((uniqueTypes[0], uniqueTypes[1]), out var unified))
            return unified;

        return $"RefSum<{string.Join(", ", uniqueTypes)}>";
    }
}
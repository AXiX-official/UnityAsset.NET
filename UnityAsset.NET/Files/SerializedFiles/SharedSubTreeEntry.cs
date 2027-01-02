namespace UnityAsset.NET.Files.SerializedFiles;

/// <summary>One entry of a SerializedFile's v26 shared-subtree table.</summary>
public sealed class SharedSubTreeEntry
{
    public Hash128 Hash;
    public SubTreeInfo? Info;

    public SharedSubTreeEntry(Hash128 hash, SubTreeInfo? info)
    {
        Hash = hash;
        Info = info;
    }
}
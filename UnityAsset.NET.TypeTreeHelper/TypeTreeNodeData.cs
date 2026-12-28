namespace UnityAsset.NET.TypeTreeHelper;

/// <summary>The immutable declaration of a single Unity field, independent of its children.</summary>
public sealed record TypeTreeNodeData(
    short Version, TypeTreeNodeFlags TypeFlags, int ByteSize,
    TransferMetaFlags MetaFlags, ulong RefTypeHash, string TypeName, string Name)
{
    public bool Equals(TypeTreeNodeData? other) =>
        ReferenceEquals(this, other) ||
        (other is not null && Version == other.Version && TypeFlags == other.TypeFlags &&
         ByteSize == other.ByteSize && MetaFlags == other.MetaFlags && RefTypeHash == other.RefTypeHash &&
         TypeName == other.TypeName && Name == other.Name);

    // A field's own name is part of its identity but does not change the layout of its type.
    internal TypeTreeHash StartLayoutHash()
    {
        var hash = new TypeTreeHash();
        hash.Add(TypeName);
        hash.Add(Version);
        hash.Add((int)TypeFlags);
        hash.Add(ByteSize);
        hash.Add(unchecked((int)MetaFlags));
        hash.Add(unchecked((int)RefTypeHash));
        hash.Add(unchecked((int)(RefTypeHash >> 32)));
        return hash;
    }

    public override int GetHashCode()
    {
        var hash = StartLayoutHash();
        hash.Add(Name);
        return hash.Value;
    }
}
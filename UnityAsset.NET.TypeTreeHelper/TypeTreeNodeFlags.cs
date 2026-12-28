namespace UnityAsset.NET.TypeTreeHelper;

[Flags]
public enum TypeTreeNodeFlags : byte
{
    None              = 0x00,
    Array             = 0x01,
    Ref               = 0x02,
    Registry          = 0x04,
    ArrayOfRefs       = 0x08,
    HasSerializedRefs = 0x10,
    SharedSubTree     = 0x20,
}

public static class TypeTreeNodeFlagsExtensions
{
    public static bool HasSerializedRefs(this TypeTreeNodeFlags flags) => (flags & TypeTreeNodeFlags.HasSerializedRefs) != 0;
}
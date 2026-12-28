namespace UnityAsset.NET.TypeTreeHelper;

public enum NodeType : byte
{
    Boolean,
    // Char,  (reserved for two-byte characters with CharPropertyMask)
    Int8,
    UInt8,
    Int16,
    UInt16,
    Int32,
    UInt32,
    Int64,
    UInt64,
    Single,
    Double,
    Vector,
    Array,
    String,
    Pair,
    Map,
    TypelessData,
    Class,
    PPtr,
}

public static class NodeTypeExtensions
{
    public static bool IsPrimitive(this NodeType type) => type is NodeType.Boolean or NodeType.Int8 or NodeType.UInt8
        or NodeType.Int16 or NodeType.UInt16 or NodeType.Int32 or NodeType.UInt32
        or NodeType.Int64 or NodeType.UInt64 or NodeType.Single or NodeType.Double or NodeType.String;
    
    public static bool IsSequence(this NodeType type) => type is NodeType.Vector or NodeType.Array;
}
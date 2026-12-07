namespace UnityAsset.NET.TypeTreeHelper;

public enum NodeKind : byte
{
    SInt8,
    UInt8,
    Char,
    Int16,
    UInt16,
    Int32,
    UInt32,
    Int64,
    UInt64,
    Single,
    Double,
    Boolean,
    String,
    Map,
    TypelessData,
    
    /// <summary>A count-prefixed sequence, either direct or inside an Array wrapper.</summary>
    Array,

    /// <summary>A structure whose subnodes are its members.</summary>
    Class,
    Pair,
    PPtr,
}

internal static class NodeKinds
{
    internal static NodeKind FromTypeName(string typeName) => typeName switch
    {
        "SInt8" => NodeKind.SInt8,
        "UInt8" => NodeKind.UInt8,
        "char" => NodeKind.Char,
        "short" or "SInt16" => NodeKind.Int16,
        "UInt16" or "unsigned short" => NodeKind.UInt16,
        "int" or "SInt32" => NodeKind.Int32,
        "UInt32" or "unsigned int" or "Type*" => NodeKind.UInt32,
        "long long" or "SInt64" => NodeKind.Int64,
        "UInt64" or "unsigned long long" or "FileSize" => NodeKind.UInt64,
        "float" => NodeKind.Single,
        "double" => NodeKind.Double,
        "bool" => NodeKind.Boolean,
        "string" => NodeKind.String,
        "map" => NodeKind.Map,
        "TypelessData" => NodeKind.TypelessData,
        "vector" or "staticvector" or "set" or "Array" => NodeKind.Array,
        "pair" => NodeKind.Pair,
        _ when typeName.StartsWith("PPtr<", StringComparison.Ordinal) && typeName.EndsWith('>') => NodeKind.PPtr,
        _ => NodeKind.Class,
    };
}
namespace UnityAsset.NET.TypeTreeHelper.Model;

internal static class PrimitiveTypeMapping
{
    internal static string GetCSharpPrimitiveType(NodeType type) => Primitive(type).Type;
    internal static string GetReaderMethodName(NodeType type) => "Read" + Primitive(type).Method;
    internal static string GetWriterMethodName(NodeType type) => "Write" + Primitive(type).Method;

    // C# storage and both IO methods must describe the same wire width. Unity char occupies one byte.
    private static (string Type, string Method) Primitive(NodeType type) => type switch
    {
        NodeType.Int8 => ("sbyte", "SByte"),
        NodeType.UInt8 => ("byte", "Byte"),
        NodeType.Int16 => ("short", "Int16"),
        NodeType.UInt16 => ("ushort", "UInt16"),
        NodeType.Int32 => ("int", "Int32"),
        NodeType.UInt32 => ("uint", "UInt32"),
        NodeType.Int64 => ("long", "Int64"),
        NodeType.UInt64 => ("ulong", "UInt64"),
        NodeType.Single => ("float", "Single"),
        NodeType.Double => ("double", "Double"),
        NodeType.Boolean => ("bool", "Boolean"),
        NodeType.String => ("string", "SizedString"),
        _ => throw new NotSupportedException($"No primitive IO mapping for {type}."),
    };
}

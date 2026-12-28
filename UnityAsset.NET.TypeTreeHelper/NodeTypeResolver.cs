using System.Diagnostics;

namespace UnityAsset.NET.TypeTreeHelper;

/// <summary>Classifies Unity layouts before either generator chooses a C# representation.</summary>
internal static class NodeTypeResolver
{
    public static NodeType Resolve(TypeTreeNodeData data, ReadOnlySpan<TypeTreeRepr> children)
    {
        if (children.IsEmpty)
            return ResolveLeaf(data);

        if (data.TypeName is ("Array" or "TypelessData" or "fixed_bitset") &&
            children is [{ Name: "size", Type: NodeType.Int32 or NodeType.UInt32 }, { Name: "data" } element])
        {
            if (data.TypeName != "TypelessData")
                return NodeType.Array;
            if (element.Type != NodeType.UInt8)
                throw new InvalidDataException($"Expected byte data in TypelessData {data.Name}.");
            return NodeType.TypelessData;
        }

        if (children is [{ Type: NodeType.Array } array])
        {
            return data.TypeName switch
            {
                "string" => array.Element.Type == NodeType.UInt8 ? NodeType.String : NodeType.Class,
                "map" => array.Element.Type == NodeType.Pair ? NodeType.Map : NodeType.Class,
                "vector" or "staticvector" or "set" or "fixed_array" or "fixed_bitset" => NodeType.Vector,
                _ when array.Name == "Array" && IsNamedVector(data.TypeName, array.Element) => NodeType.Vector,
                _ => NodeType.Class,
            };
        }

        if (data.TypeName == "pair" && children is [{ Name: "first" }, { Name: "second" }])
            return NodeType.Pair;

        if (data.TypeName.StartsWith("PPtr<", StringComparison.Ordinal) && data.TypeName.EndsWith('>') &&
            children is [{ Name: "m_FileID", SubNodes.IsEmpty: true }, { Name: "m_PathID", SubNodes.IsEmpty: true }])
            return NodeType.PPtr;

        return NodeType.Class;
    }

    // Unity can name a List<T> after T. Unity 3 also used Generic Mono for its elements.
    private static bool IsNamedVector(string typeName, TypeTreeRepr element) =>
        element.TypeName == typeName || element.TypeName == "Generic Mono" || element.IsManagedReference;

    private static NodeType ResolveLeaf(TypeTreeNodeData data) => data.TypeName switch
    {
        "bool" => Scalar(data, NodeType.Boolean, 1),
        "char" when data.ByteSize == 2 => UnsupportedCharacter(data), // NodeType.Char
        "char" or "UInt8" => Scalar(data, NodeType.UInt8, 1),
        "SInt8" => Scalar(data, NodeType.Int8, 1),
        "short" or "SInt16" => Scalar(data, NodeType.Int16, 2),
        "ushort" or "UInt16" or "unsigned short" => data.MetaFlags.IsCharPropertyMask()
            ? UnsupportedCharacter(data) // NodeType.Char
            : Scalar(data, NodeType.UInt16, 2),
        "int" or "SInt32" => Scalar(data, NodeType.Int32, 4),
        "uint" or "UInt32" or "unsigned int" or "Type*" => Scalar(data, NodeType.UInt32, 4),
        "long long" or "SInt64" => Scalar(data, NodeType.Int64, 8),
        "UInt64" or "unsigned long long" or "FileSize" => Scalar(data, NodeType.UInt64, 8),
        "float" => Scalar(data, NodeType.Single, 4),
        "double" => Scalar(data, NodeType.Double, 8),
        // Unity 6000.3 exposes int m_Data, 6000.5 exposes ulong m_rawData.
        "EntityId" => data.ByteSize switch
        {
            4 => NodeType.Int32,
            8 => NodeType.UInt64,
            _ => throw InvalidWidth(data, "4 or 8"),
        },
        _ => NodeType.Class,
    };

    private static NodeType Scalar(TypeTreeNodeData data, NodeType type, int width) =>
        data.ByteSize == width ? type : throw InvalidWidth(data, width.ToString());

    private static InvalidDataException InvalidWidth(TypeTreeNodeData data, string expected) =>
        new($"Unexpected ByteSize={data.ByteSize} for {data.TypeName} {data.Name}, expected {expected} bytes.");

    // Restore NodeType.Char only after adding two-byte character support to both backends.
    private static NodeType UnsupportedCharacter(TypeTreeNodeData data) =>
        throw new UnreachableException($"Unexpected NodeType.Char for {data.TypeName} {data.Name} " +
            $"(ByteSize={data.ByteSize}, MetaFlags={data.MetaFlags} [0x{(uint)data.MetaFlags:X8}], Version={data.Version}).");
}
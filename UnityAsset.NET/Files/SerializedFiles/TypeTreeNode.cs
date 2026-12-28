using System.Text;
using UnityAsset.NET.Enums;
using UnityAsset.NET.IO;
using UnityAsset.NET.TypeTreeHelper;

namespace UnityAsset.NET.Files.SerializedFiles;

public class TypeTreeNode
{
    public TypeTreeNodeData Data;

    public Int16 Version
    {
        get => Data.Version;
        set => Data = Data with { Version = value };
    }
    public byte Level;
    public TypeTreeNodeFlags TypeFlags
    {
        get => Data.TypeFlags;
        set => Data = Data with { TypeFlags = value };
    }
    public UInt32 TypeStringOffset;
    public UInt32 NameStringOffset;
    public Int32 ByteSize
    {
        get => Data.ByteSize;
        set => Data = Data with { ByteSize = value };
    }
    public UInt32 Index;
    public TransferMetaFlags MetaFlags
    {
        get => Data.MetaFlags;
        set => Data = Data with { MetaFlags = value };
    }
    public UInt64 RefTypeHash
    {
        get => Data.RefTypeHash;
        set => Data = Data with { RefTypeHash = value };
    }
    public string TypeName
    {
        get => Data.TypeName;
        set => Data = Data with { TypeName = value };
    }
    public string Name
    {
        get => Data.Name;
        set => Data = Data with { Name = value };
    }

    public TypeTreeNode(Int16 version, byte level, TypeTreeNodeFlags typeFlags,
        UInt32 typeStringOffset, UInt32 nameStringOffset, Int32 byteSize, UInt32 index, TransferMetaFlags metaFlags,
        UInt64 refTypeHash = 0)
    {
        Data = new TypeTreeNodeData(version, typeFlags, byteSize, metaFlags, refTypeHash, String.Empty, String.Empty);
        Level = level;
        TypeStringOffset = typeStringOffset;
        NameStringOffset = nameStringOffset;
        Index = index;
    }

    public TypeTreeNode(TypeTreeNode node)
    {
        Data = node.Data;
        Level = node.Level;
        TypeStringOffset = node.TypeStringOffset;
        NameStringOffset = node.NameStringOffset;
        Index = node.Index;
    }

    public static TypeTreeNode Parse(IReader reader, SerializedFileFormatVersion version) => new(
        reader.ReadInt16(),
        reader.ReadByte(),
        (TypeTreeNodeFlags)reader.ReadByte(),
        reader.ReadUInt32(),
        reader.ReadUInt32(),
        reader.ReadInt32(),
        reader.ReadUInt32(),
        (TransferMetaFlags)reader.ReadUInt32(),
        version >= SerializedFileFormatVersion.TypeTreeNodeWithTypeFlags 
            ? reader.ReadUInt64()
            : 0
    );

    public void Serialize(IWriter writer)
    {
        writer.WriteInt16(Version);
        writer.WriteByte(Level);
        writer.WriteByte((byte)TypeFlags);
        writer.WriteUInt32(TypeStringOffset);
        writer.WriteUInt32(NameStringOffset);
        writer.WriteInt32(ByteSize);
        writer.WriteUInt32(Index);
        writer.WriteUInt32((uint)MetaFlags); 
        writer.WriteUInt64(RefTypeHash);
    }
    
    public override string ToString()
    {
        StringBuilder sb = new StringBuilder();
        sb.Append($"Version: {Version} | ");
        sb.Append($"Level: {Level} | ");
        sb.Append($"TypeFlags: {TypeFlags} | ");
        sb.Append($"TypeStringOffset: {TypeStringOffset} | ");
        sb.Append($"Type: {TypeName} | ");
        sb.Append($"NameStringOffset: {NameStringOffset} | ");
        sb.Append($"Name: {Name} | ");
        sb.Append($"ByteSize: {ByteSize} | ");
        sb.Append($"Index: {Index} | ");
        sb.Append($"MetaFlags: {MetaFlags} | ");
        sb.Append($"RefTypeHash: {RefTypeHash}");
        return sb.ToString();
    }
}
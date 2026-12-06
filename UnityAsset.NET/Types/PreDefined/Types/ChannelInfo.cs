using UnityAsset.NET.IO;

namespace UnityAsset.NET.Types.PreDefined.Types;

public struct ChannelInfo : IPreDefinedInterface
{
    public string ClassName => "ChannelInfo";
    public byte stream { get; set; }
    public byte offset { get; set; }
    public byte format { get; set; }
    public byte dimension { get; set; }
    
    /// <summary>The component count, excluding the flags stored in the upper four bits.</summary>
    public byte GetMaskedDimension()
    {
        return (byte)(dimension & 0xF);
    }
    
    public ChannelInfo(IReader reader)
    {
        stream = reader.ReadByte();
        offset = reader.ReadByte();
        format = reader.ReadByte();
        dimension = reader.ReadByte();
    }
    
    public void Write(IWriter writer)
    {
        writer.WriteByte(stream);
        writer.WriteByte(offset);
        writer.WriteByte(format);
        writer.WriteByte(dimension);
    }

    public AssetNode? ToAssetNode(string name = "Base")
    {
        var rootAssetNode = new AssetNode
        {
            Name = name,
            TypeName = "ChannelInfo"
        };
        rootAssetNode.Children.Add(new AssetNode { Name = "stream", TypeName = "UInt8", Value = stream });
        rootAssetNode.Children.Add(new AssetNode { Name = "offset", TypeName = "UInt8", Value = offset });
        rootAssetNode.Children.Add(new AssetNode { Name = "format", TypeName = "UInt8", Value = format });
        rootAssetNode.Children.Add(new AssetNode { Name = "dimension", TypeName = "UInt8", Value = dimension });
        return rootAssetNode;
    }
}

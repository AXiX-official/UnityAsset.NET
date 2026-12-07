using UnityAsset.NET.IO;

namespace UnityAsset.NET.Types.PreDefined.Types;

public sealed class PPtrRef : IUnityObject
{
    public PPtrRef(int fileID, long pathID)
    {
        m_FileID = fileID;
        m_PathID = pathID;
    }

    public PPtrRef(IReader reader)
    {
        m_FileID = reader.ReadInt32();
        m_PathID = reader.ReadInt64();
    }

    public string ClassName => "PPtr";
    public int m_FileID { get; set; }
    public long m_PathID { get; set; }

    public void Write(IWriter writer)
    {
        writer.WriteInt32(m_FileID);
        writer.WriteInt64(m_PathID);
    }

    public AssetNode? ToAssetNode(string name = "Base")
        => Describe(name, ClassName, m_FileID, m_PathID);
    
    internal static AssetNode Describe(string name, string typeName, int fileId, long pathId)
    {
        var root = new AssetNode { Name = name, TypeName = typeName };
        root.Children.Add(new AssetNode { Name = "m_FileID", TypeName = "UInt32", Value = fileId });
        root.Children.Add(new AssetNode { Name = "m_PathID", TypeName = "UInt64", Value = pathId });
        return root;
    }
}

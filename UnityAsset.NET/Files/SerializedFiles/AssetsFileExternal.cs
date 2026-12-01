using System.Text;
using UnityAsset.NET.Enums;
using UnityAsset.NET.IO;

namespace UnityAsset.NET.Files.SerializedFiles;

public class AssetsFileExternal
{
    public string VirtualAssetPathName;
    public GUID128 Guid;
    public AssetsFileExternalType Type;
    public string PathName;
    public string OriginalPathName;
    public string FileName;

    public AssetsFileExternal(string virtualAssetPathName, GUID128 guid, AssetsFileExternalType type, string pathName,
        string originalPathName)
    {
        VirtualAssetPathName = virtualAssetPathName;
        Guid = guid;
        Type = type;
        PathName = pathName;
        OriginalPathName = originalPathName;
        FileName = PathName.Split('/')[^1];
    }

    public static AssetsFileExternal Parse(IReader reader)
    {
        if (!reader.TryReadNullTerminatedString(out var virtualAssetPathName))
            throw new InvalidDataException("Failed to read virtual asset path name.");
        var guid = new GUID128(reader);
        var type = (AssetsFileExternalType)reader.ReadInt32();
        if (!reader.TryReadNullTerminatedString(out var pathName))
            throw new InvalidDataException("Failed to read path name.");
        var originalPathName = pathName;
        
        // workaround from https://github.com/nesrak1/AssetsTools.NET/blob/main/AssetTools.NET/Standard/AssetsFileFormat/AssetsFileExternal.cs#L51
        if (pathName == "resources/unity_builtin_extra") 
            pathName = "Resources/unity_builtin_extra";
        else if (pathName == "library/unity default resources" || pathName == "Library/unity default resources")
            pathName = "Resources/unity default resources";
        else if (pathName == "library/unity editor resources" || pathName == "Library/unity editor resources")
            pathName = "Resources/unity editor resources";
        return new AssetsFileExternal(virtualAssetPathName, guid, type, pathName, originalPathName);
    }

    public void Serialize(IWriter writer)
    {
        writer.WriteNullTerminatedString(VirtualAssetPathName);
        Guid.Serialize(writer);
        writer.WriteInt32((Int32)Type);
        writer.WriteNullTerminatedString(OriginalPathName);
    }
    
    public override string ToString()
    {
        StringBuilder sb = new StringBuilder();
        sb.Append("AssetsFileExternal: ");
        sb.AppendLine($"VirtualAssetPathName: {VirtualAssetPathName} | ");
        sb.AppendLine($"GUID: {Guid} | ");
        sb.AppendLine($"Type: {Type} | ");
        sb.AppendLine($"PathName: {PathName} | ");
        sb.AppendLine($"OriginalPathName: {OriginalPathName} | ");
        return sb.ToString();
    }
}
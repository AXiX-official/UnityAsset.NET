using UnityAsset.NET.Enums;
using UnityAsset.NET.IO;

namespace UnityAsset.NET.Files.SerializedFiles;

// Based on https://github.com/aelurum/AssetStudioMod; blob version and serialization follow AssetRipper:
// https://github.com/AssetRipper/AssetRipper/blob/master/Source/AssetRipper.IO.Files/SerializedFiles/Parser/TypeTrees/TypeTree.Blob.cs
public class SubTreeInfo
{
    public TypeTreeNode[] Nodes;
    public Hash128[] SubTreeDependencies;
    public byte[]? StringBufferBytes;
    public int TypeTreeBlobVersion { get; }
    
    public SubTreeInfo(TypeTreeNode[] nodes, Hash128[] subTreeDependencies, byte[]? stringBufferBytes = null, int typeTreeBlobVersion = 0)
    {
        Nodes = nodes;
        SubTreeDependencies = subTreeDependencies;
        StringBufferBytes = stringBufferBytes;
        TypeTreeBlobVersion = typeTreeBlobVersion;
    }
    
    public static SubTreeInfo Parse(IReader reader, SerializedFileFormatVersion version)
    {
        SerializedType.ReadTypeTreeBlob(reader, version, out var nodes, out var stringBufferBytes, out var typeTreeBlobVersion, out var subTreeDependencies);
        return new SubTreeInfo(nodes, subTreeDependencies, stringBufferBytes, typeTreeBlobVersion);
    }

    public void Serialize(IWriter writer, SerializedFileFormatVersion version)
    {
        SerializedType.WriteTypeTreeBlob(writer, version, Nodes, StringBufferBytes, SubTreeDependencies, TypeTreeBlobVersion);
    }
}
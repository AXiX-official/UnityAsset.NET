using System.Text;
using UnityAsset.NET.Enums;
using UnityAsset.NET.IO;

namespace UnityAsset.NET.Files.SerializedFiles;

public sealed class SerializedFileMetadata
{
    public string UnityVersion;
    public BuildTarget TargetPlatform;
    public bool TypeTreeEnabled;
    public SerializedType[] Types;
    public AssetFileInfo[] AssetInfos;
    public AssetPPtr[] ScriptTypes;
    public AssetsFileExternal[] Externals;
    public SerializedType[]? RefTypes;
    public string UserInformation;
    public Dictionary<Hash128, List<SerializedType>> ExtractedTypeTrees;
    
    public SerializedFileMetadata(string unityVersion, BuildTarget targetPlatform, bool typeTreeEnabled,
        SerializedType[] types, AssetFileInfo[] assetInfos, AssetPPtr[] scriptTypes,
        AssetsFileExternal[] externals,SerializedType[]? refTypes, string userInformation, Dictionary<Hash128, List<SerializedType>> extractedTypeTrees)
    {
        UnityVersion = unityVersion;
        TargetPlatform = targetPlatform;
        TypeTreeEnabled = typeTreeEnabled;
        Types = types;
        AssetInfos = assetInfos;
        ScriptTypes = scriptTypes;
        Externals = externals;
        RefTypes = refTypes;
        UserInformation = userInformation;
        ExtractedTypeTrees = extractedTypeTrees;
    }
    
    /// <summary>
    /// Reads one file's metadata. <paramref name="sharedSubTrees"/> is the table this file's sub-tree references resolve
    /// against; a load passes one table to every file it opens, because a type tree whose blob was extracted names a
    /// sub-tree that lives in another file. Omitting it gives the parse a table of its own, which keeps a standalone
    /// read self-contained instead of reaching into whatever some other session happened to parse first.
    /// </summary>
    public static SerializedFileMetadata Parse(IReader reader, SerializedFileFormatVersion version,
        SharedSubTreeTable? sharedSubTrees = null)
    {
        sharedSubTrees ??= new SharedSubTreeTable();

        if (!reader.TryReadNullTerminatedString(out var unityVersion))
            throw new IOException("Failed to read Unity version string");
        var targetPlatform = (BuildTarget)reader.ReadUInt32();
        var typeTreeEnabled = reader.ReadBoolean();
        var extractedTypeTrees = new Dictionary<Hash128, List<SerializedType>>();
        var types = reader.ReadArray(
            r => SerializedType.Parse(r, version, typeTreeEnabled, false, extractedTypeTrees)
            );
        int assetCount = reader.ReadInt32();
        reader.Align(4);
        var assetInfos = reader.ReadArray(
            assetCount, 
            r => AssetFileInfo.Parse(r, version, types)
            );
        var scriptTypes = reader.ReadArray(AssetPPtr.Parse);
        var externals = reader.ReadArray(AssetsFileExternal.Parse);
        SerializedType[]? refTypes = version >= SerializedFileFormatVersion.SupportsRefObject ?
            reader.ReadArray(r => SerializedType.Parse(r, version, typeTreeEnabled, true, extractedTypeTrees)) :
            null;
        // Based on https://github.com/aelurum/AssetStudioMod
        if (version >= SerializedFileFormatVersion.SharedSubTreeSupport)
        {
            var sharedSubtreeCount = reader.ReadUInt32();
            for (var i = 0; i < sharedSubtreeCount; i++)
            {
                var subTreeHash = new Hash128(reader);
                var subTreeBlobSize = reader.ReadInt32();
                var subTreeInfo = subTreeBlobSize > 0
                    ? SubTreeInfo.Parse(reader, version)
                    : null; //extracted subTree
                sharedSubTrees.TryAdd(subTreeHash, subTreeInfo);
            }
            
            foreach (var serializedType in types)
            {
                if (serializedType.SubTreeHashList.Length == 0)
                    continue;

                serializedType.Nodes = ResolveSubTrees(serializedType.Nodes,
                    serializedType.SubTreeHashList, sharedSubTrees) ?? [];
            }
        }
        if (!reader.TryReadNullTerminatedString(out var userInformation))
            throw new IOException("Failed to read user information");
        return new SerializedFileMetadata(unityVersion, targetPlatform, typeTreeEnabled, types, assetInfos, scriptTypes, externals, refTypes, userInformation, extractedTypeTrees);
    }
    
    // Based on https://github.com/aelurum/AssetStudioMod
    internal static TypeTreeNode[]? ResolveSubTrees(TypeTreeNode[] nodes, Hash128[] subTreeHashes,
        SharedSubTreeTable sharedSubTrees)
        => ResolveSubTrees(nodes, subTreeHashes, sharedSubTrees, new HashSet<Hash128>());

    private static TypeTreeNode[]? ResolveSubTrees(TypeTreeNode[] nodes, Hash128[] subTreeHashes,
        SharedSubTreeTable sharedSubTrees, HashSet<Hash128> resolving)
    {
        var nodeList = nodes.ToList();
        for (var i = 0; i < nodeList.Count; i++)
        {
            var node = nodeList[i];
            var isSharedSubTreeNode = ((int)node.TypeFlags & 0x20) != 0;
            if (!isSharedSubTreeNode)
                continue;

            var hashIndex = (int)node.RefTypeHash;
            if ((uint)hashIndex >= (uint)subTreeHashes.Length)
            {
                return Fail($"Shared subtree index {hashIndex} is outside the subtree hash list of " +
                            $"the \"{node.TypeName}\" type");
            }

            var subtreeHash = subTreeHashes[hashIndex];
            if (!sharedSubTrees.TryGet(subtreeHash, out var subTreeInfo) || subTreeInfo is null)
            {
                return Fail($"Can't find a shared subtree for the \"{node.TypeName}\" type");
            }

            if (subTreeInfo.Nodes.Length == 0)
            {
                return Fail($"Shared subtree for the \"{node.TypeName}\" type has no base node");
            }

            if (!resolving.Add(subtreeHash))
            {
                return Fail($"Cyclic shared subtree for the \"{node.TypeName}\" type");
            }

            try
            {
                if (subTreeInfo.SubTreeDependencies.Length > 0)
                {
                    var resolved = ResolveSubTrees(subTreeInfo.Nodes, subTreeInfo.SubTreeDependencies,
                        sharedSubTrees, resolving);
                    if (resolved is null)
                        return null;

                    subTreeInfo.Nodes = resolved;
                }
            }
            finally
            {
                resolving.Remove(subtreeHash);
            }

            node.TypeFlags = subTreeInfo.Nodes[0].TypeFlags;
            for (var k = 1; k < subTreeInfo.Nodes.Length; k++) //skip Base node
            {
                var subTreeNode = new TypeTreeNode(subTreeInfo.Nodes[k]); //deep copy
                subTreeNode.Level += node.Level;
                subTreeNode.Index = node.Index + (uint)k;
                nodeList.Insert(i + k, subTreeNode);
            }
            i += subTreeInfo.Nodes.Length - 1;
        }

        foreach (var node in nodeList)
        {
            if (((int)node.TypeFlags & 0x20) != 0)
                return Fail($"Shared subtree node \"{node.TypeName}\" remained unresolved");
        }

        return nodeList.ToArray();
    }

    private static TypeTreeNode[]? Fail(string message)
    {
        if (Setting.ThrowOnTypeTreeResolutionFailure)
            throw new InvalidDataException(message);

        return null;
    }

    public void Serialize(IWriter writer, SerializedFileFormatVersion version)
    {
        writer.WriteNullTerminatedString(UnityVersion);
        writer.WriteUInt32((UInt32)TargetPlatform);
        writer.WriteBoolean(TypeTreeEnabled);
        writer.WriteArrayWithCount(Types, (d, type) => type.Serialize(d, version, TypeTreeEnabled, false));
        writer.WriteInt32(AssetInfos.Length);
        writer.Align(4);
        writer.WriteArray(AssetInfos, (d, assetInfo) => assetInfo.Serialize(d, version));
        writer.WriteArrayWithCount(ScriptTypes, (d, assetPPtr) => assetPPtr.Serialize(d));
        writer.WriteArrayWithCount(Externals, (d, external) => external.Serialize(d));
        if (version >= SerializedFileFormatVersion.SupportsRefObject)
        {
            if (RefTypes == null)
                throw new NullReferenceException("RefTypes is null");
            writer.WriteArrayWithCount(RefTypes, (d, type) => type.Serialize(d, version, TypeTreeEnabled, true));
        }

        // TODO:
        /*if (version >= SerializedFileFormatVersion.SharedSubTreeSupport)
        {
            var sharedSubtreeTypes = Types.Where(t => t.SubTreeHashList.Length != 0).ToArray();
            writer.WriteInt32(sharedSubtreeTypes.Length);
            foreach (var type in sharedSubtreeTypes)
            {
                
            }
        }*/
        writer.WriteNullTerminatedString(UserInformation);
    }
    public override string ToString()
    {
        StringBuilder sb = new StringBuilder();
        sb.AppendFormat("UnityVersion: {0} | ", UnityVersion);
        sb.AppendFormat("Platform: {0} | ", TargetPlatform);
        sb.AppendFormat("TypeTreeEnabled: {0} | ", TypeTreeEnabled);
        sb.AppendFormat("Types: {0} | ", Types.Length);
        sb.AppendFormat("AssetInfos: {0} | ", AssetInfos.Length);
        sb.AppendFormat("ScriptTypes: {0} | ", ScriptTypes.Length);
        sb.AppendFormat("Externals: {0} | ", Externals.Length);
        sb.AppendFormat("RefTypes: {0} | ", RefTypes?.Length ?? 0);
        sb.AppendFormat("UserInformation: {0}", UserInformation);
        return sb.ToString();
    }
}
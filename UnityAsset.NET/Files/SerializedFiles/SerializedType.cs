using System.Text;
using UnityAsset.NET.Enums;
using UnityAsset.NET.Extensions;
using UnityAsset.NET.IO;
using UnityAsset.NET.IO.Reader;
using UnityAsset.NET.IO.Writer;
using static UnityAsset.NET.Enums.SerializedFileFormatVersion;

namespace UnityAsset.NET.Files.SerializedFiles;

public sealed class SerializedType
{
    public Int32 TypeID;
    public bool IsStrippedType;
    public Int16 ScriptTypeIndex;
    public Hash128? ScriptIdHash;
    public Hash128 TypeHash;
    public Hash128? TypeTreeHash;
    public bool IsRefType;
    // Captured before an external type tree can populate Nodes.
    internal bool HasEmbeddedTypeTree { get; }
    public int TypeTreeBlobVersion { get; }
    public TypeTreeNode[] Nodes;
    public byte[]? StringBufferBytes;
    public int[]? TypeDependencies;
    public SerializedTypeReference? TypeReference;
    public bool IsNamed;
    public Hash128[] SubTreeHashList;

    public SerializedType(Int32 typeId, bool isStrippedType, Int16 scriptTypeIndex, Hash128? scriptIdHash, Hash128 typeHash, bool isRefType, TypeTreeNode[] nodes, byte[]? stringBufferBytes, int[]? typeDependencies, SerializedTypeReference? typeReference, Hash128[] subTreeHashList, Hash128? typeTreeHash, int typeTreeBlobVersion = 0, bool? hasEmbeddedTypeTree = null)
    {
        TypeID = typeId;
        HasEmbeddedTypeTree = hasEmbeddedTypeTree ?? nodes.Length != 0;
        IsStrippedType = isStrippedType;
        ScriptTypeIndex = scriptTypeIndex;
        ScriptIdHash = scriptIdHash;
        TypeHash = typeHash;
        IsRefType = isRefType;
        
        if (!isRefType)
        {
            var entry = TypeTreeIntern.GetOrAdd(typeHash, nodes, typeId);
            Nodes = entry.Nodes;
            IsNamed = entry.Repr?.IsNamed ?? false;
        }
        else
        {
            Nodes = nodes;
            IsNamed = nodes.Length > 0 && nodes[0].ToTypeTreeRepr(nodes).IsNamed;
        }

        StringBufferBytes = stringBufferBytes;
        TypeDependencies = typeDependencies;
        TypeReference = typeReference;
        
        TypeTreeHash = typeTreeHash;
        SubTreeHashList = subTreeHashList;
        TypeTreeBlobVersion = typeTreeBlobVersion;
    }

    public static SerializedType Parse(IReader reader, SerializedFileFormatVersion version, bool typeTreeEnabled, bool isRefType, Dictionary<Hash128, List<SerializedType>> extractedTypeTrees)
    {
        var typeId = reader.ReadInt32();
        var isStrippedType = reader.ReadBoolean();
        var scriptTypeIndex = reader.ReadInt16();
        Hash128? scriptIdHash = null;
        if ((version >= RefactorTypeData && typeId == (int)AssetClassID.MonoBehaviour) ||
            (isRefType && scriptTypeIndex >= 0))
        {
            scriptIdHash = new Hash128(reader);
        }
        var typeHash = new Hash128(reader);
        TypeTreeNode[] nodes = [];
        byte[]? stringBufferBytes = null;
        int[]? typeDependencies = null;
        SerializedTypeReference? typeReference = null;
        Hash128? typeTreeHash = null;
        bool isTypeTreeExtracted = false;
        int typeTreeBlobVersion = 0;
        Hash128[] subTreeHashList = [];
        if (typeTreeEnabled)
        {
            if (version >= ExtractedTypeTreeSupport)
            {
                typeTreeHash = new Hash128(reader);
                var typeTreeSize = reader.ReadInt32();
                if (typeTreeSize != 0)
                {
                    var blobStart = reader.Position;
                    try
                    {
                        ReadTypeTreeBlob(reader, version, out nodes, out stringBufferBytes, out typeTreeBlobVersion, out subTreeHashList);
                    }
                    catch (Exception exception) when (exception is not OutOfMemoryException &&
                                                      !Setting.ThrowOnTypeTreeResolutionFailure)
                    {
                        // The blob is corrupt. Skip the bytes the size field declares so the rest of the metadata
                        // can still be read, and drop this type's tree. The subtree hash list belongs to the blob
                        // (v26), so skipping the blob also skips it.
                        var blobEnd = blobStart + typeTreeSize;
                        if (blobEnd < blobStart || blobEnd > reader.Length)
                            throw;

                        reader.Position = blobEnd;
                        nodes = [];
                        stringBufferBytes = null;
                        subTreeHashList = [];
                        typeTreeBlobVersion = 0;
                    }
                }
                else
                {
                    isTypeTreeExtracted = true;
                }
            }
            else
            {
                ReadTypeTreeBlob(reader, version, out nodes, out stringBufferBytes, out typeTreeBlobVersion, out subTreeHashList);
            }

            if (version >= StoresTypeDependencies)
            {
                if (isRefType)
                    typeReference = SerializedTypeReference.Parse(reader);
                else
                    typeDependencies = reader.ReadArray(r => r.ReadInt32());
            }
        }
        var ret = new SerializedType(typeId, isStrippedType, scriptTypeIndex, scriptIdHash, typeHash, isRefType, nodes, stringBufferBytes, typeDependencies, typeReference, subTreeHashList, typeTreeHash, typeTreeBlobVersion, hasEmbeddedTypeTree: typeTreeEnabled && !isTypeTreeExtracted && stringBufferBytes != null);

        if (isTypeTreeExtracted)
        {
            if (extractedTypeTrees.TryGetValue(typeTreeHash!.Value, out var types))
            {
                types.Add(ret);
            }
            else
            {
                extractedTypeTrees[typeTreeHash.Value] = [ ret ];
            }
        }
        
        return ret;
    }
    
    internal static void ReadTypeTreeBlob(IReader reader, SerializedFileFormatVersion version, out TypeTreeNode[] nodes, out byte[]? stringBufferBytes, out int typeTreeVersion, out Hash128[] subTreeHashList)
    {
        typeTreeVersion = 0;
        if (version >= ExtractedTypeTreeSupport)
            typeTreeVersion = ReadTypeTreeHeader(reader, version);
        int typeTreeNodeCount = reader.ReadInt32();
        int stringBufferLen = reader.ReadInt32();
        nodes = reader.ReadArray(typeTreeNodeCount, r => TypeTreeNode.Parse(r, version));
        stringBufferBytes = reader.ReadBytes(stringBufferLen);
        MemoryReader sr = new MemoryReader(stringBufferBytes);
        for (int i = 0; i < typeTreeNodeCount; i++)
        {
            var node = nodes[i];
            node.Name = ReadString(sr, node.NameStringOffset);
            node.TypeName = ReadString(sr, node.TypeStringOffset);
        }

        if (nodes.Length > 0 && nodes[0].Level != 0)
        {
            throw new Exception(
                $"The first node of TypeTreeNodes should have a level of 0 but gets {nodes[0].Level}");
        }

        subTreeHashList = typeTreeVersion >= 33
            ? reader.ReadArray(r => new Hash128(r))
            : [];
    }

    private static int ReadTypeTreeHeader(IReader reader, SerializedFileFormatVersion version)
    {
        var typeTreeSign = reader.ReadInt32(); //0x7474686d ("tthm")
        if (typeTreeSign != 0x7474686d)
            throw new Exception($"Invalid TypeTree signature: {typeTreeSign:X8}");
        var typeTreeVersion = reader.ReadInt32();
        if (version < IndependentTypeTreeVersion) //6000.5.0a5 - 6000.7.0a6
        {
            var serializedFileVersion = (SerializedFileFormatVersion)typeTreeVersion;
            if (serializedFileVersion != version)
            {
                throw new Exception($"TypeTree version {serializedFileVersion} does not match SerializedFile version {version}");
            }
        }
        return typeTreeVersion;
    }

    private static string ReadString(IReader reader, uint value)
    {
        if ((value & 0x80000000) == 0)
        {
            reader.Seek((int)value);
            if (!reader.TryReadNullTerminatedString(out var str1))
                throw new IOException($"Failed to read string at offset {value}");
            return str1;
        }
        var offset = value & 0x7FFFFFFF;
        if (CommonString.StringBuffer.TryGetValue(offset, out var str2))
            return str2;
        return offset.ToString();
    }

    public void Serialize(IWriter writer, SerializedFileFormatVersion version, bool typeTreeEnabled, bool isRefType)
    {
        writer.WriteInt32(TypeID);
        writer.WriteBoolean(IsStrippedType);
        writer.WriteInt16(ScriptTypeIndex);
        if ((version >= RefactorTypeData && TypeID == (int)AssetClassID.MonoBehaviour) ||
            (isRefType && ScriptTypeIndex >= 0))
            ScriptIdHash?.Serialize(writer);
        TypeHash.Serialize(writer);
        bool isTypeTreeExtracted = !HasEmbeddedTypeTree;
        if (typeTreeEnabled)
        {
            if (version >= ExtractedTypeTreeSupport)
            {
                TypeTreeHash!.Value.Serialize(writer);
                if (isTypeTreeExtracted)
                {
                    writer.WriteInt32(0);
                }
                else
                {
                    var tmpStream = new MemoryStream();
                    var tmpWriter = new CustomStreamWriter(tmpStream, writer.Endian);
                    WriteTypeTreeBlob(tmpWriter, version, TypeTreeBlobVersion, SubTreeHashList);
                    tmpWriter.Finish();
                    writer.WriteInt32(checked((int)tmpStream.Position));
                    tmpStream.Seek(0, SeekOrigin.Begin);
                    writer.WriteStream(tmpStream);
                }
            }
            else
            {
                WriteTypeTreeBlob(writer, version, TypeTreeBlobVersion, SubTreeHashList);
            }
            
            if (version >= StoresTypeDependencies)
            {
                if (!isRefType && TypeDependencies != null)
                    writer.WriteArrayWithCount(TypeDependencies, (w, i) => w.WriteInt32(i));
                else if(TypeReference != null)
                    TypeReference.Serialize(writer);
                else
                    throw new NullReferenceException($"{(isRefType ? "TypeReference" : "TypeDependencies")} is null");
            }
        }
    }

    internal void WriteTypeTreeBlob(IWriter writer, SerializedFileFormatVersion version, int typeTreeBlobVersion = 0, Hash128[]? subTreeHashList = null)
        => WriteTypeTreeBlob(writer, version, Nodes, StringBufferBytes, subTreeHashList, typeTreeBlobVersion);

    internal static void WriteTypeTreeBlob(IWriter writer, SerializedFileFormatVersion version, TypeTreeNode[] nodes, byte[]? stringBufferBytes, Hash128[]? subTreeHashList, int typeTreeBlobVersion = 0)
    {
        if (nodes == null || stringBufferBytes == null)
            throw new NullReferenceException("Nodes or StringBufferBytes is null");
        var blobVersion = typeTreeBlobVersion != 0 ? typeTreeBlobVersion : GetTypeTreeBlobVersion(version);
        if (version >= ExtractedTypeTreeSupport)
            WriteTypeTreeHeader(writer, blobVersion);
        writer.WriteInt32(nodes.Length);
        writer.WriteInt32(stringBufferBytes.Length);
        writer.WriteArray(nodes, (w, node) => node.Serialize(w));
        writer.WriteBytes(stringBufferBytes);
        if (blobVersion >= 33)
        {
            subTreeHashList ??= [];
            writer.WriteInt32(subTreeHashList.Length);
            foreach (var subTreeHash in subTreeHashList)
            {
                subTreeHash.Serialize(writer);
            }
        }
    }

    private static void WriteTypeTreeHeader(IWriter writer, int typeTreeVersion)
    {
        writer.WriteInt32(0x7474686d); // tthm
        writer.WriteInt32(typeTreeVersion);
    }

    private static int GetTypeTreeBlobVersion(SerializedFileFormatVersion version)
    {
        if (version < ExtractedTypeTreeSupport)
            return 0;

        return version switch
        {
            ExtractedTypeTreeSupport => 23,
            < SharedSubTreeSupport => 32,
            SharedSubTreeSupport => 33,
            _ => 33,
        };
    }

    public override string ToString()
    {
        StringBuilder sb = new StringBuilder();
        sb.AppendLine("Serialized Type:");
        sb.AppendFormat("TypeID: {0} | ", TypeID);
        sb.AppendFormat("IsStrippedType: {0} | ", IsStrippedType);
        sb.AppendFormat("ScriptTypeIndex: {0} | ", ScriptTypeIndex);
        sb.AppendFormat("ScriptIdHash: {0} | ", ScriptIdHash?.ToString() ?? "null");
        sb.AppendFormat("TypeHash: {0} | ", TypeHash);
        sb.AppendFormat("IsRefType: {0} | ", IsRefType);
        sb.AppendFormat("Nodes: {0} | ", Nodes.Length);
        sb.AppendFormat("StringBufferBytes: {0} | ", StringBufferBytes?.Length ?? 0);
        sb.AppendFormat("TypeDependencies: {0} | ", TypeDependencies?.Length ?? 0);
        sb.AppendFormat("TypeReference: {0} | ", TypeReference);
        sb.AppendLine("Nodes:");
        foreach (var node in Nodes.AsSpan())
            sb.AppendLine(node.ToString());
        sb.AppendLine();
        return sb.ToString();
    }

    public string ToTypeName()
    {
        if (Nodes.Length == 0)
            return ((AssetClassID)TypeID).ToString();
        return Nodes[0].TypeName;
    }

    public string Describe()
    {
        ArgumentNullException.ThrowIfNull(this);

        var name = ToTypeName();
        var className = string.IsNullOrEmpty(name) ? "(unnamed)" : name;
        var hash = TypeHash.ToUpperHexString();

        return $"{className} (class id {TypeID}, hash {hash})";
    }
}
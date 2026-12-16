using System.Diagnostics.CodeAnalysis;
using UnityAsset.NET.Files.SerializedFiles;
using UnityAsset.NET.IO;
using UnityAsset.NET.IO.Reader;
using UnityAsset.NET.Types.PreDefined.Interfaces;

namespace UnityAsset.NET.Types.PreDefined.Types;

/// <summary>
/// A pointer resolved relative to the source file of an <see cref="AssetReader"/>.
/// Use <see cref="PPtrRef"/> to read just the identifiers from an ordinary reader.
/// </summary>
public class PPtr<T> : IPPtr where T : IUnityObject
{
    private static string GetGenericClassName()
    {
        var name = typeof(T).Name;
        if (name.StartsWith("I"))
            return name.Substring(1);
        return name;
    }
    public string ClassName => $"PPtr<{GetGenericClassName()}>";
    public Int32 m_FileID { get; set; }
    public Int64 m_PathID { get; set; }
    private readonly SerializedFile m_SerializedFile;

    public PPtr(IReader reader)
    {
        m_SerializedFile = AssetReader.RequireSource(reader, nameof(PPtr<T>));
        m_FileID = reader.ReadInt32();
        m_PathID = reader.ReadInt64();
    }

    public PPtr(Int32 fileID, Int64 pathID, IReader reader)
    {
        m_SerializedFile = AssetReader.RequireSource(reader, nameof(PPtr<T>));
        m_FileID = fileID;
        m_PathID = pathID;
    }

    public PPtr(PPtrRef pointer, IReader reader) : this(pointer.m_FileID, pointer.m_PathID, reader) { }
    
    public void Write(IWriter writer)
    {
        writer.WriteInt32(m_FileID);
        writer.WriteInt64(m_PathID);
    }

    public AssetNode? ToAssetNode(string name = "Base")
        => PPtrRef.Describe(name, ClassName, m_FileID, m_PathID);
    
    public bool TryGet(IUnitySession session, [NotNullWhen(true)] out T? result)
    {
        result = default;
        if (m_PathID == 0)
            return false;
        if (TryGetAssetsFile(session, out var sourceFile))
        {
            if (sourceFile.PathToAsset.TryGetValue(m_PathID, out var obj))
            {
                if (obj.Value is T variable)
                {
                    result = variable;
                    return true;
                }
            }
        }
        
        return false;
    }

    private bool TryGetAssetsFile(IUnitySession session, [NotNullWhen(true)] out SerializedFile? sf)
    {
        sf = null;
        if (m_FileID == 0)
        {
            sf = m_SerializedFile;
            return true;
        }

        var externals = m_SerializedFile.Metadata.Externals;
        if (m_FileID > 0 && m_FileID - 1 < externals.Length)
        {
            var m_External = externals[m_FileID - 1];
            var fileFound = session.TryGetLoadedFile(m_External.FileName, out var sfw);
            if (fileFound)
            {
                if (sfw is SerializedFile serializedFile)
                {
                    sf = serializedFile;
                    return true;
                }
            }
        }

        return false;
    }
}
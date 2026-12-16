using UnityAsset.NET.Files.SerializedFiles;

namespace UnityAsset.NET.IO.Reader;

/// <summary>
/// A bounded cursor carrying the serialized file for version-dependent layouts and object references.
/// Use <see cref="Asset.DataReader"/> to open an asset from its file.
/// </summary>
/// <remarks>
/// The bytes may come from an edited copy. The reader borrows both the provider and the file context.
/// </remarks>
public class AssetReader : SlicedReader
{
    public readonly SerializedFile AssetsFile;

    public AssetReader(IReaderProvider readerProvider, ulong start, ulong length, SerializedFile assetsFile,
        Endianness endian) : base(readerProvider, start, length, endian)
    {
        AssetsFile = assetsFile ?? throw new ArgumentNullException(nameof(assetsFile));
    }

    internal static SerializedFile RequireSource(IReader reader, string typeName) =>
        reader is AssetReader asset ? asset.AssetsFile :
            throw new InvalidOperationException($"Reading {typeName} requires an AssetReader with a source file.");
}
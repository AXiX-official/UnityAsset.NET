using UnityAsset.NET.BundleFiles;
using UnityAsset.NET.FileSystem;
using UnityAsset.NET.IO;
using UnityAsset.NET.IO.Reader;
using Xunit;

namespace UnityAsset.NET.Tests;

/// <summary>
/// One <see cref="IReader"/> implementation under test, identified by name.
/// </summary>
public sealed record ReaderImpl(string Name)
{
    public override string ToString() => Name;
}

public static class ReaderFactory
{
    public static ReaderImpl MemoryReader { get; } = new("MemoryReader");

    public static ReaderImpl CustomFileReader { get; } = new("CustomFileReader");

    public static ReaderImpl SlicedReader { get; } = new("SlicedReader");

    public static ReaderImpl BlockReader { get; } = new("BlockReader");

    public static IReadOnlyList<ReaderImpl> All { get; } =
    [
        MemoryReader,
        CustomFileReader,
        SlicedReader,
        BlockReader,
    ];

    public static TheoryData<ReaderImpl> AllData
    {
        get
        {
            var data = new TheoryData<ReaderImpl>();
            foreach (var impl in All)
                data.Add(impl);

            return data;
        }
    }

    public static IReader Create(this ReaderImpl impl, byte[] bytes) => impl.Name switch
    {
        "MemoryReader" => new MemoryReader(bytes),
        "CustomFileReader" => new CustomFileReader(new WindowedFileInfo(bytes), bufferSize: 16),
        "SlicedReader" => new SlicedReader(new MemoryReaderProvider([0xFF, .. bytes, 0xFF]), 1, (ulong)bytes.Length),
        "BlockReader" => new BlockReader(CompressedBlocks(bytes)),
        _ => throw new ArgumentOutOfRangeException(nameof(impl), impl.Name, "Unknown reader implementation."),
    };

    // Small blocks exercise boundary crossings even with short test inputs.
    public static BlockReaderProvider CompressedBlocks(byte[] bytes, BlockCacheContext? context = null)
    {
        var blocks = new List<StorageBlockInfo>();
        using var data = new MemoryStream();
        foreach (var part in bytes.Chunk(4))
        {
            using var packed = Compression.CompressToStream(part, CompressionType.Lz4);
            blocks.Add(new StorageBlockInfo((uint)part.Length, (uint)packed.Length, (StorageBlockFlags)CompressionType.Lz4));
            packed.CopyTo(data);
        }
        return new BlockReaderProvider(blocks.ToArray(), new MemoryReaderProvider(data.ToArray()), context: context);
    }

    /// <summary>A payload of <paramref name="length"/> bytes with a distinct, non-zero value per index.</summary>
    public static byte[] Payload(int length)
    {
        var payload = new byte[length];
        for (var i = 0; i < payload.Length; i++)
            payload[i] = (byte)(i + 1);   // 1-based and never zero, so "nothing was written" is visible

        return payload;
    }
    
    public static IVirtualFileInfo RawFile(string name, byte[] bytes)
    {
        return new MemoryFileInfo(name, bytes);
    }
}
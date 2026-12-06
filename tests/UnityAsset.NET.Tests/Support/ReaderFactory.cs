using Microsoft.Win32.SafeHandles;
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
        "CustomFileReader" => new CustomFileReader(RawFile("payload.bin", bytes), bufferSize: 16),
        "SlicedReader" => new SlicedReader(new MemoryReaderProvider(bytes), 0, (ulong)bytes.Length),
        "BlockReader" => new BlockReader(new BlockReaderProvider(
            [new StorageBlockInfo((uint)bytes.Length, (uint)bytes.Length, (StorageBlockFlags)CompressionType.None)], 
            new MemoryReaderProvider(bytes))),
        _ => throw new ArgumentOutOfRangeException(nameof(impl), impl.Name, "Unknown reader implementation."),
    };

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
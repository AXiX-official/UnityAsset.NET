using UnityAsset.NET.BundleFiles;
using UnityAsset.NET.FileSystem;
using UnityAsset.NET.IO;
using UnityAsset.NET.IO.Reader;
using Xunit;

namespace UnityAsset.NET.Tests;

public class StoredBundleReaderTests
{
    private static StorageBlockInfo Stored(uint size) => new(size, size, StorageBlockFlags.Streamed);

    [Fact]
    public void NestedReadersFetchOnlyTheAssetAndRetainBlockCoordinates()
    {
        const uint block = 128 * 1024;
        const ulong header = 8;
        var source = new CountingFile((long)header + block * 2 + 12);
        var payload = new SlicedReaderProvider(source, header, (ulong)source.Length - header);
        var blocks = new BlockReaderProvider([Stored(block), Stored(block)], payload);
        var asset = new SlicedReaderProvider(blocks, block - 2, 4);
        Assert.True(asset.TryGetReadRange(0, 4, out var range));
        Assert.Same(blocks, range.Source);
        Assert.Equal(block - 2UL, range.Offset);
        Assert.Equal([0, 1], blocks.GetBlockIndices(range.Offset, range.Length));

        var big = asset.CreateReader();
        var little = asset.CreateReader(Endianness.LittleEndian);
        Assert.Equal(0x06070809u, big.ReadUInt32());
        Assert.Equal(0x09080706u, little.ReadUInt32());
        Assert.Equal(8, source.BytesRead);
        Assert.Equal(0, big.Read(new byte[4], 0, 4));
        Assert.Throws<EndOfStreamException>(() => big.ReadByte());

        var entire = blocks.CreateReader();
        entire.Position = entire.Length - 1;
        Assert.Equal(1, entire.Read(new byte[4], 0, 4));
        Assert.Throws<EndOfStreamException>(() => entire.ReadBytes(1));
    }

    [Fact]
    public void MixedBlocksUseDecompressionAndShareTheCompressedBlock()
    {
        var unpacked = new byte[] { 1, 2, 3, 4 };
        using var packed = Compression.CompressToStream(unpacked, CompressionType.Lz4);
        var data = new byte[1 + packed.Length];
        data[0] = 17;
        packed.ReadExactly(data.AsSpan(1));
        var context = new BlockCacheContext(1024);
        var provider = new BlockReaderProvider([Stored(1), new(4, (uint)packed.Length, (StorageBlockFlags)CompressionType.Lz4)],
            new MemoryReaderProvider(data), context: context);
        context.AssetToBlockCache[new BlockCacheKey(provider, 1)] = (0, 2, 4);

        for (int i = 0; i < 2; i++)
            Assert.Equal(new byte[] { 17, 1, 2, 3, 4 }, provider.CreateReader().ReadBytes(5));
        Assert.Equal(1, context.Cache.Count);
    }

    [Fact]
    public void TruncatedAndInconsistentStoredBlocksUseTheCodec()
    {
        var source = new MemoryReaderProvider(new byte[] { 1, 2, 3 });
        var truncated = new BlockReaderProvider([Stored(2), Stored(2)], source).CreateReader();
        Assert.Equal(new byte[] { 1, 2 }, truncated.ReadBytes(2));
        Assert.Throws<EndOfStreamException>(() => truncated.ReadByte());

        var inconsistent = new BlockReaderProvider([new(2, 3, StorageBlockFlags.Streamed)], source).CreateReader();
        Assert.Throws<ArgumentException>(() => inconsistent.ReadByte());
    }

    [Fact]
    public void ReadsFirstStringWhenPlainPayloadExceedsTwoGiB()
    {
        var source = new CountingFile((long)int.MaxValue + 1);
        var reader = new BlockReaderProvider([Stored(int.MaxValue), Stored(1)], source).CreateReader();
        Assert.True(reader.TryReadNullTerminatedString(out var text));
        Assert.Equal(string.Empty, text);
        Assert.Equal(1, reader.Position);
    }

    // A seekable virtual file with predictable bytes. No storage proportional to Length is needed.
    private sealed class CountingFile(long length) : IVirtualFileInfo
    {
        public string Path => "stored.bundle";
        public string Name => Path;
        public long Length => length;
        public FileType FileType => FileType.Unknown;
        public long BytesRead { get; private set; }
        public IVirtualFile GetFile() => new Cursor(this);

        private sealed class Cursor(CountingFile file) : IVirtualFile
        {
            public long Position { get; set; }
            public long Length => file.Length;

            public uint Read(Span<byte> buffer, uint offset, uint count)
            {
                int actual = (int)Math.Min(count, Length - Position);
                for (int i = 0; i < actual; i++)
                    buffer[(int)offset + i] = (byte)(Position + i);
                Position += actual;
                file.BytesRead += actual;
                return (uint)actual;
            }
        }
    }
}

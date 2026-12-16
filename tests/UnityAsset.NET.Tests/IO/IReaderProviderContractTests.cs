using UnityAsset.NET.BundleFiles;
using UnityAsset.NET.IO;
using UnityAsset.NET.IO.Reader;
using Xunit;

namespace UnityAsset.NET.Tests;

public sealed class IReaderProviderContractTests
{
    public enum Source { Memory, File, Slice, StoredBlocks, Lz4Blocks }

    public static TheoryData<Source> Sources => new(Enum.GetValues<Source>());

    // Each source exposes the same logical bytes, 01 through 08.
    private static IReaderProvider Create(Source source)
    {
        var data = ReaderFactory.Payload(8);
        return source switch
        {
            Source.Memory => new MemoryReaderProvider(data),
            Source.File => new CustomFileReaderProvider(ReaderFactory.RawFile("input", data)),
            Source.Slice => new SlicedReaderProvider(new MemoryReaderProvider([99, .. data, 99]), 1, 8),
            Source.StoredBlocks => new BlockReaderProvider([new StorageBlockInfo(8, 8, 0)], new MemoryReaderProvider(data)),
            Source.Lz4Blocks => ReaderFactory.CompressedBlocks(data),
            _ => throw new ArgumentOutOfRangeException(nameof(source))
        };
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public void CreateReader_InterleavedReadsKeepIndependentPositionsAndByteOrders(Source source)
    {
        var provider = Create(source);
        var first = provider.CreateReader(Endianness.LittleEndian);
        first.Position = 3;
        var second = provider.CreateReader();

        Assert.Equal(0, second.Position);
        Assert.Equal(0x0102, second.ReadInt16());
        Assert.Equal(3, first.Position);
        Assert.Equal(0x07060504, first.ReadInt32());

        second.Endian = Endianness.LittleEndian;
        first.Endian = Endianness.BigEndian;
        first.Position = 0;
        Assert.Equal(2, second.Position);
        Assert.Equal(0x0403, second.ReadInt16());
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public async Task CreateReader_ConcurrentCallersCanReadTheSameRange(Source source)
    {
        var provider = Create(source);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task Read(Endianness endian, int expected)
        {
            await start.Task;
            var reader = provider.CreateReader(endian);
            reader.Position = 2;
            Assert.Equal(expected, reader.ReadInt32());
            Assert.Equal(6, reader.Position);
        }

        var big = Read(Endianness.BigEndian, 0x03040506);
        var little = Read(Endianness.LittleEndian, 0x06050403);
        start.SetResult();
        await Task.WhenAll(big, little);
    }

    [Fact]
    public void SlicedReader_OpeningAnotherSliceLeavesTheFirstSliceUntouched()
    {
        var source = new MemoryReaderProvider(ReaderFactory.Payload(12));
        var first = new SlicedReader(source, 1, 4);
        first.Position = 1;

        var second = new SlicedReader(source, 7, 4, Endianness.LittleEndian);

        Assert.Equal(0x0908, second.ReadInt16());
        Assert.Equal(1, first.Position);
        Assert.Equal(0x0304, first.ReadInt16());
        Assert.Equal(2, second.Position);
    }

    [Theory]
    [InlineData(8)]
    [InlineData(3)]
    public void StoredBlocks_OpenOnlyOneSourceCursorEvenWhenTheSourceIsShort(int sourceLength)
    {
        var source = new CountingSource(ReaderFactory.Payload(sourceLength));
        var provider = new BlockReaderProvider([new StorageBlockInfo(4, 4, 0)], source);

        var reader = provider.CreateReader(Endianness.LittleEndian);

        Assert.Equal(1, source.OpenCount);
        Assert.Equal(4, reader.Length);
        Assert.Equal(Endianness.LittleEndian, reader.Endian);
        if (sourceLength >= 4)
            Assert.Equal(0x04030201, reader.ReadInt32());
        else
            Assert.Throws<EndOfStreamException>(() => reader.ReadInt32());
    }

    private sealed class CountingSource(byte[] bytes) : IReaderProvider
    {
        private int _opens;
        public int OpenCount => _opens;

        public IReader CreateReader(Endianness endian = Endianness.BigEndian)
        {
            Interlocked.Increment(ref _opens);
            return new MemoryReader(bytes, endian: endian);
        }
    }
}
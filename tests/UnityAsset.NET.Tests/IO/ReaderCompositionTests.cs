using UnityAsset.NET.BundleFiles;
using UnityAsset.NET.IO;
using UnityAsset.NET.IO.Reader;
using Xunit;

namespace UnityAsset.NET.Tests;

public sealed class ReaderCompositionTests
{
    [Theory]
    [InlineData(-1)]
    [InlineData(5)]
    public void DirectMemoryCursor_RejectsAnInvalidInitialPosition(int position)
    {
        var bytes = new byte[4];
        Assert.Throws<ArgumentOutOfRangeException>("position", () => new MemoryReader(bytes, position));
        Assert.Throws<ArgumentOutOfRangeException>("position", () => new MemoryReader(bytes.AsMemory(), position));
        Assert.Equal(4, new MemoryReader(bytes, 4).Position);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(4)]
    public void EmptySlices_AreValidAtAnyInBoundsPosition(int offset)
    {
        byte[] data = [1, 2, 3, 4];
        IReaderProvider[] sources =
        [
            new MemoryReaderProvider(data),
            new WindowedFileInfo(data),
            new CustomFileReaderProvider(ReaderFactory.RawFile("bytes", data)),
            ReaderFactory.CompressedBlocks(data),
            new BlockReaderProvider([new StorageBlockInfo(4, 4, 0)], new WindowedFileInfo(data))
        ];
        foreach (var source in sources)
        {
            var slice = new SlicedReaderProvider(source, (ulong)offset, 0);
            IReader reader = new SlicedReader(slice, 0, 0);
            Assert.Equal(0, reader.Length);
            Assert.Equal(0, reader.Read(new byte[1], 0, 1));
            Assert.True(reader.ReadSpan(0).IsEmpty);
            Assert.False(reader.TryReadNullTerminatedString(out _));
            Assert.Throws<EndOfStreamException>(() => reader.ReadByte());
            Assert.Equal(0, reader.Position);
            Assert.Throws<ArgumentOutOfRangeException>(() => new SlicedReader(source, 5, 0));
        }
    }

    [Fact]
    public void NestedFileSlices_ShortRefillsAndDirectReadsKeepSiblingViewsIndependent()
    {
        var data = ReaderFactory.Payload(32);
        var file = new CustomFileReaderProvider(new WindowedFileInfo(data, maxRead: 3));
        var outer = new SlicedReaderProvider(file, 3, 25);
        var inner = new SlicedReaderProvider(outer, 2, 12);
        var first = inner.CreateReader();
        var second = inner.CreateReader(Endianness.LittleEndian);

        Assert.Equal(6, first.ReadByte());
        var borrowed = first.ReadSpan(2);
        Assert.Equal(data[5..17], second.ReadBytes(12));
        second.Position = 2;
        Assert.Equal(0x0B0A0908, second.ReadInt32());
        Assert.Equal(data[6..8], borrowed.ToArray());
        Assert.Equal(0x090A0B0C, first.ReadInt32());
        first.Position = 0;
        Assert.Equal(data[5..17], first.ReadSpan(12).ToArray());
        Assert.Equal(6, second.Position);
        Assert.Throws<EndOfStreamException>(() => first.ReadByte());
    }

    [Fact]
    public void NestedRanges_MapOnlyTheRequestedLogicalBytes()
    {
        var blocks = ReaderFactory.CompressedBlocks(ReaderFactory.Payload(16));
        var middle = new SlicedReaderProvider(blocks, 2, 12);
        var inner = new SlicedReaderProvider(middle, 1, 9);

        Assert.True(inner.TryGetReadRange(1, 8, out var range));
        Assert.Same(blocks, range.Source);
        Assert.Equal(4UL, range.Offset);
        Assert.Equal(8UL, range.Length);
        Assert.Equal(new[] { 1, 2 }, blocks.GetBlockIndices(range.Offset, range.Length));
        Assert.Equal(blocks.CreateReader().ReadBytes(12)[4..], inner.CreateReader().ReadBytes(9)[1..]);

        Assert.True(inner.TryGetReadRange(9, 0, out var end));
        Assert.Equal(12UL, end.Offset);
        Assert.Empty(blocks.GetBlockIndices(end.Offset, end.Length));
        Assert.False(inner.TryGetReadRange(9, 1, out _));
        Assert.False(inner.TryGetReadRange(ulong.MaxValue, 2, out _));
        Assert.False(inner.TryGetReadRange(1, ulong.MaxValue, out _));
        var opaque = new SlicedReaderProvider(new MemoryReaderProvider(new byte[8]), 1, 5);
        Assert.False(opaque.TryGetReadRange(0, 1, out _));
    }

    [Fact]
    public void EmptyBlocks_AreSkippedForReadsAndRangeMapping()
    {
        var source = new MemoryReaderProvider([1, 2, 3, 4]);
        var provider = new BlockReaderProvider([new(0, 0, 0), new(2, 2, 0), new(0, 0, 0), new(2, 2, 0)], source);
        IReader reader = new BlockReader(provider);

        Assert.Equal(new[] { 1, 3 }, provider.GetBlockIndices(0, 4));
        Assert.Equal(0x01020304, reader.ReadInt32());
        Assert.Throws<EndOfStreamException>(() => reader.ReadByte());
    }

    [Fact]
    public void TruncatedSource_SeekingDirectlyToALaterBlockReportsEndOfStream()
    {
        var provider = new BlockReaderProvider([new(4, 4, 0), new(4, 4, 0)], new MemoryReaderProvider([1, 2]));
        var reader = provider.CreateReader();
        reader.Position = 4;

        Assert.Throws<EndOfStreamException>(() => reader.ReadByte());
        Assert.Equal(4, reader.Position);
    }

    [Fact]
    public void StoredBlock_CannotSupplyBytesMissingFromItsDeclaredInput()
    {
        var source = new MemoryReaderProvider([1, 2]);
        Assert.Throws<InvalidDataException>(() => new BlockReaderProvider([new(4, 2, 0)], source));
    }
}

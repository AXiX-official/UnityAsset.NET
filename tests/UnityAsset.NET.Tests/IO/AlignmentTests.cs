using UnityAsset.NET.IO;
using UnityAsset.NET.IO.Reader;
using UnityAsset.NET.IO.Writer;
using Xunit;

namespace UnityAsset.NET.Tests;

public sealed class AlignmentTests
{
    public static TheoryData<ReaderImpl> Implementations => ReaderFactory.AllData;

    [Theory]
    [MemberData(nameof(Implementations))]
    public void Reader_AlignsOnceAndLeavesTheNextFieldUntouched(ReaderImpl impl)
    {
        var reader = impl.Create([1, 2, 3, 0, 0xAB]);
        reader.Position = 3;

        reader.Align(4);
        reader.Align(4);

        Assert.Equal(4, reader.Position);
        Assert.Equal(0xAB, reader.ReadByte());
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void Reader_StopsAtAnUnalignedEndEvenOnRepeatedCalls(ReaderImpl impl)
    {
        var reader = impl.Create([1, 2, 3, 0, 0]);
        reader.Position = 3;

        reader.Align(8);
        Assert.Equal(5, reader.Position);
        reader.Align(8);

        Assert.Equal(5, reader.Position);
        Assert.Equal(0, reader.Remaining);
        Assert.Throws<EndOfStreamException>(() => reader.ReadByte());
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void Reader_RejectsZeroWithoutMoving(ReaderImpl impl)
    {
        var reader = impl.Create([1, 2]);
        reader.Position = 1;

        Assert.Throws<ArgumentOutOfRangeException>("alignment", () => reader.Align(0));
        Assert.Equal(1, reader.Position);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void FinalString_ConsumesOnlyThePaddingInsideTheSlice(int padding)
    {
        // One byte of text needs three padding bytes. The next object's bytes remain out of bounds.
        var source = new MemoryReaderProvider([99, 0, 0, 0, 1, (byte)'x', 0, 0, 0, 42]);
        IReader reader = new SlicedReader(source, 1, (ulong)(5 + padding));

        Assert.Equal("x", reader.ReadSizedString());
        Assert.Equal(5 + padding, reader.Position);
        Assert.Throws<EndOfStreamException>(() => reader.ReadUInt16());
    }

    [Fact]
    public void Slice_AlignsRelativeToItsOwnStart()
    {
        var source = new MemoryReaderProvider([99, 1, 2, 3, 0, 42]);
        IReader reader = new SlicedReader(source, 1, 5);
        reader.Position = 3;

        reader.Align(4);

        Assert.Equal(4, reader.Position);
        Assert.Equal(42, reader.ReadByte());
    }

    [Fact]
    public void Writer_PadsWithZerosAndMatchesTheMeasuredLength()
    {
        static void Write(IWriter writer)
        {
            writer.WriteByte(1);
            writer.Align(4);
            writer.Align(4);
            writer.WriteByte(2);
        }

        using var stream = new MemoryStream();
        using (var writer = new CustomStreamWriter(stream, leaveOpen: true))
            Write(writer);

        Assert.Equal(new byte[] { 1, 0, 0, 0, 2 }, stream.ToArray());
        Assert.Equal(stream.Length, CountWriter.Measure(Write));
    }

    [Fact]
    public void BlockWriter_AlignsRelativeToTheCurrentEntry()
    {
        using var block = BlockStreamWriter.GetBlockWriter(CompressionType.None);
        IWriter writer = block;
        writer.WriteByte(99);
        block.SetAlignBegin();
        writer.WriteByte(1);

        writer.Align(4);
        writer.Align(4);

        Assert.Equal(5, writer.Position);
    }

    [Fact]
    public void Writers_RejectZeroWithoutAdvancing()
    {
        using var stream = new MemoryStream();
        using var buffered = new CustomStreamWriter(stream);
        using var block = BlockStreamWriter.GetBlockWriter(CompressionType.None);

        foreach (var writer in new IWriter[] { buffered, block, new CountWriter() })
        {
            writer.WriteByte(1);
            Assert.Throws<ArgumentOutOfRangeException>("alignment", () => writer.Align(0));
            Assert.Equal(1, writer.Position);
        }
    }
}
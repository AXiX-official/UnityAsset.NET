using UnityAsset.NET.IO;
using Xunit;

namespace UnityAsset.NET.Tests;

public sealed class IReaderContractTests
{
    public static TheoryData<ReaderImpl> Implementations => ReaderFactory.AllData;

    [Theory]
    [MemberData(nameof(Implementations))]
    public void Seek_UsesLogicalOffsetsAcrossReadsAndRefills(ReaderImpl impl)
    {
        var reader = impl.Create(ReaderFactory.Payload(35));
        reader.Endian = Endianness.LittleEndian;
        Assert.Equal(1, reader.ReadByte());

        reader.Seek(15);
        Assert.Equal(0x1110, reader.ReadUInt16());
        reader.Seek(-2, SeekOrigin.Current);
        Assert.Equal(15, reader.Position);
        Assert.Equal(20, reader.Remaining);
        Assert.Equal(0x1110, reader.ReadUInt16());

        reader.Seek(-1, SeekOrigin.End);
        Assert.Equal(35, reader.ReadByte());
        Assert.Equal(0, reader.Remaining);
        reader.Seek(-35, SeekOrigin.End);
        reader.Seek(3, SeekOrigin.Current);
        Assert.Equal(0x0504, reader.ReadUInt16());
        Assert.Equal(Endianness.LittleEndian, reader.Endian);
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void Seek_InvalidDestinationOrOriginLeavesTheNextByteReadable(ReaderImpl impl)
    {
        var reader = impl.Create(ReaderFactory.Payload(8));
        reader.ReadByte();
        foreach (var (offset, origin) in new[]
        {
            (-1, SeekOrigin.Begin), (9, SeekOrigin.Begin),
            (-2, SeekOrigin.Current), (8, SeekOrigin.Current),
            (-9, SeekOrigin.End), (1, SeekOrigin.End),
            (0, (SeekOrigin)99)
        })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => reader.Seek(offset, origin));
            Assert.Equal(1, reader.Position);
        }

        Assert.Throws<OverflowException>(() => reader.Seek(long.MaxValue, SeekOrigin.Current));
        Assert.Equal(1, reader.Position);
        Assert.Equal(2, reader.ReadByte());
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void EmptySource_OnlyAcceptsItsSinglePosition(ReaderImpl impl)
    {
        var reader = impl.Create([]);
        foreach (var origin in Enum.GetValues<SeekOrigin>())
            reader.Seek(0, origin);

        reader.Align(4);
        reader.ReadExactly(Span<byte>.Empty);
        Assert.True(reader.ReadSpan(0).IsEmpty);
        Assert.Empty(reader.ReadBytes(0));
        Assert.Equal(0, reader.Read(new byte[1], 0, 1));
        Assert.False(reader.TryReadNullTerminatedString(out _));
        Assert.Throws<EndOfStreamException>(() => reader.ReadByte());
        Assert.Throws<ArgumentOutOfRangeException>(() => reader.Seek(1));
        Assert.Equal(0, reader.Position);
        Assert.Equal(0, reader.Remaining);
    }
}
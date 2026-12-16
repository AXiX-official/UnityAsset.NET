using System.Text;
using UnityAsset.NET.IO;
using UnityAsset.NET.IO.Reader;
using Xunit;

namespace UnityAsset.NET.Tests;

public sealed class ReadStringContractTests
{
    public static TheoryData<ReaderImpl> Implementations => ReaderFactory.AllData;

    [Theory]
    [MemberData(nameof(Implementations))]
    public void Terminated_ConsumesExactlyOneFieldAtATime(ReaderImpl impl)
    {
        var reader = impl.Create("ab\0\0你好\0😀\0"u8.ToArray());
        foreach (var (expected, end) in new[] { ("ab", 3), ("", 4), ("你好", 11), ("😀", 16) })
        {
            Assert.True(reader.TryReadNullTerminatedString(out var value));
            Assert.Equal(expected, value);
            Assert.Equal(end, reader.Position);
        }
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void Terminated_LimitCountsBytesIncludingTheTerminator(ReaderImpl impl)
    {
        var reader = impl.Create("你\0x"u8.ToArray());
        foreach (var limit in new[] { 0, 2, 3 })
        {
            Assert.False(reader.TryReadNullTerminatedString(out var missing, limit));
            Assert.Null(missing);
            Assert.Equal(0, reader.Position);
        }

        Assert.True(reader.TryReadNullTerminatedString(out var value, 4));
        Assert.Equal("你", value);
        Assert.Equal(4, reader.Position);
        Assert.Equal((byte)'x', reader.ReadByte());
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void Terminated_RetryAfterCrossingBuffersDecodesSplitUtf8(ReaderImpl impl)
    {
        // The emoji starts at byte 15, the last byte in both the file window and an LZ4 block.
        const string text = "123456789abcde😀abcdefghijklmnop";
        var bytes = Encoding.UTF8.GetBytes(text);
        var reader = impl.Create([0xAA, .. bytes, 0, 0xBB]);
        reader.ReadByte();

        Assert.False(reader.TryReadNullTerminatedString(out var missing, bytes.Length));
        Assert.Null(missing);
        Assert.Equal(1, reader.Position);

        Assert.True(reader.TryReadNullTerminatedString(out var value, bytes.Length + 1));
        Assert.Equal(text, value);
        Assert.Equal(bytes.Length + 2, reader.Position);
        Assert.Equal(0xBB, reader.ReadByte());
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void Terminated_MissingTerminatorAndEofConsumeNothing(ReaderImpl impl)
    {
        var data = ReaderFactory.Payload(39);
        var reader = impl.Create(data);
        reader.Position = 1;

        Assert.False(reader.TryReadNullTerminatedString(out var missing));
        Assert.Null(missing);
        Assert.Equal(1, reader.Position);
        Assert.Equal(data[1..], reader.ReadBytes(data.Length - 1));

        Assert.False(reader.TryReadNullTerminatedString(out var atEnd));
        Assert.Null(atEnd);
        Assert.Equal(reader.Length, reader.Position);
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void Terminated_NegativeLimitIsAnArgumentErrorEvenAtEof(ReaderImpl impl)
    {
        var reader = impl.Create([0]);
        foreach (var start in new[] { 0, 1 })
        {
            reader.Position = start;
            Assert.Throws<ArgumentOutOfRangeException>("maxlength", () => reader.TryReadNullTerminatedString(out _, -1));
            Assert.Equal(start, reader.Position);
        }
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void Terminated_InvalidUtf8UsesReplacementCharacters(ReaderImpl impl)
    {
        var reader = impl.Create([0xFF, 0, 0xAA]);

        Assert.True(reader.TryReadNullTerminatedString(out var value));
        Assert.Equal("\uFFFD", value);
        Assert.Equal(0xAA, reader.ReadByte());
    }

    [Fact]
    public void Terminated_NestedSliceCannotUseATerminatorFromTheParent()
    {
        var source = ReaderFactory.CompressedBlocks("!abcdef\0"u8.ToArray());
        var parent = new SlicedReaderProvider(source, 1, 7);
        var reader = new SlicedReader(parent, 0, 6);

        Assert.False(reader.TryReadNullTerminatedString(out var missing));
        Assert.Null(missing);
        Assert.Equal(0, reader.Position);
        Assert.Equal("abcdef"u8.ToArray(), reader.ReadBytes(6));
    }

    [Fact]
    public void Terminated_LargeSliceClampsBeforeNarrowingTheByteCount()
    {
        const long length = (long)int.MaxValue + 1;
        var source = new WindowedFileInfo([65, 0], reportedLength: length);
        var reader = new SlicedReader(source, 0, (ulong)length);

        Assert.True(reader.TryReadNullTerminatedString(out var value));
        Assert.Equal("A", value);
        Assert.Equal(2, reader.Position);
    }

    [Fact]
    public void Terminated_ZeroLimitDoesNotTouchATruncatedSource()
    {
        var reader = new CustomFileReader(new WindowedFileInfo([], reportedLength: 1));

        Assert.False(reader.TryReadNullTerminatedString(out var value, 0));
        Assert.Null(value);
        Assert.Equal(0, reader.Position);
        Assert.Throws<EndOfStreamException>(() => reader.TryReadNullTerminatedString(out _));
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void Terminated_TerminatorAtStartOfNextBufferCountsTowardLimit(ReaderImpl impl)
    {
        var reader = impl.Create("0123456789abcdef\0!"u8.ToArray());

        Assert.False(reader.TryReadNullTerminatedString(out var missing, 16));
        Assert.Null(missing);
        Assert.Equal(0, reader.Position);

        Assert.True(reader.TryReadNullTerminatedString(out var value, 17));
        Assert.Equal("0123456789abcdef", value);
        Assert.Equal((byte)'!', reader.ReadByte());
    }

    [Fact]
    public void Terminated_PhysicalTruncationIsDifferentFromLogicalEof()
    {
        var reader = new CustomFileReader(new WindowedFileInfo([65, 66], maxRead: 1, reportedLength: 3));

        Assert.Throws<EndOfStreamException>(() => reader.TryReadNullTerminatedString(out _));
    }

    public sealed record SizedCase(string Hex, Endianness Endian, string Expected, int Start = 0);

    public static TheoryData<ReaderImpl, SizedCase> SizedData
    {
        get
        {
            SizedCase[] cases =
            [
                new("03000000 616263 FF", Endianness.LittleEndian, "abc"),
                new("00000006 E4BDA0E5A5BD FFFF", Endianness.BigEndian, "你好"),
                new("03000000 610062 FF", Endianness.LittleEndian, "a\0b"),
                new("00000001 FF FFFFFF", Endianness.BigEndian, "\uFFFD"),
                new("AA 00000000 FFFFFF", Endianness.BigEndian, "", Start: 1),
                // Prefix starts at byte 15. The body spans another file window.
                new("000000000000000000000000000000 11000000 6162636465666768696A6B6C6D6E6F7071",
                    Endianness.LittleEndian, "abcdefghijklmnopq", Start: 15)
            ];
            var data = new TheoryData<ReaderImpl, SizedCase>();
            foreach (var impl in ReaderFactory.All)
                foreach (var item in cases)
                    data.Add(impl, item);
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(SizedData))]
    public void Sized_DecodesExactlyTheByteCountThenAligns(ReaderImpl impl, SizedCase item)
    {
        var bytes = Convert.FromHexString(item.Hex.Replace(" ", ""));
        var reader = impl.Create([.. bytes, 0xAA]);
        reader.Position = item.Start;
        reader.Endian = item.Endian;

        Assert.Equal(item.Expected, reader.ReadSizedString());

        Assert.Equal(bytes.Length, reader.Position);
        Assert.Equal(0xAA, reader.ReadByte());
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void Sized_IncompletePrefixConsumesNothing(ReaderImpl impl)
    {
        var reader = impl.Create([0xAA, 0, 0, 0]);
        reader.Position = 1;

        Assert.Throws<EndOfStreamException>(() => reader.ReadSizedString());

        Assert.Equal(1, reader.Position);
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void Sized_InvalidByteCountConsumesOnlyThePrefix(ReaderImpl impl)
    {
        foreach (var hex in new[] { "FFFFFFFF6162", "00000001", "000000036162", "7FFFFFFF6162" })
        {
            var bytes = Convert.FromHexString(hex);
            var reader = impl.Create(bytes);

            Assert.Throws<EndOfStreamException>(() => reader.ReadSizedString());

            Assert.Equal(4, reader.Position);
            Assert.Equal(bytes[4..], reader.ReadBytes(bytes.Length - 4));
        }
    }
}
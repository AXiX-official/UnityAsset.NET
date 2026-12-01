using System.Text;
using UnityAsset.NET.IO;
using Xunit;

namespace UnityAsset.NET.Tests;

public sealed class ReadStringContractTests
{
    public static TheoryData<ReaderImpl> Implementations => ReaderFactory.AllData;

    // ---------------------------------------------------------------------------------------------------------------
    // Null-terminated strings.
    // ---------------------------------------------------------------------------------------------------------------

    public sealed record TerminatedCase(string Name, byte[] Payload, string? Expected, int ExpectedPosition, bool ExpectedResult = true)
    {
        public override string ToString() => Name;
    }

    private static readonly TerminatedCase[] Terminated =
    [
        new("ascii", Ascii("ab\0cd\0"), "ab", 3),
        new("empty", Ascii("\0rest"), "", 1),
        new("multi-byte-utf8", Utf8("你好\0tail"), "你好", 7),     // 3 + 3 bytes and the terminator
        new("four-byte-utf8", Utf8("😀\0tail"), "😀", 5),          // 4 bytes and the terminator
        new("terminator-is-the-last-byte", Ascii("abc\0"), "abc", 4),
        //new("cant-find-terminator", Ascii("abc"), null, 0, false),
    ];

    public static TheoryData<ReaderImpl, TerminatedCase> TerminatedData
    {
        get
        {
            var data = new TheoryData<ReaderImpl, TerminatedCase>();
            foreach (var impl in ReaderFactory.All)
            {
                foreach (var @case in Terminated)
                    data.Add(impl, @case);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(TerminatedData))]
    public void ReadNullTerminatedString_ReadsToTheTerminatorAndConsumesIt(ReaderImpl impl, TerminatedCase @case)
    {
        var reader = impl.Create(@case.Payload);

        var result = reader.TryReadNullTerminatedString(out var value);

        Assert.Equal(@case.Expected, value);
        Assert.Equal(@case.ExpectedPosition, reader.Position);
        Assert.Equal(@case.ExpectedResult, result);
    }

    /*[Theory]
    [MemberData(nameof(Implementations))]
    public void ReadNullTerminatedString_WithoutATerminator_WithinTheReaderBounds(ReaderImpl impl)
    {
        var reader = impl.Create([1, 2, 3, 4, 5, 6]);

        var result = reader.TryReadNullTerminatedString(out var value);

        Assert.False(result);
        Assert.Null(value);
    }*/

    /*[Theory]
    [MemberData(nameof(Implementations))]
    public void ReadNullTerminatedString_AtTheEndOfTheData(ReaderImpl impl)
    {
        var reader = impl.Create(ReaderFactory.Payload(8));
        reader.Seek(8);

        var result = reader.TryReadNullTerminatedString(out var value);
        Assert.False(result);
        Assert.Null(value);
    }*/

    // ---------------------------------------------------------------------------------------------------------------
    // Size-prefixed strings: the prefix counts bytes, and the field is padded to four.
    // ---------------------------------------------------------------------------------------------------------------

    public sealed record SizedCase(string Name, byte[] Payload, string Expected, int ExpectedPosition)
    {
        public override string ToString() => Name;
    }

    private static readonly SizedCase[] Sized =
    [
        // Four-byte prefix, three ASCII bytes, one pad byte.
        new("ascii", Concat(Int32(3), Ascii("abc"), [0x00]), "abc", 8),
        new("ascii-with-tail", Concat(Int32(2), Ascii("ab"), [0x00, 0x00], [0xAA]), "ab", 8),
        // Six UTF-8 bytes for two characters, then two pad bytes.
        new("multi-byte-utf8", Concat(Int32(6), Utf8("你好"), [0x00, 0x00]), "你好", 12),
    ];

    public static TheoryData<ReaderImpl, SizedCase> SizedData
    {
        get
        {
            var data = new TheoryData<ReaderImpl, SizedCase>();
            foreach (var impl in ReaderFactory.All)
            {
                foreach (var @case in Sized)
                    data.Add(impl, @case);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(SizedData))]
    public void ReadSizedString_ReadsTheDeclaredByteCountAndAligns(ReaderImpl impl, SizedCase @case)
    {
        var reader = impl.Create(@case.Payload);
        reader.Endian = Endianness.LittleEndian;

        var value = ((IReader)reader).ReadSizedString();

        Assert.Equal(@case.Expected, value);
        Assert.Equal(@case.ExpectedPosition, reader.Position);
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void ReadSizedString_PrefixLongerThanTheData_IsReportedNotSwallowed(ReaderImpl impl)
    {
        // The prefix claims 64 bytes and the reader holds four. Returning an empty string here — which IReader.ReadSizedString
        // used to do — makes a corrupt length read as an empty field while the cursor still moves past the prefix, so every
        // field after it is read from the wrong place. The read is reported now; the cursor is four bytes along, which is
        // worth stating out loud: the prefix itself is already consumed when the shortage is discovered.
        var reader = impl.Create(Concat(Int32(64), [(byte)'a', (byte)'b', (byte)'c', (byte)'d']));
        reader.Endian = Endianness.LittleEndian;

        var exception = Record.Exception(() => ((IReader)reader).ReadSizedString());

        Assert.NotNull(exception);
        Assert.Equal(4, reader.Position);
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void ReadSizedString_WithAPositivePrefixButNoBody_IsReportedNotSwallowed(ReaderImpl impl)
    {
        // A prefix of 1 with nothing after it: the reader holds exactly the prefix.
        var reader = impl.Create(Int32(1));
        reader.Endian = Endianness.LittleEndian;

        Assert.NotNull(Record.Exception(() => ((IReader)reader).ReadSizedString()));
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void ReadSizedString_WithANegativePrefix_IsReportedNotSwallowed(ReaderImpl impl)
    {
        // A negative prefix used to take the same "return empty" path as an over-long one.
        var reader = impl.Create(Concat(Int32(-1), [(byte)'a', (byte)'b', (byte)'c', (byte)'d']));
        reader.Endian = Endianness.LittleEndian;

        Assert.NotNull(Record.Exception(() => ((IReader)reader).ReadSizedString()));
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void ReadSizedString_WithAZeroPrefix_ReadsAnEmptyStringAndAligns(ReaderImpl impl)
    {
        // A zero-length string is legal data rather than a damaged prefix, so it has to read as an empty string and still
        // leave the cursor on the next 4-byte boundary.
        var reader = impl.Create(Concat(Int32(0), [(byte)0xAA, 0x00, 0x00, 0x00, 0xBB]));
        reader.Endian = Endianness.LittleEndian;

        Assert.Equal(string.Empty, ((IReader)reader).ReadSizedString());
        Assert.Equal(4, reader.Position);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Helpers.
    // ---------------------------------------------------------------------------------------------------------------

    private static byte[] Ascii(string value) => Encoding.ASCII.GetBytes(value);

    private static byte[] Utf8(string value) => Encoding.UTF8.GetBytes(value);

    private static byte[] Int32(int value) => BitConverter.GetBytes(value);

    private static byte[] Concat(params byte[][] parts)
    {
        var result = new byte[parts.Sum(part => part.Length)];
        var offset = 0;
        foreach (var part in parts)
        {
            part.CopyTo(result, offset);
            offset += part.Length;
        }

        return result;
    }
}

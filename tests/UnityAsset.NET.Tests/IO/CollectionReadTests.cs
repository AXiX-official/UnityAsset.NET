using UnityAsset.NET.IO;
using Xunit;

namespace UnityAsset.NET.Tests;

public sealed class CollectionReadTests
{
    public static TheoryData<ReaderImpl> Implementations => ReaderFactory.AllData;

    [Theory]
    [MemberData(nameof(Implementations))]
    public void ArraysAndLists_UseTheSameElementBoundaries(ReaderImpl impl)
    {
        byte[] expected = [10, 11];
        var reader = impl.Create([2, 0, 0, 0, 10, 11]);
        reader.Endian = Endianness.LittleEndian;
        Assert.Equal(expected, reader.ReadArray(r => r.ReadByte()));
        Assert.Equal(0, reader.Remaining);
        reader.Position = 0;
        Assert.Equal(expected, reader.ReadList(r => r.ReadByte()));
        Assert.Equal(0, reader.Remaining);

        foreach (var align in new[] { false, true })
        {
            byte[] body = align ? [10, 0, 0, 0, 11, 0, 0, 0] : [10, 11];
            reader = impl.Create([0, 0, 0, 2, .. body, 0xAA]);
            Assert.Equal(expected, reader.ReadArrayWithAlign(r => r.ReadByte(), align));
            Assert.Equal(0xAA, reader.ReadByte());
            reader.Position = 4;
            Assert.Equal(expected, reader.ReadListWithAlign(2, r => r.ReadByte(), align));
            Assert.Equal(0xAA, reader.ReadByte());
        }
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void FixedArray_KnownShortageLeavesDestinationAndCursorUntouched(ReaderImpl impl)
    {
        var reader = impl.Create([1, 2]);
        byte[] values = [9, 9, 9];

        Assert.Throws<EndOfStreamException>(() => reader.ReadFixedArray(values, r => r.ReadByte()));

        Assert.Equal(0, reader.Position);
        Assert.Equal(new byte[] { 9, 9, 9 }, values);
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void FixedArray_CallbackFailureKeepsCompletedElementsWithoutReadingAPrefix(ReaderImpl impl)
    {
        var reader = impl.Create([0, 10, 0, 11, 0xAA]);
        short[] values = [-1, -1, -1];

        Assert.Throws<EndOfStreamException>(() => reader.ReadFixedArray(values, r => r.ReadInt16()));

        Assert.Equal(new short[] { 10, 11, -1 }, values);
        Assert.Equal(4, reader.Position);
        Assert.Equal(0xAA, reader.ReadByte());
        reader.Position = 0;
        reader.ReadFixedArray(values, r => (short)r.ReadByte());
        Assert.Equal(new short[] { 0, 10, 0 }, values);
        Assert.Equal(3, reader.Position);
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void Pair_AlignsKeyAndValueSeparately(ReaderImpl impl)
    {
        var reader = impl.Create(ReaderFactory.Payload(9));
        var pair = reader.ReadPairWithAlign(r => r.ReadByte(), r => r.ReadByte(), true, false);
        Assert.Equal(((byte)1, (byte)5), pair);
        Assert.Equal(5, reader.Position);

        reader.Position = 0;
        pair = reader.ReadPairWithAlign(r => r.ReadByte(), r => r.ReadByte(), false, true);
        Assert.Equal(((byte)1, (byte)2), pair);
        Assert.Equal(4, reader.Position);
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void PairArrays_KeepOrderAndApplyPaddingBetweenEntriesAndAfterTheLast(ReaderImpl impl)
    {
        foreach (bool key in new[] { false, true })
        foreach (bool value in new[] { false, true })
        foreach (bool pair in new[] { false, true })
        {
            // The second key can start unaligned. Duplicate keys must survive in source order.
            var bytes = Convert.FromHexString((key, value || pair) switch
            {
                (false, false) => "070A070B",
                (false, true)  => "070A0000070B0000",
                (true, false)  => "070000000A0700000B",
                (true, true)   => "070000000A000000070000000B000000"
            });
            var reader = impl.Create([0, 0, 0, 2, .. bytes, 0xAA]);

            var entries = reader.ReadPairArrayWithAlign(r => r.ReadByte(), r => r.ReadByte(), key, value, pair);

            Assert.Equal(new (byte, byte)[] { (7, 10), (7, 11) }, entries);
            Assert.Equal(0xAA, reader.ReadByte());
        }
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void StringSpecializations_RespectStringPaddingAndEntryAlignment(ReaderImpl impl)
    {
        byte[] key = [0, 0, 0, 1, 65, 0, 0, 0];
        foreach (var align in new[] { false, true })
        {
            var strings = impl.Create([0, 0, 0, 2, .. key, 0, 0, 0, 0, 0xAA]);
            Assert.Equal(new[] { "A", "" }, strings.ReadSizedStringArray(align));
            Assert.Equal(0xAA, strings.ReadByte());
        }

        foreach (bool value in new[] { false, true })
        foreach (bool pair in new[] { false, true })
        {
            // The empty second key aligns itself even when the preceding byte has no padding.
            byte[] body = value || pair
                ? [.. key, 7, 0, 0, 0, 0, 0, 0, 0, 8, 0, 0, 0]
                : [.. key, 7, 0, 0, 0, 0, 0, 0, 0, 8];
            var reader = impl.Create([0, 0, 0, 2, .. body, 0xAA]);
            var entries = reader.ReadStringKeyedPairArrayWithAlign(r => r.ReadByte(), value, pair);
            Assert.Equal(new (string, byte)[] { ("A", 7), ("", 8) }, entries);
            Assert.Equal(0xAA, reader.ReadByte());
        }
    }
}
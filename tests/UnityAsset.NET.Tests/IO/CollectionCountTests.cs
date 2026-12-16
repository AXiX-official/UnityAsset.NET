using UnityAsset.NET.IO;
using Xunit;

namespace UnityAsset.NET.Tests;

public sealed class CollectionCountTests
{
    public sealed record Collection(string Name, int MinimumBytes,
        Func<IReader, int, int> Explicit, Func<IReader, int> Prefixed)
    {
        public override string ToString() => Name;
    }

    // These checks must finish before any user callback can run.
    private static byte Unexpected(IReader _) => throw new InvalidOperationException("Unexpected element read");

    private static readonly Collection[] Cases =
    [
        new("Array", 1, (r, n) => r.ReadArray(n, Unexpected).Length, r => r.ReadArray(Unexpected).Length),
        new("List", 1, (r, n) => r.ReadList(n, Unexpected).Count, r => r.ReadList(Unexpected).Count),
        new("AlignedArray", 1, (r, n) => r.ReadArrayWithAlign(n, Unexpected, true).Length,
            r => r.ReadArrayWithAlign(Unexpected, true).Length),
        new("AlignedList", 1, (r, n) => r.ReadListWithAlign(n, Unexpected, true).Count,
            r => r.ReadListWithAlign(Unexpected, true).Count),
        new("Block", 8, (r, n) => r.ReadArrayBlock<long>(n).Length, r => r.ReadArrayBlock<long>().Length),
        new("Strings", 4, (r, n) => r.ReadSizedStringArray(n, false).Length, r => r.ReadSizedStringArray(false).Length),
        new("Pairs", 1, (r, n) => r.ReadPairArrayWithAlign(n, Unexpected, Unexpected, false, false, false).Length,
            r => r.ReadPairArrayWithAlign(Unexpected, Unexpected, false, false, false).Length),
        new("StringKeys", 4, (r, n) => r.ReadStringKeyedPairArrayWithAlign(n, Unexpected, false, false).Length,
            r => r.ReadStringKeyedPairArrayWithAlign(Unexpected, false, false).Length)
    ];

    public static TheoryData<ReaderImpl, Collection> Collections
    {
        get
        {
            var data = new TheoryData<ReaderImpl, Collection>();
            foreach (var impl in ReaderFactory.All)
                foreach (var item in Cases)
                    data.Add(impl, item);
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Collections))]
    public void NegativeCount_DistinguishesArgumentsFromEncodedData(ReaderImpl impl, Collection item)
    {
        var reader = impl.Create([0xFF, 0xFF, 0xFF, 0xFE, 0xAA]);

        Assert.Throws<ArgumentOutOfRangeException>("count", () => item.Explicit(reader, -2));
        Assert.Equal(0, reader.Position);
        Assert.Throws<EndOfStreamException>(() => item.Prefixed(reader));
        Assert.Equal(4, reader.Position);
        Assert.Equal(0xAA, reader.ReadByte());
    }

    [Theory]
    [MemberData(nameof(Collections))]
    public void ZeroCount_ConsumesOnlyAnEncodedPrefix(ReaderImpl impl, Collection item)
    {
        var reader = impl.Create([0xAA, 0, 0, 0, 0, 0xBB]);
        reader.Position = 1;

        Assert.Equal(0, item.Explicit(reader, 0));
        Assert.Equal(1, reader.Position);
        Assert.Equal(0, item.Prefixed(reader));
        Assert.Equal(5, reader.Position);
        Assert.Equal(0xBB, reader.ReadByte());
    }

    [Theory]
    [MemberData(nameof(Collections))]
    public void IncompletePrefix_LeavesPositionUnchanged(ReaderImpl impl, Collection item)
    {
        var reader = impl.Create([0xAA, 0, 0, 0]);
        reader.Position = 1;

        Assert.Throws<EndOfStreamException>(() => item.Prefixed(reader));
        Assert.Equal(1, reader.Position);
    }

    [Theory]
    [MemberData(nameof(Collections))]
    public void KnownShortage_RejectsBeforeReadingElements(ReaderImpl impl, Collection item)
    {
        var body = ReaderFactory.Payload(2 * item.MinimumBytes - 1);
        var reader = impl.Create([2, 0, 0, 0, .. body]);
        reader.Endian = Endianness.LittleEndian;

        Assert.Throws<EndOfStreamException>(() => item.Prefixed(reader));
        Assert.Equal(4, reader.Position);
        Assert.Throws<EndOfStreamException>(() => item.Explicit(reader, 2));
        Assert.Equal(4, reader.Position);
        Assert.Equal(body, reader.ReadBytes(body.Length));
    }
}
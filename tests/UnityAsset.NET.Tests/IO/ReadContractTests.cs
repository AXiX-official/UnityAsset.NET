using UnityAsset.NET.IO;
using Xunit;

namespace UnityAsset.NET.Tests;

public sealed class ReadContractTests
{
    // ---------------------------------------------------------------------------------------------------------------
    // A read that succeeds: the count is what gets consumed, the bytes land at `offset`, nothing else is touched.
    // ---------------------------------------------------------------------------------------------------------------

    public sealed record ReadCase(string Name, int Source, int Target, int Offset, int Count, int Expected)
    {
        public override string ToString() => Name;
    }

    private static readonly ReadCase[] Reads =
    [
        new("basic-4", Source: 64, Target: 64, Offset: 0, Count: 4, Expected: 4),
        new("basic-8", Source: 64, Target: 64, Offset: 0, Count: 8, Expected: 8),
        new("offset-4", Source: 64, Target: 64, Offset: 4, Count: 8, Expected: 8),
        new("to-target-end", Source: 64, Target: 64, Offset: 12, Count: 52, Expected: 52),
        new("last-4", Source: 64, Target: 64, Offset: 60, Count: 4, Expected: 4),
        new("late-offset-big-target", Source: 64, Target: 256, Offset: 100, Count: 8, Expected: 8),
        new("short-by-54", Source: 10, Target: 64, Offset: 0, Count: 64, Expected: 10),
        new("short-by-1", Source: 10, Target: 64, Offset: 0, Count: 11, Expected: 10),
        new("zero-count", Source: 64, Target: 64, Offset: 0, Count: 0, Expected: 0),
        new("empty-at-target-end", Source: 8, Target: 8, Offset: 8, Count: 0, Expected: 0),
    ];

    public static TheoryData<ReaderImpl, ReadCase> ReadsData => Cross(Reads);

    [Theory]
    [MemberData(nameof(ReadsData))]
    public void Read_ConsumesWhatTheCountAllows_AndLandsItAtTheOffset(ReaderImpl impl, ReadCase @case)
    {
        var payload = ReaderFactory.Payload(@case.Source);
        var reader = impl.Create(payload);
        var buffer = new byte[@case.Target];
        buffer.AsSpan().Fill(0xFF);

        var read = reader.Read(buffer, @case.Offset, @case.Count);

        Assert.Equal(@case.Expected, read);
        Assert.Equal(@case.Expected, reader.Position);
        Assert.Equal(@case.Expected, payload.Length - reader.Remaining);
        Assert.Equal(payload.Take(@case.Expected), buffer.Skip(@case.Offset).Take(@case.Expected));
        // Everything outside the written span is untouched: before the offset, and after what was written.
        Assert.All(buffer.Take(@case.Offset), b => Assert.Equal(0xFF, b));
        Assert.All(buffer.Skip(@case.Offset + @case.Expected), b => Assert.Equal(0xFF, b));
    }

    // ---------------------------------------------------------------------------------------------------------------
    // End of source: a short read of zero, never an exception. This is the contract ReadExactly builds on.
    // ---------------------------------------------------------------------------------------------------------------

    public sealed record ExhaustedCase(string Name, int Source, int Count)
    {
        public override string ToString() => Name;
    }

    private static readonly ExhaustedCase[] Exhausted =
    [
        new("ask-past-end", Source: 64, Count: 8),
        new("ask-full-window", Source: 64, Count: 64),
        new("source-below-window", Source: 8, Count: 4),
        new("source-below-window-ask-more", Source: 8, Count: 64),
    ];

    public static TheoryData<ReaderImpl, ExhaustedCase> ExhaustedData => Cross(Exhausted);

    [Theory]
    [MemberData(nameof(ExhaustedData))]
    public void Read_AtTheEndOfTheData_ReturnsZero(ReaderImpl impl, ExhaustedCase @case)
    {
        var reader = impl.Create(ReaderFactory.Payload(@case.Source));
        Assert.Equal(@case.Source, reader.Read(new byte[@case.Source], 0, @case.Source));

        var buffer = new byte[64];
        buffer.AsSpan().Fill(0xFF);

        Assert.Equal(0, reader.Read(buffer, 0, @case.Count));
        Assert.All(buffer, b => Assert.Equal(0xFF, b));
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void Read_WithTheCursorAtTheEnd_ReturnsZero(ReaderImpl impl)
    {
        var reader = impl.Create(ReaderFactory.Payload(16));
        reader.Seek(16);

        Assert.Equal(16, reader.Position);
        Assert.Equal(0, reader.Remaining);
        Assert.Equal(0, reader.Read(new byte[16], 0, 16));
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void Position_PastTheEnd_IsRefused(ReaderImpl impl)
    {
        var reader = impl.Create(ReaderFactory.Payload(16));

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => reader.Position = 17);

        Assert.Equal("value", exception.ParamName);
        Assert.Equal(0, reader.Position);
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void Position_ThatTheInternalStorageCannotHold_IsRefused(ReaderImpl impl)
    {
        var reader = impl.Create(ReaderFactory.Payload(16));

        Assert.Throws<ArgumentOutOfRangeException>(() => reader.Position = int.MaxValue + 1L);
        Assert.Throws<ArgumentOutOfRangeException>(() => reader.Position = long.MaxValue);
        Assert.Equal(0, reader.Position);
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void Position_Negative_IsRefused(ReaderImpl impl)
    {
        var reader = impl.Create(ReaderFactory.Payload(16));

        Assert.Throws<ArgumentOutOfRangeException>(() => reader.Position = -1);
        Assert.Equal(0, reader.Position);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Arguments that cannot work: the one case that throws, and it has to name the parameter that was wrong.
    // ---------------------------------------------------------------------------------------------------------------

    public sealed record BadArgumentCase(string Name, int Offset, int Count, string ExpectedParamName)
    {
        public override string ToString() => Name;
    }

    private static readonly BadArgumentCase[] BadArguments =
    [
        new("offset-negative", Offset: -1, Count: 4, ExpectedParamName: "offset"),
        new("offset-past-target", Offset: 9, Count: 0, ExpectedParamName: "offset"),
        new("offset-max", Offset: int.MaxValue, Count: 0, ExpectedParamName: "offset"),
        new("count-negative", Offset: 0, Count: -1, ExpectedParamName: "count"),
        new("count-very-negative", Offset: 4, Count: -8, ExpectedParamName: "count"),
        new("overrun-by-1", Offset: 8, Count: 1, ExpectedParamName: "count"),
        new("overrun-mid", Offset: 4, Count: 5, ExpectedParamName: "count"),
        new("count-past-target", Offset: 0, Count: 9, ExpectedParamName: "count"),
        new("overflow", Offset: 1, Count: int.MaxValue, ExpectedParamName: "count"),
    ];

    public static TheoryData<ReaderImpl, BadArgumentCase> BadArgumentsData => Cross(BadArguments);

    [Theory]
    [MemberData(nameof(BadArgumentsData))]
    public void Read_WithArgumentsThatCannotFitTheTarget_ThrowsAndNamesTheParameter(
        ReaderImpl impl, BadArgumentCase @case)
    {
        var reader = impl.Create(ReaderFactory.Payload(64));

        var buffer = new byte[8];
        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => reader.Read(buffer, @case.Offset, @case.Count));

        Assert.Equal(@case.ExpectedParamName, exception.ParamName);
        Assert.Equal(new byte[8], buffer);
        Assert.Equal(0, reader.Position);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // ReadExactly
    // ---------------------------------------------------------------------------------------------------------------

    public sealed record ExactlyCase(string Name, int Source, int Consume, int Request)
    {
        public override string ToString() => Name;
    }

    private static readonly ExactlyCase[] Exactly =
    [
        new("whole-source", Source: 64, Consume: 0, Request: 64),
        new("from-offset", Source: 64, Consume: 8, Request: 16),
        new("tail", Source: 64, Consume: 60, Request: 4),
        new("below-window", Source: 8, Consume: 0, Request: 8),
        new("zero-request", Source: 64, Consume: 0, Request: 0),
    ];

    public static TheoryData<ReaderImpl, ExactlyCase> ExactlyData => Cross(Exactly);

    [Theory]
    [MemberData(nameof(ExactlyData))]
    public void ReadExactly_WhenTheDataIsThere_ConsumesExactlyThatMuch(ReaderImpl impl, ExactlyCase @case)
    {
        var payload = ReaderFactory.Payload(@case.Source);
        var reader = impl.Create(payload);
        if (@case.Consume > 0)
            reader.ReadExactly(new byte[@case.Consume]);

        var buffer = new byte[@case.Request];
        reader.ReadExactly(buffer);

        Assert.Equal(@case.Consume + @case.Request, reader.Position);
        Assert.Equal(payload.Skip(@case.Consume).Take(@case.Request), buffer);
    }

    public sealed record ShortExactlyCase(string Name, int Source, int Consume, int Request)
    {
        public override string ToString() => Name;
    }

    private static readonly ShortExactlyCase[] ShortExactly =
    [
        new("one-byte-left", Source: 64, Consume: 63, Request: 4),
        new("at-the-end", Source: 64, Consume: 64, Request: 1),
        new("source-below-window", Source: 8, Consume: 0, Request: 9),
    ];

    public static TheoryData<ReaderImpl, ShortExactlyCase> ShortExactlyData => Cross(ShortExactly);

    [Theory]
    [MemberData(nameof(ShortExactlyData))]
    public void ReadExactly_KnownShortagePreservesPositionAndBuffer(ReaderImpl impl, ShortExactlyCase @case)
    {
        var payload = ReaderFactory.Payload(@case.Source);
        var reader = impl.Create(payload);
        reader.Position = @case.Consume;
        var buffer = Enumerable.Repeat((byte)0xFF, @case.Request).ToArray();

        Assert.Throws<EndOfStreamException>(() => reader.ReadExactly(buffer));

        Assert.All(buffer, b => Assert.Equal(0xFF, b));
        Assert.Equal(@case.Consume, reader.Position);
        Assert.Equal(payload.Skip(@case.Consume), reader.ReadBytes(@case.Source - @case.Consume));
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void ReadExactly_OnAnEmptySource_ThrowsEndOfStream(ReaderImpl impl)
    {
        var reader = impl.Create([]);

        Assert.Throws<EndOfStreamException>(() => reader.ReadExactly(new byte[1]));
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void ReadExactly_WithAZeroLengthBuffer_DoesNothing(ReaderImpl impl)
    {
        var reader = impl.Create(ReaderFactory.Payload(8));

        reader.ReadExactly([]);

        Assert.Equal(0, reader.Position);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // ReadByte, ReadBytes and ReadSpan
    // ---------------------------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Implementations))]
    public void ReadByte_ConsumesTheLastByteThenRejectsFurtherReads(ReaderImpl impl)
    {
        var reader = impl.Create([0xFF]);

        Assert.Equal(0xFF, reader.ReadByte());
        Assert.Throws<EndOfStreamException>(() => reader.ReadByte());
        Assert.Equal(1, reader.Position);
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void ReadBytes_ReturnsAnIndependentCopy(ReaderImpl impl)
    {
        var reader = impl.Create([1, 2, 3, 4]);
        reader.Position = 1;

        var bytes = reader.ReadBytes(2);

        Assert.Equal(new byte[] { 2, 3 }, bytes);
        Assert.Equal(3, reader.Position);
        bytes[0] = 99;
        reader.Position = 1;
        Assert.Equal(2, reader.ReadByte());
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void ReadBytes_ConsumesTheWholePayload(ReaderImpl impl)
    {
        var payload = ReaderFactory.Payload(40);
        var reader = impl.Create(payload);

        Assert.Equal(payload, reader.ReadBytes(40));
        Assert.Equal(40, reader.Position);
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void ReadSpan_ConsumesExactlyTheRequestedRange(ReaderImpl impl)
    {
        var reader = impl.Create([0, 0, 0, 1, 2, 3, 0xAA]);
        reader.Position = 3;

        Assert.Equal(new byte[] { 1, 2, 3 }, reader.ReadSpan(3).ToArray());

        Assert.Equal(6, reader.Position);
        Assert.Equal(0xAA, reader.ReadByte());
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void ReadBytesAndSpan_KnownShortageLeavesRemainingDataReadable(ReaderImpl impl)
    {
        var reader = impl.Create([1, 2, 3]);
        reader.Position = 1;

        Assert.Throws<EndOfStreamException>(() => reader.ReadBytes(3));
        Assert.Equal(1, reader.Position);
        Assert.Throws<EndOfStreamException>(() => reader.ReadSpan(3));
        Assert.Equal(1, reader.Position);

        Assert.Equal(new byte[] { 2, 3 }, reader.ReadSpan(2).ToArray());
        Assert.Throws<EndOfStreamException>(() => reader.ReadBytes(1));
        Assert.Throws<EndOfStreamException>(() => reader.ReadSpan(1));
        Assert.Equal(3, reader.Position);
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void ReadBytesAndSpan_NegativeCountIsAnArgumentErrorEvenAtEof(ReaderImpl impl)
    {
        var reader = impl.Create([1, 2]);
        reader.Position = 2;

        Assert.Throws<ArgumentOutOfRangeException>("count", () => reader.ReadBytes(-1));
        Assert.Throws<ArgumentOutOfRangeException>("count", () => reader.ReadSpan(-1));
        Assert.Equal(2, reader.Position);
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void ReadBytesAndSpan_ZeroCountSucceedsAtEof(ReaderImpl impl)
    {
        var reader = impl.Create([1]);
        reader.Position = 1;

        Assert.Empty(reader.ReadBytes(0));
        Assert.True(reader.ReadSpan(0).IsEmpty);
        Assert.Equal(1, reader.Position);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Helpers.
    // ---------------------------------------------------------------------------------------------------------------

    public static TheoryData<ReaderImpl> Implementations => ReaderFactory.AllData;

    private static TheoryData<ReaderImpl, TCase> Cross<TCase>(TCase[] cases)
    {
        var data = new TheoryData<ReaderImpl, TCase>();
        foreach (var impl in ReaderFactory.All)
        {
            foreach (var @case in cases)
                data.Add(impl, @case);
        }

        return data;
    }
}
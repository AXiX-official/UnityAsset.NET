using UnityAsset.NET.IO;
using UnityAsset.NET.IO.Reader;
using Xunit;

namespace UnityAsset.NET.Tests;

public sealed class CustomFileReaderTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ScalarRead_WithShortRefills_PreservesTheTailAndResumesAtTheNextByte(uint maxRead)
    {
        var source = new WindowedFileInfo(ReaderFactory.Payload(12), maxRead);
        var reader = new CustomFileReader(source, bufferSize: 4);

        Assert.Equal(1, reader.ReadByte());
        Assert.Equal(0x0203040506070809L, reader.ReadInt64());
        Assert.Equal(9, reader.Position);
        Assert.Equal(0x0A0B, reader.ReadInt16());

        reader.Position = 2;
        Assert.Equal(0x03040506, reader.ReadInt32());
        Assert.Equal(6, reader.Position);
    }

    [Fact]
    public void ReadSpan_ColdLargeRead_DoesNotPrefillTheWindow()
    {
        var bytes = ReaderFactory.Payload(12);
        var source = new WindowedFileInfo(bytes);
        var reader = new CustomFileReader(source, bufferSize: 4);

        Assert.Equal(bytes[..8], reader.ReadSpan(8).ToArray());
        Assert.Equal(8, source.BytesRead);
        Assert.Equal(0x090A0B0C, reader.ReadInt32());
    }

    [Theory]
    [InlineData(3)] // Buffered
    [InlineData(4)] // Direct at window size
    [InlineData(6)] // Direct across chunks
    [InlineData(8)] // Direct up to EOF
    public void Read_RetriesShortSourceReadsAndRespectsTheDestinationRange(int count)
    {
        var data = ReaderFactory.Payload(8);
        IReader reader = new CustomFileReader(new WindowedFileInfo(data, maxRead: 2), bufferSize: 4);
        Assert.Equal(1, reader.ReadByte());
        var buffer = Enumerable.Repeat((byte)0xFF, count + 2).ToArray();

        int actual = reader.Read(buffer, 1, count);

        var expected = data.Skip(1).Take(count).ToArray();
        Assert.Equal(expected.Length, actual);
        Assert.Equal(expected, buffer[1..(actual + 1)]);
        Assert.Equal(0xFF, buffer[0]);
        Assert.All(buffer.Skip(actual + 1), b => Assert.Equal(0xFF, b));
        Assert.Equal(1 + actual, reader.Position);
        if (reader.Remaining > 0)
            Assert.Equal(data[1 + actual], reader.ReadByte());
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    public void Read_SourceStopsBeforeItsDeclaredEnd_ReportsTruncation(int count)
    {
        var source = new WindowedFileInfo([1, 2], reportedLength: 5);
        IReader reader = new CustomFileReader(source, bufferSize: 4);
        var buffer = new byte[count];

        Assert.Throws<EndOfStreamException>(() => reader.Read(buffer, 0, count));

        Assert.Equal(2, reader.Position);
        Assert.Equal(new byte[] { 1, 2 }, buffer[..2]);
    }

    [Fact]
    public void ReadExactly_UnexpectedTruncationAfterPreflightReportsTheFailure()
    {
        IReader reader = new CustomFileReader(new WindowedFileInfo([1, 2], reportedLength: 4), bufferSize: 4);

        Assert.Throws<EndOfStreamException>(() => reader.ReadExactly(new byte[4]));
    }

    [Fact]
    public void ReadSpan_AcrossAWindowBoundary_LeavesTheNextByteReadable()
    {
        var reader = new CustomFileReader(new WindowedFileInfo([1, 2, 3, 4, 5, 6, 7]), bufferSize: 4);
        reader.ReadByte();
        reader.Position = 3;

        Assert.Equal(new byte[] { 4, 5, 6 }, reader.ReadSpan(3).ToArray());
        Assert.Equal(7, reader.ReadByte());
    }
}

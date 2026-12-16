using UnityAsset.NET.Enums;
using UnityAsset.NET.Files.SerializedFiles;
using UnityAsset.NET.IO;
using UnityAsset.NET.IO.Reader;
using UnityAsset.NET.Types.PreDefined.Types;
using Xunit;

namespace UnityAsset.NET.Tests;

public sealed class AssetReaderTests
{
    private static Asset CreateAsset(IReaderProvider source, ulong offset, uint size, string version = "2021.3.0f1")
    {
        var type = new SerializedType(1, false, -1, null, default, true, [], null, null, null, [], null);
        var info = new AssetFileInfo(1, offset, size, 0, type);
        var header = new SerializedFileHeader(0, (ulong)source.CreateReader().Length,
            SerializedFileFormatVersion.LargeFilesSupport, 2, Endianness.LittleEndian, []);
        var metadata = new SerializedFileMetadata(version, default, false, [type], [info], [], [], null, "", []);
        var file = new SerializedFile(header, metadata, [], source, null);
        return new Asset(file, info);
    }

    [Fact]
    public void DataReader_BoundsAndByteOrderAreRelativeToTheSerializedFile()
    {
        var blocks = ReaderFactory.CompressedBlocks(ReaderFactory.Payload(16));
        var file = new SlicedReaderProvider(blocks, 1, 13);
        var asset = CreateAsset(file, 2, 6);

        var first = asset.DataReader;
        Assert.Same(asset.SourceFile, first.AssetsFile);
        Assert.Equal(6, first.Length);
        Assert.Equal(0x09080706, first.ReadInt32());
        first.Endian = Endianness.BigEndian;
        var second = asset.DataReader;

        Assert.Equal(0, second.Position);
        Assert.Equal(Endianness.LittleEndian, second.Endian);
        Assert.Equal(0x0A0B, first.ReadUInt16());
        Assert.Throws<EndOfStreamException>(() => first.ReadByte());
        Assert.Equal(new byte[] { 6, 7, 8, 9, 10, 11 }, second.ReadBytes(6));
    }

    [Fact]
    public void DataReader_RejectsWrappedOffsetsAndOverruns()
    {
        var source = new MemoryReaderProvider(ReaderFactory.Payload(12));
        var wrapped = CreateAsset(source, ulong.MaxValue, 1);
        var overrun = CreateAsset(source, 9, 2);

        Assert.Throws<InvalidDataException>(() => wrapped.DataReader);
        Assert.Throws<ArgumentOutOfRangeException>(() => overrun.DataReader);
    }

    [Fact]
    public void EmptyAssetAtFileEnd_IsAValidCursor()
    {
        var asset = CreateAsset(new WindowedFileInfo([1, 2, 3]), 1, 0);
        IReader reader = asset.DataReader;

        Assert.Equal(0, reader.Position);
        Assert.Equal(0, reader.Remaining);
        Assert.False(reader.TryReadNullTerminatedString(out _));
        Assert.Throws<EndOfStreamException>(() => reader.ReadByte());
    }

    [Fact]
    public void MissingContext_IsReportedBeforeDecodingAnyField()
    {
        IReader reader = new MemoryReader(new byte[16]);
        reader.Position = 1;

        Assert.Throws<InvalidOperationException>(() => new StreamingInfo(reader));
        Assert.Throws<InvalidOperationException>(() => new SpriteAtlasData(reader));
        Assert.Throws<InvalidOperationException>(() => new PPtr<PPtrRef>(reader));
        Assert.Throws<InvalidOperationException>(() => new PPtr<PPtrRef>(1, 2, reader));
        Assert.Throws<InvalidOperationException>(() => new PPtr<PPtrRef>(new PPtrRef(1, 2), reader));
        Assert.Equal(1, reader.Position);

        // Reading just the two identifiers needs no resolution context.
        _ = new PPtrRef(reader);
        Assert.Equal(13, reader.Position);
    }

    [Fact]
    public void DirectConstruction_RequiresAFileAndPassesByteOrderToTheProvider()
    {
        var provider = new TrackingProvider();
        var file = CreateAsset(provider, 0, 12).SourceFile;

        Assert.Throws<ArgumentNullException>(() => new AssetReader(provider, 0, 12, null!, Endianness.BigEndian));
        var reader = new AssetReader(provider, 0, 12, file, Endianness.LittleEndian);
        Assert.Equal(Endianness.LittleEndian, provider.Requested);
        var pointer = new PPtr<PPtrRef>(reader);
        Assert.Equal(1, pointer.m_FileID);
        Assert.Equal(2, pointer.m_PathID);
        Assert.Equal(12, reader.Position);
    }

    private sealed class TrackingProvider : IReaderProvider
    {
        public Endianness Requested { get; private set; }
        public IReader CreateReader(Endianness endian = Endianness.BigEndian)
        {
            Requested = endian;
            return new MemoryReader([1, 0, 0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0], endian: endian);
        }
    }

    [Theory]
    [InlineData("2019.4.0f1", "01000000", 1L)]
    [InlineData("2020.3.0f1", "0100000001000000", 4294967297L)]
    public void StreamingInfo_UsesTheSourceVersionForOffsetWidth(string version, string offset, long expected)
    {
        var bytes = Convert.FromHexString("FFFF" + offset + "030000000100000041000000");
        var reader = CreateAsset(new MemoryReaderProvider(bytes), 0, (uint)bytes.Length - 2, version).DataReader;

        var value = new StreamingInfo(reader);

        Assert.Equal((ulong)expected, value.offset);
        Assert.Equal(3u, value.size);
        Assert.Equal("A", value.path);
        Assert.Equal(reader.Length, reader.Position);
    }
}
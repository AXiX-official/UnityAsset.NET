using UnityAsset.NET.FileSystem;
using UnityAsset.NET.FileSystem.DirectFileSystem;
using UnityAsset.NET.IO;
using Xunit;

namespace UnityAsset.NET.Tests;

public sealed class VirtualFileContractTests : IDisposable
{
    public enum Kind { Memory, Disk, MemorySlice, DiskSlice, Transformed, Declared }
    public static TheoryData<Kind> Kinds => new(Enum.GetValues<Kind>());

    private DirectFileInfo? _disk;

    private IVirtualFileInfo Create(Kind kind)
    {
        byte[] payload = [1, 2, 3, 4];
        byte[] padded = [99, ..payload, 98];
        switch (kind)
        {
            case Kind.Disk:
            case Kind.DiskSlice:
                string path = Path.GetTempFileName();
                File.WriteAllBytes(path, kind == Kind.Disk ? payload : padded);
                _disk = new DirectFileInfo(path);
                return kind == Kind.Disk ? _disk : new SliceFileInfo(_disk, 1, 4);
            case Kind.MemorySlice:
                return new SliceFileInfo(new MemoryFileInfo("padded", padded), 1, 4);
            case Kind.Transformed:
                return new TransformedFileInfo(new MemoryFileInfo("coded", new byte[] { 1, 0x12, 0x23, 4 }),
                    new XorByteTransform([0x10, 0x20], 1, 2));
            case Kind.Declared:
                return new DeclaredFileInfo(new MemoryFileInfo("raw", payload), "name", "path", FileType.ResourceFile);
            default:
                return new MemoryFileInfo("memory", payload);
        }
    }

    public void Dispose()
    {
        if (_disk is null) return;
        _disk.Dispose();
        File.Delete(_disk.Path);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Read_RespectsLogicalBoundsAndDoesNotMoveOtherCursors(Kind kind)
    {
        var info = Create(kind);
        var file = info.GetFile();
        Assert.Equal(info.Length, file.Length);
        file.Seek(-2, SeekOrigin.End);
        byte[] buffer = [9, 9, 9, 9, 9];
        Assert.Equal(2u, file.Read(buffer, 1, 4));
        Assert.Equal(new byte[] { 9, 3, 4, 9, 9 }, buffer);
        Assert.Equal(0u, file.Read(buffer, 5, 0));
        Assert.Equal(0u, file.Read(buffer, 0, 1));
        Assert.Equal(0x01020304, info.CreateReader().ReadInt32());
        Assert.Equal(0, info.GetFile().Position);
        Assert.Equal(4, file.Position);
        file.Position = 1;
        Assert.Equal(new byte[] { 2, 3 }, file.ReadBytes(2));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void InvalidRequests_PreserveBufferAndPosition(Kind kind)
    {
        var file = Create(kind).GetFile();
        file.Position = 2;
        byte[] buffer = [9, 9, 9];
        Assert.Throws<ArgumentOutOfRangeException>(() => file.Position = -1);
        Assert.Throws<ArgumentOutOfRangeException>(() => file.Position = 5);
        Assert.Throws<ArgumentOutOfRangeException>(() => file.Read(buffer, uint.MaxValue, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => file.Read(buffer, 1, uint.MaxValue));
        Assert.Throws<ArgumentOutOfRangeException>(() => file.ReadBytes(uint.MaxValue));
        Assert.Throws<EndOfStreamException>(() => file.ReadBytes(3));
        Assert.Throws<EndOfStreamException>(() => file.ReadExactly(buffer));
        Assert.Equal(2, file.Position);
        Assert.Equal(new byte[] { 9, 9, 9 }, buffer);
        file.ReadExactly(buffer.AsSpan(1));
        Assert.Equal(new byte[] { 9, 3, 4 }, buffer);
    }

    [Fact]
    public void ReadExactly_UnexpectedPhysicalEofCommitsOnlyTheAvailablePrefix()
    {
        var file = new WindowedFileInfo([1, 2], maxRead: 1, reportedLength: 4).GetFile();
        byte[] data = [9, 9, 9];
        Assert.Throws<EndOfStreamException>(() => file.ReadExactly(data));
        Assert.Equal(new byte[] { 1, 2, 9 }, data);
        Assert.Equal(2, file.Position);
    }

    [Fact]
    public void NestedViews_ApplyXorAtTheDecoratedOffsetAndStopRangeMapping()
    {
        var source = new MappedFile();
        var slice = new SliceFileInfo(source, 1, 5);
        var named = new DeclaredFileInfo(slice, "entry", "root", FileType.Unknown);
        var nested = new SliceFileInfo(named, 1, 3);
        Assert.True(nested.TryGetReadRange(1, 2, out var range));
        Assert.Same(source, range.Source);
        Assert.Equal(3UL, range.Offset);
        Assert.Equal(2UL, range.Length);
        Assert.False(nested.TryGetReadRange(2, ulong.MaxValue, out _));
        Assert.True(nested.TryGetReadRange(3, 0, out _));

        byte[] key = [0x10, 0x20];
        var coded = new TransformedFileInfo(named, new XorByteTransform(key, 0, 3));
        key[1] = 0;
        var view = new SliceFileInfo(coded, 1, 3);
        Assert.False(view.TryGetReadRange(0, 3, out _));
        Assert.Equal(new byte[] { 0x22, 0x13, 4 }, view.GetFile().ReadBytes(3));
        Assert.Equal(new byte[] { 0x22, 0x13, 4 }, view.CreateReader().ReadBytes(3));
    }

    [Fact]
    public void Classification_IgnoresBytesPastTheDeclaredLogicalEnd()
    {
        var payload = BundleTransformTests.Bundle(1);
        using var stream = new MemoryStream(payload);
        Assert.Throws<ArgumentOutOfRangeException>(() => FileTypeHelper.GetFileType(stream, -1));
        Assert.Equal(0, stream.Position);
        Assert.Equal(FileType.ResourceFile, FileTypeHelper.GetFileType(stream, 7));
        Assert.Equal(7, stream.Position);
        Assert.Equal(FileType.ResourceFile, FileTypeHelper.GetFileType(payload, 7));
        Assert.Equal(FileType.BundleFile, FileTypeHelper.GetFileType(payload, 8));
    }

    [Fact]
    public void Classification_RetriesShortReadsAndRestoresCursor()
    {
        var file = new WindowedFileInfo(BundleTransformTests.Bundle(1), maxRead: 1).GetFile();
        file.Position = 3;
        Assert.Equal(FileType.BundleFile, FileTypeHelper.GetFileType(file));
        Assert.Equal(3, file.Position);
    }

    private sealed class MappedFile : VirtualFileInfo, IReaderRangeProvider
    {
        public override string Path => "root";
        public override string Name => Path;
        public override long Length => 6;
        public override FileType FileType => FileType.Unknown;
        public override IVirtualFile GetFile() => new MemoryFile(new byte[] { 0, 1, 2, 3, 4, 5 });

        public bool TryGetReadRange(ulong offset, ulong length, out ReaderRange range)
        {
            range = new ReaderRange(this, offset, length);
            return offset <= 6 && length <= 6 - offset;
        }
    }
}

using System.Buffers.Binary;
using UnityAsset.NET.FileSystem;
using Xunit;

namespace UnityAsset.NET.Tests;

public sealed class BundleTransformTests
{
    // Independent fixtures with variable-length revision strings. The last byte identifies the payload.
    internal static byte[] Bundle(byte marker, string revision = "0.0.0", int length = 96)
    {
        byte[] bytes = new byte[length];
        "UnityFS\0\0\0\0\u00085.x.x\0"u8.CopyTo(bytes);
        int sizeAt = 18 + System.Text.Encoding.ASCII.GetBytes(revision, bytes.AsSpan(18)) + 1;
        BinaryPrimitives.WriteInt64BigEndian(bytes.AsSpan(sizeAt), length);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(sizeAt + 8), 24);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(sizeAt + 12), 24);
        bytes[^1] = marker;
        return bytes;
    }

    [Fact]
    public async Task PrefixThenSplit_UsesDeclaredSizesAndKeepsTheLocator()
    {
        var first = Bundle(1);
        var second = Bundle(2, "2022.3.52f1c1", 137);
        "UnityFS\0"u8.CopyTo(first.AsSpan(68)); // embedded payload is not a boundary
        var source = new MemoryFileInfo("pack|dir/file", (byte[])[9, 8, 7, ..first, ..second]);
        var stripped = Assert.Single(await new FakeHeaderTransform(3, _ => true).TransformAsync([source]));
        Assert.Equal(FileType.BundleFile, stripped.FileType);
        Assert.Equal(first.Length + second.Length, stripped.Length);

        var entries = await new MultipleBundleTransform().TransformAsync([stripped]);
        Assert.Equal(["file_00000000", "file_00000060"], entries.Select(f => f.Name));
        Assert.All(entries, f =>
        {
            Assert.Equal(source.Path, f.Path);
            Assert.Equal(FileType.BundleFile, f.FileType);
            Assert.Same(stripped, f.Source!.Source);
        });
        Assert.Equal(first, entries[0].CreateReader().ReadBytes(first.Length));
        Assert.Equal(second, entries[1].GetFile().ReadBytes((uint)second.Length));
        var cursor = entries[0].GetFile();
        cursor.Position = first.Length;
        Assert.Equal(0u, cursor.Read(new byte[1], 0, 1));
    }

    [Fact]
    public async Task Decoder_RestartsAtEachEntryAndWorksWithShortReads()
    {
        var first = Bundle(1, length: 115);
        var second = Bundle(2, length: 119);
        var data = first.Select(b => (byte)(b ^ 13)).Concat(second.Select(b => (byte)(b ^ 17))).ToArray();
        var offsets = new List<long>();
        var split = new MultipleBundleTransform(decoder: (prefix, offset) =>
        {
            offsets.Add(offset);
            return new XorByteTransform([(byte)(prefix[0] ^ 'U')], 0, long.MaxValue);
        });
        var container = new WindowedFileInfo([99, ..data], maxRead: 2);
        var suffix = await new FakeHeaderTransform(1, _ => true).TransformAsync([container]);
        Assert.Equal(FileType.ResourceFile, Assert.Single(suffix).FileType);
        var files = await split.TransformAsync(suffix);
        Assert.Equal([0L, 115L], offsets);
        Assert.Equal(first, files[0].CreateReader().ReadBytes(first.Length));
        var reader = files[1].CreateReader();
        reader.Position = 117;
        Assert.Equal(second[117..], reader.ReadBytes(2));
        Assert.Equal(second, files[1].CreateReader().ReadBytes(second.Length));
    }

    [Fact]
    public async Task Decoder_SingleEncodedBundleKeepsItsNameAndUsesTheDecodedView()
    {
        var bytes = Bundle(1);
        var encoded = new MemoryFileInfo("single", bytes.Select(b => (byte)(b ^ 42)).ToArray(), FileType.ResourceFile);
        var split = new MultipleBundleTransform(decoder: (_, _) => new XorByteTransform([42], 0, bytes.Length));
        var entry = Assert.Single(await split.TransformAsync([encoded]));
        Assert.Equal(encoded.Name, entry.Name);
        Assert.Equal(FileType.BundleFile, entry.FileType);
        Assert.Equal(bytes, entry.CreateReader().ReadBytes(bytes.Length));
    }

    [Fact]
    public async Task Split_BoundsLookaheadAndPreservesAnOrdinaryBundle()
    {
        var file = new WindowedFileInfo(Bundle(1, length: 100000));
        var known = new DeclaredFileInfo(file, "single", "same", FileType.BundleFile);
        Assert.Same(known, Assert.Single(await new MultipleBundleTransform().TransformAsync([known])));
        Assert.InRange(file.BytesRead, 44, 256);
    }

    [Fact]
    public async Task Split_FilesWithoutSignatureAndExcludedFilesPassThrough()
    {
        var plain = new MemoryFileInfo("other", "GFF"u8.ToArray());
        var excluded = new WindowedFileInfo(Bundle(1));
        var transform = new MultipleBundleTransform(f => f != excluded);
        var errors = new List<Exception>();
        transform.OnError = (_, ex, _) => errors.Add(ex);
        Assert.Equal([plain, excluded], await transform.TransformAsync([plain, excluded]));
        Assert.Equal(0, excluded.BytesRead);
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData(-1L)]
    [InlineData(0L)]
    [InlineData(43L)]
    [InlineData(67L)]
    [InlineData(71L)]
    [InlineData(97L)]
    [InlineData(long.MaxValue)]
    public async Task Split_InvalidDeclaredSizeFallsBackOnceAndContinuesWithNextFile(long size)
    {
        var bytes = Bundle(1);
        BinaryPrimitives.WriteInt64BigEndian(bytes.AsSpan(24), size);
        var bad = new MemoryFileInfo("bad", bytes);
        var good = new MemoryFileInfo("good", Bundle(2));
        var errors = new List<Exception>();
        var split = new MultipleBundleTransform { OnError = (_, ex, _) => errors.Add(ex) };
        var files = await split.TransformAsync([bad, good]);
        Assert.IsType<InvalidDataException>(Assert.Single(errors));
        Assert.Same(bad, files[0]);
        Assert.Equal(FileType.BundleFile, files[1].FileType);
    }

    [Fact]
    public async Task Split_TruncatedTailKeepsCompleteEntriesAndReportsTheFailingOffset()
    {
        var first = Bundle(1);
        var input = new MemoryFileInfo("pack", (byte[])[..first, .."UnityFS\0"u8]);
        var errors = new List<string>();
        var split = new MultipleBundleTransform { OnError = (_, _, message) => errors.Add(message) };
        var entry = Assert.Single(await split.TransformAsync([input]));
        Assert.Contains("0x60", Assert.Single(errors));
        Assert.Equal(first, entry.GetFile().ReadBytes(96));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    [InlineData(long.MaxValue)]
    public async Task FakeHeader_RejectsInvalidLengthAndPreservesInput(long length)
    {
        var file = new MemoryFileInfo("short", new byte[] { 1, 2 });
        var errors = new List<Exception>();
        var stage = new FakeHeaderTransform(_ => length) { OnError = (_, ex, _) => errors.Add(ex) };
        Assert.Same(file, Assert.Single(await stage.TransformAsync([file])));
        Assert.IsType<InvalidDataException>(Assert.Single(errors));
    }

    [Fact]
    public async Task FakeHeader_SelectorCanPassThroughOrReturnAFileSpecificLength()
    {
        var plain = new MemoryFileInfo("plain", Bundle(1), FileType.BundleFile);
        var padded = new MemoryFileInfo("padded", new byte[] { 2, 0, 42 }, FileType.BundleFile);
        var stage = new FakeHeaderTransform(f => f == plain ? 0 : f.GetFile().ReadBytes(1)[0]);
        var result = await stage.TransformAsync([plain, padded]);
        Assert.Same(plain, result[0]);
        Assert.Equal(FileType.ResourceFile, result[1].FileType);
        Assert.Equal(42, result[1].CreateReader().ReadByte());
    }
}

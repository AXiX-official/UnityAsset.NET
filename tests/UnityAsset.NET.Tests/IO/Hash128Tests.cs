using UnityAsset.NET.Files.SerializedFiles;
using UnityAsset.NET.IO;
using UnityAsset.NET.IO.Reader;
using UnityAsset.NET.IO.Writer;
using Xunit;

namespace UnityAsset.NET.Tests;

public sealed class Hash128Tests
{
    private const string Hex = "000102030405060789abcdef012345ff";

    [Theory]
    [InlineData(Endianness.LittleEndian)]
    [InlineData(Endianness.BigEndian)]
    public void FileOrderIsIndependentOfStreamEndianness(Endianness endian)
    {
        var bytes = Convert.FromHexString(Hex);
        var reader = new MemoryReader(bytes, endian: endian);
        var hash = new Hash128(reader);
        Assert.Equal(16, reader.Position);
        Assert.Equal(Hex, hash.ToString());
        Assert.Equal(Hex.ToUpperInvariant(), hash.ToUpperHexString());
        Assert.Equal(new Hash128(bytes), hash);

        using var stream = new MemoryStream();
        using (var writer = new CustomStreamWriter(stream, endian, leaveOpen: true))
            hash.Serialize(writer);
        Assert.Equal(bytes, stream.ToArray());
    }

    [Fact]
    public void KeyIsIndependentOfInputAndExportedArrays()
    {
        var bytes = Convert.FromHexString(Hex);
        var hash = new Hash128(bytes);
        var keys = new Dictionary<Hash128, int> { [hash] = 42 };
        bytes[0] = 1;
        hash.data[1] = 2;

        Assert.Equal(42, keys[new Hash128(Convert.FromHexString(Hex))]);
        Assert.Equal(Hex, hash.ToString());
    }

    [Fact]
    public void DefaultIsTheZeroHash()
    {
        Assert.True(default(Hash128).IsZero());
        Assert.Equal(default, Hash128.NewBlankHash());
        Assert.Equal(default, new Hash128(new byte[16]));
        Assert.Equal(new string('0', 32), default(Hash128).ToString());
    }

    [Theory]
    [InlineData(15)]
    [InlineData(17)]
    public void RequiresExactlySixteenBytes(int length) =>
        Assert.Throws<ArgumentException>(() => new Hash128(new byte[length]));
}

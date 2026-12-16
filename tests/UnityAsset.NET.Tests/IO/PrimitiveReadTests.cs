using UnityAsset.NET.IO;
using Xunit;

namespace UnityAsset.NET.Tests;

public sealed class PrimitiveReadTests
{
    // The expected values are independent of the machine byte order and the library's writer.
    public sealed record Scalar(string Name, string BigEndianHex, Action<IReader> Check)
    {
        public override string ToString() => Name;
    }

    private static readonly Scalar[] Cases =
    [
        new("Boolean-zero", "00", r => Assert.False(r.ReadBoolean())),
        new("Boolean-nonzero", "80", r => Assert.True(r.ReadBoolean())),
        new("SByte", "FF", r => Assert.Equal(-1, r.ReadSByte())),
        new("Int8", "80", r => Assert.Equal(sbyte.MinValue, r.ReadInt8())),
        new("UInt8", "FF", r => Assert.Equal(byte.MaxValue, r.ReadUInt8())),
        new("Int16", "8000", r => Assert.Equal(short.MinValue, r.ReadInt16())),
        new("UInt16", "FEDC", r => Assert.Equal(0xFEDC, r.ReadUInt16())),
        new("Int32", "80000000", r => Assert.Equal(int.MinValue, r.ReadInt32())),
        new("UInt32", "FEDCBA98", r => Assert.Equal(0xFEDCBA98u, r.ReadUInt32())),
        new("Int64", "8000000000000000", r => Assert.Equal(long.MinValue, r.ReadInt64())),
        new("UInt64", "FEDCBA9876543210", r => Assert.Equal(0xFEDCBA9876543210ul, r.ReadUInt64())),
        new("Single", "BFC00000", r => Assert.Equal(-1.5f, r.ReadSingle())),
        new("Double", "4004000000000000", r => Assert.Equal(2.5, r.ReadDouble())),
        new("Single-negative-zero", "80000000", r => Assert.Equal(int.MinValue, BitConverter.SingleToInt32Bits(r.ReadSingle()))),
        new("Double-negative-zero", "8000000000000000", r => Assert.Equal(long.MinValue, BitConverter.DoubleToInt64Bits(r.ReadDouble()))),
        new("Single-NaN", "7FC01234", r => Assert.Equal(0x7FC01234, BitConverter.SingleToInt32Bits(r.ReadSingle()))),
        new("Double-NaN", "7FF8000000001234", r => Assert.Equal(0x7FF8000000001234L, BitConverter.DoubleToInt64Bits(r.ReadDouble())))
    ];

    public static TheoryData<ReaderImpl, Scalar> Scalars
    {
        get
        {
            var data = new TheoryData<ReaderImpl, Scalar>();
            foreach (var impl in ReaderFactory.All)
                foreach (var scalar in Cases)
                    data.Add(impl, scalar);
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Scalars))]
    public void EndianChange_AppliesToTheNextValueWithoutMovingTheCursor(ReaderImpl impl, Scalar scalar)
    {
        var bytes = Convert.FromHexString(scalar.BigEndianHex);
        var reader = impl.Create([.. bytes, .. bytes.Reverse(), 0xAA]);

        Assert.Equal(Endianness.BigEndian, reader.Endian);
        scalar.Check(reader);
        Assert.Equal(bytes.Length, reader.Position);

        reader.Endian = Endianness.LittleEndian;
        Assert.Equal(bytes.Length, reader.Position);
        scalar.Check(reader);
        Assert.Equal(2 * bytes.Length, reader.Position);
        Assert.Equal(0xAA, reader.ReadByte());
    }

    [Theory]
    [MemberData(nameof(Scalars))]
    public void UnalignedRead_CrossesAWindowOrBlockInEitherByteOrder(ReaderImpl impl, Scalar scalar)
    {
        var bytes = Convert.FromHexString(scalar.BigEndianHex);
        // The factory uses a 16-byte file window and four-byte LZ4 blocks.
        foreach (var endian in new[] { Endianness.BigEndian, Endianness.LittleEndian })
        {
            if (endian == Endianness.LittleEndian) Array.Reverse(bytes);
            var reader = impl.Create([.. new byte[15], .. bytes, 0xAA]);
            reader.Endian = endian;
            reader.ReadByte(); // Load the window at offset zero before seeking to its last byte.
            reader.Position = 15;

            scalar.Check(reader);

            Assert.Equal(15 + bytes.Length, reader.Position);
            Assert.Equal(0xAA, reader.ReadByte());
        }
    }

    [Theory]
    [MemberData(nameof(Scalars))]
    public void ShortValue_ThrowsWithoutConsumingThePrefix(ReaderImpl impl, Scalar scalar)
    {
        var bytes = Convert.FromHexString(scalar.BigEndianHex);
        var reader = impl.Create([0xAA, .. bytes[..^1]]);
        reader.ReadByte();

        Assert.Throws<EndOfStreamException>(() => scalar.Check(reader));

        Assert.Equal(1, reader.Position);
        Assert.Equal(bytes[..^1], reader.ReadBytes(bytes.Length - 1));
        Assert.Throws<EndOfStreamException>(() => scalar.Check(reader));
        Assert.Equal(reader.Length, reader.Position);
    }
}
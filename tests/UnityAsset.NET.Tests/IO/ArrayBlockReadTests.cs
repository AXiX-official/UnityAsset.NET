using System.Buffers.Binary;
using System.Runtime.InteropServices;
using UnityAsset.NET.IO;
using UnityAsset.NET.IO.Reader;
using UnityAsset.NET.IO.Writer;
using Xunit;

namespace UnityAsset.NET.Tests;

public sealed class ArrayBlockReadTests
{
    public static TheoryData<ReaderImpl> Implementations => ReaderFactory.AllData;

    [Theory]
    [MemberData(nameof(Implementations))]
    public void PackedValues_UseTheCurrentOrderForEachElementAndCount(ReaderImpl impl)
    {
        foreach (var order in new[] { Endianness.BigEndian, Endianness.LittleEndian })
        {
            var data = Convert.FromHexString(order == Endianness.BigEndian
                ? "00000002FEDC80000123456789ABCDEFBFC000007FC0123480000000000000004004000000000000"
                : "02000000DCFE008067452301EFCDAB890000C0BF3412C07F00000000000000800000000000000440");
            var reader = impl.Create([0xAA, .. data, 0xEE]);
            reader.Endian = order;
            reader.ReadByte();

            Assert.Equal(new short[] { -292, short.MinValue }, reader.ReadArrayBlock<short>());
            Assert.Equal(new uint[] { 0x01234567u, 0x89ABCDEFu }, reader.ReadArrayBlock<uint>(2));
            var singles = reader.ReadArrayBlock<float>(2);
            Assert.Equal(-1.5f, singles[0]);
            Assert.Equal(0x7FC01234, BitConverter.SingleToInt32Bits(singles[1]));
            var doubles = reader.ReadArrayBlock<double>(2);
            Assert.Equal(long.MinValue, BitConverter.DoubleToInt64Bits(doubles[0]));
            Assert.Equal(2.5, doubles[1]);
            Assert.Equal(1, reader.Remaining);
            Assert.Equal(0xEE, reader.ReadByte());
        }
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void BooleanBlock_AgreesWithReadBooleanForEveryNonzeroEncoding(ReaderImpl impl)
    {
        var bytes = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
        var reader = impl.Create(bytes);
        var values = reader.ReadArrayBlock<bool>(bytes.Length);
        Assert.Equal(bytes.Length, reader.Position);

        reader.Position = 0;
        foreach (var value in values)
            Assert.Equal(reader.ReadBoolean(), value);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private readonly record struct Triple(byte A, byte B, byte C);

    [Theory]
    [MemberData(nameof(Implementations))]
    public void NonstandardWidth_ReversesEachWholeElementWhenOrderDiffers(ReaderImpl impl)
    {
        var reader = impl.Create([1, 2, 3, 4, 5, 6]);
        reader.Endian = BitConverter.IsLittleEndian ? Endianness.BigEndian : Endianness.LittleEndian;

        Assert.Equal(new[] { new Triple(3, 2, 1), new Triple(6, 5, 4) }, reader.ReadArrayBlock<Triple>(2));
        Assert.Equal(6, reader.Position);
    }

    [Fact]
    public void BulkSwap_HandlesAnUnevenTailAndLeavesTheWritersInputIntact()
    {
        const int count = 67;
        var data = new byte[count * sizeof(int)];
        var expected = new int[count];
        for (int i = 0; i < count; i++)
        {
            expected[i] = 0x12340000 + i;
            BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(i * sizeof(int)), expected[i]);
        }

        IReader reader = new MemoryReader(data);
        var values = reader.ReadArrayBlock<int>(count);
        Assert.Equal(expected, values);

        using var stream = new MemoryStream();
        using (var writer = new CustomStreamWriter(stream, leaveOpen: true))
            ((IWriter)writer).WriteArrayBlockValues(values);
        Assert.Equal(data, stream.ToArray());
        Assert.Equal(expected, values);
    }

    [Fact]
    public void BlockExceedingOneSpan_IsRejectedBeforeAllocationEvenWithEnoughSourceBytes()
    {
        IReader reader = new CustomFileReader(new WindowedFileInfo([], reportedLength: 1L << 31));

        Assert.Throws<InvalidDataException>(() => reader.ReadArrayBlock<int>(1 << 29));
        Assert.Equal(0, reader.Position);
    }
}
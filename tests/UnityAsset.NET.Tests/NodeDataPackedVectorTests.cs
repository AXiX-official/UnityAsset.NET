using UnityAsset.NET.IO;
using UnityAsset.NET.IO.Reader;
using UnityAsset.NET.TypeTreeHelper;
using Xunit;

namespace UnityAsset.NET.Tests;

public class NodeDataPackedVectorTests
{
    [Fact]
    public void FlatStructRunsSwapEachScalarInFileOrder()
    {
        var vector = TypeTreeRepr.Create("data", "Vector2f", [
            TypeTreeRepr.Create("x", "float", [], false),
            TypeTreeRepr.Create("y", "float", [], false)
        ], false);
        var reader = new MemoryReader([0, 0, 0, 2,
            0x3f, 0x80, 0, 0, 0x40, 0, 0, 0,
            0x40, 0x40, 0, 0, 0x40, 0x80, 0, 0], endian: Endianness.BigEndian);
        Assert.Equal(new float[] { 1, 2, 3, 4 }, Assert.IsType<float[]>(NodeData.ReadValue(reader, ArrayOf(vector))));
        Assert.Equal(reader.Length, reader.Position);
    }

    [Fact]
    public void IndividuallyAlignedScalarsSkipPaddingBetweenElements()
    {
        var scalar = TypeTreeRepr.Create("data", "UInt16", [], true);
        var reader = new MemoryReader([0, 0, 0, 2, 0, 1, 99, 99, 0, 2, 99, 99], endian: Endianness.BigEndian);
        Assert.Equal(new ushort[] { 1, 2 }, Assert.IsType<ushort[]>(NodeData.ReadValue(reader, ArrayOf(scalar))));
        Assert.Equal(reader.Length, reader.Position);
    }

    private static TypeTreeRepr ArrayOf(TypeTreeRepr element) =>
        TypeTreeRepr.Create("items", "Array", [TypeTreeRepr.Create("size", "int", [], false), element], false);
}

using UnityAsset.NET.IO;
using UnityAsset.NET.IO.Reader;
using UnityAsset.NET.IO.Writer;
using UnityAsset.NET.TypeTreeHelper;
using Xunit;

namespace UnityAsset.NET.Tests;

public class NodeDataByteVectorTests
{
    [Theory]
    [InlineData("char", false)]
    [InlineData("char", true)]
    [InlineData("bool", false)]
    [InlineData("bool", true)]
    public void ByteVectorsKeepTheirSlotTypesAndRespectElementPadding(string type, bool aligned)
    {
        var schema = TypeTreeRepr.Create("items", "Array", [
            TypeTreeRepr.Create("size", "int", [], false),
            TypeTreeRepr.Create("data", type, [], aligned)
        ], false);
        byte[] payload = aligned
            ? [3, 0, 0, 0, 0, 99, 99, 99, 1, 99, 99, 99, 255, 99, 99, 99]
            : [3, 0, 0, 0, 0, 1, 255];
        var reader = new MemoryReader(payload, endian: Endianness.LittleEndian);
        var slots = Assert.IsType<object[]>(NodeData.ReadValue(reader, schema));
        object[] expected = type == "char" ? [(byte)0, (byte)1, (byte)255] : [false, true, true];
        Assert.Equal(expected, slots);
        Assert.Equal(payload.Length, reader.Position);

        using var stream = new MemoryStream();
        using (var writer = new CustomStreamWriter(stream, Endianness.LittleEndian, leaveOpen: true))
            NodeData.WriteValue(writer, schema, slots);
        var reread = new MemoryReader(stream.ToArray(), endian: Endianness.LittleEndian);
        Assert.Equal(expected, Assert.IsType<object[]>(NodeData.ReadValue(reread, schema)));
    }
}

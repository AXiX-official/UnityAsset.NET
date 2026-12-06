using UnityAsset.NET.Files.SerializedFiles;
using UnityAsset.NET.IO;
using UnityAsset.NET.IO.Reader;
using UnityAsset.NET.IO.Writer;
using UnityAsset.NET.Types;
using UnityAsset.NET.Types.PreDefined;
using UnityAsset.NET.Types.PreDefined.Types;
using UnityAsset.NET.TypeTreeHelper;
using UnityAsset.NET.TypeTreeHelper.Model;
using Xunit;

namespace UnityAsset.NET.Tests;

public class TypeTreeCompilerTests
{
    private static TypeTreeRepr Node(string name, string type, params TypeTreeRepr[] children) =>
        TypeTreeRepr.Create(name, type, children, false);

    [Theory]
    [InlineData("vector")]
    [InlineData("staticvector")]
    [InlineData("set")]
    [InlineData("Array")]
    [InlineData("fixed_bitset")]
    public void CountedLayoutsShareAnElement(string alias)
    {
        var size = Node("size", "int");
        var element = Node("data", "unsigned int");
        var direct = Node("items", alias, size, element);
        var wrapped = Node("items", alias, Node("Array", "Array", size, element));
        foreach (var layout in new[] { direct, wrapped })
        {
            Assert.Equal(NodeKind.Array, layout.Kind);
            Assert.Same(element, layout.Element);
            Assert.Equal("uint[]", UnityTypeResolver.GetTypeName(layout));
        }
    }

    [Fact]
    public void WrapperRecognitionPreservesStringsAndSiblings()
    {
        var raw = TypeTreeRepr.Create("Array", "Array", [Node("size", "int"), Node("data", "char")], true);
        Assert.Equal(NodeKind.String, Node("name", "string", raw).Kind);
        Assert.Equal(NodeKind.Array, Node("bits", "fixed_bitset", raw).Kind);
        Assert.Equal(NodeKind.Class, Node("value", "Record", raw, Node("next", "bool")).Kind);
        Assert.True(Node("bits", "set", raw).RequiresAlign);
        Assert.Throws<InvalidDataException>(() => Node("bad", "set").Element);
    }

#if !UNITYASSET_NODEDATA
    [Theory]
    [InlineData(Endianness.LittleEndian)]
    [InlineData(Endianness.BigEndian)]
    public void GeneratedAndInterpretedLayoutsRoundTrip(Endianness endian)
    {
        var size = Node("size", "int");
        var pair = Node("data", "pair", Node("first", "string"), Node("second", "UInt16"));
        var position = Node("data", "Vector2f", Node("x", "float"), Node("y", "float"));
        var channel = Node("data", "ChannelInfo", Node("stream", "UInt8"), Node("offset", "UInt8"),
            Node("format", "UInt8"), Node("dimension", "UInt8"));
        var channels = Node("channels", "vector", Node("Array", "Array", size, channel));
        var schema = Node("Base", "CompilerTestAsset",
            Node("reader", "char"),
            Node("bits", "staticvector", size, Node("data", "UInt8")),
            Node("lookup", "map", TypeTreeRepr.Create("Array", "Array", [size, pair], true)),
            Node("positions", "set", Node("Array", "Array", size, position)), channels);

        byte[] bytes = Encode(endian, w =>
        {
            w.WriteByte(65);
            w.WriteInt32(2);
            w.WriteByte(15);
            w.WriteByte(42);
            w.WriteInt32(1);
            w.WriteSizedString("k");
            w.WriteUInt16(1234);
            w.Align(4);
            w.WriteInt32(1);
            w.WriteSingle(1.5f);
            w.WriteSingle(-4.25f);
            w.WriteInt32(1);
            w.WriteBytes([1, 2, 3, 0xf3]);
        });

        using var registry = new TypeRegistry();
        var hash = new Hash128(Guid.NewGuid().ToByteArray());
        registry.LoadTypes(new Dictionary<Hash128, UnityTypeSource> { [hash] = new(schema.TypeName, "test", schema) });
        var descriptor = new SerializedType(-1, false, -1, null, hash, false, [], null, null, null, []);
        var reader = new MemoryReader(bytes, endian: endian);
        var asset = (IUnityObject)registry.GetFactory(descriptor)(reader);
        Assert.Equal(bytes.Length, reader.Position);
        var tree = asset.ToAssetNode()!;
        var vector = tree.Children[3].Children.Single();
        Assert.Equal(1.5f, vector.Children[0].Value);
        Assert.Equal(-4.25f, vector.Children[1].Value);
        var dimension = tree.Children[4].Children.Single().Children[3].Value;
        Assert.Equal((byte)0xf3, dimension);
        Assert.Equal(bytes, Encode(endian, asset.Write));

        var interpreter = new MemoryReader(bytes, endian: endian);
        var value = NodeData.ReadValue(interpreter, schema);
        Assert.Equal(reader.Position, interpreter.Position);
        var channelValue = NodeData.StructArray<ChannelInfo>(((object[])value)[4], channel).Single();
        Assert.Equal((byte)3, channelValue.GetMaskedDimension());
        Assert.Equal(dimension, channelValue.ToAssetNode()!.Children[3].Value);
        Assert.Equal(bytes, Encode(endian, w => NodeData.WriteValue(w, schema, value)));
    }

#else
    [Fact]
    public void FontAdapterReadsAndWritesCharVector()
    {
        var schema = Node("Base", "Font", Node("m_FontData", "staticvector", Node("size", "int"), Node("data", "char")));
        var reader = new MemoryReader(new byte[] { 3, 0, 0, 0, 1, 2, 3 }, endian: Endianness.LittleEndian);
        var value = NodeData.ReadValue(reader, schema);
        var font = (UnityAsset.NET.Types.PreDefined.Interfaces.IFont)NodeAdapters.Create("Font", value, schema, reader);
        Assert.Equal(new byte[] { 1, 2, 3 }, font.m_FontData);
        font.m_FontData = [9, 8, 6];
        font.m_FontData[2] = 7;
        Assert.Equal(new byte[] { 3, 0, 0, 0, 9, 8, 7 }, Encode(Endianness.LittleEndian, font.Write));
    }
#endif

    private static byte[] Encode(Endianness endian, Action<IWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new CustomStreamWriter(stream, endian, leaveOpen: true))
            write(writer);
        return stream.ToArray();
    }
}

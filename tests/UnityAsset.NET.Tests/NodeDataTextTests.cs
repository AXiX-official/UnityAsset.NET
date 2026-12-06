using UnityAsset.NET.Files.SerializedFiles;
using UnityAsset.NET.IO;
using UnityAsset.NET.IO.Reader;
using UnityAsset.NET.Types;
using UnityAsset.NET.Types.PreDefined;
using UnityAsset.NET.TypeTreeHelper;
using Xunit;

namespace UnityAsset.NET.Tests;

public class NodeDataTextTests
{
    [Fact]
    public void ValueTreeAndRegisteredObjectProduceTheSamePlainText()
    {
        var vector = Node("data", "Vector2f", Node("x", "float"), Node("y", "float"));
        var pair = Node("data", "pair", Node("first", "int"), Node("second", "PPtr<GameObject>"));
        var schema = Node("Base", "TextFixture",
            Node("nested", "NestedFixture", Node("id", "int")),
            Collection("points", "staticvector", vector),
            Collection("links", "map", pair),
            Collection("empty", "vector", Node("data", "UInt8")));
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(17);
            writer.Write(2);
            foreach (var coordinate in new float[] { 1, 2, 3, 4 }) writer.Write(coordinate);
            writer.Write(2);
            foreach (var pathId in new long[] { 15, 18 })
            {
                writer.Write(7); // Duplicate map keys remain visible in wire order.
                writer.Write(1);
                writer.Write(pathId);
            }
            writer.Write(0);
        }

        var bytes = stream.ToArray();
        var value = new NodeData(new MemoryReader(bytes, endian: Endianness.LittleEndian), schema);
        var hash = new Hash128(Guid.NewGuid().ToByteArray());
        using var registry = new TypeRegistry();
        registry.LoadTypes(new Dictionary<Hash128, UnityTypeSource> { [hash] = new(schema.TypeName, "", schema) });
        var type = new SerializedType(int.MaxValue, false, -1, null, hash, false, [], null, null, null, []);
        var reader = new AssetReader(new MemoryReaderProvider(bytes), 0, (ulong)bytes.Length, null!, Endianness.LittleEndian);
        var asset = Assert.IsAssignableFrom<IUnityObject>(registry.GetFactory(type)(reader));

        string[] lines = [
            "TextFixture Base: ", "    NestedFixture nested: ", "        int id: 17",
            "    vector points: ", "        Vector2f data: ", "            float x: 1", "            float y: 2",
            "        Vector2f data: ", "            float x: 3", "            float y: 4",
            "    map links: ", "        pair data: ", "            int first: 7",
            "            PPtr<GameObject> second: ", "                UInt32 m_FileID: 1", "                UInt64 m_PathID: 15",
            "        pair data: ", "            int first: 7",
            "            PPtr<GameObject> second: ", "                UInt32 m_FileID: 1", "                UInt64 m_PathID: 18",
            "    vector empty: "
        ];
        var expected = Environment.NewLine + string.Join(Environment.NewLine, lines);
        Assert.Equal(expected, asset.ToPlainText());
        Assert.Equal(expected, value.ToString());
        Assert.Equal(Environment.NewLine + string.Join(Environment.NewLine, lines.Select(line => "    " + line)), value.ToString(1));
    }

    private static TypeTreeRepr Collection(string name, string type, TypeTreeRepr element) =>
        Node(name, type, Node("Array", "Array", Node("size", "int"), element));

    private static TypeTreeRepr Node(string name, string type, params TypeTreeRepr[] children) =>
        TypeTreeRepr.Create(name, type, children, false);
}

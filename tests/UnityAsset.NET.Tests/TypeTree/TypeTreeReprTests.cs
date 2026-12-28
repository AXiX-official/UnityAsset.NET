using System.Diagnostics;
using UnityAsset.NET.IO.Reader;
using UnityAsset.NET.IO.Writer;
using UnityAsset.NET.TypeTreeHelper;
using UnityAsset.NET.TypeTreeHelper.Model;
using Xunit;

namespace UnityAsset.NET.Tests;

public sealed class TypeTreeReprTests
{
    private static TypeTreeRepr Node(string type, string name, params TypeTreeRepr[] children) =>
        TypeTreeRepr.Create(new TypeTreeNodeData(1, 0, type switch
        {
            "int" => 4,
            "char" => 1,
            _ => -1
        }, 0, 0, type, name), children);

    private static TypeTreeRepr StringField(string name) =>
        Node("string", name, Node("Array", "Array", Node("int", "size"), Node("char", "data")));

    [Fact]
    public void IsNamed_RequiresDirectStringMemberWithExactName()
    {
        var named = Node("Child", "child", StringField("m_Name"));

        Assert.True(named.IsNamed);
        Assert.False(Node("Root", "Base", named).IsNamed);
        Assert.False(Node("Root", "Base", Node("int", "m_Name")).IsNamed);
        Assert.False(Node("Root", "Base", StringField("m_name")).IsNamed);
    }

    [Fact]
    public void Interning_PreservesMetadataAndChildOrder()
    {
        var data = new TypeTreeNodeData(1, 0, 2, 0, 0, "UInt16", "value");
        var value = TypeTreeRepr.Create(data, []);
        Assert.Same(value, TypeTreeRepr.Create(data with { }, []));
        Assert.Equal(data.GetHashCode(), (data with { }).GetHashCode());
        Assert.NotEqual(data, data with { ByteSize = 4 });
        Assert.NotEqual(value, TypeTreeRepr.Create(data with { Version = 2 }, []));
        Assert.NotEqual(value, TypeTreeRepr.Create(data with { TypeFlags = TypeTreeNodeFlags.Ref }, []));
        Assert.NotEqual(value, TypeTreeRepr.Create(data with { RefTypeHash = 1UL << 40 }, []));
        Assert.NotEqual(value, TypeTreeRepr.Create(data with { MetaFlags = TransferMetaFlags.FixedBuffer }, []));

        var other = TypeTreeRepr.Create(data with { Name = "other" }, []);
        Assert.NotEqual(value, other);
        Assert.Equal(value.Hash, other.Hash);
        var root = Node("Root", "Base", value, other);
        var reversed = Node("Root", "Base", other, value);
        Assert.NotEqual(root, reversed);
        Assert.NotEqual(root.Hash, reversed.Hash);
    }

    [Fact]
    public void Interning_SnapshotsChildArray()
    {
        var original = StringField("m_Name");
        TypeTreeRepr[] children = [original];
        var root = Node("Asset", "Base", children);
        children[0] = Node("int", "replacement");

        Assert.Same(original, root.SubNodes[0]);
        Assert.Same(root, Node("Asset", "Base", original));
    }

    [Theory]
    [InlineData("UInt16")]
    [InlineData("unsigned short")]
    [InlineData("ushort")]
    public void CharacterMask_ReportsUnsupportedCharacter(string type)
    {
        var data = new TypeTreeNodeData(1, 0, 2, TransferMetaFlags.CharPropertyMask, 0, type, "letter");
        var error = Assert.Throws<UnreachableException>(() => TypeTreeRepr.Create(data, []));
        Assert.Contains("letter", error.Message);
        Assert.Contains("CharPropertyMask", error.Message);
    }

    [Fact]
    public void ScalarWidth_DeterminesEntityIdAndRejectsInvalidSizes()
    {
        var data = new TypeTreeNodeData(1, 0, 4, 0, 0, "EntityId", "modelId");
        Assert.Equal(NodeType.Int32, TypeTreeRepr.Create(data, []).Type);
        var wide = TypeTreeRepr.Create(data with { ByteSize = 8 }, []);
        Assert.Equal(NodeType.UInt64, wide.Type);
        var reader = new MemoryReader(new byte[] { 0x80, 0, 0, 0, 0, 0, 0, 1 });
        Assert.Equal(0x8000000000000001UL, Assert.IsType<ulong>(NodeData.ReadValue(reader, wide)));
        Assert.Throws<InvalidDataException>(() => TypeTreeRepr.Create(data with { ByteSize = 2 }, []));
        Assert.Throws<InvalidDataException>(() => TypeTreeRepr.Create(data with { TypeName = "UInt16" }, []));
        Assert.Throws<UnreachableException>(() =>
            TypeTreeRepr.Create(data with { TypeName = "char", ByteSize = 2 }, []));
    }

    [Fact]
    public void Containers_RequireMatchingChildren()
    {
        var size = Node("int", "size");
        var pair = Node("pair", "data", Node("int", "first"), Node("int", "second"));
        var array = Node("Array", "Array", size, pair);
        Assert.Equal(NodeType.Map, Node("map", "items", array).Type);
        Assert.Equal(NodeType.Class, Node("map", "items", Node("Array", "Array", size, Node("int", "data"))).Type);
        Assert.Equal(NodeType.Class, Node("pair", "data", pair.SubNodes[1], pair.SubNodes[0]).Type);
        Assert.Equal(NodeType.Class, Node("Array", "Array", pair, size).Type);
        Assert.Equal(NodeType.Class, Node("Wrapper", "field", array).Type);
        Assert.Equal(NodeType.Vector, Node("Item", "items", Node("Array", "Array", size, Node("Item", "data"))).Type);
        Assert.Equal(NodeType.TypelessData, Node("TypelessData", "bytes", size, Node("char", "data")).Type);
    }

    [Fact]
    public void RecognizesPointersAndManagedReferenceLists()
    {
        var file = Node("int", "m_FileID");
        var path = Node("int", "m_PathID");
        Assert.Equal(NodeType.PPtr, Node("PPtr<$Object>", "ptr", file, path).Type);
        Assert.Equal(NodeType.Class, Node("PPtr<$Object>", "ptr", path, file).Type);

        var item = Node("managedRefArrayItem", "data", Node("int", "id"));
        Assert.True(item.IsIndexedManagedReference);
        var list = Node("Item", "list", Node("Array", "Array", Node("int", "size"), item));
        Assert.Equal(NodeType.Vector, list.Type);
        Assert.Same(item, list.Element);
    }

    [Fact]
    public void PropertyName_PreservesTheDeclarationAndResolvesBothIdLayouts()
    {
        var text = StringField("id");
        foreach (var id in new[] { Node("int", "id"), text })
        {
            var wrapper = Node("string", "m_Name", id);
            Assert.Equal("string", wrapper.TypeName);
            Assert.Equal(NodeType.Class, wrapper.Type);
            Assert.Equal("PropertyName", wrapper.ResolvedTypeName);
            Assert.Equal("IPropertyName", UnityTypeResolver.GetTypeName(wrapper));
            Assert.False(Node("Root", "Base", wrapper).IsNamed);
        }

        Assert.Equal("string", UnityTypeResolver.GetTypeName(text));
        Assert.Equal("string", Node("string", "x", Node("int", "other")).ResolvedTypeName);
        Assert.Equal("string", Node("string", "x", Node("char", "id")).ResolvedTypeName);
    }

    [Fact]
    public void Vector_UsesArrayAlignmentAndByteElementsForUnityChar()
    {
        var array = TypeTreeRepr.Create(
            new TypeTreeNodeData(1, TypeTreeNodeFlags.Array, -1, TransferMetaFlags.AlignBytes, 0, "Array", "Array"),
            [Node("int", "size"), Node("char", "data")]);
        var vector = Node("vector", "m_FontData", array);

        Assert.Equal(NodeType.Vector, vector.Type);
        Assert.True(vector.RequiresAlign);
        Assert.False(vector.MetaFlags.IsAlignBytes());
        Assert.Same(array.Element, vector.Element);
        Assert.Equal(NodeType.UInt8, vector.Element.Type);
        Assert.Equal("byte[]", UnityTypeResolver.GetTypeName(vector));

        byte[] payload = [0, 0, 0, 2, 0x80, 0xFF, 0, 0];
        var reader = new MemoryReader(payload);
        var bytes = Assert.IsType<byte[]>(NodeData.ReadValue(reader, vector));
        Assert.Equal(new byte[] { 0x80, 0xFF }, bytes);
        Assert.Equal(payload.Length, reader.Position);

        using var stream = new MemoryStream();
        using (var writer = new CustomStreamWriter(stream, leaveOpen: true))
            NodeData.WriteValue(writer, vector, bytes);
        Assert.Equal(payload, stream.ToArray());
    }
}

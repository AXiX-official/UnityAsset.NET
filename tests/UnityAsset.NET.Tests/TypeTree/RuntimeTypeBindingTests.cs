using UnityAsset.NET.Files.SerializedFiles;
using UnityAsset.NET.IO;
using UnityAsset.NET.IO.Reader;
using UnityAsset.NET.IO.Writer;
using UnityAsset.NET.Types;
using UnityAsset.NET.Types.PreDefined;
using UnityAsset.NET.TypeTreeHelper;
using UnityAsset.NET.TypeTreeHelper.Compiler;
using UnityAsset.NET.TypeTreeHelper.Compiler.IR;
using Xunit;

namespace UnityAsset.NET.Tests;

public sealed class RuntimeTypeBindingTests
{
    private static TypeTreeRepr Node(string type, string name, params TypeTreeRepr[] children) =>
        TypeTreeRepr.Create(new TypeTreeNodeData(1, 0, type is "int" or "float" ? 4 : -1, 0, 0, type, name), children);

    private static UnityTypeSource Source(TypeTreeRepr tree) =>
        new(123456, "CustomAsset", "2022.3.0f1", tree, UnityTypeSourceKind.Tpk);

    [Fact]
    public void RegistryUsesSourceClassAndReadsNestedFieldsInFileOrder()
    {
        var source = Source(Node("TextAsset", "Base",
            Node("int", "z_Value"), Node("string", "a_Key", Node("int", "id"))));
        var type = new SerializedType(source.ClassID, false, -1, null, new Hash128(Guid.NewGuid().ToByteArray()),
            false, [], null, null, null, [], null);
        using var registry = new TypeRegistry();
        registry.LoadTypes(new Dictionary<Hash128, UnityTypeSource> { [type.TypeHash] = source });

        byte[] bytes = [42, 0, 0, 0, 7, 0, 0, 0];
        var reader = new MemoryReader(bytes, endian: Endianness.LittleEndian);
        var asset = Assert.IsAssignableFrom<IUnityAsset>(registry.GetFactory(type)(reader));
        Assert.Equal("CustomAsset", asset.ClassName);
        Assert.Equal(8, reader.Position);
        var fields = asset.ToAssetNode()!.Children;
        Assert.Equal("z_Value", fields[0].Name);
        Assert.Equal(42, fields[0].Value);
        Assert.Equal("a_Key", fields[1].Name);
        Assert.Equal(7, Assert.Single(fields[1].Children).Value);

        using var output = new MemoryStream();
        using (var writer = new CustomStreamWriter(output, Endianness.LittleEndian, leaveOpen: true))
            asset.Write(writer);
        Assert.Equal(bytes, output.ToArray());
    }

    [Fact]
    public void NestedTypesUseTheirOwnContractsAndGenericArguments()
    {
        var frame = Node("Keyframe", "data", Node("float", "time"), Node("float", "value"));
        var curve = Node("AnimationCurve", "curve", Node("vector", "m_Curve",
            Node("Array", "Array", Node("int", "size"), frame)));
        var pointer = Node("PPtr<Material>", "material", Node("int", "m_FileID"), Node("int", "m_PathID"));
        var source = Source(Node("BaseClass", "Base", curve, pointer, Node("Vector3f", "position"),
            Node("string", "key", Node("int", "id"))));

        var builder = new SemanticModelBuilder();
        var root = Assert.IsType<ClassTypeInfo>(builder.Build(source));
        Assert.Equal("IUnityAsset", root.InterfaceName);
        Assert.Equal("IAnimationCurve<float>", root.Fields[0].DeclaredTypeSyntax.ToString());
        Assert.Equal("IKeyframe<float>", builder.DiscoveredTypes[("Keyframe", frame.Hash)].InterfaceName);
        Assert.Equal("PPtr<IMaterial>", root.Fields[1].DeclaredTypeSyntax.ToString());
        Assert.IsType<PredefinedTypeInfo>(root.Fields[2].TypeInfo);
        var key = Assert.IsType<ClassTypeInfo>(root.Fields[3].TypeInfo);
        Assert.Equal("IPropertyName", key.InterfaceName);
        Assert.Equal("RefSum<int, string>", Assert.Single(key.Fields).DeclaredTypeSyntax.ToString());
    }
}

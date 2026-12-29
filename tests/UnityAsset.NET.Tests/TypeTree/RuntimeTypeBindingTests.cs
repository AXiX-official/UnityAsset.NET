using UnityAsset.NET.Files.SerializedFiles;
using UnityAsset.NET.IO;
using UnityAsset.NET.IO.Reader;
using UnityAsset.NET.IO.Writer;
using UnityAsset.NET.Types;
using UnityAsset.NET.Types.PreDefined;
using UnityAsset.NET.Types.PreDefined.Interfaces;
using UnityAsset.NET.TypeTreeHelper;
using UnityAsset.NET.TypeTreeHelper.Compiler;
using UnityAsset.NET.TypeTreeHelper.Compiler.IR;
using Xunit;

namespace UnityAsset.NET.Tests;

public sealed class RuntimeTypeBindingTests
{
    private static TypeTreeRepr Node(string type, string name, params TypeTreeRepr[] children) =>
        TypeTreeRepr.Create(new TypeTreeNodeData(1, 0, type switch
        {
            "int" or "float" => 4,
            "char" => 1,
            _ => -1
        }, 0, 0, type, name), children);

    private static UnityTypeSource Source(TypeTreeRepr tree) =>
        new(123456, "CustomAsset", "2022.3.0f1", tree, UnityTypeSourceKind.Tpk);

    private static object Read(TypeRegistry registry, UnityTypeSource source, IReader reader)
    {
        var type = new SerializedType(source.ClassID, false, -1, null, new Hash128(Guid.NewGuid().ToByteArray()),
            false, [], null, null, null, [], null);
        registry.LoadTypes(new Dictionary<Hash128, UnityTypeSource> { [type.TypeHash] = source });
        return registry.GetFactory(type)(reader);
    }

    [Fact]
    public void RegistryUsesSourceClassAndReadsNestedFieldsInFileOrder()
    {
        var source = Source(Node("TextAsset", "Base",
            Node("int", "z_Value"), Node("string", "a_Key", Node("int", "id"))));
        using var registry = new TypeRegistry();

        byte[] bytes = [42, 0, 0, 0, 7, 0, 0, 0];
        var reader = new MemoryReader(bytes, endian: Endianness.LittleEndian);
        var asset = Assert.IsAssignableFrom<IUnityAsset>(Read(registry, source, reader));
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ColliderContractBelongsOnlyToTheNestedLayout(bool rootFirst)
    {
        // Deliberately give both layouts m_Type. Only the nested one should get ICollider's uint.
        var root = Source(Node("Component", "Base", Node("int", "m_Type"))) with { ClassID = 56, ClassName = "Collider" };
        var collider = Node("Collider", "data", Node("int", "m_Type"));
        var array = Node("vector", "m_ColliderArray", Node("Array", "Array", Node("int", "size"), collider));
        var human = Node("Human", "m_Human", array);
        var avatar = Source(Node("Avatar", "Base", human)) with { ClassID = 90, ClassName = "Avatar" };

        var builder = new SemanticModelBuilder();
        builder.Build(rootFirst ? root : avatar);
        builder.Build(rootFirst ? avatar : root);

        var asset = builder.DiscoveredTypes[("Collider", root.TypeTree.Hash)];
        Assert.Equal("IUnityAsset", asset.InterfaceName);
        Assert.Equal("int", Assert.Single(asset.Fields).DeclaredTypeSyntax.ToString());

        var field = Assert.Single(builder.DiscoveredTypes[("Human", human.Hash)].Fields);
        Assert.Equal("ICollider[]?", field.DeclaredTypeSyntax.ToString());
        var vector = Assert.IsType<VectorTypeInfo>(field.TypeInfo);
        Assert.Equal("ICollider[]", vector.ToTypeSyntax().ToString());
        var element = Assert.IsType<ClassTypeInfo>(vector.ElementType);
        Assert.Equal("uint", Assert.Single(element.Fields).DeclaredTypeSyntax.ToString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void KeyframeInterfaceReadsWeightedModeOnlyWhenPresent(bool weighted)
    {
        var fields = new List<TypeTreeRepr>
        {
            Node("float", "time"), Node("float", "value"), Node("float", "inSlope"), Node("float", "outSlope")
        };
        if (weighted)
            fields.AddRange([Node("int", "weightedMode"), Node("float", "inWeight"), Node("float", "outWeight")]);

        var frame = Node("Keyframe", "data", fields.ToArray());
        var curve = Node("AnimationCurve", "curve",
            Node("vector", "m_Curve", Node("Array", "Array", Node("int", "size"), frame)),
            Node("int", "m_PreInfinity"), Node("int", "m_PostInfinity"), Node("int", "m_RotationOrder"));
        var text = Node("string", "name", Node("Array", "Array", Node("int", "size"), Node("char", "data")));
        var source = Source(Node("ClipAnimationInfoCurve", "Base", text, curve)) with { ClassName = "ClipAnimationInfoCurve" };
        using var registry = new TypeRegistry();

        // Empty name, one frame, optional mode and weights (3, 1f, 2f), then three curve settings.
        byte[] weights = weighted ? [3, 0, 0, 0, 0, 0, 128, 63, 0, 0, 0, 64] : [];
        byte[] bytes = [0, 0, 0, 0, 1, 0, 0, 0, ..new byte[16], ..weights, 7, 0, 0, 0, ..new byte[8]];
        var reader = new MemoryReader(bytes, endian: Endianness.LittleEndian);
        var clip = Assert.IsAssignableFrom<IClipAnimationInfoCurve>(Read(registry, source, reader));
        var key = Assert.Single(clip.curve.m_Curve);
        Assert.Equal(weighted ? 3 : (int?)null, key.weightedMode);
        Assert.Equal(weighted ? 1f : 0f, key.inWeight);
        Assert.Equal(weighted ? 2f : 0f, key.outWeight);
        Assert.Equal(7, clip.curve.m_PreInfinity);
        Assert.Equal(bytes.Length, reader.Position);
        var mode = key.ToAssetNode()!.Children.SingleOrDefault(child => child.Name == "weightedMode");
        if (weighted)
            Assert.Equal(3, mode?.Value);
        else
            Assert.Null(mode);

        using var output = new MemoryStream();
        using (var writer = new CustomStreamWriter(output, Endianness.LittleEndian, leaveOpen: true))
            clip.Write(writer);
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

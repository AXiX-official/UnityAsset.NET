using UnityAsset.NET.Types.PreDefined;
using UnityAsset.NET.Types.PreDefined.Types;
using UnityAsset.NET.TypeTreeHelper;
using UnityAsset.NET.TypeTreeHelper.Compiler;

namespace UnityAsset.NET;

/// <summary>Projects interpreted values into the same display tree as the generated ToAssetNode method.</summary>
internal static class NodeAssetTree
{
    public static AssetNode Create(object value, TypeTreeRepr schema, string name, string? typeName = null)
    {
        if (value is PPtrRef pointer && schema.Kind == NodeKind.PPtr)
        {
            // PPtrRef stores only the two IDs. Recover the same target used by the generated PPtr<T>.
            var target = Helper.GetGenericPPtrInterfaceName(schema.TypeName[5..^1]);
            if (target.StartsWith('I')) target = target[1..];
            return PPtrRef.Describe(name, $"PPtr<{target}>", pointer.m_FileID, pointer.m_PathID);
        }
        if (value is IUnityObject concrete && concrete.ToAssetNode(name) is { } described)
            return described;

        var result = new AssetNode
        {
            Name = name,
            TypeName = schema.Kind == NodeKind.Array ? "vector" : typeName ?? schema.TypeName
        };
        switch (schema.Kind)
        {
            case NodeKind.Class:
            case NodeKind.Pair:
                var members = (object[])value;
                for (var i = 0; i < schema.SubNodes.Length; i++)
                    Add(result, members[i], schema.SubNodes[i]);
                break;
            case NodeKind.Map:
                var pair = schema.Element;
                foreach (var entry in (List<KeyValuePair<object, object>>)value)
                {
                    var child = new AssetNode { Name = pair.Name, TypeName = "pair" };
                    Add(child, entry.Key, pair.SubNodes[0]);
                    Add(child, entry.Value, pair.SubNodes[1]);
                    result.Children.Add(child);
                }
                break;
            case NodeKind.Array:
                var element = schema.Element;
                var items = (Array)value;
                // A packed Vector3f array, for example, stores three floats per logical element.
                // Its concrete type supplies the same child labels and grouping as the generated backend.
                if (items is not object[] && element.Kind == NodeKind.Class &&
                    PreDefinedTypeTable.ByExactName.TryGetValue(element.TypeName, out var predefined) &&
                    predefined.StructArray is { } expand)
                    items = expand(items, element);
                foreach (var item in items)
                    Add(result, item, element);
                break;
            default:
                result.Value = value;
                break;
        }
        return result;
    }

    private static void Add(AssetNode parent, object value, TypeTreeRepr schema) =>
        parent.Children.Add(Create(value, schema, schema.Name));
}

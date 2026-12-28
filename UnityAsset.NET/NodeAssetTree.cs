using UnityAsset.NET.Extensions;
using UnityAsset.NET.Files.SerializedFiles;
using UnityAsset.NET.Types.PreDefined;
using UnityAsset.NET.Types.PreDefined.Types;
using UnityAsset.NET.TypeTreeHelper;
using UnityAsset.NET.TypeTreeHelper.Compiler;

namespace UnityAsset.NET;

/// <summary>Projects interpreted values into the same display tree as the generated ToAssetNode method.</summary>
internal static class NodeAssetTree
{
    public static AssetNode Create(object value, TypeTreeRepr schema, string name, string? typeName = null, SerializedFile? sourceFile = null, bool hasRegistered = false)
    {
        if (value is PPtrRef pointer && schema.IsGenericPPtr)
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
            TypeName = schema.Type is NodeType.Array or NodeType.Vector ? "vector" : typeName ?? schema.TypeName
        };
        switch (schema.Type)
        {
            case NodeType.Class:
            case NodeType.Pair:
                var members = (object[])value;
                var subNodes = schema.SubNodes;
                if (schema.TypeName == "ReferencedObject")
                {
                    var typeIndex = -1;
                    foreach (var (subNode, i) in subNodes.WithIndex())
                    {
                        if (subNode.Name == "type") typeIndex = i;
                        if (subNode.IsReferencedObjectData)
                        {
                            var refTypeNode = NodeData.GetRefTypeNode((object[])members[typeIndex], subNodes[typeIndex].SubNodes.AsSpan(), sourceFile);
                            var current = new AssetNode
                            {
                                Name = subNode.Name,
                                TypeName = subNode.TypeName,
                            };
                            result.Children.Add(current);
                            if (refTypeNode == null) continue;
                            var subMembers = (object[])members[i];
                            foreach (var (refSubNode, j) in refTypeNode.SubNodes.WithIndex())
                            {
                                if (refSubNode.IsManagedReferencesRegistry)
                                {
                                    if (hasRegistered)
                                        continue;
                                    hasRegistered = true;
                                }
                                Add(current, subMembers[j], refSubNode, sourceFile, hasRegistered);
                            }
                        }
                        else
                        {
                            Add(result, members[i], subNode, sourceFile, hasRegistered);
                        }
                    }
                    break;
                }
                
                foreach (var (subNode, i) in subNodes.WithIndex())
                {
                    if (subNode.IsManagedReferencesRegistry)
                    {
                        if (hasRegistered)
                            continue;
                        hasRegistered = true;
                    }
                    Add(result, members[i], subNode, sourceFile, hasRegistered);
                }
                break;
            case NodeType.Map:
                var pair = schema.Element;
                foreach (var entry in (List<KeyValuePair<object, object>>)value)
                {
                    var child = new AssetNode { Name = pair.Name, TypeName = "pair" };
                    Add(child, entry.Key, pair.SubNodes[0], sourceFile, hasRegistered);
                    Add(child, entry.Value, pair.SubNodes[1], sourceFile, hasRegistered);
                    result.Children.Add(child);
                }
                break;
            case NodeType.Vector:
            case NodeType.Array:
                var element = schema.Element;
                var items = (Array)value;
                // A packed Vector3f array, for example, stores three floats per logical element.
                // Its concrete type supplies the same child labels and grouping as the generated backend.
                if (items is not object[] && element.Type == NodeType.Class &&
                    PreDefinedTypeTable.ByExactName.TryGetValue(element.TypeName, out var predefined) &&
                    predefined.StructArray is { } expand)
                    items = expand(items, element);
                foreach (var item in items)
                    Add(result, item, element, sourceFile, hasRegistered);
                break;
            default:
                result.Value = value;
                break;
        }
        return result;
    }

    private static void Add(AssetNode parent, object value, TypeTreeRepr schema, SerializedFile? sourceFile = null, bool hasRegistered = false) =>
        parent.Children.Add(Create(value, schema, schema.Name, schema.TypeName, sourceFile, hasRegistered));
}
using UnityAsset.NET.Files.SerializedFiles;
using UnityAsset.NET.TypeTreeHelper;

namespace UnityAsset.NET.Extensions;

public static class TypeTreeNodeExtensions
{
    public static TypeTreeNode Parent(this TypeTreeNode current, List<TypeTreeNode> nodes)
    {
        if (current.Index == 0)
            throw new IndexOutOfRangeException();
        for (int i = (int)current.Index - 1; i >= 0; i--)
        {
            if (nodes[i].Level < current.Level)
                return nodes[i];
        }
        throw new IndexOutOfRangeException();
    }
    
    public static List<TypeTreeNode> Children(this TypeTreeNode current, TypeTreeNode[] nodes)
    {
        if ((int)current.Index + 1 >= nodes.Length || nodes[(int)current.Index + 1].Level <= current.Level)
            return new();
        var children = new List<TypeTreeNode>();
        for (int i = (int)current.Index + 1; i < nodes.Length; i++)
        {
            if (nodes[i].Level <= current.Level)
                break;
            if (nodes[i].Level == current.Level + 1)
                children.Add(nodes[i]);
        }
        return children;
    }
    
    public static TypeTreeRepr ToTypeTreeRepr(this TypeTreeNode current, TypeTreeNode[] nodes)
    {
        if (String.IsNullOrEmpty(current.TypeName) || String.IsNullOrEmpty(current.Name))
            throw new Exception("Type/Name is empty");

        return TypeTreeRepr.Create
        (
            current.Data,
            current.Children(nodes).Select(n => n.ToTypeTreeRepr(nodes)).ToArray()
        );
    }
}
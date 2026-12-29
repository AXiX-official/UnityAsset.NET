using System.Collections.Concurrent;
using UnityAsset.NET.Extensions;
using UnityAsset.NET.TypeTreeHelper;

namespace UnityAsset.NET.Files.SerializedFiles;

public readonly record struct TypeTreeEntry(TypeTreeNode[] Nodes, int TypeId, TypeTreeRepr? Repr)
{
    public bool HasNodes => Nodes.Length > 0;
}

public static class TypeTreeIntern
{
    private static readonly ConcurrentDictionary<Hash128, TypeTreeEntry> Store = new();

    public static TypeTreeEntry GetOrAdd(Hash128 key, TypeTreeNode[] nodes, int typeId)
    {
        // Only the session can resolve a missing declaration against other files.
        if (nodes.Length == 0)
            return new TypeTreeEntry(nodes, typeId, null);

        return Store.GetOrAdd(key, static (_, input) =>
            new TypeTreeEntry(input.nodes, input.typeId, input.nodes[0].ToTypeTreeRepr(input.nodes)),
            (nodes, typeId));
    }

    public static bool TryGet(Hash128 key, out TypeTreeEntry entry) => Store.TryGetValue(key, out entry);

    public static int Count => Store.Count;

    public static void Clear() => Store.Clear();
}
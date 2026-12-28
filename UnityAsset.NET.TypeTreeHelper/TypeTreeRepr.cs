using System.Collections.Concurrent;
using System.Collections.Immutable;
using AssetRipper.Tpk.TypeTrees;

namespace UnityAsset.NET.TypeTreeHelper;

public sealed class TypeTreeRepr : IEquatable<TypeTreeRepr>
{
    private static readonly ConcurrentDictionary<TypeTreeRepr, TypeTreeRepr> Cache = new();

    public TypeTreeNodeData Data { get; }
    public short Version => Data.Version;
    public TypeTreeNodeFlags TypeFlags => Data.TypeFlags;
    public int ByteSize => Data.ByteSize;
    public TransferMetaFlags MetaFlags => Data.MetaFlags;
    public ulong RefTypeHash => Data.RefTypeHash;
    public string TypeName => Data.TypeName;
    public string Name => Data.Name;
    public ImmutableArray<TypeTreeRepr> SubNodes { get; }

    /// <summary>Unity type name for generated classes. TypeName retains the original declaration.</summary>
    public string ResolvedTypeName => TypeName == "string" && SubNodes is
        [{ Name: "id", Type: NodeType.String } or { Name: "id", Type: NodeType.Int32, TypeName: "int" or "SInt32" }]
            ? "PropertyName"
            : TypeName;

    public NodeType Type { get; }
    public bool IsPrimitive => Type.IsPrimitive();
    public bool IsSequence => Type.IsSequence();
    public bool IsPair => Type == NodeType.Pair;
    public bool IsMap => Type == NodeType.Map;
    public bool IsGenericPPtr => Type == NodeType.PPtr;
    public bool IsNamed { get; }
    public bool HasSerializedRefs => TypeFlags.HasSerializedRefs();
    public bool IsManagedReference => TypeName is "managedReference" or "managedRefArrayItem" &&
        SubNodes is [{ Name: "id" or "rid" }];
    public bool IsIndexedManagedReference => IsManagedReference && SubNodes[0].Name == "id";
    public bool IsManagedReferencesRegistry => TypeName == "ManagedReferencesRegistry" &&
        Name == "references" && SubNodes.Length > 1;
    public bool IsReferencedObjectData => TypeName == "ReferencedObjectData" && Name == "data" && SubNodes.IsEmpty;

    /// <summary>Alignment after this value, including any consumed Array wrapper.</summary>
    public bool RequiresAlign { get; }
    public bool AlignBytes => MetaFlags.IsAlignBytes();
    public bool AnyChildUsesAlignBytes =>
        MetaFlags.IsAnyChildUsesAlignBytes();

    private readonly TypeTreeRepr? _element;
    public TypeTreeRepr Element => _element ??
        throw new InvalidDataException($"Expected a counted container for {TypeName} {Name}.");

    /// <summary>Stable layout hash for generated names. Excludes this field's name, includes child names.</summary>
    public int Hash { get; }
    private readonly int _nodeHash;

    private TypeTreeRepr(TypeTreeNodeData data, ImmutableArray<TypeTreeRepr> children)
    {
        Data = data;
        SubNodes = children;
        Type = NodeTypeResolver.Resolve(data, children.AsSpan());
        RequiresAlign = MetaFlags.IsAlignBytes();
        if (Type is NodeType.Array or NodeType.TypelessData)
            _element = children[1];
        else if (Type is NodeType.Vector or NodeType.Map or NodeType.String)
        {
            var array = children[0];
            _element = array.Element;
            RequiresAlign |= array.RequiresAlign;
        }

        var hash = data.StartLayoutHash();
        hash.Add(children.Length);
        foreach (var child in children)
        {
            IsNamed |= child is { Type: NodeType.String, Name: "m_Name" };
            hash.Add(child.GetHashCode());
        }
        Hash = hash.Value;
        hash.Add(Name);
        _nodeHash = hash.Value;
    }

    /// <summary>Snapshots the caller's array before computing identity or interning the tree.</summary>
    public static TypeTreeRepr Create(TypeTreeNodeData data, TypeTreeRepr[] subNodes) =>
        Intern(data, ImmutableArray.CreateRange(subNodes));

    private static TypeTreeRepr Intern(TypeTreeNodeData data, ImmutableArray<TypeTreeRepr> children)
    {
        var candidate = new TypeTreeRepr(data, children);
        return Cache.GetOrAdd(candidate, candidate);
    }

    public override int GetHashCode() => _nodeHash;
    public override bool Equals(object? obj) => Equals(obj as TypeTreeRepr);

    public bool Equals(TypeTreeRepr? other) =>
        ReferenceEquals(this, other) ||
        (other is not null && _nodeHash == other._nodeHash && Data == other.Data &&
         SubNodes.AsSpan().SequenceEqual(other.SubNodes.AsSpan()));

    public IEnumerable<(TypeTreeRepr Node, byte Level)> Traverse(byte level = 0)
    {
        yield return (this, level);
        foreach (var child in SubNodes)
            foreach (var item in child.Traverse((byte)(level + 1)))
                yield return item;
    }

    internal static TypeTreeRepr Create(TpkTypeTreeBlob blob, ushort index, TypeTreeRepr?[]? cache = null)
    {
        if (cache?[index] is { } cached)
            return cached;

        var node = blob.NodeBuffer[index];
        var data = new TypeTreeNodeData(
            node.Version, (TypeTreeNodeFlags)node.TypeFlags, node.ByteSize, (TransferMetaFlags)node.MetaFlag,
            RefTypeHash: 0, // TPK nodes have no RefTypeHash.
            TypeName: blob.StringBuffer[node.TypeName],
            Name: blob.StringBuffer[node.Name]);
        var children = ImmutableArray.CreateBuilder<TypeTreeRepr>(node.SubNodes.Length);
        foreach (var child in node.SubNodes)
            children.Add(Create(blob, child, cache));
        var repr = Intern(data, children.MoveToImmutable());
        if (cache is not null)
            cache[index] = repr;
        return repr;
    }
}
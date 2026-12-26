using System.Collections.Concurrent;
using AssetRipper.Tpk.TypeTrees;

namespace UnityAsset.NET.TypeTreeHelper;

public class TypeTreeRepr : IEquatable<TypeTreeRepr>
{
    /// <summary>Meta flag marking a node need align.</summary>
    private const int AlignMetaFlag = 0x4000;
    
    public static ConcurrentDictionary<TypeTreeRepr, TypeTreeRepr> Cache = new();
    
    public readonly string Name;
    public readonly string TypeName;
    public readonly TypeTreeRepr[] SubNodes;
    
    public bool RequiresAlign { get; }
    public bool IsNamed { get; }
    public int Hash { get; }
    public NodeKind Kind { get; }
    private readonly TypeTreeRepr? _element;
    /// <summary>element type for container types.</summary>
    public TypeTreeRepr Element =>
        _element ?? throw new InvalidDataException($"Expected size and data children for {TypeName} {Name}.");

    private TypeTreeRepr(string name, string typeName, TypeTreeRepr[] subNodes, bool requiresAlign)
    {
        Name = name;
        TypeName = typeName;
        SubNodes = subNodes;
        RequiresAlign = requiresAlign;
        Kind = NodeKinds.FromTypeName(typeName);
        IsNamed = subNodes.Any(sb => sb is { Kind: NodeKind.String, Name: "m_Name" });

        var layout = subNodes;
        if (subNodes is [{ TypeName: "Array" } array])
        {
            layout = array.SubNodes;
            if (Kind == NodeKind.Class)
                Kind = NodeKind.Array;
            RequiresAlign |= array.RequiresAlign;
        }
        else if (typeName == "fixed_bitset" && subNodes is [{ Kind: NodeKind.Int32 or NodeKind.UInt32, Name: "size" }, _])
        {
            // A counted bitset may carry its size/data fields directly, like a raw Array.
            Kind = NodeKind.Array;
        }

        if (Kind is NodeKind.Array or NodeKind.Map &&
            layout is [{ Kind: NodeKind.Int32 or NodeKind.UInt32 }, var element])
            _element = element;
        
        if (Kind == NodeKind.Map)
            RequiresAlign |= Element.RequiresAlign;

        Hash = 17;
        Hash = Hash * 31 + TypeName.GetDeterministicHashCode();
        foreach (var child in SubNodes)
            Hash = Hash * 31 + child.GetHashCode();
        Hash = Hash * 31 + RequiresAlign.GetHashCode();
    }

    public static TypeTreeRepr Create(string name, string typeName, TypeTreeRepr[] subNodes, bool requiresAlign)
    {
        var candidate = new TypeTreeRepr(name, typeName, subNodes, requiresAlign);
        return Cache.GetOrAdd(candidate, key => key);
    }
    
    public override int GetHashCode() => Hash * 31 + Name.GetDeterministicHashCode();
    
    public IEnumerable<(TypeTreeRepr Node, byte Level)> Traverse(byte level = 0)
    {
        yield return (this, level);

        foreach (var child in SubNodes)
        {
            foreach (var item in child.Traverse((byte)(level + 1)))
                yield return item;
        }
    }

    public override bool Equals(object? obj) => Equals(obj as TypeTreeRepr);

    public bool Equals(TypeTreeRepr? other)
    {
        if (ReferenceEquals(this, other)) 
            return true;
        
        if (other is null) 
            return false;
        
        if (GetHashCode() != other.GetHashCode()) 
            return false;
        
        if (!string.Equals(Name, other.Name, StringComparison.Ordinal)) 
            return false;
        
        if (!string.Equals(TypeName, other.TypeName, StringComparison.Ordinal)) 
            return false;
        
        if (RequiresAlign != other.RequiresAlign)
            return false;
        
        if (SubNodes.Length != other.SubNodes.Length) 
            return false;

        for (int i = 0; i < SubNodes.Length; i++)
        {
            if (!Equals(SubNodes[i], other.SubNodes[i])) 
                return false;
        } 
        
        return true;
    }
    
    /// <summary>
    /// Interning the type tree node at <paramref name="index"/> in <paramref name="blob"/>,
    /// memoizing the result in <paramref name="cache"/>.
    /// </summary>
    /// <param name="blob">TypeTree Blob to read form.</param>
    /// <param name="index">Index of the node in the <paramref name="blob"/>.</param>
    /// <param name="cache">Cache for memoization, indexed by node index. The caller owns it.</param>
    internal static TypeTreeRepr Create(TpkTypeTreeBlob blob, ushort index, TypeTreeRepr?[]? cache = null)
    {
        if (cache?[index] is { } cached)
            return cached;

        var node = blob.NodeBuffer[index];
        var repr = Create(
            blob.StringBuffer[node.Name],
            blob.StringBuffer[node.TypeName],
            node.SubNodes.Select(child => Create(blob, child, cache)).ToArray(),
            (node.MetaFlag & AlignMetaFlag) != 0);

        if (cache is not null)
            cache[index] = repr;

        return repr;
    }
}
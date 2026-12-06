using System.Collections.Concurrent;

namespace UnityAsset.NET.TypeTreeHelper;

public class TypeTreeRepr : IEquatable<TypeTreeRepr>
{
    public static ConcurrentDictionary<TypeTreeRepr, TypeTreeRepr> Cache = new();
    
    public readonly string Name;
    public readonly string TypeName;
    public readonly TypeTreeRepr[] SubNodes;
    
    public bool RequiresAlign { get; }
    public bool IsNamed { get; }
    public int Hash { get; }
    public NodeKind Kind { get; }
    private readonly TypeTreeRepr? _element;

    private TypeTreeRepr(string name, string typeName, TypeTreeRepr[] subNodes, bool requiresAlign)
    {
        Name = name;
        TypeName = typeName;
        SubNodes = subNodes;
        RequiresAlign = requiresAlign;
        IsNamed = subNodes.Any(x => x.Name == "m_Name");
        Kind = NodeKinds.FromTypeName(typeName);

        // Unity also uses unnamed container conventions, e.g. fixed_bitset with a single Array child.
        // Strings use that layout too, but have their own UTF-8, length and padding rules.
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

        // A map entry can request padding after each pair, including at the end of the container.
        if (Kind == NodeKind.Map)
            RequiresAlign |= Element.RequiresAlign;

        Hash = 17;
        Hash = Hash * 31 + TypeName.GetDeterministicHashCode();
        foreach (var child in SubNodes)
            Hash = Hash * 31 + child.GetHashCode();
        Hash = Hash * 31 + RequiresAlign.GetHashCode();
    }

    /// <summary>The element of a counted sequence, or the pair of a map. Both direct and wrapped layouts occur.</summary>
    public TypeTreeRepr Element =>
        _element ?? throw new InvalidDataException($"Expected size and data children for {TypeName} {Name}.");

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
}
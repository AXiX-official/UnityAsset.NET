namespace UnityAsset.NET.TypeTreeHelper;

/// <summary>Deterministic FNV-1a for generated type names and node interning.</summary>
internal struct TypeTreeHash
{
    private uint _value;

    public TypeTreeHash() => _value = 2166136261u;

    public readonly int Value => unchecked((int)_value);

    private void AddByte(int value) => _value = unchecked((_value ^ (byte)value) * 16777619u);

    public void Add(int value)
    {
        for (var shift = 0; shift < 32; shift += 8)
            AddByte(value >> shift);
    }

    public void Add(string value)
    {
        foreach (var c in value)
        {
            AddByte(c);
            AddByte(c >> 8);
        }
    }
}
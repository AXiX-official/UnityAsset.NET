using System.Buffers.Binary;
using UnityAsset.NET.IO;

namespace UnityAsset.NET.Files.SerializedFiles;

public readonly struct Hash128 : IEquatable<Hash128>
{
    private const int Size = 16;
    // The first byte in the file is the first hex pair, regardless of the stream's byte order.
    private readonly UInt128 _value;

    public Hash128(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length != Size)
            throw new ArgumentException("A Hash128 must contain exactly 16 bytes.", nameof(data));

        _value = BinaryPrimitives.ReadUInt128BigEndian(data);
    }

    public Hash128(IReader reader) =>
        _value = BinaryPrimitives.ReadUInt128BigEndian(reader.ReadSpan(Size));

    /// <summary>Returns a copy in file order. Use CopyTo to reuse an existing buffer.</summary>
    public byte[] data
    {
        get
        {
            var bytes = new byte[Size];
            CopyTo(bytes);
            return bytes;
        }
    }

    public void CopyTo(Span<byte> destination) =>
        BinaryPrimitives.WriteUInt128BigEndian(destination, _value);

    public void Serialize(IWriter writer)
    {
        Span<byte> bytes = stackalloc byte[Size];
        CopyTo(bytes);
        writer.WriteBytes(bytes);
    }

    public static Hash128 NewBlankHash() => default;
    public bool IsZero() => _value == 0;
    public bool Equals(Hash128 other) => _value == other._value;
    public override bool Equals(object? obj) => obj is Hash128 other && Equals(other);
    public override int GetHashCode() => _value.GetHashCode();
    public override string ToString() => _value.ToString("x32");
    internal string ToUpperHexString() => _value.ToString("X32");
}
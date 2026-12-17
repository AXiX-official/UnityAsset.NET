namespace UnityAsset.NET.FileSystem;

/// <summary>A bounded cursor. Reads reposition the supplied cursor, which must be reserved for this slice.</summary>
public sealed class SliceFile : IVirtualFile
{
    private readonly IVirtualFile _source;
    private readonly long _offset;
    private long _position;

    public SliceFile(IVirtualFile source, long offset, long length)
    {
        if (source is null) throw new ArgumentNullException(nameof(source));
        ValidateRange(source.Length, offset, length);
        _source = source;
        _offset = offset;
        Length = length;
    }

    public long Length { get; }
    public long Position
    {
        get => _position;
        set
        {
            if (value < 0 || value > Length) throw new ArgumentOutOfRangeException(nameof(value));
            _position = value;
        }
    }

    public uint Read(Span<byte> buffer, uint offset, uint count)
    {
        IVirtualFile.ValidateRead(buffer.Length, offset, count);
        var available = (uint)Math.Min(count, Length - Position);
        if (available == 0) return 0;
        _source.Position = _offset + Position;
        var read = _source.Read(buffer, offset, available);
        _position += read;
        return read;
    }

    internal static void ValidateRange(long sourceLength, long offset, long length)
    {
        if (offset < 0 || offset > sourceLength) throw new ArgumentOutOfRangeException(nameof(offset));
        if (length < 0 || length > sourceLength - offset) throw new ArgumentOutOfRangeException(nameof(length));
    }
}

// Borrow the cursor as well as the bytes so an archive can revoke access when it is cleared.
internal sealed class InMemorySlice(IInMemoryFile source, int offset, int length) : IInMemoryFile
{
    private readonly SliceFile _cursor = new(source, offset, length);
    public ReadOnlyMemory<byte> Content => source.Content.Slice(offset, length);
    public long Length => _cursor.Length;
    public long Position { get => _cursor.Position; set => _cursor.Position = value; }
    public uint Read(Span<byte> buffer, uint offset, uint count) => _cursor.Read(buffer, offset, count);
}
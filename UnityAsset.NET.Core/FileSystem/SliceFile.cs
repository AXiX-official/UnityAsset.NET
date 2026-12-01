namespace UnityAsset.NET.FileSystem;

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
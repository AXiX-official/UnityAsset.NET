namespace UnityAsset.NET.FileSystem;

/// <summary>
/// A deterministic, position-preserving transform. Must be thread safe and independent of read order and chunk size.
/// Offset is relative to the decorated source, not its root file.
/// </summary>
public interface IByteTransform
{
    void Apply(Span<byte> buffer, long offset);
}

/// <summary>Changes bytes on read, sharing only the immutable transformation and reusable source.</summary>
public sealed class TransformedFileInfo : DecoratedFileInfo
{
    private readonly IByteTransform _transform;
    public TransformedFileInfo(IVirtualFileInfo source, IByteTransform transform) : base(source)
        => _transform = transform ?? throw new ArgumentNullException(nameof(transform));

    public override FileType FileType => FileType.Unknown;
    public override IVirtualFile GetFile() => new TransformedCursor(Source.GetFile(), _transform);

    private sealed class TransformedCursor(IVirtualFile source, IByteTransform transform) : IVirtualFile
    {
        public long Length => source.Length;
        public long Position { get => source.Position; set => source.Position = value; }

        public uint Read(Span<byte> buffer, uint offset, uint count)
        {
            IVirtualFile.ValidateRead(buffer.Length, offset, count);
            var position = Position;
            var read = source.Read(buffer, offset, count);
            if (read != 0)
                transform.Apply(buffer.Slice((int)offset, (int)read), position);
            return read;
        }
    }
}

/// <summary>XOR over a bounded range. The repeating key is aligned to the start of the range.</summary>
public sealed class XorByteTransform : IByteTransform
{
    private readonly byte[] _key;
    private readonly long _offset;
    private readonly long _end;

    public XorByteTransform(byte[] key, long offset, long length)
    {
        if (key is null) throw new ArgumentNullException(nameof(key));
        if (key.Length == 0) throw new ArgumentException("The key must not be empty.", nameof(key));
        if (offset < 0) throw new ArgumentOutOfRangeException(nameof(offset));
        if (length < 0 || length > long.MaxValue - offset) throw new ArgumentOutOfRangeException(nameof(length));
        _key = (byte[])key.Clone();
        _offset = offset;
        _end = offset + length;
    }

    public void Apply(Span<byte> buffer, long offset)
    {
        if (offset < 0 || offset > long.MaxValue - buffer.Length) throw new ArgumentOutOfRangeException(nameof(offset));
        var start = Math.Max(offset, _offset);
        var end = Math.Min(offset + buffer.Length, _end);
        for (var position = start; position < end; position++)
            buffer[(int)(position - offset)] ^= _key[(int)((position - _offset) % _key.Length)];
    }
}
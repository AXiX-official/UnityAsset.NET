namespace UnityAsset.NET.FileSystem;

public sealed class MemoryFile : IInMemoryFile
{
    private readonly ReadOnlyMemory<byte> _data;
    private long _position;
    public MemoryFile(ReadOnlyMemory<byte> data) => _data = data;
    public long Length => _data.Length;
    public ReadOnlyMemory<byte> Content => _data;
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
        var length = (int)Math.Min(count, Length - Position);
        _data.Span.Slice((int)Position, length).CopyTo(buffer.Slice((int)offset, length));
        _position += length;
        return (uint)length;
    }
}

public sealed class MemoryFileInfo : VirtualFileInfo
{
    private readonly byte[] _data;
    public MemoryFileInfo(string path, ReadOnlyMemory<byte> data, FileType fileType = FileType.Unknown)
    {
        Path = path ?? throw new ArgumentNullException(nameof(path));
        Name = System.IO.Path.GetFileName(path);
        _data = data.ToArray();
        FileType = fileType;
    }
    public override string Path { get; }
    public override string Name { get; }
    public override long Length => _data.LongLength;
    public override FileType FileType { get; }
    public override IVirtualFile GetFile() => new MemoryFile(_data);
}
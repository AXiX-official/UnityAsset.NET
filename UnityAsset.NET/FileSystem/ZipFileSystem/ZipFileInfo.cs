using Microsoft.Win32.SafeHandles;
using UnityAsset.NET.FileSystem.DirectFileSystem;

namespace UnityAsset.NET.FileSystem.ZipFileSystem;

internal sealed class ZipFileInfo : IVirtualFileInfo, IDisposable
{
    private readonly Lock _gate = new();
    private readonly Func<ZipFileInfo, ZipEntryStorage> _materialise;
    private ZipEntryStorage? _storage;
    private bool _disposed;

    public ZipFileInfo(string archivePath, string entryPath, int entryIndex, long length, FileType fileType,
        Func<ZipFileInfo, ZipEntryStorage> materialise)
    {
        ArchivePath = archivePath;
        EntryPath = entryPath;
        EntryIndex = entryIndex;
        Path = archivePath + ZipFileSystem.ArchiveSeparator + entryPath;
        Name = entryPath;
        Length = length;
        FileType = fileType;
        _materialise = materialise;
    }

    internal string ArchivePath { get; }
    internal string EntryPath { get; }
    internal int EntryIndex { get; }
    public string Path { get; }
    public string Name { get; }
    public long Length { get; }
    public FileType FileType { get; }

    public IVirtualFile GetFile()
    {
        lock (_gate)
        {
            if (_disposed)
                throw new ObjectDisposedException(Path);
            _storage ??= _materialise(this);
            return _storage.Open();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _storage?.Dispose();
        }
    }
}

internal sealed class ZipEntryStorage : IDisposable
{
    private readonly object _gate = new();
    private byte[]? _data;
    private readonly SafeFileHandle? _handle;
    private readonly Action<string>? _delete;
    private bool _disposed;

    private ZipEntryStorage(byte[]? data, SafeFileHandle? handle, long length, string? spillPath, Action<string>? delete)
    {
        _data = data;
        _handle = handle;
        Length = length;
        SpillPath = spillPath;
        _delete = delete;
    }

    public static ZipEntryStorage InMemory(byte[] data)
        => new(data, null, data.LongLength, null, null);

    public static ZipEntryStorage OnDisk(SafeFileHandle handle, long length, string spillPath, Action<string> delete)
        => new(null, handle, length, spillPath, delete);

    public long Length { get; }
    public string? SpillPath { get; }

    public IVirtualFile Open()
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            if (_data is { } bytes)
                return new InMemStorageCursor(this, bytes);

            return new StorageCursor(this, new DirectFile(_handle!, 0, Length));
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _handle?.Dispose();
            _data = null;
            if (SpillPath is { } path)
                _delete!(path);
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
            throw new ObjectDisposedException(SpillPath ?? nameof(ZipEntryStorage));
    }

    // Memory-backed and disk-backed cursors share the same lifetime rule.
    private sealed class StorageCursor(ZipEntryStorage owner, IVirtualFile cursor) : IVirtualFile
    {
        public long Length => cursor.Length;
        public long Position
        {
            get { lock (owner._gate) { owner.ThrowIfDisposed(); return cursor.Position; } }
            set { lock (owner._gate) { owner.ThrowIfDisposed(); cursor.Position = value; } }
        }

        public uint Read(Span<byte> buffer, uint offset, uint count)
        {
            lock (owner._gate)
            {
                owner.ThrowIfDisposed();
                return cursor.Read(buffer, offset, count);
            }
        }
    }
    
    private sealed class InMemStorageCursor(ZipEntryStorage owner, byte[] data) : IInMemoryFile
    {
        private long _position;
        public long Length => data.LongLength;
        public ReadOnlyMemory<byte> Content
        {
            get { lock (owner._gate) { owner.ThrowIfDisposed(); return data; } }
        }
        public long Position
        {
            get { lock (owner._gate) { owner.ThrowIfDisposed(); return _position; } }
            set
            {
                lock (owner._gate)
                {
                    owner.ThrowIfDisposed();
                    if (value < 0 || value > Length) throw new ArgumentOutOfRangeException(nameof(value));
                    _position = value;
                }
            }
        }

        public uint Read(Span<byte> buffer, uint offset, uint count)
        {
            lock (owner._gate)
            {
                owner.ThrowIfDisposed();
                IVirtualFile.ValidateRead(buffer.Length, offset, count);
                var length = (int)Math.Min(count, Length - _position);
                data.AsSpan((int)_position, length).CopyTo(buffer.Slice((int)offset, length));
                _position += length;
                return (uint)length;
            }
        }
    }
}
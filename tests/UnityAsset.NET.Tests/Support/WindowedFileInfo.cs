using UnityAsset.NET.FileSystem;

namespace UnityAsset.NET.Tests;

/// <summary>A file without an in-memory shortcut. Limits individual reads and can simulate a truncated source.</summary>
internal sealed class WindowedFileInfo(byte[] bytes, uint maxRead = uint.MaxValue, long? reportedLength = null)
    : VirtualFileInfo
{
    public override string Name => "payload.bin";
    public override string Path => Name;
    public override long Length => reportedLength ?? bytes.Length;
    public override FileType FileType => FileType.Unknown;

    public override IVirtualFile GetFile() => new Cursor(bytes, maxRead, Length);

    private sealed class Cursor(byte[] bytes, uint maxRead, long length) : IVirtualFile
    {
        public long Length => length;
        public long Position { get; set; }

        public uint Read(Span<byte> buffer, uint offset, uint count)
        {
            IVirtualFile.ValidateRead(buffer.Length, offset, count);
            if (Position >= bytes.Length) return 0;
            var size = (int)Math.Min(bytes.Length - Position, Math.Min(count, maxRead));
            bytes.AsSpan((int)Position, size).CopyTo(buffer[(int)offset..]);
            Position += size;
            return (uint)size;
        }
    }
}
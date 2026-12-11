using UnityAsset.NET.IO;

namespace UnityAsset.NET.FileSystem;

public interface IVirtualFile : ISeek
{
    /// <summary>Reads up to count bytes. Zero means EOF; invalid buffer ranges consume nothing.</summary>
    uint Read(Span<byte> buffer, uint offset, uint count);

    byte[] ReadBytes(uint count)
    {
        if (count > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(count));
        if (count > Length - Position) throw new EndOfStreamException();
        var bytes = new byte[(int)count];
        ReadExactly(bytes);
        return bytes;
    }

    void ReadExactly(Span<byte> buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = Read(buffer, (uint)total, (uint)(buffer.Length - total));
            if (read == 0) throw new EndOfStreamException();
            total += checked((int)read);
        }
    }

    static void ValidateRead(int bufferLength, uint offset, uint count)
    {
        if (offset > (uint)bufferLength) throw new ArgumentOutOfRangeException(nameof(offset));
        if (count > (uint)bufferLength - offset) throw new ArgumentOutOfRangeException(nameof(count));
    }
}

/// <summary>
/// All data are in a managed buffer
/// </summary>
public interface IInMemoryFile : IVirtualFile
{
    ReadOnlyMemory<byte> Content { get; }
}
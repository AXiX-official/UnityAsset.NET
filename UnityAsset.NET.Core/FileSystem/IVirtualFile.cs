using UnityAsset.NET.IO;

namespace UnityAsset.NET.FileSystem;

/// <summary>
/// A single byte cursor over a logical file. Positions range from zero through Length.
/// Use a separate cursor per caller and finish reading before the owning file system is cleared.
/// </summary>
public interface IVirtualFile : ISeek
{
    /// <summary>
    /// Copies up to count bytes at the destination offset and advances by the number copied.
    /// Short reads are allowed. A nonempty request returns zero only at EOF.
    /// An invalid destination range throws ArgumentOutOfRangeException without changing either cursor or buffer.
    /// </summary>
    uint Read(Span<byte> buffer, uint offset, uint count);

    /// <summary>Returns a new array. Rejects lengths above Int32.MaxValue or past EOF before reading.</summary>
    byte[] ReadBytes(uint count)
    {
        if (count > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(count));
        if (count > Length - Position) throw new EndOfStreamException();
        var bytes = new byte[(int)count];
        ReadExactly(bytes);
        return bytes;
    }

    /// <summary>
    /// Retries short reads. A request past Length throws EndOfStreamException before reading.
    /// If the source ends prematurely, a prefix may already have been consumed and copied.
    /// </summary>
    void ReadExactly(Span<byte> buffer)
    {
        if (buffer.Length > Length - Position) throw new EndOfStreamException();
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
/// The complete logical file can be borrowed as stable memory while the source is valid.
/// </summary>
public interface IInMemoryFile : IVirtualFile
{
    ReadOnlyMemory<byte> Content { get; }
}
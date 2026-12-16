using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace UnityAsset.NET.IO.Reader
{
    internal interface IBufferedReader : IReader
    {
        // Before EOF, borrow up to limit bytes from the current buffer without advancing.
        ReadOnlySpan<byte> PeekBuffer(int limit);
    }

    internal static class ReadAcrossBuffers
    {
        internal static bool TryReadStringContinuation(IBufferedReader reader, ReadOnlySpan<byte> first, int maxlength,
            [NotNullWhen(true)] out string? result)
        {
            result = null;
            int limit = (int)Math.Min(maxlength, reader.Remaining);
            if (first.Length == limit)
                return false;

            long start = reader.Position;
            int scanned = first.Length;
            var bytes = ArrayPool<byte>.Shared.Rent((int)Math.Min(2L * scanned, limit));
            try
            {
                first.CopyTo(bytes);
                while (scanned < limit)
                {
                    reader.Position = start + scanned;
                    var part = reader.PeekBuffer(limit - scanned);
                    int end = part.IndexOf((byte)0);
                    if (end < 0 && scanned + part.Length == limit)
                        break;

                    int count = end < 0 ? part.Length : end;
                    if (scanned + count > bytes.Length)
                    {
                        int size = (int)Math.Min(limit, Math.Max(scanned + count, 2L * bytes.Length));
                        var larger = ArrayPool<byte>.Shared.Rent(size);
                        bytes.AsSpan(0, scanned).CopyTo(larger);
                        ArrayPool<byte>.Shared.Return(bytes);
                        bytes = larger;
                    }
                    part.Slice(0, count).CopyTo(bytes.AsSpan(scanned));
                    scanned += count;
                    if (end >= 0)
                    {
                        result = Encoding.UTF8.GetString(bytes, 0, scanned);
                        reader.Position = start + scanned + 1;
                        return true;
                    }
                }

                reader.Position = start;
                return false;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(bytes);
            }
        }

        internal static short ReadInt16(IReader reader)
        {
            Span<byte> bytes = stackalloc byte[sizeof(short)];
            reader.ReadExactly(bytes);
            return reader.Endian == Endianness.BigEndian
                ? BinaryPrimitives.ReadInt16BigEndian(bytes)
                : BinaryPrimitives.ReadInt16LittleEndian(bytes);
        }

        internal static int ReadInt32(IReader reader)
        {
            Span<byte> bytes = stackalloc byte[sizeof(int)];
            reader.ReadExactly(bytes);
            return reader.Endian == Endianness.BigEndian
                ? BinaryPrimitives.ReadInt32BigEndian(bytes)
                : BinaryPrimitives.ReadInt32LittleEndian(bytes);
        }

        internal static long ReadInt64(IReader reader)
        {
            Span<byte> bytes = stackalloc byte[sizeof(long)];
            reader.ReadExactly(bytes);
            return reader.Endian == Endianness.BigEndian
                ? BinaryPrimitives.ReadInt64BigEndian(bytes)
                : BinaryPrimitives.ReadInt64LittleEndian(bytes);
        }
    }
}
using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;

namespace UnityAsset.NET.IO.Reader
{
    internal static class ReadAcrossBuffers
    {
        internal static bool TryReadStringContinuation(BufferedReader reader, ReadOnlySpan<byte> first, int maxlength,
            [NotNullWhen(true)] out string? result)
        {
            result = null;
            int limit = (int)Math.Min(maxlength, reader.Length - reader.Position);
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
    
    public abstract class BufferedReader : IReader
    {
        // where the buffer start in Length
        private long _start;
        // current pos offset in buffer
        private int _offset;
        private ReadOnlyMemory<byte> _buffer;

        private protected BufferedReader(Endianness endian) => Endian = endian;

        #region ISeek

        public abstract long Length { get; }

        public long Position
        {
            get => _start + _offset;
            set
            {
                if (value < 0 || value > Length)
                    throw new ArgumentOutOfRangeException(nameof(value),
                        $"Position {value} is outside a {Length}-byte reader.");

                var offset = value - _start;
                if ((ulong)offset <= (uint)_buffer.Length)
                {
                    _offset = (int)offset;
                    return;
                }

                _start = value;
                _offset = 0;
                _buffer = default;
            }
        }

        #endregion
        
        private protected abstract void LoadBuffer(long position);

        private protected void SetBuffer(long start, ReadOnlyMemory<byte> buffer)
        {
            _offset = checked((int)(Position - start));
            _start = start;
            _buffer = buffer;
        }

        private protected int BufferRemaining => _buffer.Length - _offset;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void EnsureLoaded()
        {
            if (_offset < _buffer.Length) return;
            if (Position == Length) throw new EndOfStreamException();
            LoadBuffer(Position);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool EnsureScalar(int width)
        {
            if (BufferRemaining >= width) return true;
            return EnsureScalarSlow(width);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool EnsureScalarSlow(int width)
        {
            EnsureLoaded();
            return BufferRemaining >= width;
        }

        #region IReader
        
        public Endianness Endian { get; set; }
        
        public virtual int Read(Span<byte> buffer, int offset, int count)
        {
            IReader.ValidCount(buffer.Length, offset, count, nameof(offset), nameof(count));
            int written = 0;
            while (written < count && Position < Length)
            {
                EnsureLoaded();
                int take = Math.Min(count - written, BufferRemaining);
                _buffer.Span.Slice(_offset, take).CopyTo(buffer.Slice(offset + written, take));
                _offset += take;
                written += take;
            }
            return written;
        }
        
        public byte ReadByte()
        {
            EnsureLoaded();
            return _buffer.Span[_offset++];
        }
        
        public byte[] ReadBytes(int count)
        {
            if (count < 0)
                throw new ArgumentOutOfRangeException(nameof(count), "Count must be non-negative.");
            if (count > Length - Position)
                throw new EndOfStreamException();

            var bytes = new byte[count];
            ((IReader)this).ReadExactly(bytes);
            return bytes;
        }
        
        /// <summary>Borrow a view within a single window and copy ranges that span windows.</summary>
        public virtual ReadOnlySpan<byte> ReadSpan(int count)
        {
            if (count < 0)
                throw new ArgumentOutOfRangeException(nameof(count), "Count must be non-negative.");
            if (count > Length - Position)
                throw new EndOfStreamException();
            if (count == 0)
                return ReadOnlySpan<byte>.Empty;

            EnsureLoaded();
            if (count > BufferRemaining)
                return ReadBytes(count);

            var span = _buffer.Span.Slice(_offset, count);
            _offset += count;
            return span;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public short ReadInt16()
        {
            if (!EnsureScalar(2))
                return ReadAcrossBuffers.ReadInt16(this);

            var span = _buffer.Span.Slice(_offset, 2);
            _offset += 2;
            return Endian == Endianness.BigEndian
                ? BinaryPrimitives.ReadInt16BigEndian(span)
                : BinaryPrimitives.ReadInt16LittleEndian(span);
        }

        public ushort ReadUInt16() => unchecked((ushort)ReadInt16());

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int ReadInt32()
        {
            if (!EnsureScalar(4))
                return ReadAcrossBuffers.ReadInt32(this);

            var span = _buffer.Span.Slice(_offset, 4);
            _offset += 4;
            return Endian == Endianness.BigEndian
                ? BinaryPrimitives.ReadInt32BigEndian(span)
                : BinaryPrimitives.ReadInt32LittleEndian(span);
        }

        public uint ReadUInt32() => unchecked((uint)ReadInt32());

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public long ReadInt64()
        {
            if (!EnsureScalar(8))
                return ReadAcrossBuffers.ReadInt64(this);

            var span = _buffer.Span.Slice(_offset, 8);
            _offset += 8;
            return Endian == Endianness.BigEndian
                ? BinaryPrimitives.ReadInt64BigEndian(span)
                : BinaryPrimitives.ReadInt64LittleEndian(span);
        }

        public ulong ReadUInt64() => unchecked((ulong)ReadInt64());
        public float ReadSingle() => BitConverter.Int32BitsToSingle(ReadInt32());
        public double ReadDouble() => BitConverter.Int64BitsToDouble(ReadInt64());

        public bool TryReadNullTerminatedString([NotNullWhen(true)] out string? result, int maxlength = int.MaxValue)
        {
            if (maxlength < 0)
                throw new ArgumentOutOfRangeException(nameof(maxlength));
            result = null;
            if (maxlength == 0 || Position == Length) return false;

            var span = PeekBuffer(maxlength);
            int end = span.IndexOf((byte)0);
            if (end < 0)
                return ReadAcrossBuffers.TryReadStringContinuation(this, span, maxlength, out result);

            result = Encoding.UTF8.GetString(span[..end]);
            _offset += end + 1;
            return true;
        }
        
        #endregion

        // Before EOF, borrow up to limit bytes without advancing.
        internal ReadOnlySpan<byte> PeekBuffer(int limit)
        {
            EnsureLoaded();
            return _buffer.Span.Slice(_offset, Math.Min(BufferRemaining, limit));
        }
    }
}
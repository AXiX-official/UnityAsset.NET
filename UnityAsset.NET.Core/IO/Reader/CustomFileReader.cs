using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;
using UnityAsset.NET.FileSystem;

namespace UnityAsset.NET.IO.Reader
{
    /// <summary>
    /// Opens a private file cursor. Reads borrow in-memory content when available, otherwise
    /// use a reusable window or read large requests directly into the destination.
    /// </summary>
    public class CustomFileReader : IBufferedReader
    {
        private readonly IVirtualFile _data;

        // If the source implements IInMemoryFile, _window aliases the source's content
        // Otherwise, _storage is allocated lazily on first use and _window is backed by it.
        private ReadOnlyMemory<byte> _window = ReadOnlyMemory<byte>.Empty;
        private byte[]? _storage;
        private int _windowCapacity;
        private uint _bufferPos;
        private uint _bufferSize;
        private long _bufferStart;
        private ulong BufferRemaining => _bufferSize - _bufferPos;
        private readonly bool _sourceInMem;

        public CustomFileReader(IVirtualFileInfo fileInfo, Endianness endian = Endianness.BigEndian, int bufferSize = 8192)
        {
            var cursor = fileInfo.GetFile();
            if (bufferSize <= 0) throw new ArgumentOutOfRangeException(nameof(bufferSize));
            _data = cursor;
            Endian = endian;

            _windowCapacity = bufferSize;
            if (cursor is IInMemoryFile inMem)
            {
                _sourceInMem = true;
                _window = inMem.Content;
                _bufferStart = 0;
                _bufferPos = checked((uint)cursor.Position);
                _bufferSize = checked((uint)inMem.Content.Length);
                _windowCapacity = int.MaxValue;
            }
            else
            {
                _bufferStart = cursor.Position;
            }
        }
        
        // A slice knows its whole payload before the first refill. Its cursor never needs a larger window.
        internal void LimitWindowSize(ulong length)
        {
            // An empty slice never refills, so leave the underlying window usable.
            if (_sourceInMem || length == 0) return;
            _windowCapacity = checked((int)Math.Min(length, (ulong)_windowCapacity));
        }
        
        private bool TryFillBuffer()
        {
            if (_sourceInMem) return false;
            
            if (_storage is null)
            {
                _storage = new byte[_windowCapacity];
                _window = _storage;
            }
            _bufferStart = Position;
            _bufferPos = 0;
            _bufferSize = 0;
            _data.Position = _bufferStart;
            _bufferSize = _data.Read(_storage, 0, (uint)_storage.Length);
            if (_bufferSize == 0 && _bufferStart < Length)
                throw new EndOfStreamException();
            return _bufferSize != 0;
        }

        private void EnsureFilled()
        {
            if (_bufferPos >= _bufferSize && !TryFillBuffer())
                throw new EndOfStreamException();
        }

        # region ISeek

        public long Position
        {
            get => _bufferStart + _bufferPos;
            set
            {
                if (value < 0 || value > Length)
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        $"Position {value} is outside a {Length}-byte reader.");

                var currentPos = Position;
                if (currentPos == value)
                {
                    return;
                }

                if (value >= _bufferStart && value <= _bufferStart + _bufferSize)
                {
                    _bufferPos = (uint)(value - _bufferStart);
                    return;
                }

                _bufferPos = 0;
                _bufferSize = 0;
                _bufferStart = value;
                _data.Position = value;
            }
        }

        public long Length => _data.Length;

        # endregion

        # region IReader

        public Endianness Endian { get; set; }

        public int Read(Span<byte> buffer, int offset, int count)
        {
            IReader.ValidCount(buffer.Length, offset, count, nameof(offset), nameof(count));
            if (count == 0)
                return 0;

            if (count >= _windowCapacity && !_sourceInMem)
            {
                var position = Position;
                var target = (int)Math.Min(count, Length - position);
                if (target == 0)
                    return 0;

                _data.Position = position;
                _bufferStart = position;
                _bufferPos = 0;
                _bufferSize = 0;

                // IVirtualFile may return a short chunk while more data is still available.
                var direct = 0;
                while (direct < target)
                {
                    var read = _data.Read(buffer, (uint)(offset + direct), (uint)(target - direct));
                    if (read == 0)
                        throw new EndOfStreamException();
                    direct += (int)read;
                    _bufferStart += read;
                }
                return direct;
            }
            
            var end = offset + count;
            var written = 0;
            while (offset + written < end && EnsureWindow())
            {
                var toCopy = Math.Min(end - (offset + written), (int)BufferRemaining);
                _window.Span.Slice((int)_bufferPos, toCopy).CopyTo(buffer.Slice(offset + written, toCopy));
                Position += (uint)toCopy;
                written += toCopy;
            }

            return written;
        }

        // A successful refill must expose at least one byte so Read always makes progress.
        private bool EnsureWindow() => _bufferPos < _bufferSize || TryFillBuffer();

        public byte ReadByte()
        {
            EnsureFilled();
            return _window.Span[(int)_bufferPos++];
        }

        public byte[] ReadBytes(int count)
        {
            if (count < 0)
                throw new ArgumentOutOfRangeException(nameof(count), "Count must be non-negative.");
            if ((uint)count > ((IReader)this).Remaining)
                throw new EndOfStreamException();
            byte[] bytes = new byte[count];
            ((IReader)this).ReadExactly(bytes);
            return bytes;
        }
        
        public ReadOnlySpan<byte> ReadSpan(int count)
        {
            if (count < 0)
                throw new ArgumentOutOfRangeException(nameof(count), "Count must be non-negative.");
            if ((ulong)count > BufferRemaining)
                return ReadBytes(count);
            
            var span = _window.Span.Slice((int)_bufferPos, count);
            Position += count;
            return span;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public short ReadInt16()
        {
            if (BufferRemaining < 2)
                return ReadAcrossBuffers.ReadInt16(this);

            var span = _window.Span.Slice((int)_bufferPos, 2);
            _bufferPos += 2;
            return Endian == Endianness.BigEndian
                ? BinaryPrimitives.ReadInt16BigEndian(span)
                : BinaryPrimitives.ReadInt16LittleEndian(span);
        }

        public ushort ReadUInt16() => unchecked((ushort)ReadInt16());

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int ReadInt32()
        {
            if (BufferRemaining < 4)
                return ReadAcrossBuffers.ReadInt32(this);

            var span = _window.Span.Slice((int)_bufferPos, 4);
            _bufferPos += 4;
            return Endian == Endianness.BigEndian
                ? BinaryPrimitives.ReadInt32BigEndian(span)
                : BinaryPrimitives.ReadInt32LittleEndian(span);
        }

        public uint ReadUInt32() => unchecked((uint)ReadInt32());

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public long ReadInt64()
        {
            if (BufferRemaining < 8)
                return ReadAcrossBuffers.ReadInt64(this);

            var span = _window.Span.Slice((int)_bufferPos, 8);
            _bufferPos += 8;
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
            if (maxlength == 0 || (BufferRemaining == 0 && Position == Length))
                return false;

            var span = PeekBuffer(maxlength);
            int end = span.IndexOf((byte)0);
            if (end < 0)
                return ReadAcrossBuffers.TryReadStringContinuation(this, span, maxlength, out result);

            result = Encoding.UTF8.GetString(span[..end]);
            _bufferPos += (uint)(end + 1);
            return true;
        }

        ReadOnlySpan<byte> IBufferedReader.PeekBuffer(int limit) => PeekBuffer(limit);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ReadOnlySpan<byte> PeekBuffer(int limit)
        {
            EnsureFilled();
            return _window.Span.Slice((int)_bufferPos, Math.Min(limit, (int)BufferRemaining));
        }

        # endregion
    }

    /// <summary>Opens independent cursors through the supplied virtual file and forwards its known range mappings.</summary>
    public class CustomFileReaderProvider : IReaderProvider, IReaderRangeProvider
    {
        public readonly IVirtualFileInfo FileInfo;

        public CustomFileReaderProvider(IVirtualFileInfo fileInfo)
        {
            FileInfo = fileInfo;
        }

        public IReader CreateReader(Endianness endian = Endianness.BigEndian) => FileInfo.CreateReader(endian);

        public bool TryGetReadRange(ulong offset, ulong length, out ReaderRange range)
        {
            if (FileInfo is IReaderRangeProvider provider)
                return provider.TryGetReadRange(offset, length, out range);
            range = default;
            return false;
        }
    }
}
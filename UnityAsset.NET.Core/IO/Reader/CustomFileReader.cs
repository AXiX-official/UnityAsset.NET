using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using UnityAsset.NET.FileSystem;

namespace UnityAsset.NET.IO.Reader
{
    public class CustomFileReader : IReader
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
            if (length == 0) throw new ArgumentOutOfRangeException(nameof(length), "Slice length must be positive.");
            if (_sourceInMem) return;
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
            if (_bufferSize == 0) return false;

            return true;
        }

        private void EnsureFilled()
        {
            if (_bufferPos >= _bufferSize && !TryFillBuffer())
                throw new EndOfStreamException();
        }

        private void FillBuffer() => EnsureFilled();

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

            if (count >= _windowCapacity)
            {
                var position = _bufferStart + _bufferPos;
                _data.Position = position;
                var direct = (int)_data.Read(buffer, (uint)offset, (uint)count);
                _bufferStart = position + direct;
                _bufferPos = 0;
                _bufferSize = 0;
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

        /// <summary>
        /// True while the window holds an unread byte; refills when it is empty, and gives up at end of file.
        /// <para>
        /// The loop in <see cref="Read"/> relies on the returned window being non-empty, which is what keeps
        /// <c>toCopy</c> at one byte or more and therefore keeps the loop making progress. A "true but empty" answer
        /// here would spin forever.
        /// </para>
        /// </summary>
        private bool EnsureWindow() => _bufferPos < _bufferSize || TryFillBuffer();

        public byte ReadByte()
        {
            if (_bufferPos >= _bufferSize)
            {
                FillBuffer();
            }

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

        public short ReadInt16()
        {
            if (BufferRemaining >= 2)
            {
                var span = _window.Span.Slice((int)_bufferPos, 2);
                _bufferPos += 2;

                return Endian == Endianness.BigEndian
                    ? BinaryPrimitives.ReadInt16BigEndian(span)
                    : BinaryPrimitives.ReadInt16LittleEndian(span);
            }

            Span<byte> tmp = stackalloc byte[2];
            ((IReader)this).ReadExactly(tmp);
            return Endian == Endianness.BigEndian
                ? BinaryPrimitives.ReadInt16BigEndian(tmp)
                : BinaryPrimitives.ReadInt16LittleEndian(tmp);
        }

        public ushort ReadUInt16()
        {
            if (BufferRemaining >= 2)
            {
                var span = _window.Span.Slice((int)_bufferPos, 2);
                _bufferPos += 2;

                return Endian == Endianness.BigEndian
                    ? BinaryPrimitives.ReadUInt16BigEndian(span)
                    : BinaryPrimitives.ReadUInt16LittleEndian(span);
            }

            Span<byte> tmp = stackalloc byte[2];
            ((IReader)this).ReadExactly(tmp);
            return Endian == Endianness.BigEndian
                ? BinaryPrimitives.ReadUInt16BigEndian(tmp)
                : BinaryPrimitives.ReadUInt16LittleEndian(tmp);
        }

        public int ReadInt32()
        {
            if (BufferRemaining >= 4)
            {
                var span = _window.Span.Slice((int)_bufferPos, 4);
                _bufferPos += 4;

                return Endian == Endianness.BigEndian
                    ? BinaryPrimitives.ReadInt32BigEndian(span)
                    : BinaryPrimitives.ReadInt32LittleEndian(span);
            }

            Span<byte> tmp = stackalloc byte[4];
            ((IReader)this).ReadExactly(tmp);
            return Endian == Endianness.BigEndian
                ? BinaryPrimitives.ReadInt32BigEndian(tmp)
                : BinaryPrimitives.ReadInt32LittleEndian(tmp);
        }

        public uint ReadUInt32()
        {
            if (BufferRemaining >= 4)
            {
                var span = _window.Span.Slice((int)_bufferPos, 4);
                _bufferPos += 4;

                return Endian == Endianness.BigEndian
                    ? BinaryPrimitives.ReadUInt32BigEndian(span)
                    : BinaryPrimitives.ReadUInt32LittleEndian(span);
            }

            Span<byte> tmp = stackalloc byte[4];
            ((IReader)this).ReadExactly(tmp);
            return Endian == Endianness.BigEndian
                ? BinaryPrimitives.ReadUInt32BigEndian(tmp)
                : BinaryPrimitives.ReadUInt32LittleEndian(tmp);
        }

        public long ReadInt64()
        {
            if (BufferRemaining >= 8)
            {
                var span = _window.Span.Slice((int)_bufferPos, 8);
                _bufferPos += 8;

                return Endian == Endianness.BigEndian
                    ? BinaryPrimitives.ReadInt64BigEndian(span)
                    : BinaryPrimitives.ReadInt64LittleEndian(span);
            }

            Span<byte> tmp = stackalloc byte[8];
            ((IReader)this).ReadExactly(tmp);
            return Endian == Endianness.BigEndian
                ? BinaryPrimitives.ReadInt64BigEndian(tmp)
                : BinaryPrimitives.ReadInt64LittleEndian(tmp);
        }

        public ulong ReadUInt64()
        {
            if (BufferRemaining >= 8)
            {
                var span = _window.Span.Slice((int)_bufferPos, 8);
                _bufferPos += 8;

                return Endian == Endianness.BigEndian
                    ? BinaryPrimitives.ReadUInt64BigEndian(span)
                    : BinaryPrimitives.ReadUInt64LittleEndian(span);
            }

            Span<byte> tmp = stackalloc byte[8];
            ((IReader)this).ReadExactly(tmp);
            return Endian == Endianness.BigEndian
                ? BinaryPrimitives.ReadUInt64BigEndian(tmp)
                : BinaryPrimitives.ReadUInt64LittleEndian(tmp);
        }

        public float ReadSingle()
        {
            if (BufferRemaining >= 4)
            {
                var span = _window.Span.Slice((int)_bufferPos, 4);
                _bufferPos += 4;

                #if NETSTANDARD2_1
                var intBits = Endian == Endianness.BigEndian
                    ? BinaryPrimitives.ReadInt32BigEndian(span)
                    : BinaryPrimitives.ReadInt32LittleEndian(span);
                return BitConverter.Int32BitsToSingle(intBits);
                #else
                return Endian == Endianness.BigEndian
                    ? BinaryPrimitives.ReadSingleBigEndian(span)
                    : BinaryPrimitives.ReadSingleLittleEndian(span);
                #endif
            }

            Span<byte> tmp = stackalloc byte[4];
            ((IReader)this).ReadExactly(tmp);
            #if NETSTANDARD2_1
            var tmpBits = Endian == Endianness.BigEndian
                ? BinaryPrimitives.ReadInt32BigEndian(tmp)
                : BinaryPrimitives.ReadInt32LittleEndian(tmp);
            return BitConverter.Int32BitsToSingle(tmpBits);
            #else
            return Endian == Endianness.BigEndian
                ? BinaryPrimitives.ReadSingleBigEndian(tmp)
                : BinaryPrimitives.ReadSingleLittleEndian(tmp);
            #endif
        }

        public double ReadDouble()
        {
            if (BufferRemaining >= 8)
            {
                var span = _window.Span.Slice((int)_bufferPos, 8);
                _bufferPos += 8;

                #if NETSTANDARD2_1
                var intBits = Endian == Endianness.BigEndian
                    ? BinaryPrimitives.ReadInt64BigEndian(span)
                    : BinaryPrimitives.ReadInt64LittleEndian(span);
                return BitConverter.Int64BitsToDouble(intBits);
                #else
                return Endian == Endianness.BigEndian
                    ? BinaryPrimitives.ReadDoubleBigEndian(span)
                    : BinaryPrimitives.ReadDoubleLittleEndian(span);
                #endif
            }

            Span<byte> tmp = stackalloc byte[8];
            ((IReader)this).ReadExactly(tmp);
            #if NETSTANDARD2_1
            var tmpBits = Endian == Endianness.BigEndian
                ? BinaryPrimitives.ReadInt64BigEndian(tmp)
                : BinaryPrimitives.ReadInt64LittleEndian(tmp);
            return BitConverter.Int64BitsToDouble(tmpBits);
            #else
            return Endian == Endianness.BigEndian
                ? BinaryPrimitives.ReadDoubleBigEndian(tmp)
                : BinaryPrimitives.ReadDoubleLittleEndian(tmp);
            #endif
        }

        public bool TryReadNullTerminatedString([NotNullWhen(true)] out string? result, int maxlength = int.MaxValue)
        {
            result = null;
            int scanned = 0;
            
            if (BufferRemaining == 0)
                FillBuffer();
            
            int scanLen = Math.Min(maxlength, (int)BufferRemaining);
            if (scanLen == 0)
                return false;
            
            var span = _window.Span.Slice((int)_bufferPos, scanLen);
            int nullIndex = span.IndexOf((byte)0);
            
            if (nullIndex >= 0)
            {
                result = Encoding.UTF8.GetString(span.Slice(0, nullIndex));
                _bufferPos += (uint)(nullIndex + 1);
                return true;
            }
            
            return TryReadNullTerminatedStringSlow(span, maxlength, scanned, out result);
        }

        private bool TryReadNullTerminatedStringSlow(ReadOnlySpan<byte> firstSegment, int maxlength, int scanned,
            [NotNullWhen(true)] out string? result)
        {
            result = null;
            using var ms = new MemoryStream(firstSegment.Length * 2);
            ms.Write(firstSegment);
            _bufferPos += (uint)firstSegment.Length;
            scanned += firstSegment.Length;
            
            while (scanned < maxlength)
            {
                if (BufferRemaining == 0)
                    FillBuffer();
                
                int scanLen = Math.Min(maxlength - scanned, (int)BufferRemaining);
                if (scanLen == 0)
                    return false;
                
                var span = _window.Span.Slice((int)_bufferPos, scanLen);
                int nullIndex = span.IndexOf((byte)0);
                
                if (nullIndex >= 0)
                {
                    ms.Write(span.Slice(0, nullIndex));
                    _bufferPos += (uint)(nullIndex + 1);
                    result = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
                    return true;
                }
                
                ms.Write(span);
                _bufferPos += (uint)scanLen;
                scanned += scanLen;
            }

            return false;
        }

        # endregion
    }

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
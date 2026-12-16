using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;

namespace UnityAsset.NET.IO.Reader
{
    /// <summary>Reads directly from memory. Supplying an array or memory region does not copy it.</summary>
    public class MemoryReader : IReader
    {
        private readonly Memory<byte> _data;
        private int _position;

        public MemoryReader(byte[] data, int position = 0, Endianness endian = Endianness.BigEndian)
            : this(data.AsMemory(), position, endian) { }

        public MemoryReader(Memory<byte> data, int position = 0, Endianness endian = Endianness.BigEndian)
        {
            if ((uint)position > (uint)data.Length)
                throw new ArgumentOutOfRangeException(nameof(position));
            _data = data;
            _position = position;
            Endian = endian;
        }

        /// <summary>Allocates a zero-filled region that can be initialized through <see cref="AsWritableSpan"/>.</summary>
        public MemoryReader(int length = 0, Endianness endian = Endianness.BigEndian)
        {
            _data = new byte[length];
            _position = 0;
            Endian = endian;
        }

        /// <summary>Views the entire region without moving the cursor.</summary>
        public ReadOnlySpan<byte> AsReadOnlySpan => _data.Span;

        # region ISeek

        /// <inheritdoc/>
        public long Position
        {
            get => _position;
            set
            {
                if (value < 0 || value > _data.Length)
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        $"Position {value} is outside a {_data.Length}-byte reader.");

                _position = (int)value;
            }
        }

        public long Length => _data.Length;

        # endregion

        # region IReader

        public Endianness Endian { get; set; }

        public int Read(Span<byte> buffer, int offset, int count)
        {
            IReader.ValidCount(buffer.Length, offset, count, nameof(offset), nameof(count));

            var bytesToRead = Math.Min(count, Math.Max(0, _data.Length - _position));
            if (bytesToRead == 0)
                return 0;

            ReadSpan(bytesToRead).CopyTo(buffer.Slice(offset, bytesToRead));
            return bytesToRead;
        }

        public byte ReadByte()
        {
            if (_position >= _data.Length)
                throw new EndOfStreamException();
            return _data.Span[_position++];
        }

        public byte[] ReadBytes(int count) => ReadSpan(count).ToArray();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ReadOnlySpan<byte> ReadSpan(int count)
        {
            if (count < 0)
                throw new ArgumentOutOfRangeException(nameof(count));
            if (count > _data.Length - _position)
                throw new EndOfStreamException();

            var span = _data.Span.Slice(_position, count);
            _position += count;
            return span;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public short ReadInt16()
        {
            var bytes = ReadSpan(sizeof(short));
            return Endian == Endianness.BigEndian
                ? BinaryPrimitives.ReadInt16BigEndian(bytes)
                : BinaryPrimitives.ReadInt16LittleEndian(bytes);
        }

        public ushort ReadUInt16() => unchecked((ushort)ReadInt16());

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int ReadInt32()
        {
            var bytes = ReadSpan(sizeof(int));
            return Endian == Endianness.BigEndian
                ? BinaryPrimitives.ReadInt32BigEndian(bytes)
                : BinaryPrimitives.ReadInt32LittleEndian(bytes);
        }

        public uint ReadUInt32() => unchecked((uint)ReadInt32());

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public long ReadInt64()
        {
            var bytes = ReadSpan(sizeof(long));
            return Endian == Endianness.BigEndian
                ? BinaryPrimitives.ReadInt64BigEndian(bytes)
                : BinaryPrimitives.ReadInt64LittleEndian(bytes);
        }

        public ulong ReadUInt64() => unchecked((ulong)ReadInt64());

        public float ReadSingle() => BitConverter.Int32BitsToSingle(ReadInt32());

        public double ReadDouble() => BitConverter.Int64BitsToDouble(ReadInt64());

        public bool TryReadNullTerminatedString([NotNullWhen(true)] out string? result, int maxlength = int.MaxValue)
        {
            if (maxlength < 0)
                throw new ArgumentOutOfRangeException(nameof(maxlength));
            result = null;
            var span = _data.Span.Slice(_position, Math.Min(_data.Length - _position, maxlength));
            var nullTerminator = span.IndexOf((byte)0);
            if (nullTerminator < 0)
                return false;
            var strBytes = span.Slice(0, nullTerminator);
            _position += nullTerminator + 1;
            result = Encoding.UTF8.GetString(strBytes);
            return true;
        }

        # endregion

        /// <summary>Views the entire writable region, including bytes before the cursor.</summary>
        public Span<byte> AsWritableSpan => _data.Span;
    }

    /// <summary>
    /// Creates independent cursors over the supplied memory without copying it.
    /// </summary>
    public class MemoryReaderProvider : IReaderProvider
    {
        private readonly Memory<byte> _data;

        public MemoryReaderProvider(byte[] data)
        {
            _data = new Memory<byte>(data);
        }

        public MemoryReaderProvider(Memory<byte> data)
        {
            _data = data;
        }

        public IReader CreateReader(Endianness endian = Endianness.BigEndian) => new MemoryReader(_data, 0, endian);
    }
}
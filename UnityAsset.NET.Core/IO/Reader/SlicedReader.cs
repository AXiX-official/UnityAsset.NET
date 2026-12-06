using System.Diagnostics.CodeAnalysis;

namespace UnityAsset.NET.IO.Reader
{
    public class SlicedReader : IReader
    {
        protected readonly IReader BaseReader;
        private readonly ulong _offset;

        public static EndOfStreamException BeyondSlice(string what, long position, long length) =>
            new($"Trying to read beyond slice range: {what} at offset {position} of a {length}-byte slice.");

        # region ISeek

        /// <summary>
        /// The cursor relative to the start of the slice, kept inside <c>[0, Length]</c>. The slice's own <c>Length</c> is
        /// the boundary rather than the base reader's: a position past the slice has no bytes to read even though the
        /// file below continues.
        /// </summary>
        public long Position
        {
            get => BaseReader.Position - (long)_offset;
            set
            {
                if (value < 0 || value > Length)
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        $"Position {value} is outside a {Length}-byte slice.");

                BaseReader.Position = (long)_offset + value;
            }
        }

        public long Length { get; }

        public Endianness Endian
        {
            get => BaseReader.Endian;
            set => BaseReader.Endian = value;
        }

        # endregion

        public int Read(Span<byte> buffer, int offset, int count)
        {
            IReader.ValidCount(buffer.Length, offset, count, nameof(offset), nameof(count));

            var bytesToRead = (int)Math.Min(count, Math.Max(0, Length - Position));
            if (bytesToRead == 0)
                return 0;

            return BaseReader.Read(buffer, offset, bytesToRead);
        }

        public byte ReadByte()
        {
            if (Position == Length)
                throw BeyondSlice("a byte", Position, Length);
            return BaseReader.ReadByte();
        }

        public byte[] ReadBytes(int count)
        {
            if (count < 0)
                throw new ArgumentOutOfRangeException(nameof(count), "Count must be non-negative.");
            if (count > Length - Position)
                throw BeyondSlice($"{count} bytes", Position, Length);
            return BaseReader.ReadBytes(count);
        }

        public ReadOnlySpan<byte> ReadSpan(int count)
        {
            if (count < 0)
                throw new ArgumentOutOfRangeException(nameof(count), "Count must be non-negative.");
            if (count > Length - Position)
                throw BeyondSlice($"{count} bytes", Position, Length);
            return BaseReader.ReadSpan(count);
        }

        public short ReadInt16()
        {
            if (2 > Length - Position)
                throw BeyondSlice("2 bytes", Position, Length);
            return BaseReader.ReadInt16();
        }

        public ushort ReadUInt16()
        {
            if (2 > Length - Position)
                throw BeyondSlice("2 bytes", Position, Length);
            return BaseReader.ReadUInt16();
        }

        public int ReadInt32()
        {
            if (4 > Length - Position)
                throw BeyondSlice("4 bytes", Position, Length);
            return BaseReader.ReadInt32();
        }

        public uint ReadUInt32()
        {
            if (4 > Length - Position)
                throw BeyondSlice("4 bytes", Position, Length);
            return BaseReader.ReadUInt32();
        }

        public long ReadInt64()
        {
            if (8 > Length - Position)
                throw BeyondSlice("8 bytes", Position, Length);
            return BaseReader.ReadInt64();
        }

        public ulong ReadUInt64()
        {
            if (8 > Length - Position)
                throw BeyondSlice("8 bytes", Position, Length);
            return BaseReader.ReadUInt64();
        }

        public float ReadSingle()
        {
            if (4 > Length - Position)
                throw BeyondSlice("4 bytes", Position, Length);
            return BaseReader.ReadSingle();
        }

        public double ReadDouble()
        {
            if (8 > Length - Position)
                throw BeyondSlice("8 bytes", Position, Length);
            return BaseReader.ReadDouble();
        }

        public bool TryReadNullTerminatedString([NotNullWhen(true)] out string? result, int maxlength = int.MaxValue)
        {
            return BaseReader.TryReadNullTerminatedString(out result, (int)Math.Min(maxlength, Length - Position));
        }

        public SlicedReader(IReaderProvider readerProvider, ulong start, ulong length,
            Endianness endian = Endianness.BigEndian)
            : this(readerProvider.CreateReader(endian), start, length) { }

        /// <summary>A bounded view using an existing reader's cursor and byte order.</summary>
        public SlicedReader(IReader reader, ulong start, ulong length)
        {
            if (start > long.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(start));
            if (length > long.MaxValue - start)
                throw new ArgumentOutOfRangeException(nameof(length));
            BaseReader = reader;
            _offset = start;
            Length = (long)length;
            if (start > (ulong)BaseReader.Length || length > (ulong)BaseReader.Length - start)
                throw new ArgumentOutOfRangeException(nameof(length),
                    $"Slice [{start}, {start + length}) does not fit in a reader of length {BaseReader.Length}.");
            // An asset view can lie inside a stored bundle view and a serialized-file view.
            // Bound the one underlying read-ahead window by the smallest of those lengths.
            var underlying = BaseReader;
            while (underlying is SlicedReader slice)
                underlying = slice.BaseReader;
            if (underlying is CustomFileReader fileReader)
                fileReader.LimitWindowSize(length);
            BaseReader.Position = (long)_offset;
        }
    }

    public class SlicedReaderProvider : IReaderProvider, IReaderRangeProvider
    {
        public readonly IReaderProvider BaseReaderProvider;
        public readonly ulong Offset;
        public readonly ulong Length;

        public SlicedReaderProvider(IReaderProvider readerProvider, ulong offset, ulong length)
        {
            if (offset > long.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(offset));
            if (length > long.MaxValue - offset)
                throw new ArgumentOutOfRangeException(nameof(length));
            BaseReaderProvider = readerProvider ?? throw new ArgumentNullException(nameof(readerProvider));
            Offset = offset;
            Length = length;
        }

        public IReader CreateReader(Endianness endian = Endianness.BigEndian) => new SlicedReader(BaseReaderProvider, Offset, Length, endian);

        public bool TryGetReadRange(ulong offset, ulong length, out ReaderRange range)
        {
            range = default;
            return offset <= Length && length <= Length - offset &&
                   BaseReaderProvider is IReaderRangeProvider source &&
                   source.TryGetReadRange(Offset + offset, length, out range);
        }
    }
}

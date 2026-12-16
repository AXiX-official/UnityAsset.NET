using System.Diagnostics.CodeAnalysis;

namespace UnityAsset.NET.IO.Reader
{
    /// <summary>
    /// An independent cursor over a bounded source range. Positions are relative to its start.
    /// </summary>
    public class SlicedReader : IReader
    {
        protected readonly IReader BaseReader;
        private readonly ulong _offset;

        public static EndOfStreamException BeyondSlice(string what, long position, long length) =>
            new($"Trying to read beyond slice range: {what} at offset {position} of a {length}-byte slice.");

        # region ISeek

        /// <summary>Position relative to the slice start. The slice end is valid even when the source continues.</summary>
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
        
        # endregion

        #region IReader
        
        public Endianness Endian
        {
            get => BaseReader.Endian;
            set => BaseReader.Endian = value;
        }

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
            var limit = (int)Math.Min(maxlength, Length - Position);
            return BaseReader.TryReadNullTerminatedString(out result, limit);
        }

        #endregion
        
        /// <summary>
        /// Opens an independent cursor over <paramref name="length"/> bytes starting at
        /// <paramref name="start"/> in the provider's logical content. Position is relative to the slice.
        /// </summary>
        public SlicedReader(IReaderProvider readerProvider, ulong start, ulong length,
            Endianness endian = Endianness.BigEndian)
            : this(readerProvider.CreateReader(endian), start, length) { }

        // Only transfer a freshly opened cursor. Position and Endian delegate to it, so retaining
        // another user of this cursor would let that user move the slice outside its bounds.
        internal SlicedReader(IReader reader, ulong start, ulong length)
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
            var underlying = BaseReader;
            while (underlying is SlicedReader slice)
                underlying = slice.BaseReader;
            if (underlying is CustomFileReader fileReader)
                fileReader.LimitWindowSize(length);
            BaseReader.Position = (long)_offset;
        }
    }

    /// <summary>
    /// Opens independent slices of the same range. The source length is checked when opening a reader.
    /// </summary>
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
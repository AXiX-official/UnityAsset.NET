using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;
using UnityAsset.NET.BundleFiles;
using UnityAsset.NET.Extensions;

namespace UnityAsset.NET.IO.Reader
{

#if NETSTANDARD2_1
    public struct BlockInfo
    {
        public readonly uint UncompressedSize;
        public readonly uint CompressedSize;
        public readonly ulong CompressedOffset;
        public readonly ulong UncompressedOffset;
        public readonly CompressionType CompressionType;

        public BlockInfo(uint uncompressedSize, uint compressedSize, ulong compressedOffset, ulong uncompressedOffset, CompressionType compressionType)
        {
            UncompressedSize = uncompressedSize;
            CompressedSize = compressedSize;
            CompressedOffset = compressedOffset;
            UncompressedOffset = uncompressedOffset;
            CompressionType = compressionType;
        }
    }
#else
    public readonly record struct BlockInfo(
        uint UncompressedSize,
        uint CompressedSize,
        ulong CompressedOffset,
        ulong UncompressedOffset,
        CompressionType CompressionType);
#endif

    /// <summary>
    /// Opens cursors in uncompressed byte coordinates. A fully stored layout may open a direct slice.
    /// Registered blocks share cached bytes only within the same provider and cache context.
    /// </summary>
    public class BlockReaderProvider : IReaderProvider, IReaderRangeProvider
    {
        // for none compressed block
        private readonly bool _allStored;
        public IReadOnlyList<BlockInfo> Blocks { get; }
        public IReaderProvider Source { get; }
        public long Length { get; }
        internal UnityCN? UnityCnInfo { get; }
        internal BlockCacheContext Context { get; }

        public BlockReaderProvider(StorageBlockInfo[] blocks, IReaderProvider source,
            UnityCN? unityCnInfo = null, BlockCacheContext? context = null)
        {
            Source = source;
            var layout = new BlockInfo[blocks.Length];
            _allStored = true;
            ulong currentOffset = 0;
            ulong uncompressedOffset = 0;
            foreach (var (block, i) in blocks.WithIndex())
            {
                if (block.CompressedSize > int.MaxValue || block.UncompressedSize > int.MaxValue)
                    throw new ArgumentOutOfRangeException(nameof(blocks), "A block must fit in a managed byte buffer.");
                var compressionType = (CompressionType)(block.Flags & StorageBlockFlags.CompressionTypeMask);
                if (compressionType == CompressionType.None && block.CompressedSize != block.UncompressedSize)
                    throw new InvalidDataException(
                        $"Stored block {i} declares {block.CompressedSize} input bytes and {block.UncompressedSize} output bytes.");
                if (compressionType != CompressionType.None)
                    _allStored = false;
                layout[i] = new BlockInfo(
                    block.UncompressedSize,
                    block.CompressedSize,
                    currentOffset,
                    uncompressedOffset,
                    compressionType
                );
                currentOffset = checked(currentOffset + block.CompressedSize);
                uncompressedOffset = checked(uncompressedOffset + block.UncompressedSize);
            }

            if (currentOffset > long.MaxValue || uncompressedOffset > long.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(blocks), "The block layout exceeds the addressable file length.");
            Blocks = Array.AsReadOnly(layout);
            Length = (long)uncompressedOffset;
            UnityCnInfo = unityCnInfo;
            Context = context ?? BlockCacheContext.Shared;
        }

        public IReader CreateReader(Endianness endian = Endianness.BigEndian)
        {
            if (!_allStored)
                return new BlockReader(this, endian);

            var source = Source.CreateReader(endian);
            if (Length <= source.Length)
                return new SlicedReader(source, 0, (ulong)Length);
            
            return new BlockReader(this, endian, source);
        }
        
        public bool TryGetReadRange(ulong offset, ulong length, out ReaderRange range)
        {
            range = default;
            if (offset > (ulong)Length || length > (ulong)Length - offset)
                return false;
            range = new ReaderRange(this, offset, length);
            return true;
        }

        /// <summary>Indices of blocks intersecting a valid, nonempty range in this provider's output.</summary>
        public IEnumerable<int> GetBlockIndices(ulong offset, ulong length)
        {
            if (!TryGetReadRange(offset, length, out _) || length == 0)
                yield break;
            var index = BlockReader.FindBlockIndex(Blocks, offset);
            if (index < 0)
                yield break;
            var end = offset + length;
            for (; index < Blocks.Count && Blocks[index].UncompressedOffset < end; index++)
                if (Blocks[index].UncompressedSize != 0)
                    yield return index;
        }
    }

    /// <summary>
    /// Reads a logical stream of uncompressed bytes. Blocks are loaded on demand.
    /// Use <see cref="BlockReaderProvider.CreateReader"/> to allow direct reads of fully stored data.
    /// </summary>
    public class BlockReader : IBufferedReader
    {
        public BlockReaderProvider Provider { get; }
        public IReadOnlyList<BlockInfo> Blocks => Provider.Blocks;
        private readonly IReader _source;
        private byte[] _buffer = Array.Empty<byte>();
        private ulong _posOffset;
        private ulong _bufferSize;
        private readonly UnityCN? _unityCnInfo;

        private ulong BufferPos => (ulong)Position - _posOffset;
        private ulong BufferRemaining => _bufferSize - BufferPos;

        private readonly BlockCacheContext _context;

        public BlockReader(BlockReaderProvider provider, Endianness endian = Endianness.BigEndian)
            : this(provider, endian, provider.Source.CreateReader()) { }

        internal BlockReader(BlockReaderProvider provider, Endianness endian, IReader source)
        {
            Provider = provider;
            _source = source;
            Length = provider.Length;
            _unityCnInfo = provider.UnityCnInfo;
            _context = provider.Context;
            Endian = endian;
        }

        #region ISeek

        private long _position;

        /// <summary>Byte position in the uncompressed stream, including the end position.</summary>
        public long Position
        {
            get => _position;
            set
            {
                if (value < 0 || value > Length)
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        $"Position {value} is outside a {Length}-byte block reader.");

                _position = value;
            }
        }

        public long Length { get; }

        #endregion

        public static int FindBlockIndex(IReadOnlyList<BlockInfo> blocks, ulong position)
        {
            int low = 0;
            int high = blocks.Count - 1;
            int blockIndex = -1;

            while (low <= high)
            {
                int mid = low + (high - low) / 2;
                var block = blocks[mid];
                if (position >= block.UncompressedOffset &&
                    position < block.UncompressedOffset + block.UncompressedSize)
                {
                    blockIndex = mid;
                    break;
                }

                if (position < block.UncompressedOffset)
                {
                    high = mid - 1;
                }
                else
                {
                    low = mid + 1;
                }
            }

            return blockIndex;
        }

        private byte[] DecompressBlock(int index)
        {
            var block = Blocks[index];
            if (block.CompressedOffset + block.CompressedSize > (ulong)_source.Length)
                throw new EndOfStreamException($"Block {index} extends beyond the source.");
            _source.Position = (long)block.CompressedOffset;

            var compressedBuffer = ArrayPool<byte>.Shared.Rent((int)block.CompressedSize);
            var compressedSpan = compressedBuffer.AsSpan(0, (int)block.CompressedSize);
            try
            {
                _source.ReadExactly(compressedSpan);
                // Readers and ReadSpan callers may retain this array after cache eviction. It must not be returned
                // to a pool while those references are alive; ordinary managed ownership gives that guarantee.
                var uncompressedBuffer = new byte[(int)block.UncompressedSize];
                var uncompressedSpan = uncompressedBuffer.AsSpan(0, (int)block.UncompressedSize);
                if (_unityCnInfo != null && (block.CompressionType == CompressionType.Lz4 ||
                                             block.CompressionType == CompressionType.Lz4HC))
                {
                    _unityCnInfo.DecryptAndDecompress(compressedSpan, uncompressedSpan, index);
                }
                else
                {
                    Compression.DecompressToBytes(compressedBuffer, 0, (int)block.CompressedSize,
                        uncompressedBuffer, 0, (int)block.UncompressedSize, block.CompressionType);
                }

                return uncompressedBuffer;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(compressedBuffer);
            }
        }

        private void EnsureBlockLoaded(long position)
        {
            if ((ulong)position < _posOffset || (ulong)position >= _posOffset + _bufferSize)
                LoadBlock(position);
        }

        private void LoadBlock(long position)
        {
            var index = FindBlockIndex(Blocks, (ulong)position);
            if (index < 0)
                throw new EndOfStreamException(
                    $"Position {position} is not covered by the {Blocks.Count} blocks of this reader " +
                    $"(total uncompressed length {Length}).");

            var block = Blocks[index];
            var key = new BlockCacheKey(Provider, index);
            _buffer = _context.AssetToBlockCache.ContainsKey(key)
                ? GetCachedBlock(key, block.UncompressedSize)
                : DecompressBlock(index);
            _bufferSize = block.UncompressedSize;
            _posOffset = block.UncompressedOffset;
        }

        // Keep the factory's closure off the paths for a resident block and an uncached load.
        private byte[] GetCachedBlock(BlockCacheKey key, uint size) =>
            _context.Cache.GetOrCreate(key, () => DecompressBlock(key.BlockIndex), size);

        # region IReader

        public Endianness Endian { get; set; }

        public int Read(Span<byte> buffer, int offset, int count)
        {
            IReader.ValidCount(buffer.Length, offset, count, nameof(offset), nameof(count));
            if (count == 0)
                return 0;

            var written = 0;
            while (written < count && Position < Length)
            {
                // The provider lays out contiguous blocks. Only a change of block needs a lookup.
                EnsureBlockLoaded(Position);
                var toCopy = Math.Min(count - written, (int)BufferRemaining);
                _buffer.AsSpan((int)BufferPos, toCopy).CopyTo(buffer.Slice(offset + written, toCopy));
                Position += (uint)toCopy;
                written += toCopy;
            }

            return written;
        }

        public byte ReadByte()
        {
            if (Position >= Length)
                throw new EndOfStreamException();

            EnsureBlockLoaded(Position);
            var ret = _buffer[BufferPos];
            Position++;
            return ret;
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

        /// <summary>
        /// Borrows a view for a range inside one decompressed block. Spanning multiple blocks requires a copy.
        /// </summary>
        public ReadOnlySpan<byte> ReadSpan(int count)
        {
            if (count < 0)
                throw new ArgumentOutOfRangeException(nameof(count), "Count must be non-negative.");
            if (count > ((IReader)this).Remaining)
                throw new EndOfStreamException();
            if (count == 0)
                return ReadOnlySpan<byte>.Empty;

            EnsureBlockLoaded(Position);
            if ((ulong)count <= BufferRemaining)
            {
                var span = _buffer.AsSpan((int)BufferPos, count);
                Position += count;
                return span;
            }

            return ReadBytes(count);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public short ReadInt16()
        {
            EnsureBlockLoaded(Position);
            if (BufferRemaining < 2)
                return ReadAcrossBuffers.ReadInt16(this);

            var span = _buffer.AsSpan((int)BufferPos, 2);
            Position += 2;
            return Endian == Endianness.BigEndian
                ? BinaryPrimitives.ReadInt16BigEndian(span)
                : BinaryPrimitives.ReadInt16LittleEndian(span);
        }

        public ushort ReadUInt16() => unchecked((ushort)ReadInt16());

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int ReadInt32()
        {
            EnsureBlockLoaded(Position);
            if (BufferRemaining < 4)
                return ReadAcrossBuffers.ReadInt32(this);

            var span = _buffer.AsSpan((int)BufferPos, 4);
            Position += 4;
            return Endian == Endianness.BigEndian
                ? BinaryPrimitives.ReadInt32BigEndian(span)
                : BinaryPrimitives.ReadInt32LittleEndian(span);
        }

        public uint ReadUInt32() => unchecked((uint)ReadInt32());

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public long ReadInt64()
        {
            EnsureBlockLoaded(Position);
            if (BufferRemaining < 8)
                return ReadAcrossBuffers.ReadInt64(this);

            var span = _buffer.AsSpan((int)BufferPos, 8);
            Position += 8;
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
            if (maxlength == 0 || Position == Length)
                return false;

            var span = PeekBuffer(maxlength);
            var end = span.IndexOf((byte)0);
            if (end < 0)
                return ReadAcrossBuffers.TryReadStringContinuation(this, span, maxlength, out result);

            result = Encoding.UTF8.GetString(span[..end]);
            Position += end + 1;
            return true;
        }

        ReadOnlySpan<byte> IBufferedReader.PeekBuffer(int limit) => PeekBuffer(limit);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ReadOnlySpan<byte> PeekBuffer(int limit)
        {
            EnsureBlockLoaded(Position);
            return _buffer.AsSpan((int)BufferPos, Math.Min(limit, (int)BufferRemaining));
        }

        #endregion
    }
}
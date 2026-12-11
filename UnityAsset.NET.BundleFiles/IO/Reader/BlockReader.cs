using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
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
                if (compressionType != CompressionType.None || block.CompressedSize != block.UncompressedSize)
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

    public class BlockReader : IReader
    {
        public BlockReaderProvider Provider { get; }
        public IReadOnlyList<BlockInfo> Blocks => Provider.Blocks;
        private readonly IReader _source;
        private byte[] _buffer = Array.Empty<byte>();
        private ulong _posOffset;
        private ulong _bufferSize;
        private int _currentBlockIndex = -1;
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

        /// <summary>
        /// The cursor in the decompressed stream, kept inside <c>[0, Length]</c>. Without the check a position past the
        /// last block reached <see cref="EnsureBlockLoaded"/> and came back as an <c>ArgumentOutOfRangeException</c>
        /// naming a parameter the caller never passed.
        /// </summary>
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
            var blockIndex = _currentBlockIndex;
            if (_currentBlockIndex == -1 || (ulong)position < _posOffset || (ulong)position >= _posOffset + _bufferSize)
            {
                blockIndex = FindBlockIndex(Blocks, (ulong)position);
                if (blockIndex == -1)
                {
                    // The position is inside the layout (the setter guarantees it) but the blocks do not cover it, which
                    // means the layout itself is short. Reported as "no data here" with the numbers, not as a bad
                    // argument: `position` is not a parameter the caller passed.
                    throw new EndOfStreamException(
                        $"Position {position} is not covered by the {Blocks.Count} blocks of this reader " +
                        $"(total uncompressed length {Length}).");
                }
            }

            if (blockIndex != _currentBlockIndex)
            {
                var block = Blocks[blockIndex];
                var key = new BlockCacheKey(Provider, blockIndex);

                _buffer = _context.AssetToBlockCache.ContainsKey(key)
                    ? _context.Cache.GetOrCreate(
                        key: key,
                        factory: () => DecompressBlock(blockIndex),
                        size: block.UncompressedSize
                    )
                    : DecompressBlock(blockIndex);
                _currentBlockIndex = blockIndex;
                _bufferSize = block.UncompressedSize;
                _posOffset = block.UncompressedOffset;
            }
        }

        # region IReader

        public Endianness Endian { get; set; }

        public int Read(Span<byte> buffer, int offset, int count)
        {
            IReader.ValidCount(buffer.Length, offset, count, nameof(offset), nameof(count));
            if (count == 0)
                return 0;

            var end = offset + count;
            var written = 0;
            while (offset + written < end)
            {
                if (Position < 0 || (ulong)Position >= (ulong)Length)
                    break;
                if (FindBlockIndex(Blocks, (ulong)Position) < 0)
                    break;

                EnsureBlockLoaded(Position);

                var toCopy = Math.Min(end - (offset + written), (int)BufferRemaining);
                if (toCopy <= 0)
                    break;

                _buffer.AsSpan((int)BufferPos, toCopy).CopyTo(buffer.Slice(offset + written, toCopy));
                Position += (uint)toCopy;
                written += toCopy;
            }

            return written;
        }

        public byte ReadByte()
        {
            // "No more data" is the truthful answer at the end of the last block, not a bad argument: the cursor is
            // always inside the block layout now, so reaching the end is the only way to get here. Without this guard the
            // lookup below fails and reports ArgumentOutOfRangeException("position"), a parameter the caller never passed.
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
        /// Hands back a view of the decompressed block instead of allocating and copying, which is what the default
        /// implementation does and what every block read used to pay. A range that runs past the end of the current
        /// block cannot be one contiguous view, so that case still falls back to a copy.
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

        public short ReadInt16()
        {
            EnsureBlockLoaded(Position);
            if (BufferRemaining >= 2)
            {
                var span = _buffer.AsSpan((int)BufferPos, 2);
                Position += 2;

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
            EnsureBlockLoaded(Position);
            if (BufferRemaining >= 2)
            {
                var span = _buffer.AsSpan((int)BufferPos, 2);
                Position += 2;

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
            EnsureBlockLoaded(Position);
            if (BufferRemaining >= 4)
            {
                var span = _buffer.AsSpan((int)BufferPos, 4);
                Position += 4;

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
            EnsureBlockLoaded(Position);
            if (BufferRemaining >= 4)
            {
                var span = _buffer.AsSpan((int)BufferPos, 4);
                Position += 4;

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
            EnsureBlockLoaded(Position);
            if (BufferRemaining >= 8)
            {
                var span = _buffer.AsSpan((int)BufferPos, 8);
                Position += 8;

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
            EnsureBlockLoaded(Position);
            if (BufferRemaining >= 8)
            {
                var span = _buffer.AsSpan((int)BufferPos, 8);
                Position += 8;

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
            EnsureBlockLoaded(Position);
            if (BufferRemaining >= 4)
            {
                var span = _buffer.AsSpan((int)BufferPos, 4);
                Position += 4;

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
            EnsureBlockLoaded(Position);
            if (BufferRemaining >= 8)
            {
                var span = _buffer.AsSpan((int)BufferPos, 8);
                Position += 8;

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
            EnsureBlockLoaded(Position);
            
            result = null;
            
            int scanned = 0;
            
            int scanLen = Math.Min(maxlength, (int)BufferRemaining);
            if (scanLen == 0)
                return false;
            
            var span = _buffer.AsSpan((int)BufferPos, scanLen);
            int nullIndex = span.IndexOf((byte)0);
            
            if (nullIndex >= 0)
            {
                result = Encoding.UTF8.GetString(span.Slice(0, nullIndex));
                Position += (uint)(nullIndex + 1);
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
            Position += (uint)firstSegment.Length;
            scanned += firstSegment.Length;
            
            while (scanned < maxlength)
            {
                if (BufferRemaining == 0)
                    EnsureBlockLoaded(Position);
                
                int scanLen = Math.Min(maxlength - scanned, (int)BufferRemaining);
                if (scanLen == 0)
                    return false;
                
                var span = _buffer.AsSpan((int)BufferPos, scanLen);
                int nullIndex = span.IndexOf((byte)0);
                
                if (nullIndex >= 0)
                {
                    ms.Write(span.Slice(0, nullIndex));
                    Position += (uint)(nullIndex + 1);
                    result = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
                    return true;
                }
                
                ms.Write(span);
                Position += (uint)scanLen;
                scanned += scanLen;
            }

            return false;
        }

        #endregion
    }
}
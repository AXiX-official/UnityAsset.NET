using System.Buffers;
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
                if (compressionType != CompressionType.None ||
                    (block.Offset.HasValue && i < blocks.Length - 1 && block.CompressedSize % 16 != 0))
                    _allStored = false;
                if (block.Offset.HasValue && block.Offset.Value != currentOffset)
                    throw new InvalidDataException($"Block {i} offset {block.Offset.Value} does not match {currentOffset}.");
                layout[i] = new BlockInfo(
                    block.UncompressedSize,
                    block.CompressedSize,
                    currentOffset,
                    uncompressedOffset,
                    compressionType
                );
                currentOffset = checked(currentOffset + block.CompressedSize);
                if (block.Offset.HasValue)
                    currentOffset = Align.AlignUp(currentOffset, 16);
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
    public class BlockReader : BufferedReader
    {
        public BlockReaderProvider Provider { get; }
        public IReadOnlyList<BlockInfo> Blocks => Provider.Blocks;
        private readonly IReader _source;
        private readonly UnityCN? _unityCnInfo;

        private readonly BlockCacheContext _context;

        // A seek away and back can still reuse the last decoded block.
        private int _residentIndex = -1;
        private byte[] _residentBytes = Array.Empty<byte>();

        public BlockReader(BlockReaderProvider provider, Endianness endian = Endianness.BigEndian)
            : this(provider, endian, provider.Source.CreateReader()) { }

        internal BlockReader(BlockReaderProvider provider, Endianness endian, IReader source) : base(endian)
        {
            Provider = provider;
            _source = source;
            Length = provider.Length;
            _unityCnInfo = provider.UnityCnInfo;
            _context = provider.Context;
        }

        public override long Length { get; }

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

        private protected override void LoadBuffer(long position)
        {
            var index = FindBlockIndex(Blocks, (ulong)position);
            if (index < 0)
                throw new EndOfStreamException(
                    $"Position {position} is not covered by the {Blocks.Count} blocks of this reader " +
                    $"(total uncompressed length {Length}).");

            var block = Blocks[index];
            if (index != _residentIndex)
            {
                var key = new BlockCacheKey(Provider, index);
                _residentBytes = _context.AssetToBlockCache.ContainsKey(key)
                    ? GetCachedBlock(key, block.UncompressedSize)
                    : DecompressBlock(index);
                _residentIndex = index;
            }
            SetBuffer((long)block.UncompressedOffset, _residentBytes);
        }

        // Keep the factory's closure off the paths for a resident block and an uncached load.
        private byte[] GetCachedBlock(BlockCacheKey key, uint size) =>
            _context.Cache.GetOrCreate(key, () => DecompressBlock(key.BlockIndex), size);
    }
}
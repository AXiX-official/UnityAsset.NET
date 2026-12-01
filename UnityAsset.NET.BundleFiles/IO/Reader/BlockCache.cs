using System.Runtime.CompilerServices;
using Microsoft.Extensions.Caching.Memory;

namespace UnityAsset.NET.IO.Reader
{
    public readonly struct BlockCacheKey : IEquatable<BlockCacheKey>
    {
        public readonly BlockReaderProvider Provider;
        public readonly int BlockIndex;

        public BlockCacheKey(BlockReaderProvider provider, int blockIndex)
        {
            Provider = provider;
            BlockIndex = blockIndex;
        }

        public override int GetHashCode() => HashCode.Combine(RuntimeHelpers.GetHashCode(Provider), BlockIndex);
        public bool Equals(BlockCacheKey other) => ReferenceEquals(Provider, other.Provider) && BlockIndex == other.BlockIndex;
        public override bool Equals(object? obj) => obj is BlockCacheKey other && Equals(other);
        public static bool operator ==(BlockCacheKey left, BlockCacheKey right) => left.Equals(right);
        public static bool operator !=(BlockCacheKey left, BlockCacheKey right) => !left.Equals(right);
    }

    public sealed class BlockCache
    {
#if NETSTANDARD2_1
        private readonly object _gate = new();
#else
        private readonly Lock _gate = new();
#endif
        private MemoryCache _cache;

        public BlockCache(long maxSize) => _cache = CreateCache(maxSize);

        private static MemoryCache CreateCache(long maxSize) => new(new MemoryCacheOptions
        {
            SizeLimit = maxSize,
            TrackStatistics = true
        });

        public byte[] GetOrCreate(BlockCacheKey key, Func<byte[]> factory, long size)
        {
            Lazy<byte[]> lazy;
            MemoryCache cache;
            lock (_gate)
            {
                cache = _cache;
                if (!cache.TryGetValue(key, out Lazy<byte[]>? existing))
                {
                    lazy = new Lazy<byte[]>(factory, LazyThreadSafetyMode.ExecutionAndPublication);
                    cache.Set(key, lazy, new MemoryCacheEntryOptions().SetSize(size));
                }
                else
                {
                    lazy = existing!;
                }
            }

            try
            {
                return lazy.Value;
            }
            catch
            {
                lock (_gate)
                {
                    // Reset or eviction may have replaced this entry while decoding was in progress.
                    if (ReferenceEquals(cache, _cache) &&
                        cache.TryGetValue(key, out Lazy<byte[]>? current) && ReferenceEquals(current, lazy))
                        cache.Remove(key);
                }
                throw;
            }
        }

        public void Remove(BlockCacheKey key)
        {
            lock (_gate)
                _cache.Remove(key);
        }

        public int Count
        {
            get { lock (_gate) return _cache.Count; }
        }

        public void Reset(long maxSize)
        {
            var replacement = CreateCache(maxSize);
            lock (_gate)
            {
                _cache.Dispose();
                _cache = replacement;
            }
        }

        public MemoryCacheStatistics? GetCurrentStatistics()
        {
            lock (_gate)
                return _cache.GetCurrentStatistics();
        }
    }
}
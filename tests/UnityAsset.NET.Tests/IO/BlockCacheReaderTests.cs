using UnityAsset.NET.IO;
using UnityAsset.NET.IO.Reader;
using Xunit;

namespace UnityAsset.NET.Tests;

public sealed class BlockCacheReaderTests
{
    private static BlockReaderProvider Registered(BlockCacheContext context, byte[] bytes)
    {
        var blocks = ReaderFactory.CompressedBlocks(bytes, context);
        for (int i = 0; i < blocks.Blocks.Count; i++)
            context.AssetToBlockCache[new BlockCacheKey(blocks, i)] = (0, 2, blocks.Blocks[i].UncompressedSize);
        return blocks;
    }

    [Fact]
    public void CacheKeys_SeparateProvidersAndOnlyAdmitRegisteredBlocks()
    {
        var context = new BlockCacheContext(1024);
        var left = Registered(context, [1, 2, 3, 4]);
        var right = Registered(context, [5, 6, 7, 8]);
        var uncached = ReaderFactory.CompressedBlocks([9, 10, 11, 12], context);

        Assert.Equal(0x01020304, left.CreateReader().ReadInt32());
        Assert.Equal(0x05060708, right.CreateReader().ReadInt32());
        Assert.Equal(0x090A0B0C, uncached.CreateReader().ReadInt32());
        Assert.Equal(2, context.Cache.Count);
        Assert.Equal(0x04030201, left.CreateReader(Endianness.LittleEndian).ReadInt32());
        Assert.Equal(2, context.Cache.Count);
    }

    [Fact]
    public void SeekAwayAndBack_WithoutReadingAnotherBlock_ReusesTheResidentBlock()
    {
        var context = new BlockCacheContext(1024);
        var blocks = Registered(context, ReaderFactory.Payload(12));
        var reader = blocks.CreateReader();
        Assert.Equal(0x0102, reader.ReadInt16());
        context.Cache.Remove(new BlockCacheKey(blocks, 0));

        reader.Position = 9;
        reader.Position = 1;

        Assert.Equal(0x0203, reader.ReadInt16());
        Assert.Equal(0, context.Cache.Count);
        Assert.Equal(0x04050607, reader.ReadInt32());
        Assert.Equal(7, reader.Position);
        Assert.Equal(1, context.Cache.Count);
    }

    [Fact]
    public void EvictionAndReset_PreserveAnotherReadersBorrowedViewAndCursor()
    {
        var context = new BlockCacheContext(1024);
        var blocks = Registered(context, ReaderFactory.Payload(12));
        var first = blocks.CreateReader();
        var second = blocks.CreateReader(Endianness.LittleEndian);
        var view = first.ReadSpan(3);

        context.Cache.Remove(new BlockCacheKey(blocks, 0));
        Assert.Equal(0x04030201, second.ReadInt32());
        context.Reset(512);
        Assert.Equal(0, context.Cache.Count);
        Assert.Equal(0x08070605, second.ReadInt32());

        Assert.Equal(new byte[] { 1, 2, 3 }, view.ToArray());
        Assert.Equal(3, first.Position);
        Assert.Equal(0x04050607, first.ReadInt32());
        Assert.Equal(8, second.Position);
    }

    [Fact]
    public async Task ConcurrentSlices_ShareDecodedBlocksWithoutSharingMutableState()
    {
        var context = new BlockCacheContext(1024);
        var blocks = Registered(context, ReaderFactory.Payload(12));
        var inner = new SlicedReaderProvider(new SlicedReaderProvider(blocks, 1, 10), 1, 8);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task Read(Endianness order, int expected)
        {
            await start.Task;
            var reader = inner.CreateReader(order);
            Assert.Equal(expected, reader.ReadInt32());
            Assert.Equal(4, reader.Position);
            Assert.Equal(new byte[] { 7, 8, 9, 10 }, reader.ReadSpan(4).ToArray());
        }

        var big = Read(Endianness.BigEndian, 0x03040506);
        var little = Read(Endianness.LittleEndian, 0x06050403);
        start.SetResult();
        await Task.WhenAll(big, little);
        Assert.Equal(3, context.Cache.Count);
    }

    [Fact]
    public void FailedFactory_DoesNotPoisonTheNextRead()
    {
        var context = new BlockCacheContext(1024);
        var blocks = Registered(context, [1, 2, 3, 4]);
        var key = new BlockCacheKey(blocks, 0);

        Assert.Throws<IOException>(() => context.Cache.GetOrCreate(key, () => throw new IOException(), 4));
        Assert.Equal(0, context.Cache.Count);
        Assert.Equal(0x01020304, blocks.CreateReader().ReadInt32());
    }

    [Fact]
    public void OldFactoryFailure_AfterResetCannotRemoveANewerEntry()
    {
        var context = new BlockCacheContext(1024);
        var blocks = Registered(context, [1, 2, 3, 4]);
        var key = new BlockCacheKey(blocks, 0);

        // Reproduce the ordering deterministically, with no timer or thread scheduling assumptions.
        byte[] OldFactory()
        {
            context.Reset(1024);
            Assert.Equal(0x01020304, blocks.CreateReader().ReadInt32());
            throw new IOException();
        }

        Assert.Throws<IOException>(() => context.Cache.GetOrCreate(key, OldFactory, 4));
        Assert.Equal(1, context.Cache.Count);
        Assert.Equal(0x01020304, blocks.CreateReader().ReadInt32());
    }
}

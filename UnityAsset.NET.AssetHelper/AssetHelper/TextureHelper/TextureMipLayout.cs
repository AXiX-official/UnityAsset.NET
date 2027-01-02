using UnityAsset.NET.Enums;

namespace UnityAsset.NET.AssetHelper.TextureHelper;

internal readonly record struct MipChainInfo(int MipCount, int FirstMipLevel);

internal static class TextureMipLayout
{
    private readonly record struct BlockLayout(int Width, int Height, int Bytes, int MinBlocksX = 1, int MinBlocksY = 1);

    public static bool IsCrunched(TextureFormat format) => format switch
    {
        TextureFormat.DXT1Crunched or
            TextureFormat.DXT5Crunched or
            TextureFormat.ETC_RGB4Crunched or
            TextureFormat.ETC2_RGBA8Crunched => true,
        _ => false
    };

    public static int GetMipCount(int width, int height)
    {
        if (width <= 0 || height <= 0)
            return 0;

        var count = 0;
        while (true)
        {
            count++;
            if (width == 1 && height == 1)
                return count;

            width = Math.Max(1, width >> 1);
            height = Math.Max(1, height >> 1);
        }
    }

    public static int GetMipWidth(int width, int mipLevel)
    {
        if (mipLevel < 0)
            throw new ArgumentOutOfRangeException(nameof(mipLevel), mipLevel, "Mip level must be non-negative.");
        if (width <= 0)
            return 0;
        return mipLevel >= 31 ? 1 : Math.Max(1, width >> mipLevel);
    }

    public static int GetMipHeight(int height, int mipLevel)
    {
        if (mipLevel < 0)
            throw new ArgumentOutOfRangeException(nameof(mipLevel), mipLevel, "Mip level must be non-negative.");
        if (height <= 0)
            return 0;
        return mipLevel >= 31 ? 1 : Math.Max(1, height >> mipLevel);
    }

    public static int GetMipDataSize(TextureFormat format, int width, int height, int mipLevel)
    {
        if (IsCrunched(format))
            throw new NotSupportedException("The raw size of a crunched mip is not described by the unpacked block layout.");

        if (mipLevel < 0)
            throw new ArgumentOutOfRangeException(nameof(mipLevel), mipLevel, "Mip level must be non-negative.");

        if (width <= 0 || height <= 0)
            return mipLevel == 0 ? 0 : throw new ArgumentOutOfRangeException(nameof(mipLevel), mipLevel, "The texture has no mip levels.");

        var mipCount = GetMipCount(width, height);
        if (mipLevel >= mipCount)
        {
            throw new ArgumentOutOfRangeException(nameof(mipLevel), mipLevel,
                $"The {width}x{height} texture has {mipCount} mip level(s).");
        }

        var mipWidth = GetMipWidth(width, mipLevel);
        var mipHeight = GetMipHeight(height, mipLevel);
        var block = GetBlockLayout(format);
        var blocksX = Math.Max(block.MinBlocksX, (mipWidth + block.Width - 1) / block.Width);
        var blocksY = Math.Max(block.MinBlocksY, (mipHeight + block.Height - 1) / block.Height);

        var size = (long)blocksX * blocksY * block.Bytes;
        if (size > int.MaxValue)
            throw new OverflowException($"The {mipWidth}x{mipHeight} {format} mip is too large to fit in a byte array.");

        return (int)size;
    }

    public static (int Offset, int Size) GetMipDataRange(TextureFormat format, int width, int height, int mipLevel)
    {
        if (IsCrunched(format))
            throw new NotSupportedException("A crunched texture is a single compressed container; use the crunch decoder to select a mip.");

        if (mipLevel < 0)
            throw new ArgumentOutOfRangeException(nameof(mipLevel), mipLevel, "Mip level must be non-negative.");

        if (width <= 0 || height <= 0)
            return (0, 0);

        var mipCount = GetMipCount(width, height);
        if (mipLevel >= mipCount)
        {
            throw new ArgumentOutOfRangeException(nameof(mipLevel), mipLevel,
                $"The {width}x{height} texture has {mipCount} mip level(s).");
        }

        long offset = 0;
        for (var level = 0; level < mipLevel; level++)
            offset += GetMipDataSize(format, width, height, level);

        var size = GetMipDataSize(format, width, height, mipLevel);
        if (offset > int.MaxValue)
            throw new OverflowException("The mip chain offset does not fit in an int.");

        return ((int)offset, size);
    }

    public static int GetChainDataSize(TextureFormat format, int width, int height, int mipCount)
    {
        if (IsCrunched(format))
            throw new NotSupportedException("The raw size of a crunched texture is stored in its crunch header.");

        if (mipCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(mipCount), mipCount, "Mip count must be positive.");

        if (width <= 0 || height <= 0)
            return 0;

        var maximumMipCount = GetMipCount(width, height);
        if (mipCount > maximumMipCount)
        {
            throw new ArgumentOutOfRangeException(nameof(mipCount), mipCount,
                $"The {width}x{height} texture has at most {maximumMipCount} mip level(s).");
        }

        long total = 0;
        for (var level = 0; level < mipCount; level++)
            total += GetMipDataSize(format, width, height, level);

        if (total > int.MaxValue)
            throw new OverflowException("The mip chain is too large to fit in a byte array.");

        return (int)total;
    }

    public static MipChainInfo ResolveMipChainInfo(TextureFormat format, int width, int height, int mipCount,
        int mipsStripped = 0, int? dataSize = null)
    {
        var maximum = GetMipCount(width, height);
        if (maximum == 0)
            return new MipChainInfo(0, 0);

        var stripped = Math.Max(0, mipsStripped);
        if (IsCrunched(format))
            dataSize = null;

        if (mipCount > 0)
        {
            if (stripped == 0)
                return new MipChainInfo(Math.Min(mipCount, maximum), 0);

            var candidates = new List<MipChainInfo>(4);
            foreach (var first in new[] { stripped, 0 })
            foreach (var count in new[] { mipCount - stripped, mipCount })
            {
                if (count > 0 && count <= maximum - first)
                    candidates.Add(new MipChainInfo(count, first));
            }

            if (dataSize is int size)
            {
                foreach (var candidate in candidates)
                {
                    var candidateWidth = GetMipWidth(width, candidate.FirstMipLevel);
                    var candidateHeight = GetMipHeight(height, candidate.FirstMipLevel);
                    if (GetChainDataSize(format, candidateWidth, candidateHeight, candidate.MipCount) == size)
                        return candidate;
                }
            }

            // Without a data size, the serialized dimensions may already be the
            // reduced dimensions. Only apply the strip offset when the mip count
            // is smaller than a full chain for those dimensions.
            if (mipCount <= maximum - stripped)
                return new MipChainInfo(mipCount, stripped);
            if (mipCount <= maximum)
                return new MipChainInfo(mipCount, 0);
            return new MipChainInfo(Math.Max(1, Math.Min(mipCount - stripped, maximum)), 0);
        }

        if (0 < stripped && stripped < maximum)
        {
            if (dataSize is int size)
            {
                var shiftedCount = maximum - stripped;
                var candidateWidth = GetMipWidth(width, stripped);
                var candidateHeight = GetMipHeight(height, stripped);
                if (GetChainDataSize(format, candidateWidth, candidateHeight, shiftedCount) == size)
                    return new MipChainInfo(shiftedCount, stripped);
                if (GetChainDataSize(format, width, height, maximum) == size)
                    return new MipChainInfo(maximum, 0);
            }

            // As above, prefer already-reduced dimensions when the data cannot
            // tell us which layout is stored.
            return new MipChainInfo(maximum, 0);
        }

        return new MipChainInfo(1, 0);
    }

    private static BlockLayout GetBlockLayout(TextureFormat format) => format switch
    {
        TextureFormat.Alpha8 or
            TextureFormat.R8 or
            TextureFormat.R8_SIGNED => new BlockLayout(1, 1, 1),

        TextureFormat.ARGB4444 or
            TextureFormat.RGB565 or
            TextureFormat.R16 or
            TextureFormat.RGBA4444 or
            TextureFormat.RHalf or
            TextureFormat.RG16 or
            TextureFormat.R16_SIGNED or
            TextureFormat.RG16_SIGNED => new BlockLayout(1, 1, 2),

        TextureFormat.RGB24 or
            TextureFormat.BGR24 or
            TextureFormat.RGB24_SIGNED => new BlockLayout(1, 1, 3),

        TextureFormat.RGBA32 or
            TextureFormat.ARGB32 or
            TextureFormat.BGRA32 or
            TextureFormat.RGHalf or
            TextureFormat.RFloat or
            TextureFormat.RGB9e5Float or
            TextureFormat.RG32 or
            TextureFormat.RGBA32_SIGNED or
            TextureFormat.RG32_SIGNED => new BlockLayout(1, 1, 4),

        TextureFormat.RGB48 or
            TextureFormat.RGB48_SIGNED => new BlockLayout(1, 1, 6),

        TextureFormat.RGBAHalf or
            TextureFormat.RGFloat or
            TextureFormat.RGBA64 or
            TextureFormat.RGBA64_SIGNED => new BlockLayout(1, 1, 8),

        TextureFormat.RGBFloat => new BlockLayout(1, 1, 12),

        TextureFormat.ARGBFloat or
            TextureFormat.RGBAFloat => new BlockLayout(1, 1, 16),

        // One packed Y0/U/Y1/V group covers two horizontal pixels.
        TextureFormat.YUY2 => new BlockLayout(2, 1, 4),

        TextureFormat.DXT1 or
            TextureFormat.BC4 or
            TextureFormat.ETC_RGB4 or
            TextureFormat.ATC_RGB4 or
            TextureFormat.EAC_R or
            TextureFormat.EAC_R_SIGNED or
            TextureFormat.ETC2_RGB4 or
            TextureFormat.ETC2_RGB4_PUNCHTHROUGH_ALPHA or
            TextureFormat.ETC_RGB4_3DS or
            TextureFormat.DXT1Crunched or
            TextureFormat.ETC_RGB4Crunched => new BlockLayout(4, 4, 8),

        TextureFormat.DXT3 or
            TextureFormat.DXT5 or
            TextureFormat.BC6H or
            TextureFormat.BC7 or
            TextureFormat.BC5 or
            TextureFormat.ATC_RGBA8 or
            TextureFormat.EAC_RG or
            TextureFormat.EAC_RG_SIGNED or
            TextureFormat.ETC2_RGBA8 or
            TextureFormat.ETC_RGBA8_3DS or
            TextureFormat.DXT5Crunched or
            TextureFormat.ETC2_RGBA8Crunched => new BlockLayout(4, 4, 16),

        // PVRTC needs at least 2x2 64-bit blocks even for a tiny mip.
        TextureFormat.PVRTC_RGB2 or
            TextureFormat.PVRTC_RGBA2 => new BlockLayout(8, 4, 8, 2, 2),

        TextureFormat.PVRTC_RGB4 or
            TextureFormat.PVRTC_RGBA4 => new BlockLayout(4, 4, 8, 2, 2),

        TextureFormat.ASTC_RGB_4x4 or
            TextureFormat.ASTC_RGBA_4x4 or
            TextureFormat.ASTC_HDR_4x4 => new BlockLayout(4, 4, 16),

        TextureFormat.ASTC_RGB_5x5 or
            TextureFormat.ASTC_RGBA_5x5 or
            TextureFormat.ASTC_HDR_5x5 => new BlockLayout(5, 5, 16),

        TextureFormat.ASTC_RGB_6x6 or
            TextureFormat.ASTC_RGBA_6x6 or
            TextureFormat.ASTC_HDR_6x6 => new BlockLayout(6, 6, 16),

        TextureFormat.ASTC_RGB_8x8 or
            TextureFormat.ASTC_RGBA_8x8 or
            TextureFormat.ASTC_HDR_8x8 => new BlockLayout(8, 8, 16),

        TextureFormat.ASTC_RGB_10x10 or
            TextureFormat.ASTC_RGBA_10x10 or
            TextureFormat.ASTC_HDR_10x10 => new BlockLayout(10, 10, 16),

        TextureFormat.ASTC_RGB_12x12 or
            TextureFormat.ASTC_RGBA_12x12 or
            TextureFormat.ASTC_HDR_12x12 => new BlockLayout(12, 12, 16),

        _ => throw new NotSupportedException($"Texture format {format} has no known mip block layout.")
    };
}
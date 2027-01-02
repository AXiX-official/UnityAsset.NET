using SkiaSharp;
using UnityAsset.NET.AssetHelper.AssetHelper.TextureHelper;
using UnityAsset.NET.Enums;
using UnityAsset.NET.FileSystem;
using UnityAsset.NET.Types.PreDefined.Interfaces;

namespace UnityAsset.NET.AssetHelper;

public static class AssetManagerExtension
{
    /// <summary>Decodes mip 0 of a texture to Bgra8888 bytes, reading only that level when the data is streamed.</summary>
    public static byte[] DecodeTexture2D(this IUnitySession session, ITexture2D tex, IVirtualFileInfo? src)
    {
        return DecodeTexture2DMip(session, tex, src, 0).Data;
    }

    /// <summary>Decodes one mip level of a texture to Bgra8888 bytes.</summary>
    public static byte[] DecodeTexture2D(this IUnitySession session, ITexture2D tex, IVirtualFileInfo? src, int mipLevel)
    {
        return DecodeTexture2DMip(session, tex, src, mipLevel).Data;
    }

    /// <summary>
    /// Decodes one mip level. <paramref name="mipLevel"/> indexes the stored mip chain; it defaults to the first
    /// stored mip. When <c>m_MipsStripped</c> is greater than zero, level 0 is the first stored mip rather than the
    /// original full-resolution mip.
    /// </summary>
    public static DecodedTextureMip DecodeTexture2DMip(this IUnitySession session, ITexture2D tex,
        IVirtualFileInfo? src, int mipLevel = 0)
    {
        if (mipLevel < 0)
            throw new ArgumentOutOfRangeException(nameof(mipLevel), mipLevel, "Mip level must be non-negative.");

        var chain = GetTextureMipChainInfo(tex);
        var mipCount = chain.MipCount;
        if (mipCount == 0)
        {
            if (mipLevel != 0)
                throw new ArgumentOutOfRangeException(nameof(mipLevel), mipLevel, "An empty texture only has mip level 0.");

            return new DecodedTextureMip(0, tex.m_Width, tex.m_Height, []);
        }

        if (mipLevel >= mipCount)
        {
            throw new ArgumentOutOfRangeException(nameof(mipLevel), mipLevel,
                $"Texture '{tex.m_Name}' has {mipCount} mip level(s).");
        }

        var chainWidth = TextureHelper.TextureMipLayout.GetMipWidth(tex.m_Width, chain.FirstMipLevel);
        var chainHeight = TextureHelper.TextureMipLayout.GetMipHeight(tex.m_Height, chain.FirstMipLevel);
        var levelWidth = TextureHelper.TextureMipLayout.GetMipWidth(chainWidth, mipLevel);
        var levelHeight = TextureHelper.TextureMipLayout.GetMipHeight(chainHeight, mipLevel);
        var format = (TextureFormat)tex.m_TextureFormat;
        var buildTarget = session.BuildTarget;

        if (TextureHelper.TextureMipLayout.IsCrunched(format))
        {
            var imageData = ReadAllTextureData(session, tex, src);
            var pixels = TextureHelper.TextureHelper.DecodeMip(imageData, chainWidth, chainHeight, format, mipLevel, buildTarget).Data;
            return new DecodedTextureMip(mipLevel, levelWidth, levelHeight, pixels);
        }

        var range = TextureHelper.TextureMipLayout.GetMipDataRange(format, chainWidth, chainHeight, mipLevel);
        var levelData = ReadTextureData(session, tex, src, range.Offset, range.Size);
        var decoded = TextureHelper.TextureHelper.Decode(levelData, levelWidth, levelHeight, format, buildTarget);
        return new DecodedTextureMip(mipLevel, levelWidth, levelHeight, decoded);
    }

    /// <summary>Decodes the full stored mip chain, largest stored level first. Stripped levels are not included.</summary>
    public static IReadOnlyList<DecodedTextureMip> DecodeTexture2DAllMips(this IUnitySession session, ITexture2D tex,
        IVirtualFileInfo? src)
    {
        var chain = GetTextureMipChainInfo(tex);
        var mipCount = chain.MipCount;
        if (mipCount == 0)
            return [];

        var chainWidth = TextureHelper.TextureMipLayout.GetMipWidth(tex.m_Width, chain.FirstMipLevel);
        var chainHeight = TextureHelper.TextureMipLayout.GetMipHeight(tex.m_Height, chain.FirstMipLevel);
        var format = (TextureFormat)tex.m_TextureFormat;
        var buildTarget = session.BuildTarget;
        
        // can't read specific mip data form crunch container
        if (TextureHelper.TextureMipLayout.IsCrunched(format))
        {
            var imageData = ReadAllTextureData(session, tex, src);
            return TextureHelper.TextureHelper.DecodeAllMips(imageData, chainWidth, chainHeight, mipCount, format,
                buildTarget);
        }

        var totalSize = TextureHelper.TextureMipLayout.GetChainDataSize(format, chainWidth, chainHeight, mipCount);
        var rawData = ReadTextureData(session, tex, src, 0, totalSize);
        return TextureHelper.TextureHelper.DecodeAllMips(rawData, chainWidth, chainHeight, mipCount, format,
            buildTarget);
    }

    /// <summary>Decodes a texture into a bitmap, optionally flipping it the way Unity stores it.</summary>
    public static SKBitmap DecodeTexture2DToBitmap(this IUnitySession session, ITexture2D tex, IVirtualFileInfo? src,
        bool flip = true)
    {
        return DecodeTexture2DToBitmap(session, tex, src, 0, flip);
    }

    /// <summary>Decodes one mip level of a texture into a bitmap.</summary>
    public static SKBitmap DecodeTexture2DToBitmap(this IUnitySession session, ITexture2D tex, IVirtualFileInfo? src,
        int mipLevel, bool flip = true)
    {
        var mip = DecodeTexture2DMip(session, tex, src, mipLevel);
        return BitmapHelper.FromBytes(mip.Data, mip.Width, mip.Height, flip);
    }

    /// <summary>Decodes the texture a sprite points at, cropped to the sprite rectangle.</summary>
    public static SKBitmap DecodeSpriteToImage(this IUnitySession session, ISprite sprite, IVirtualFileInfo? src)
        => SpriteHelper.GetImage(session, sprite, src);

    private static TextureHelper.MipChainInfo GetTextureMipChainInfo(ITexture2D tex)
    {
        if (tex.m_Width <= 0 || tex.m_Height <= 0)
            return new TextureHelper.MipChainInfo(0, 0);

        var format = (TextureFormat)tex.m_TextureFormat;
        var stripped = Math.Max(0, tex.m_MipsStripped ?? 0);
        var maximumMipCount = TextureHelper.TextureMipLayout.GetMipCount(tex.m_Width, tex.m_Height);
        if (stripped == 0 && tex.m_MipCount > maximumMipCount)
        {
            throw new InvalidDataException(
                $"Texture '{tex.m_Name}' declares {tex.m_MipCount} mip level(s), but {tex.m_Width}x{tex.m_Height} can hold at most {maximumMipCount}.");
        }

        var dataSize = GetStoredTextureDataSize(tex);
        return TextureHelper.TextureMipLayout.ResolveMipChainInfo(format, tex.m_Width, tex.m_Height, tex.m_MipCount,
            stripped, dataSize);
    }

    private static int? GetStoredTextureDataSize(ITexture2D tex)
    {
        if (tex.image_data.size != 0)
            return tex.image_data.data.Length;
        if (tex.m_StreamData is not null && tex.m_StreamData.size != 0)
            return checked((int)tex.m_StreamData.size);
        return null;
    }

    private static byte[] ReadTextureData(IUnitySession session, ITexture2D tex, IVirtualFileInfo? src, int offset,
        int size)
    {
        if (size <= 0)
            return [];

        if (tex.image_data.size != 0)
        {
            var data = tex.image_data.data;
            if (offset > data.Length || size > data.Length - offset)
                throw new InvalidDataException("The inline texture data is shorter than the requested mip level.");

            return data.AsSpan(offset, size).ToArray();
        }

        var streamed = session.LoadStreamingData(tex.m_StreamData, src, offset, size);
        if (streamed is null)
            throw new InvalidOperationException($"Could not load the streaming data for texture '{tex.m_Name}'.");
        if (streamed.Length < size)
            throw new InvalidDataException("The streaming data is shorter than the requested mip level.");

        return streamed;
    }

    private static byte[] ReadAllTextureData(IUnitySession session, ITexture2D tex, IVirtualFileInfo? src)
    {
        if (tex.image_data.size != 0)
            return tex.image_data.data;

        var size = checked((int)tex.m_StreamData.size);
        if (size == 0)
            return [];

        var streamed = session.LoadStreamingData(tex.m_StreamData, src, 0, size);
        if (streamed is null)
            throw new InvalidOperationException($"Could not load the streaming data for texture '{tex.m_Name}'.");
        if (streamed.Length < size)
            throw new InvalidDataException("The streaming data is shorter than its declared size.");

        return streamed;
    }
}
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
    /// Decodes one mip level. <paramref name="mipLevel"/> is the original Unity mip index; it defaults to mip 0.
    /// </summary>
    public static DecodedTextureMip DecodeTexture2DMip(this IUnitySession session, ITexture2D tex,
        IVirtualFileInfo? src, int mipLevel = 0)
    {
        if (mipLevel < 0)
            throw new ArgumentOutOfRangeException(nameof(mipLevel), mipLevel, "Mip level must be non-negative.");

        var mipCount = GetTextureMipCount(tex);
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

        var width = tex.m_Width;
        var height = tex.m_Height;
        var levelWidth = TextureHelper.TextureMipLayout.GetMipWidth(width, mipLevel);
        var levelHeight = TextureHelper.TextureMipLayout.GetMipHeight(height, mipLevel);
        var format = (TextureFormat)tex.m_TextureFormat;
        var buildTarget = session.BuildTarget;

        if (TextureHelper.TextureMipLayout.IsCrunched(format))
        {
            var imageData = ReadAllTextureData(session, tex, src);
            var pixels = TextureHelper.TextureHelper.DecodeMip(imageData, width, height, format, mipLevel, buildTarget).Data;
            return new DecodedTextureMip(mipLevel, levelWidth, levelHeight, pixels);
        }

        var range = TextureHelper.TextureMipLayout.GetMipDataRange(format, width, height, mipLevel);
        var levelData = ReadTextureData(session, tex, src, range.Offset, range.Size);
        var decoded = TextureHelper.TextureHelper.Decode(levelData, levelWidth, levelHeight, format, buildTarget);
        return new DecodedTextureMip(mipLevel, levelWidth, levelHeight, decoded);
    }

    /// <summary>Decodes the full stored mip chain, largest level first.</summary>
    public static IReadOnlyList<DecodedTextureMip> DecodeTexture2DAllMips(this IUnitySession session, ITexture2D tex,
        IVirtualFileInfo? src)
    {
        var mipCount = GetTextureMipCount(tex);
        if (mipCount == 0)
            return [];

        var format = (TextureFormat)tex.m_TextureFormat;
        var buildTarget = session.BuildTarget;
        
        // can't read specific mip data form crunch container
        if (TextureHelper.TextureMipLayout.IsCrunched(format))
        {
            var imageData = ReadAllTextureData(session, tex, src);
            return TextureHelper.TextureHelper.DecodeAllMips(imageData, tex.m_Width, tex.m_Height, mipCount, format,
                buildTarget);
        }

        var totalSize = TextureHelper.TextureMipLayout.GetChainDataSize(format, tex.m_Width, tex.m_Height, mipCount);
        var rawData = ReadTextureData(session, tex, src, 0, totalSize);
        return TextureHelper.TextureHelper.DecodeAllMips(rawData, tex.m_Width, tex.m_Height, mipCount, format,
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

    private static int GetTextureMipCount(ITexture2D tex)
    {
        if (tex.m_Width <= 0 || tex.m_Height <= 0)
            return 0;

        var maximumMipCount = TextureHelper.TextureMipLayout.GetMipCount(tex.m_Width, tex.m_Height);
        var mipCount = tex.m_MipCount <= 0 ? 1 : tex.m_MipCount;
        if (mipCount > maximumMipCount)
        {
            throw new InvalidDataException(
                $"Texture '{tex.m_Name}' declares {mipCount} mip level(s), but {tex.m_Width}x{tex.m_Height} can hold at most {maximumMipCount}.");
        }

        return mipCount;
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

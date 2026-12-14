using AssetRipper.TextureDecoder.Astc;
using AssetRipper.TextureDecoder.Atc;
using AssetRipper.TextureDecoder.Bc;
using AssetRipper.TextureDecoder.Dxt;
using AssetRipper.TextureDecoder.Etc;
using AssetRipper.TextureDecoder.Pvrtc;
using AssetRipper.TextureDecoder.Rgb;
using AssetRipper.TextureDecoder.Rgb.Formats;
using AssetRipper.TextureDecoder.Yuy2;
using UnityAsset.NET.AssetHelper.AssetHelper.TextureHelper;
using UnityAsset.NET.Enums;

namespace UnityAsset.NET.AssetHelper.TextureHelper;

public static class TextureHelper
{
    private static byte[] SwapBytesForXbox(byte[] input)
    {
        byte[] output = new byte[input.Length];
    
        for (int i = 0; i < input.Length; i += 2)
        {
            if (i + 1 < input.Length)
            {
                output[i] = input[i + 1];
                output[i + 1] = input[i];
            }
            else
            {
                output[i] = input[i];
            }
        }
    
        return output;
    }

    private static byte[] PrepareForXbox(byte[] imageData, TextureFormat format, BuildTarget? buildTarget)
    {
        if (buildTarget != BuildTarget.XBOX360)
            return imageData;

        return format switch
        {
            TextureFormat.RGB565 or
                TextureFormat.DXT1 or
                TextureFormat.DXT1Crunched or
                TextureFormat.DXT5 or
                TextureFormat.DXT5Crunched => SwapBytesForXbox(imageData),
            _ => imageData
        };
    }

    /// <summary>
    /// Decodes mip 0 from <paramref name="imageData"/>. 
    /// </summary>
    public static byte[] Decode(byte[] imageData, int width, int height, TextureFormat format, BuildTarget? buildTarget = null)
    {
        return DecodeLevel(imageData, width, height, format, buildTarget, 0);
    }

    /// <summary>
    /// Decodes a single mip level from a full image-data blob.
    /// Assuming blob started with mip 0.
    /// </summary>
    public static byte[] Decode(byte[] imageData, int width, int height, TextureFormat format, int mipLevel,
        BuildTarget? buildTarget = null)
    {
        return DecodeMip(imageData, width, height, format, mipLevel, buildTarget).Data;
    }

    /// <summary>
    /// Decodes one mip level and returns its dimensions together with the Bgra8888 pixel data.
    /// <paramref name="imageData"/> starts at mip 0; it is not a slice that already starts at <paramref name="mipLevel"/>.
    /// </summary>
    public static DecodedTextureMip DecodeMip(byte[] imageData, int width, int height, TextureFormat format,
        int mipLevel = 0, BuildTarget? buildTarget = null)
    {
        if (mipLevel < 0)
            throw new ArgumentOutOfRangeException(nameof(mipLevel), mipLevel, "Mip level must be non-negative.");

        if (width <= 0 || height <= 0)
        {
            if (mipLevel != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(mipLevel), mipLevel,
                    "An empty texture only has mip level 0.");
            }

            return new DecodedTextureMip(0, width, height, []);
        }

        var mipCount = TextureMipLayout.GetMipCount(width, height);
        if (mipLevel >= mipCount)
        {
            throw new ArgumentOutOfRangeException(nameof(mipLevel), mipLevel,
                $"The {width}x{height} texture has {mipCount} mip level(s).");
        }

        var levelWidth = TextureMipLayout.GetMipWidth(width, mipLevel);
        var levelHeight = TextureMipLayout.GetMipHeight(height, mipLevel);

        if (TextureMipLayout.IsCrunched(format))
        {
            var decoded = DecodeLevel(imageData, levelWidth, levelHeight, format, buildTarget, mipLevel);
            return new DecodedTextureMip(mipLevel, levelWidth, levelHeight, decoded);
        }

        var range = TextureMipLayout.GetMipDataRange(format, width, height, mipLevel);
        if (imageData.Length < range.Offset + range.Size)
        {
            throw new ArgumentException(
                $"The image data is too short for mip {mipLevel}: need at least {range.Offset + range.Size} bytes, got {imageData.Length}.",
                nameof(imageData));
        }

        var levelData = imageData.AsSpan(range.Offset, range.Size).ToArray();
        var pixels = DecodeLevel(levelData, levelWidth, levelHeight, format, buildTarget, 0);
        return new DecodedTextureMip(mipLevel, levelWidth, levelHeight, pixels);
    }

    /// <summary>
    /// Decodes mip levels 0 through <paramref name="mipCount"/> - 1 from one image-data blob.
    /// </summary>
    public static IReadOnlyList<DecodedTextureMip> DecodeAllMips(byte[] imageData, int width, int height, int mipCount,
        TextureFormat format, BuildTarget? buildTarget = null)
    {
        if (mipCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(mipCount), mipCount, "Mip count must be positive.");

        if (width <= 0 || height <= 0)
        {
            if (mipCount != 1)
                throw new ArgumentOutOfRangeException(nameof(mipCount), mipCount, "An empty texture only has mip level 0.");

            return [new DecodedTextureMip(0, width, height, [])];
        }

        var maximumMipCount = TextureMipLayout.GetMipCount(width, height);
        if (mipCount > maximumMipCount)
        {
            throw new ArgumentOutOfRangeException(nameof(mipCount), mipCount,
                $"The {width}x{height} texture has at most {maximumMipCount} mip level(s).");
        }

        var result = new DecodedTextureMip[mipCount];

        if (TextureMipLayout.IsCrunched(format))
        {
            var prepared = PrepareForXbox(imageData, format, buildTarget);
            var decoded = CrunchDecoder.DecompressAll(prepared, width, height, format, mipCount);
            for (var level = 0; level < mipCount; level++)
            {
                result[level] = new DecodedTextureMip(
                    level,
                    TextureMipLayout.GetMipWidth(width, level),
                    TextureMipLayout.GetMipHeight(height, level),
                    decoded[level]);
            }

            return result;
        }

        var totalSize = TextureMipLayout.GetChainDataSize(format, width, height, mipCount);
        if (imageData.Length < totalSize)
        {
            throw new ArgumentException(
                $"The image data is too short for {mipCount} mip level(s): need at least {totalSize} bytes, got {imageData.Length}.",
                nameof(imageData));
        }

        var offset = 0;
        for (var level = 0; level < mipCount; level++)
        {
            var levelWidth = TextureMipLayout.GetMipWidth(width, level);
            var levelHeight = TextureMipLayout.GetMipHeight(height, level);
            var size = TextureMipLayout.GetMipDataSize(format, width, height, level);
            var levelData = imageData.AsSpan(offset, size).ToArray();
            var pixels = DecodeLevel(levelData, levelWidth, levelHeight, format, buildTarget, 0);
            result[level] = new DecodedTextureMip(level, levelWidth, levelHeight, pixels);
            offset += size;
        }

        return result;
    }

    private static byte[] DecodeLevel(byte[] imageData, int width, int height, TextureFormat format,
        BuildTarget? buildTarget, int crunchMipLevel)
    {
        byte[] output = [];
        imageData = PrepareForXbox(imageData, format, buildTarget);
        
        /*if (buildTarget == BuildTarget.Switch)
        {
            var m_PlatformBlob = tex.GetPropertyByOriginalName<List<byte>>("m_PlatformBlob");
            if (m_PlatformBlob.Count >= 12)
            {
                var gobsPerBlock = 1 << BinaryPrimitives.ReadInt32LittleEndian(m_PlatformBlob[8..12].ToArray());
                if (gobsPerBlock > 1)
                {
                    if (format == TextureFormat.RGB24)
                        format = TextureFormat.RGBA32;
                    else if (format == TextureFormat.BGR24)
                        format = TextureFormat.BGRA32;

                    //
                }
            }
        }*/

        _ = format switch
        {
            TextureFormat.Alpha8 => RgbConverter.Convert<ColorA<byte>, byte, ColorBGRA<byte>, byte>(imageData, width,
                height, out output),
            TextureFormat.ARGB4444 => RgbConverter.Convert<ColorARGB16, byte, ColorBGRA<byte>, byte>(imageData, width,
                height, out output),
            //TextureFormat.ARGBFloat => not supported :(
            TextureFormat.RGB24 => RgbConverter.Convert<ColorRGB<byte>, byte, ColorBGRA<byte>, byte>(imageData, width,
                height, out output),
            //TextureFormat.BGR24 => not supported :(
            TextureFormat.RGBA32 => RgbConverter.Convert<ColorRGBA<byte>, byte, ColorBGRA<byte>, byte>(imageData, width,
                height, out output),
            TextureFormat.RGB565 => RgbConverter.Convert<ColorRGB16, byte, ColorBGRA<byte>, byte>(imageData, width, height,
                out output),
            TextureFormat.ARGB32 => RgbConverter.Convert<ColorARGB<byte>, byte, ColorBGRA<byte>, byte>(imageData, width, height,
                out output),
            TextureFormat.R16 => RgbConverter.Convert<ColorR<ushort>, ushort, ColorBGRA<byte>, byte>(imageData, width,
                height, out output),
            TextureFormat.RGBA4444 => RgbConverter.Convert<ColorRGBA16, byte, ColorBGRA<byte>, byte>(imageData, width,
                height, out output),
            TextureFormat.BGRA32 => DecodeBGRA32(imageData, width, height, out output),
            TextureFormat.RG16 => RgbConverter.Convert<ColorRG<byte>, byte, ColorBGRA<byte>, byte>(imageData, width, height,
                out output),
            TextureFormat.R8 => RgbConverter.Convert<ColorR<byte>, byte, ColorBGRA<byte>, byte>(imageData, width, height,
                out output),
            TextureFormat.RHalf => RgbConverter.Convert<ColorR<Half>, Half, ColorBGRA<byte>, byte>(imageData, width, height,
                out output),
            TextureFormat.RGHalf => RgbConverter.Convert<ColorRG<Half>, Half, ColorBGRA<byte>, byte>(imageData, width,
                height, out output),
            TextureFormat.RGBAHalf => RgbConverter.Convert<ColorRGBA<Half>, Half, ColorBGRA<byte>, byte>(imageData, width,
                height, out output),
            TextureFormat.RFloat => RgbConverter.Convert<ColorR<float>, float, ColorBGRA<byte>, byte>(imageData, width,
                height, out output),
            TextureFormat.RGFloat => RgbConverter.Convert<ColorRG<float>, float, ColorBGRA<byte>, byte>(imageData, width,
                height, out output),
            TextureFormat.RGBFloat => RgbConverter.Convert<ColorRGB<float>, float, ColorBGRA<byte>, byte>(imageData, width,
                height, out output),
            TextureFormat.RGBAFloat => RgbConverter.Convert<ColorRGBA<float>, float, ColorBGRA<byte>, byte>(imageData,
                width, height, out output),
            TextureFormat.RGB9e5Float => RgbConverter.Convert<ColorRGB9e5, double, ColorBGRA<byte>, byte>(imageData, width,
                height, out output),
            TextureFormat.RG32 => RgbConverter.Convert<ColorRG<ushort>, ushort, ColorBGRA<byte>, byte>(imageData, width,
                height, out output),
            TextureFormat.RGB48 => RgbConverter.Convert<ColorRGB<ushort>, ushort, ColorBGRA<byte>, byte>(imageData, width,
                height, out output),
            TextureFormat.RGBA64 => RgbConverter.Convert<ColorRGBA<ushort>, ushort, ColorBGRA<byte>, byte>(imageData, width,
                height, out output),

            TextureFormat.DXT1 => DxtDecoder.DecompressDXT1<ColorBGRA<byte>, byte>(imageData, width, height, out output),
            TextureFormat.DXT3 => DxtDecoder.DecompressDXT3<ColorBGRA<byte>, byte>(imageData, width, height, out output),
            TextureFormat.DXT5 => DxtDecoder.DecompressDXT5<ColorBGRA<byte>, byte>(imageData, width, height, out output),
            TextureFormat.BC4 => Bc4.Decompress<ColorBGRA<byte>, byte>(imageData, width, height, out output),
            TextureFormat.BC5 => Bc5.Decompress<ColorBGRA<byte>, byte>(imageData, width, height, out output),
            TextureFormat.BC6H => Bc6h.Decompress<ColorBGRA<byte>, byte>(imageData, width, height, false, out output),
            TextureFormat.BC7 => Bc7.Decompress<ColorBGRA<byte>, byte>(imageData, width, height, out output),

            TextureFormat.ETC_RGB4 => EtcDecoder.DecompressETC<ColorBGRA<byte>, byte>(imageData, width, height, out output),
            TextureFormat.ETC2_RGB4 => EtcDecoder.DecompressETC2<ColorBGRA<byte>, byte>(imageData, width, height, out output),
            TextureFormat.ETC2_RGB4_PUNCHTHROUGH_ALPHA => EtcDecoder.DecompressETC2A1<ColorBGRA<byte>, byte>(imageData, width, height,
                out output),
            TextureFormat.ETC2_RGBA8 => EtcDecoder.DecompressETC2A8<ColorBGRA<byte>, byte>(imageData, width, height, out output),
            TextureFormat.EAC_R => EtcDecoder.DecompressEACRUnsigned<ColorBGRA<byte>, byte>(imageData, width, height, out output),
            TextureFormat.EAC_R_SIGNED => EtcDecoder.DecompressEACRSigned<ColorBGRA<byte>, byte>(imageData, width, height, out output),
            TextureFormat.EAC_RG => EtcDecoder.DecompressEACRGUnsigned<ColorBGRA<byte>, byte>(imageData, width, height, out output),
            TextureFormat.EAC_RG_SIGNED => EtcDecoder.DecompressEACRGSigned<ColorBGRA<byte>, byte>(imageData, width, height, out output),

            TextureFormat.ASTC_RGB_4x4 or
                TextureFormat.ASTC_RGBA_4x4 => AstcDecoder.DecodeASTC<ColorBGRA<byte>, byte>(imageData, width, height, 4, 4, out output),
            TextureFormat.ASTC_RGB_5x5 or
                TextureFormat.ASTC_RGBA_5x5 => AstcDecoder.DecodeASTC<ColorBGRA<byte>, byte>(imageData, width, height, 5, 5, out output),
            TextureFormat.ASTC_RGB_6x6 or
                TextureFormat.ASTC_RGBA_6x6 => AstcDecoder.DecodeASTC<ColorBGRA<byte>, byte>(imageData, width, height, 6, 6, out output),
            TextureFormat.ASTC_RGB_8x8 or
                TextureFormat.ASTC_RGBA_8x8 => AstcDecoder.DecodeASTC<ColorBGRA<byte>, byte>(imageData, width, height, 8, 8, out output),
            TextureFormat.ASTC_RGB_10x10 or
                TextureFormat.ASTC_RGBA_10x10 => AstcDecoder.DecodeASTC<ColorBGRA<byte>, byte>(imageData, width, height, 10, 10, out output),
            TextureFormat.ASTC_RGB_12x12 or
                TextureFormat.ASTC_RGBA_12x12 => AstcDecoder.DecodeASTC<ColorBGRA<byte>, byte>(imageData, width, height, 12, 12, out output),

            TextureFormat.ATC_RGB4 => AtcDecoder.DecompressAtcRgb4<ColorBGRA<byte>, byte>(imageData, width, height, out output),
            TextureFormat.ATC_RGBA8 => AtcDecoder.DecompressAtcRgba8<ColorBGRA<byte>, byte>(imageData, width, height, out output),

            TextureFormat.PVRTC_RGB2 or
                TextureFormat.PVRTC_RGBA2 => PvrtcDecoder.DecompressPVRTC<ColorBGRA<byte>, byte>(imageData, width, height, true, out output),
            TextureFormat.PVRTC_RGB4 or
                TextureFormat.PVRTC_RGBA4 => PvrtcDecoder.DecompressPVRTC<ColorBGRA<byte>, byte>(imageData, width, height, false, out output),

            TextureFormat.YUY2 => Yuy2Decoder.DecompressYUY2<ColorBGRA<byte>, byte>(imageData, width, height, out output),

            TextureFormat.DXT1Crunched => CrunchDecoder.Decompress(imageData, width, height, format, crunchMipLevel, out output),
            TextureFormat.DXT5Crunched => CrunchDecoder.Decompress(imageData, width, height, format, crunchMipLevel, out output),
            TextureFormat.ETC_RGB4Crunched => CrunchDecoder.Decompress(imageData, width, height, format, crunchMipLevel, out output),
            TextureFormat.ETC2_RGBA8Crunched => CrunchDecoder.Decompress(imageData, width, height, format, crunchMipLevel, out output),

            _ => 0
        };

        return output;
    }

    private static int DecodeBGRA32(byte[] imageData, int width, int height, out byte[] buff)
    {
        buff = new byte[width * height * 4];
        Array.Copy(imageData, buff, width * height * 4);
        return buff.Length;
    }
}
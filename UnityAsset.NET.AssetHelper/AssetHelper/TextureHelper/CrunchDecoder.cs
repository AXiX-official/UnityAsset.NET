using AssetRipper.TextureDecoder.Dxt;
using AssetRipper.TextureDecoder.Etc;
using AssetRipper.TextureDecoder.Rgb.Formats;
using UnityAsset.NET.Enums;

namespace UnityAsset.NET.AssetHelper.TextureHelper;

public static class CrunchDecoder
{
    public static int Decompress(byte[] data, int width, int height, TextureFormat format, int mipLevel, out byte[] output)
    {
        output = [];
        var faceData = Crunch.Crunch.UnpackLevel(data, (uint)mipLevel);
        return DecompressFace(faceData[0], width, height, format, out output);
    }
    
    public static byte[][] DecompressAll(byte[] data, int width, int height, TextureFormat format, int mipCount)
    {
        if (mipCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(mipCount), mipCount, "Mip count must be positive.");

        var result = new byte[mipCount][];
        for (var level = 0; level < mipCount; level++)
        {
            var faceData = Crunch.Crunch.UnpackLevel(data, (uint)level);
            var levelWidth = TextureMipLayout.GetMipWidth(width, level);
            var levelHeight = TextureMipLayout.GetMipHeight(height, level);
            DecompressFace(faceData[0], levelWidth, levelHeight, format, out result[level]);
        }

        return result;
    }

    private static int DecompressFace(byte[] firstFace, int width, int height, TextureFormat format, out byte[] output)
    {
        switch (format)
        {
            case TextureFormat.DXT1Crunched:
                return DxtDecoder.DecompressDXT1<ColorBGRA<byte>, byte>(firstFace, width, height, out output);
            case TextureFormat.DXT5Crunched:
                return DxtDecoder.DecompressDXT5<ColorBGRA<byte>, byte>(firstFace, width, height, out output);
            case TextureFormat.ETC_RGB4Crunched:
                return EtcDecoder.DecompressETC<ColorBGRA<byte>, byte>(firstFace, width, height, out output);
            case TextureFormat.ETC2_RGBA8Crunched:
                return EtcDecoder.DecompressETC2A8<ColorBGRA<byte>, byte>(firstFace, width, height, out output);
            default:
                output = [];
                return 0;
        }
    }
}
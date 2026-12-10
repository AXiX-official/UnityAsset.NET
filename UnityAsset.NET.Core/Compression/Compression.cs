using SevenZip.Compression.LZMA;
using K4os.Compression.LZ4;
// for netstandard2.1, 'MemoryStream' does not contain a definition for 'ReadExactly'
using UnityAsset.NET.Extensions;

namespace UnityAsset.NET
{
    public static class Compression
    {
        private static void DecompressToBytes(ReadOnlySpan<byte> compressedData, Span<byte> decompressedData, CompressionType compressionType)
        {
            switch (compressionType)
            {
                case CompressionType.None:
                    compressedData.CopyTo(decompressedData);
                    break;
                case CompressionType.Lz4:
                case CompressionType.Lz4HC:
                    var sizeLz4 = LZ4Codec.Decode(compressedData, decompressedData);
                    if (sizeLz4 != decompressedData.Length)
                        throw new Exception($"Decompressed size mismatch, expected {decompressedData.Length}, got {sizeLz4}");
                    break;
                case CompressionType.Lzma:
                {
                    throw new NotSupportedException(
                        "Use Compression.DecompressToBytes(byte[] compressed, int compressedOffset, int compressedLength, " +
                        "byte[] destination, int destinationOffset, int destinationLength, CompressionType compressionType) instead.");
                    
                    // LZMA's Decoder.Code() only works with Streams, and building a MemoryStream
                    // over spans would require copying the input/output to arrays.
                    // Callers that need LZMA should use the byte[]/offset/length overload below.
                    
                    var properties = LzmaProperties;
                    if (compressedData.Length < 5)
                        throw new Exception("Input .lzma data is too short (need at least 5 bytes for properties).");
                    compressedData.Slice(0, 5).CopyTo(properties);
                    var decoder = _lzmaDecoder ??= new Decoder();
                    var known = _lzmaPropertiesKnown;
                    if (known is null || !known.AsSpan().SequenceEqual(properties))
                    {
                        // SetDecoderProperties will allocate match window byte[]
                        decoder.SetDecoderProperties(properties);
                        _lzmaPropertiesKnown = (byte[])properties.Clone();
                    }
                    MemoryStream compressedStream = new MemoryStream(compressedData.Slice(5).ToArray());
                    using var decompressedStream = new MemoryStream(decompressedData.Length);
                    decoder.Code(compressedStream, decompressedStream, compressedData.Length - 5, decompressedData.Length, null);
                    decompressedStream.Position = 0;
                    var sizeLzma = decompressedStream.Read(decompressedData);
                    if (sizeLzma != decompressedData.Length)
                        throw new Exception($"Decompressed size mismatch, expected {decompressedData.Length}, got {sizeLzma}");
                    break;
                }
                default:
                    throw new ArgumentException($"Unsupported compression type {compressionType}");
            }
        }

        public static void DecompressToBytes(byte[] compressed, byte[] destination, CompressionType compressionType)
            => DecompressToBytes(compressed, 0, compressed.Length, destination, 0, destination.Length, compressionType);

        public static void DecompressToBytes(byte[] compressed, int compressedOffset, int compressedLength,
            byte[] destination, int destinationOffset, int destinationLength, CompressionType compressionType)
        {
            if ((uint)compressedOffset > (uint)compressed.Length ||
                (uint)compressedLength > (uint)(compressed.Length - compressedOffset))
                throw new ArgumentOutOfRangeException(nameof(compressedLength));
            if ((uint)destinationOffset > (uint)destination.Length ||
                (uint)destinationLength > (uint)(destination.Length - destinationOffset))
                throw new ArgumentOutOfRangeException(nameof(destinationLength));
            
            if (compressionType != CompressionType.Lzma)
            {
                // Everything else already works on spans without copying
                DecompressToBytes(compressed.AsSpan(compressedOffset, compressedLength),
                    destination.AsSpan(destinationOffset, destinationLength), compressionType);
                return;
            }
            
            // LZMA
            if (compressedLength < 5)
                throw new Exception("Input .lzma data is too short (need at least 5 bytes for properties).");
            var properties = LzmaProperties;
            compressed.AsSpan(compressedOffset, 5).CopyTo(properties);
            
            var decoder = _lzmaDecoder ??= new Decoder();
            var known = _lzmaPropertiesKnown;
            if (known is null || !known.AsSpan().SequenceEqual(properties))
            {
                // SetDecoderProperties will allocate match window byte[]
                decoder.SetDecoderProperties(properties);
                _lzmaPropertiesKnown = (byte[])properties.Clone();
            }
            
            using var compressedStream = new MemoryStream(compressed, compressedOffset + 5, compressedLength - 5,
                writable: false, publiclyVisible: true);
            using var decompressedStream = new MemoryStream(destination, destinationOffset, destinationLength,
                writable: true, publiclyVisible: true);
            decoder.Code(compressedStream, decompressedStream, compressedLength - 5, destinationLength, null);
        }

        [ThreadStatic]
        private static byte[]? _lzmaProperties;

        [ThreadStatic]
        private static Decoder? _lzmaDecoder;

        [ThreadStatic]
        private static byte[]? _lzmaPropertiesKnown;

        private static byte[] LzmaProperties => _lzmaProperties ??= new byte[5];

        public static long CompressToBytes(ReadOnlySpan<byte> uncompressedData, Span<byte> compressedData, CompressionType compressionType)
        {
            switch (compressionType)
            {
                case CompressionType.None:
                    uncompressedData.CopyTo(compressedData);
                    return uncompressedData.Length;
                case CompressionType.Lz4:
                    int compressedSize = LZ4Codec.Encode(uncompressedData, compressedData);
                    return compressedSize;
                case CompressionType.Lz4HC:
                    int compressedSizeHc = LZ4Codec.Encode(uncompressedData, compressedData, LZ4Level.L12_MAX);
                    return compressedSizeHc;
                case CompressionType.Lzma:
                {
                    var encoder = new Encoder();
                    using MemoryStream compressedStream = new MemoryStream();
                    using MemoryStream subStream = new MemoryStream();
                    encoder.WriteCoderProperties(compressedStream);
                    using MemoryStream uncompressedStream = new MemoryStream(uncompressedData.ToArray());
                    encoder.Code(uncompressedStream, subStream, -1, -1, null);
                    subStream.Position = 0;
                    subStream.CopyTo(compressedStream);
                    var size = compressedStream.Position;
                    compressedStream.Position = 0;
                    compressedStream.ReadExactly(compressedData.Slice(0, (int)size));
                    return size;
                }
                default:
                    throw new ArgumentException($"Unsupported compression type {compressionType}");
            }
        }

        public static Stream CompressToStream(ReadOnlySpan<byte> uncompressedData, CompressionType compressionType)
        {
            switch (compressionType)
            {
                case CompressionType.None:
                    return new MemoryStream(uncompressedData.ToArray());
                case CompressionType.Lz4:
                    byte[] compressedData = new byte[LZ4Codec.MaximumOutputSize(uncompressedData.Length)];
                    int compressedSize = LZ4Codec.Encode(uncompressedData, compressedData);
                    return new MemoryStream(compressedData[..compressedSize]);
                case CompressionType.Lz4HC:
                    byte[] compressedDataHC = new byte[LZ4Codec.MaximumOutputSize(uncompressedData.Length)];
                    int compressedSizeHC = LZ4Codec.Encode(uncompressedData, compressedDataHC, LZ4Level.L12_MAX);
                    return new MemoryStream(compressedDataHC[..compressedSizeHC]);
                case CompressionType.Lzma:
                    var uncompressedStream = new MemoryStream(uncompressedData.ToArray());
                    var encoder = new Encoder();
                    MemoryStream compressedStream = new MemoryStream();
                    encoder.WriteCoderProperties(compressedStream);
                    encoder.Code(uncompressedStream, compressedStream, -1, -1, null);

                    compressedStream.Position = 0;
                    return compressedStream;
                default:
                    throw new ArgumentException($"Unsupported compression type {compressionType}");
            }
        }
    }
}
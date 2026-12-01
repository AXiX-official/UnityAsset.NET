using System.Diagnostics.CodeAnalysis;
using System.Text;
using UnityAsset.NET.Files;
using UnityAsset.NET.IO;
using UnityAsset.NET.IO.Reader;

namespace UnityAsset.NET.BundleFiles
{
    public class Header
    {
        public string Signature;
        public UInt32 Version;
        public string UnityVersion;
        public UnityRevision UnityRevision;
        public Int64 Size;
        public UInt32 CompressedBlocksInfoSize;
        public UInt32 UncompressedBlocksInfoSize;
        public ArchiveFlags Flags;

        public Header(string signature, UInt32 version, string unityVersion, string unityRevision,
            Int64 size, UInt32 compressedBlocksInfoSize, UInt32 uncompressedBlocksInfoSize,
            ArchiveFlags flags)
        {
            Signature = signature;
            Version = version;
            UnityVersion = unityVersion;
            UnityRevision = unityRevision;
            Size = size;
            CompressedBlocksInfoSize = compressedBlocksInfoSize;
            UncompressedBlocksInfoSize = uncompressedBlocksInfoSize;
            Flags = flags;
        }

        public static Header Parse(IReader reader)
        {
            if (!reader.TryReadNullTerminatedString(out var signature))
                throw new InvalidDataException("Failed to read signature.");
            var version = reader.ReadUInt32();
            if (!reader.TryReadNullTerminatedString(out var unityVersion))
                throw new InvalidDataException("Failed to read version.");
            if (!reader.TryReadNullTerminatedString(out var unityRevisionStr))
                throw new InvalidDataException("Failed to read revision.");
            var size = reader.ReadInt64();
            var compressedBlocksInfoSize = reader.ReadUInt32();
            var uncompressedBlocksInfoSize = reader.ReadUInt32();
            var flags = (ArchiveFlags)reader.ReadUInt32();
            return new Header(
                signature,
                version,
                unityVersion,
                unityRevisionStr,
                size,
                compressedBlocksInfoSize,
                uncompressedBlocksInfoSize,
                flags
            );
        }

        public static bool TryParse(IReader reader, [NotNullWhen(true)] out Header? header)
        {
            header = null;
            if (reader.Length < 34)
                return false;
            
            try
            {
                header = Parse(reader);
            }
            catch (Exception e)
            {
                return false;
            }
        
            return true;
        }

        public void Serialize(IWriter writer)
        {
            writer.WriteNullTerminatedString(Signature);
            writer.WriteUInt32(Version);
            writer.WriteNullTerminatedString(UnityVersion);
            writer.WriteNullTerminatedString(UnityRevision.ToString());
            writer.WriteInt64(Size);
            writer.WriteUInt32(CompressedBlocksInfoSize);
            writer.WriteUInt32(UncompressedBlocksInfoSize);
            writer.WriteUInt32((UInt32)Flags);
        }

        public long SerializeSize => 27 + Signature.Length + UnityVersion.Length + UnityRevision.ToString().Length;

        public override string ToString()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append($"Signature: {Signature} | ");
            sb.Append($"Version: {Version} | ");
            sb.Append($"UnityVersion: {UnityVersion} | ");
            sb.Append($"UnityRevision: {UnityRevision} | ");
            sb.Append($"Size: 0x{Size:X8} | ");
            sb.Append($"CompressedBlocksInfoSize: 0x{CompressedBlocksInfoSize:X8} | ");
            sb.Append($"UncompressedBlocksInfoSize: 0x{UncompressedBlocksInfoSize:X8} | ");
            sb.Append($"Flags: 0x{(int)Flags:X8}");
            return sb.ToString();
        }

        public bool NeedAlign()
        {
            return Version >= 7 || UnityRevision is { Major: 2019, Minor: 4, Patch: >= 15};
        }
    }
}
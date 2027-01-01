using System.Text;
using UnityAsset.NET.IO;

namespace UnityAsset.NET.BundleFiles
{
    public class StorageBlockInfo
    {
        public UInt32 UncompressedSize;
        public UInt32 CompressedSize;
        public StorageBlockFlags Flags;
        public UInt64? Offset;

        public StorageBlockInfo(UInt32 uncompressedSize, UInt32 compressedSize, StorageBlockFlags flags, UInt64? offset = null)
        {
            UncompressedSize = uncompressedSize;
            CompressedSize = compressedSize;
            Flags = flags;
            Offset = offset;
        }

        public static StorageBlockInfo Parse(IReader reader, uint version) => new (
            reader.ReadUInt32(),
            reader.ReadUInt32(),
            (StorageBlockFlags)reader.ReadUInt16(),
            version >= 9 ? reader.ReadUInt64() : null
        );

        public void Serialize(IWriter writer)
        {
            writer.WriteUInt32(UncompressedSize);
            writer.WriteUInt32(CompressedSize);
            writer.WriteUInt16((UInt16)Flags);
            if (Offset.HasValue)
                writer.WriteUInt64(Offset.Value);
        }

        public override string ToString()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append($"UncompressedSize: 0x{UncompressedSize:X8} | ");
            sb.Append($"CompressedSize: 0x{CompressedSize:X8} | ");
            sb.Append($"Flags: 0x{(int)Flags:X4}");
            if (Offset.HasValue)
                sb.Append($" | Offset: 0x{Offset.Value:X16}");
            return sb.ToString();
        }
    }
}
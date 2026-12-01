using System.Text;
using UnityAsset.NET.IO;

namespace UnityAsset.NET.BundleFiles
{
    public class FileEntry
    {
        public ulong Offset;
        public ulong Size;
        public UInt32 Flags;
        public string Path;

        public FileEntry(ulong offset, ulong size, UInt32 flags, string path)
        {
            Offset = offset;
            Size = size;
            Flags = flags;
            Path = path;
        }
    
        public static FileEntry Parse(IReader reader)
        {
            var offset = reader.ReadUInt64();
            var size = reader.ReadUInt64();
            var flags = reader.ReadUInt32();
            if (!reader.TryReadNullTerminatedString(out var path))
                throw new InvalidDataException("Failed to read file entry path.");
            return new FileEntry(offset, size, flags, path);
        }

        public void Serialize(IWriter writer)
        {
            writer.WriteUInt64(Offset);
            writer.WriteUInt64(Size);
            writer.WriteUInt32(Flags);
            writer.WriteNullTerminatedString(Path);
        }
    
        public override string ToString()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append($"Offset: 0x{Offset:X8} | ");
            sb.Append($"Size: 0x{Size:X8} | ");
            sb.Append($"Flags: {Flags} | ");
            sb.Append($"Path: {Path}");
            return sb.ToString();
        }
    }
}
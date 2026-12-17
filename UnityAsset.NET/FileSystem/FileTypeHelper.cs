using UnityAsset.NET.Files.SerializedFiles;
using UnityAsset.NET.IO.Reader;

namespace UnityAsset.NET.FileSystem;

public static class FileTypeHelper
{
    private const int ClassificationBytes = 48;

    public static FileType GetFileType(IVirtualFileInfo fileInfo)
        => GetFileType(fileInfo.GetFile());

    public static FileType GetFileType(IVirtualFile file)
    {
        var position = file.Position;
        try
        {
            file.Position = 0;
            Span<byte> head = stackalloc byte[ClassificationBytes];
            var read = 0;
            while (read < head.Length)
            {
                var count = file.Read(head, (uint)read, (uint)(head.Length - read));
                if (count == 0) break;
                read += checked((int)count);
            }
            return GetFileType(head[..read], file.Length);
        }
        finally { file.Position = position; }
    }

    public static FileType GetFileType(Stream stream, long length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        Span<byte> head = stackalloc byte[(int)Math.Min(length, ClassificationBytes)];
        var read = 0;
        while (read < head.Length)
        {
            var count = stream.Read(head[read..]);
            if (count == 0) break;
            read += count;
        }
        return GetFileType(head[..read], length);
    }

    public static FileType GetFileType(ReadOnlySpan<byte> head, long length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        head = head[..(int)Math.Min(length, head.Length)];
        if (head.StartsWith("UnityFS\0"u8))
            return FileType.BundleFile;
        if (head.Length < 20)
            return FileType.ResourceFile;

        if (SerializedFileHeader.TryParse(new MemoryReader(head[..Math.Min(head.Length, ClassificationBytes)].ToArray()), out var header) && header.FileSize <= (ulong)length)
            return FileType.SerializedFile;

        return FileType.ResourceFile;
    }
}
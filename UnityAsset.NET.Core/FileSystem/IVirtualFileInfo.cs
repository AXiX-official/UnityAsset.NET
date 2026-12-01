using UnityAsset.NET.IO;
using UnityAsset.NET.IO.Reader;

namespace UnityAsset.NET.FileSystem;

public interface IVirtualFileInfo : IReaderProvider
{
    string Path { get; }
    string Name { get; }
    long Length { get; }
    FileType FileType { get; }

    IVirtualFileInfo? Source => null;

    IVirtualFile GetFile();

    IReader IReaderProvider.CreateReader(Endianness endian) => new CustomFileReader(this, endian);
}
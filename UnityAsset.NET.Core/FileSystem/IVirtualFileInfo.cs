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

    /// <summary>
    /// Opens an independent cursor at the start of the file.
    /// Concurrent calls is safe because each file reader obtains its own cursor here.
    /// </summary>
    IVirtualFile GetFile();

    IReader IReaderProvider.CreateReader(Endianness endian) => new CustomFileReader(this, endian);
}
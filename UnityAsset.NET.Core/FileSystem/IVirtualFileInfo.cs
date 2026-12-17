using UnityAsset.NET.IO;
using UnityAsset.NET.IO.Reader;

namespace UnityAsset.NET.FileSystem;

/// <summary>
/// A reusable description of logical bytes. Views borrow their source and share its lifetime.
/// The descriptor identifies the file. Several logical files can have the same path.
/// </summary>
public interface IVirtualFileInfo : IReaderProvider
{
    /// <summary>Locator used to resolve related files, including an archive entry when applicable.</summary>
    string Path { get; }
    /// <summary>Display name, which may distinguish entries at the same location.</summary>
    string Name { get; }
    /// <summary>Byte length shared by all cursors and readers opened from this descriptor.</summary>
    long Length { get; }
    /// <summary>Format of this view. A change of bytes or bounds may invalidate an earlier classification.</summary>
    FileType FileType { get; }

    /// <summary>Immediate source of a derived view. This does not imply identical byte offsets or content.</summary>
    IVirtualFileInfo? Source => null;

    /// <summary>
    /// Opens an independent cursor at the start of the file.
    /// Concurrent calls are safe while the owner is alive.
    /// </summary>
    IVirtualFile GetFile();

    IReader IReaderProvider.CreateReader(Endianness endian) => new CustomFileReader(this, endian);
}
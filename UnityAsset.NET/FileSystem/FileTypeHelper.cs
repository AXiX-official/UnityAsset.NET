using UnityAsset.NET.Enums;
using UnityAsset.NET.Files.SerializedFiles;
using UnityAsset.NET.IO;
using UnityAsset.NET.IO.Reader;

namespace UnityAsset.NET.FileSystem;

public static class FileTypeHelper
{
    public static FileType GetFileType(IVirtualFileInfo fileInfo)
    {
        var reader = new CustomFileReader(fileInfo);
        
        if (SerializedFileHeader.TryParse(reader, out _))
            return FileType.SerializedFile;
        
        reader.Position = 0;
        if (BundleFiles.Header.TryParse(reader, out _))
            return FileType.BundleFile;
        
        return FileType.ResourceFile;
    }
}

using Microsoft.Win32.SafeHandles;

namespace UnityAsset.NET.FileSystem.DirectFileSystem;

public class DirectFileInfo : IVirtualFileInfo, IDisposable
{
    private readonly Lazy<SafeFileHandle> _handle;
    public SafeFileHandle Handle => _handle.Value;
    public string Path { get; }
    public string Name { get; }
    public long Length { get; }
    public FileType FileType { get; set; }
    public IVirtualFile GetFile() => new DirectFile(Handle, 0, Length);

    public DirectFileInfo(string path)
    {
        Path = path;
        Name = System.IO.Path.GetFileName(path);
        Length = new FileInfo(path).Length;

        _handle = new Lazy<SafeFileHandle>(
            () => File.OpenHandle(path),
            LazyThreadSafetyMode.ExecutionAndPublication);

        FileType = FileTypeHelper.GetFileType(this);
    }

    public void Dispose()
    {
        if (_handle.IsValueCreated)
            _handle.Value.Dispose();
    }
}
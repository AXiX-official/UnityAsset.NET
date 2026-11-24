namespace UnityAsset.NET.FileSystem;

public interface IVirtualFileTransform
{
    public string Name { get; }

    public IFileSystem.ErrorHandler? OnError { get; set; }

    public Task<List<IVirtualFileInfo>> TransformAsync(List<IVirtualFileInfo> files,
        IProgress<LoadProgress>? progress = null);
}

public abstract class VirtualFileTransform : IVirtualFileTransform
{
    public abstract string Name { get; }

    public IFileSystem.ErrorHandler? OnError { get; set; }

    public abstract Task<List<IVirtualFileInfo>> TransformAsync(List<IVirtualFileInfo> files,
        IProgress<LoadProgress>? progress = null);
}

namespace UnityAsset.NET.FileSystem;

public interface IVirtualFileTransform
{
    string Name { get; }
    IFileSystem.ErrorHandler? OnError { get; set; }
    Task<List<IVirtualFileInfo>> TransformAsync(List<IVirtualFileInfo> files, IProgress<LoadProgress>? progress = null);
}

public abstract class VirtualFileTransform : IVirtualFileTransform
{
    public abstract string Name { get; }
    public IFileSystem.ErrorHandler? OnError { get; set; }

    public virtual Task<List<IVirtualFileInfo>> TransformAsync(List<IVirtualFileInfo> files,
        IProgress<LoadProgress>? progress = null) => Task.Run(() =>
    {
        var result = new List<IVirtualFileInfo>();
        for (var index = 0; index < files.Count; index++)
        {
            var file = files[index];
            var output = new List<IVirtualFileInfo>();
            try
            {
                Transform(file, output);
                result.AddRange(output);
            }
            catch (Exception exception)
            {
                OnError?.Invoke(file.Path, exception, $"Fail to run {Name} on {file.Name}: {exception.Message}");
                result.Add(file);
            }
            progress?.Report(new LoadProgress($"{Name}: {file.Name}", files.Count, index + 1));
        }
        return result;
    });

    protected virtual void Transform(IVirtualFileInfo fileInfo, List<IVirtualFileInfo> transformedFiles)
        => transformedFiles.Add(fileInfo);
}
namespace UnityAsset.NET.FileSystem;

/// <summary>
/// An ordered batch stage. Each stage consumes the preceding stage's logical files.
/// Use separate instances for concurrent loads because OnError is scoped to the active load.
/// </summary>
public interface IVirtualFileTransform
{
    string Name { get; }
    IFileSystem.ErrorHandler? OnError { get; set; }
    Task<List<IVirtualFileInfo>> TransformAsync(List<IVirtualFileInfo> files, IProgress<LoadProgress>? progress = null);
}

/// <summary>
/// Processes each input independently. If Transform throws, discards its output, reports the error
/// and passes through the original input. Cancellation and allocation failures propagate.
/// </summary>
public abstract class VirtualFileTransform : IVirtualFileTransform
{
    public abstract string Name { get; }
    public IFileSystem.ErrorHandler? OnError { get; set; }

    public virtual Task<List<IVirtualFileInfo>> TransformAsync(List<IVirtualFileInfo> files,
        IProgress<LoadProgress>? progress = null) => Task.Run(() =>
    {
        var result = new List<IVirtualFileInfo>(files.Count);
        for (var index = 0; index < files.Count; index++)
        {
            var file = files[index];
            var output = new List<IVirtualFileInfo>();
            try
            {
                Transform(file, output);
                result.AddRange(output);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException and not OperationCanceledException)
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
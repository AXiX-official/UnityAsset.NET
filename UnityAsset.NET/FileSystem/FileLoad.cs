namespace UnityAsset.NET.FileSystem;

/// <summary>Tracks published logical files separately from the storage owned by each file system.</summary>
internal sealed class FileLoad
{
    private readonly List<IVirtualFileInfo> _files = [];

    public List<IVirtualFileInfo> Snapshot()
    {
        lock (_files) return [.. _files];
    }

    public void Clear()
    {
        lock (_files) _files.Clear();
    }

    public void Add(IEnumerable<IVirtualFileInfo> files)
    {
        lock (_files) _files.AddRange(files);
    }

    public async Task<List<IVirtualFileInfo>> PublishAsync(List<IVirtualFileInfo> files,
        IReadOnlyList<IVirtualFileTransform> transforms, IFileSystem.ErrorHandler? onError,
        IProgress<LoadProgress>? progress)
    {
        foreach (var transform in transforms)
        {
            if (files.Count == 0) break;
            var previous = transform.OnError;
            transform.OnError = onError ?? previous;
            try
            {
                files = await transform.TransformAsync(files, progress).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException and not OperationCanceledException)
            {
                transform.OnError?.Invoke(transform.Name, exception, $"Fail to run {transform.Name}: {exception.Message}");
            }
            finally { transform.OnError = previous; }
        }
        Add(files);
        return files;
    }

    public static bool IsLeafName(string name) =>
        !string.IsNullOrEmpty(name) && name is not "." and not ".." && name.IndexOfAny(['/', '\\', ':', '*', '?', '\0']) < 0;
}

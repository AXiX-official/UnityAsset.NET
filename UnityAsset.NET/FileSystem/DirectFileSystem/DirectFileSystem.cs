using UnityAsset.NET.Extensions;

namespace UnityAsset.NET.FileSystem.DirectFileSystem;

public class DirectFileSystem : IFileSystem
{
    private readonly SemaphoreSlim _operations = new(1, 1);
    private readonly List<DirectFileInfo> _ownedFiles = new();
    private bool _disposed;

    public IFileSystem.ErrorHandler? OnError { get; set; }
    public IReadOnlyList<IVirtualFileTransform> Transforms { get; }
    public List<IVirtualFileInfo> LoadedFiles => _ownedFiles.Cast<IVirtualFileInfo>().ToList();

    public DirectFileSystem(IFileSystem.ErrorHandler? onError = null, IReadOnlyList<IVirtualFileTransform>? transforms = null)
    {
        OnError = onError;
        Transforms = transforms ?? [];
    }

    public async Task<List<IVirtualFileInfo>> LoadAsync(List<string> paths, IProgress<LoadProgress>? progress = null)
    {
        await _operations.WaitAsync();
        try
        {
            ThrowIfDisposed();
            ReleaseFiles();
            try
            {
                var files = await Task.Run(() => AddFiles(paths, progress));
                foreach (var transform in Transforms)
                {
                    if (files.Count == 0) break;
                    transform.OnError = OnError;
                    try { files = await transform.TransformAsync(files, progress); }
                    catch (Exception exception)
                    {
                        OnError?.Invoke(transform.Name, exception,
                            $"Fail to run {transform.Name}: {exception.Message}");
                    }
                }
                return files;
            }
            catch
            {
                ReleaseFiles();
                throw;
            }
        }
        finally { _operations.Release(); }
    }

    public List<IVirtualFileInfo> LoadFile(List<string> paths)
    {
        _operations.Wait();
        try
        {
            ThrowIfDisposed();
            return AddFiles(paths, null);
        }
        finally { _operations.Release(); }
    }

    private List<IVirtualFileInfo> AddFiles(List<string> paths, IProgress<LoadProgress>? progress)
    {
        var added = new List<IVirtualFileInfo>();
        foreach (var (path, index) in paths.WithIndex())
        {
            try
            {
                var file = new DirectFileInfo(path);
                _ownedFiles.Add(file);
                added.Add(file);
                progress?.Report(new LoadProgress($"DirectFileSystem: Loading {file.Name}", paths.Count, index + 1));
            }
            catch (Exception exception)
            {
                OnError?.Invoke(path, exception, $"Fail to load DirectFile {path}: {exception.Message}");
            }
        }
        return added;
    }
    
    public IReadOnlyList<IVirtualFileInfo> LoadRelated(IVirtualFileInfo anchor, string fileName)
    {
        var directory = Path.GetDirectoryName(anchor.Path);
        if (string.IsNullOrEmpty(directory))
            return [];

        try
        {
            var beside = Path.Combine(directory, fileName);
            string? found = File.Exists(beside) ? beside : null;

            found ??= Directory.GetFiles(directory, fileName, SearchOption.AllDirectories)
                .OrderBy(path => path, StringComparer.Ordinal)
                .FirstOrDefault();

            if (found is null)
                return [];

            return LoadFile([found]);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            OnError?.Invoke(anchor.Path, exception,
                $"Fail to look for {fileName} beside {anchor.Path}: {exception.Message}");
            return [];
        }
    }

    public void Clear()
    {
        _operations.Wait();
        try
        {
            ReleaseFiles();
        }
        finally { _operations.Release(); }
    }

    public void Dispose()
    {
        _operations.Wait();
        try
        {
            if (_disposed) return;
            _disposed = true;
            ReleaseFiles();
        }
        finally { _operations.Release(); }
    }

    private void ReleaseFiles()
    {
        foreach (var file in _ownedFiles)
            file.Dispose();
        _ownedFiles.Clear();
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}
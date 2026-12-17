using UnityAsset.NET.Extensions;

namespace UnityAsset.NET.FileSystem.DirectFileSystem;

public class DirectFileSystem : IFileSystem
{
    private readonly SemaphoreSlim _operations = new(1, 1);
    private readonly List<DirectFileInfo> _ownedFiles = new();
    private readonly FileLoad _load = new();
    private bool _disposed;

    public IFileSystem.ErrorHandler? OnError { get; set; }
    public IReadOnlyList<IVirtualFileTransform> Transforms { get; }
    public List<IVirtualFileInfo> LoadedFiles => _load.Snapshot();

    public DirectFileSystem(IFileSystem.ErrorHandler? onError = null, IReadOnlyList<IVirtualFileTransform>? transforms = null)
    {
        OnError = onError;
        Transforms = transforms ?? [];
    }

    public async Task<List<IVirtualFileInfo>> LoadAsync(List<string> paths, IProgress<LoadProgress>? progress = null)
    {
        await _operations.WaitAsync().ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            ReleaseFiles();
            try
            {
                var files = await Task.Run(() => AddFiles(paths, progress)).ConfigureAwait(false);
                return await _load.PublishAsync(files, Transforms, OnError, progress).ConfigureAwait(false);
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
            var files = AddFiles(paths, null);
            _load.Add(files);
            return files;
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
            catch (Exception exception) when (exception is not OutOfMemoryException and not OperationCanceledException)
            {
                OnError?.Invoke(path, exception, $"Fail to load DirectFile {path}: {exception.Message}");
            }
        }
        return added;
    }
    
    public IReadOnlyList<IVirtualFileInfo> LoadRelated(IVirtualFileInfo anchor, string fileName)
    {
        _operations.Wait();
        try
        {
            ThrowIfDisposed();
            if (!FileLoad.IsLeafName(fileName)) return [];

            var directory = Path.GetDirectoryName(Path.GetFullPath(anchor.Path));
            if (string.IsNullOrEmpty(directory)) return [];
            var beside = Path.Combine(directory, fileName);
            var found = File.Exists(beside) ? beside : Directory.EnumerateFiles(directory, fileName, SearchOption.AllDirectories)
                .OrderBy(path => path, StringComparer.Ordinal)
                .FirstOrDefault();
            if (found is null) return [];

            var files = AddFiles([found], null);
            _load.Add(files);
            return files;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            OnError?.Invoke(anchor.Path, exception,
                $"Fail to look for {fileName} beside {anchor.Path}: {exception.Message}");
            return [];
        }
        finally { _operations.Release(); }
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
        _load.Clear();
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}
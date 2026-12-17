using System.IO.Compression;
using UnityAsset.NET.Extensions;

namespace UnityAsset.NET.FileSystem.ZipFileSystem;

public sealed class ZipFileSystem : IFileSystem
{
    internal static readonly string ArchiveSeparator = "|";
    private readonly IFileSystem _source;
    private readonly List<ZipFileInfo> _entries = new();
    private readonly SemaphoreSlim _operations = new(1, 1);
    private readonly FileLoad _load = new();
    private bool _disposed;

    public IFileSystem.ErrorHandler? OnError { get; set; }
    public IReadOnlyList<IVirtualFileTransform> Transforms { get; }
    public List<IVirtualFileInfo> LoadedFiles => _load.Snapshot();

    public ZipFileSystem(IFileSystem? source = null, IFileSystem.ErrorHandler? onError = null,
        IReadOnlyList<IVirtualFileTransform>? transforms = null)
    {
        _source = source ?? new DirectFileSystem.DirectFileSystem();
        OnError = onError;
        _source.OnError ??= onError;
        Transforms = transforms ?? [];
    }

    public int SpillThreshold { get; set; } = Setting.ZipSpillThreshold;
    public string SpillDirectory { get; set; } = Setting.ZipSpillDirectory;

    public async Task<List<IVirtualFileInfo>> LoadAsync(List<string> paths, IProgress<LoadProgress>? progress = null)
    {
        await _operations.WaitAsync().ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            ClearOwnedFiles();
            var files = new List<IVirtualFileInfo>();
            var noneArchivePaths = new List<string>();
            try
            {
                await Task.Run(() =>
                {
                    foreach (var (path, index) in paths.WithIndex())
                    {
                        try
                        {
                            if (IsArchive(path))
                                Expand(path, files, progress);
                            else
                                noneArchivePaths.Add(path);
                        }
                        catch (Exception exception) when (exception is not OutOfMemoryException and not OperationCanceledException)
                        {
                            OnError?.Invoke(path, exception, $"Fail to read archive {path}: {exception.Message}");
                        }
                        progress?.Report(new LoadProgress(
                            $"ZipFileSystem: {Path.GetFileName(path)}", paths.Count, index + 1));
                    }
                }).ConfigureAwait(false);
                if (noneArchivePaths.Count > 0)
                    files.AddRange(await _source.LoadAsync(noneArchivePaths, progress).ConfigureAwait(false));
                return await _load.PublishAsync(files, Transforms, OnError, progress).ConfigureAwait(false);
            }
            catch (Exception loadError)
            {
                try { ClearOwnedFiles(); }
                catch (Exception cleanupError)
                {
                    throw new AggregateException("Archive loading and cleanup both failed.", loadError, cleanupError);
                }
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
            var added = new List<IVirtualFileInfo>();
            foreach (var path in paths)
            {
                var separator = path.IndexOf(ArchiveSeparator, StringComparison.Ordinal);
                if (separator < 0)
                {
                    added.AddRange(_source.LoadFile([path]));
                    continue;
                }
                try
                {
                    var archivePath = path[..separator];
                    var entryPath = path[(separator + ArchiveSeparator.Length)..];
                    using var archive = ZipFile.OpenRead(archivePath);
                    var entry = archive.GetEntry(entryPath);
                    if (entry is not null && !IsDirectory(entry))
                        AddEntry(archivePath, entry, archive.Entries.IndexOf(entry), added);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException and not OperationCanceledException)
                {
                    OnError?.Invoke(path, exception, $"Fail to read archive entry {path}: {exception.Message}");
                }
            }
            _load.Add(added);
            return added;
        }
        finally { _operations.Release(); }
    }
    
    public IReadOnlyList<IVirtualFileInfo> LoadRelated(IVirtualFileInfo anchor, string fileName)
    {
        _operations.Wait();
        try
        {
            ThrowIfDisposed();
            if (!FileLoad.IsLeafName(fileName)) return [];

            var separator = anchor.Path.IndexOf(ArchiveSeparator, StringComparison.Ordinal);
            if (separator < 0)
            {
                var related = _source.LoadRelated(anchor, fileName);
                _load.Add(related);
                return related;
            }

            var archivePath = anchor.Path[..separator];
            var entryDirectory = anchor.Path[(separator + ArchiveSeparator.Length)..];
            var cut = entryDirectory.LastIndexOf('/');
            var entryPath = cut < 0 ? fileName : entryDirectory[..(cut + 1)] + fileName;

            using var archive = ZipFile.OpenRead(archivePath);
            var entry = archive.GetEntry(entryPath);
            if (entry is null || IsDirectory(entry))
                return [];

            var loaded = new List<IVirtualFileInfo>();
            AddEntry(archivePath, entry, archive.Entries.IndexOf(entry), loaded);
            _load.Add(loaded);
            return loaded;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not ObjectDisposedException and not OperationCanceledException)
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
            ClearOwnedFiles();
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
            ClearOwnedFiles(disposeSource: true);
        }
        finally { _operations.Release(); }
    }

    private static bool IsArchive(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            Span<byte> head = stackalloc byte[4];
            var read = 0;
            while (read < head.Length)
            {
                var count = stream.Read(head[read..]);
                if (count == 0) return false;
                read += count;
            }
            return head.SequenceEqual("PK\x03\x04"u8) ||
                   head.SequenceEqual("PK\x05\x06"u8) ||
                   head.SequenceEqual("PK\x07\x08"u8);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void Expand(string archivePath, List<IVirtualFileInfo> into, IProgress<LoadProgress>? progress)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        foreach (var (entry, index) in archive.Entries.WithIndex())
        {
            if (IsDirectory(entry))
                continue;
            try
            {
                AddEntry(archivePath, entry, index, into);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException and not OperationCanceledException)
            {
                var path = archivePath + ArchiveSeparator + entry.FullName;
                OnError?.Invoke(path, exception, $"Fail to read archive entry {path}: {exception.Message}");
            }
            progress?.Report(new LoadProgress($"ZipFileSystem: {entry.FullName}", archive.Entries.Count, index + 1));
        }
    }

    private void AddEntry(string archivePath, ZipArchiveEntry entry, int entryIndex, List<IVirtualFileInfo> into)
    {
        using var stream = entry.Open();
        var type = FileTypeHelper.GetFileType(stream, entry.Length);
        var file = new ZipFileInfo(archivePath, entry.FullName, entryIndex, entry.Length, type, Materialise);
        _entries.Add(file);
        into.Add(file);
    }

    private static bool IsDirectory(ZipArchiveEntry entry)
        => entry.FullName.EndsWith('/') || entry.Name.Length == 0;

    private ZipEntryStorage Materialise(ZipFileInfo info)
    {
        try
        {
            using var archive = ZipFile.OpenRead(info.ArchivePath);
            if (info.EntryIndex < 0 || info.EntryIndex >= archive.Entries.Count)
                throw new InvalidDataException($"Entry {info.Path} is no longer at its listed directory position.");
            var entry = archive.Entries[info.EntryIndex];
            if (!string.Equals(entry.FullName, info.EntryPath, StringComparison.Ordinal) || entry.Length != info.Length)
                throw new InvalidDataException($"Entry {info.Path} changed name or size since it was listed.");

            if (entry.Length <= SpillThreshold)
                return ZipEntryStorage.InMemory(ReadEntry(entry));

            var spillPath = Spill(entry);
            try
            {
                return ZipEntryStorage.OnDisk(
                    File.OpenHandle(spillPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete),
                    entry.Length, spillPath, TryDelete);
            }
            catch
            {
                TryDelete(spillPath);
                throw;
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not OperationCanceledException)
        {
            OnError?.Invoke(info.Path, exception, $"Fail to read {info.EntryPath}: {exception.Message}");
            throw;
        }
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry)
    {
        var data = new byte[checked((int)entry.Length)];
        using var stream = entry.Open();
        stream.ReadExactly(data);
        if (stream.ReadByte() != -1)
            throw new InvalidDataException($"Entry {entry.FullName} contains more bytes than its declared length.");
        return data;
    }

    private string Spill(ZipArchiveEntry entry)
    {
        var directory = string.IsNullOrWhiteSpace(SpillDirectory) ? Setting.ZipSpillDirectory : SpillDirectory;
        Directory.CreateDirectory(directory);
        var spillPath = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".bin");
        try
        {
            using var source = entry.Open();
            using var target = new FileStream(spillPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            source.CopyTo(target);
            if (target.Length != entry.Length)
                throw new InvalidDataException($"Entry {entry.FullName} does not match its declared length.");
            return spillPath;
        }
        catch
        {
            TryDelete(spillPath);
            throw;
        }
    }

    private void ClearOwnedFiles(bool disposeSource = false)
    {
        List<Exception>? errors = null;
        // An error callback is user code and can itself throw. Release every owner before propagating it.
        foreach (var entry in _entries)
        {
            try { entry.Dispose(); }
            catch (Exception exception) { (errors ??= new()).Add(exception); }
        }
        _entries.Clear();
        try
        {
            if (disposeSource)
                _source.Dispose();
            else
                _source.Clear();
        }
        catch (Exception exception) { (errors ??= new()).Add(exception); }
        finally { _load.Clear(); }

        if (errors is not null)
            throw new AggregateException("One or more archive resources could not be cleaned up.", errors);
    }

    private void TryDelete(string spillPath)
    {
        try { File.Delete(spillPath); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            OnError?.Invoke(spillPath, exception, $"Fail to delete spilled entry {spillPath}: {exception.Message}");
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}
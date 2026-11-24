using System.IO.Compression;
using UnityAsset.NET.Extensions;

namespace UnityAsset.NET.FileSystem.ZipFileSystem;

public sealed class ZipFileSystem : IFileSystem
{
    internal static readonly string ArchiveSeparator = "|";
    private readonly IFileSystem _source;
    
    private readonly List<ZipFileInfo> _entries = new();
    
    public IFileSystem.ErrorHandler? OnError { get; set; }
    public IReadOnlyList<IVirtualFileTransform> Transforms { get; }
    public List<IVirtualFileInfo> LoadedFiles { get; private set; } = new();

    public ZipFileSystem(IFileSystem? source = null, IFileSystem.ErrorHandler? onError = null, IReadOnlyList<IVirtualFileTransform>? transforms = null)
    {
        _source = source ?? new DirectFileSystem.DirectFileSystem();
        OnError = onError;
        _source.OnError ??= onError;
        Transforms = transforms ?? [];
    }

    /// <summary>
    /// Entries above <see cref="SpillThreshold"/>  bytes are inflated to a temp file instead of a buffer.
    /// </summary>
    public long SpillThreshold { get; set; } = Setting.ZipSpillThreshold;

    /// <summary>
    /// Where an entry above <see cref="SpillThreshold"/> is written.
    /// </summary>
    public string SpillDirectory { get; set; } = Setting.ZipSpillDirectory;
    
    public async Task<List<IVirtualFileInfo>> LoadAsync(List<string> paths, IProgress<LoadProgress>? progress = null)
    {
        var files = new List<IVirtualFileInfo>();
        var noneArchivePaths = new List<string>();
        
        ReleaseEntries();
        LoadedFiles = new List<IVirtualFileInfo>();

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
                    catch (Exception exception)
                    {
                        OnError?.Invoke(path, exception, $"Fail to read archive {path}: {exception.Message}");
                    }

                    progress?.Report(new LoadProgress(
                        $"ZipFileSystem: {Path.GetFileName(path)}", paths.Count, index + 1));
                }
            });

            if (noneArchivePaths.Count > 0)
            {
                files.AddRange(await _source.LoadAsync(noneArchivePaths, progress));
            }

            files = await RunTransformsAsync(files, progress);
        }
        catch
        {
            ReleaseEntries();
            throw;
        }

        LoadedFiles = files;
        return files;
    }

    public void Clear()
    {
        ReleaseEntries();
        LoadedFiles = new List<IVirtualFileInfo>();
        _source.Clear();
    }

    private async Task<List<IVirtualFileInfo>> RunTransformsAsync(
        List<IVirtualFileInfo> files,
        IProgress<LoadProgress>? progress)
    {
        foreach (var transform in Transforms)
        {
            if (files.Count == 0)
                break;

            transform.OnError = OnError;
            try
            {
                files = await transform.TransformAsync(files, progress);
            }
            catch (Exception exception)
            {
                OnError?.Invoke(transform.Name, exception,
                    $"Fail to run {transform.Name}: {exception.Message}");
            }
        }

        return files;
    }

    private static bool IsArchive(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            Span<byte> head = stackalloc byte[4];
            if (stream.Read(head) < 4)
                return false;

            // PK\3\4 (a normal archive), PK\5\6 (an empty one), PK\7\8 (spanned).
            return head[0] == (byte)'P' && head[1] == (byte)'K' && head[2] is 3 or 5 or 7;
        }
        catch
        {
            return false;
        }
    }
    
    private ZipEntryStorage Materialise(ZipFileInfo info)
    {
        try
        {
            using var archive = ZipFile.OpenRead(info.ArchivePath);
            var entry = archive.GetEntry(info.EntryPath)
                        ?? throw new FileNotFoundException(
                            $"Entry {info.EntryPath} is no longer in {info.ArchivePath}.");
            
            if (entry.Length <= SpillThreshold)
                return ZipEntryStorage.InMemory(ReadEntry(entry));

            var spillPath = Spill(entry);
            try
            {
                return ZipEntryStorage.OnDisk(
                    File.OpenHandle(spillPath), entry.Length, spillPath);
            }
            catch
            {
                TryDelete(spillPath);
                throw;
            }
        }
        catch (Exception exception)
        {
            OnError?.Invoke(info.Path, exception, $"Fail to read {info.EntryPath}: {exception.Message}");
            throw;
        }
    }

    private void Expand(string archivePath, List<IVirtualFileInfo> into, IProgress<LoadProgress>? progress)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        var entries = archive.Entries.Where(entry => !IsDirectory(entry)).ToList();
        
        foreach (var (entry, index) in entries.WithIndex())
        {
            progress?.Report(new LoadProgress($"ZipFileSystem: {entry.FullName}", entries.Count, index + 1));
            
            var file = new ZipFileInfo(archivePath, entry.FullName, entry.Length, Materialise);

            _entries.Add(file);
            into.Add(file);
        }
    }

    /// <summary>A directory entry carries no content and no name worth reporting.</summary>
    private static bool IsDirectory(ZipArchiveEntry entry)
        => entry.FullName.EndsWith('/') || entry.Name.Length == 0;
    
    private static byte[] ReadEntry(ZipArchiveEntry entry)
    {
        var length = checked((int)entry.Length);
        var data = new byte[length];
        using var stream = entry.Open();

        var read = 0;
        while (read < length)
        {
            var count = stream.Read(data, read, length - read);
            if (count == 0)
                break;

            read += count;
        }

        // A central directory that disagrees with the payload is a damaged archive, not something to pad.
        return read == length ? data : data[..read];
    }

    private string Spill(ZipArchiveEntry entry)
    {
        var directory = string.IsNullOrWhiteSpace(SpillDirectory) ? Setting.ZipSpillDirectory : SpillDirectory;
        Directory.CreateDirectory(directory);

        var spillPath = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".bin");
        using var source = entry.Open();
        using var target = File.Create(spillPath);
        source.CopyTo(target);
        return spillPath;
    }

    /// <summary>Releases every entry of the current load, including the ones a stage consumed and anything spilled.</summary>
    private void ReleaseEntries()
    {
        foreach (var entry in _entries)
        {
            // The handle has to go before the file can be deleted on Windows, so this order is not cosmetic.
            entry.Dispose();

            if (entry.SpillPath is { } spillPath)
                TryDelete(spillPath);
        }

        _entries.Clear();
    }

    /// <summary>
    /// Deletes a spilled payload. A temp file that will not delete is reported rather than hidden: it is the caller's
    /// disk, and a temp directory quietly filling up is the kind of failure only noticed when it is too late.
    /// </summary>
    private void TryDelete(string spillPath)
    {
        try
        {
            File.Delete(spillPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            OnError?.Invoke(spillPath, exception, $"Fail to delete spilled entry {spillPath}: {exception.Message}");
        }
    }
    
    public List<IVirtualFileInfo> LoadFile(List<string> paths)
    {
        var directFiles = paths.Where(p => !p.Contains(ArchiveSeparator)).ToList();
        var archiveFiles = paths.Where(p => p.Contains(ArchiveSeparator)).ToList();
        
        var addedFiles = _source.LoadFile(directFiles);
        
        foreach (var group in archiveFiles
                     .Select(p => p.Split(ArchiveSeparator, 2))
                     .Where(parts => parts.Length == 2)
                     .GroupBy(parts => parts[0], parts => parts[1], StringComparer.Ordinal))
        {
            using var archive = ZipFile.OpenRead(group.Key);
            foreach (var entryName in group)
            {
                var entry = archive.GetEntry(entryName);
                if (entry is null) continue;
                addedFiles.Add(new ZipFileInfo(group.Key, entry.FullName, entry.Length, Materialise));
            }
        }

        return addedFiles;
    }
}
using System.IO.Compression;
using UnityAsset.NET.FileSystem;
using UnityAsset.NET.FileSystem.DirectFileSystem;
using UnityAsset.NET.FileSystem.ZipFileSystem;
using Xunit;

namespace UnityAsset.NET.Tests;

public sealed class FileSystemContractTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory();
    public void Dispose() => _temp.Delete(recursive: true);

    public enum Storage { Direct, ZipWithPlainFile, ZipMemory, ZipDisk }

    public static TheoryData<Storage> Stores => new(Enum.GetValues<Storage>());

    private (IFileSystem System, string Path) Prepare(Storage storage, byte[] bytes,
        params IVirtualFileTransform[] stages)
    {
        string path = Path.Combine(_temp.FullName, "input.bin");
        if (storage is Storage.Direct or Storage.ZipWithPlainFile)
        {
            File.WriteAllBytes(path, bytes);
            File.WriteAllBytes(Path.Combine(_temp.FullName, "side"), [42]);
        }
        else
        {
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            using (var stream = zip.CreateEntry("dir/input.bin").Open()) stream.Write(bytes);
            using (var stream = zip.CreateEntry("dir/side").Open()) stream.WriteByte(42);
        }

        IFileSystem system = storage == Storage.Direct
            ? new DirectFileSystem(transforms: stages)
            : new ZipFileSystem(transforms: stages)
            {
                SpillDirectory = _temp.FullName,
                SpillThreshold = storage == Storage.ZipDisk ? 0 : int.MaxValue
            };
        return (system, path);
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task LoadAsync_PublishesLogicalViewsAndResolvesRawCompanions(Storage storage)
    {
        var first = BundleTransformTests.Bundle(1);
        var second = BundleTransformTests.Bundle(2);
        var (system, path) = Prepare(storage, [9, ..first, ..second],
            new FakeHeaderTransform(1, f => f.Name.EndsWith("input.bin")), new MultipleBundleTransform());
        using var owner = system;
        var results = await system.LoadAsync([path]);
        var entries = results.Where(f => f.FileType == FileType.BundleFile).ToArray();
        Assert.Equal(2, entries.Length);
        Assert.Equal(results, system.LoadedFiles);
        var count = results.Count;
        results.Clear();
        system.LoadedFiles.Clear();
        Assert.Equal(count, system.LoadedFiles.Count);

        Assert.Equal(first, entries[0].GetFile().ReadBytes(96));
        Assert.Equal(second, entries[1].GetFile().ReadBytes(96));
        var sibling = Assert.Single(system.LoadRelated(entries[1], "side"));
        Assert.Equal(42, sibling.CreateReader().ReadByte());
        Assert.Same(sibling, system.LoadedFiles.Last());
        Assert.Empty(system.LoadRelated(entries[1], "*"));
        Assert.Empty(system.LoadRelated(entries[1], "../side"));
        Assert.Empty(system.LoadRelated(entries[1], "missing"));

        var raw = Assert.Single(system.LoadFile([entries[0].Path]));
        Assert.Equal(9, raw.CreateReader().ReadByte());
        Assert.Equal(count + 2, system.LoadedFiles.Count);
        var cursor = entries[0].GetFile();
        if (storage == Storage.ZipDisk)
            Assert.Contains(_temp.GetFiles("*.bin"), f => f.FullName != path);
        system.Clear();
        Assert.Empty(system.LoadedFiles);
        Assert.Throws<ObjectDisposedException>(() => cursor.ReadBytes(1));
        Assert.Throws<ObjectDisposedException>(() => entries[0].GetFile());
        Assert.Throws<ObjectDisposedException>(() => sibling.GetFile());
        Assert.Throws<ObjectDisposedException>(() => raw.GetFile());
        if (storage == Storage.ZipDisk) Assert.Single(_temp.GetFiles());
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task Reload_ReleasesOldStorageAndDisposeRejectsFurtherLoads(Storage storage)
    {
        var (system, path) = Prepare(storage, [1, 2, 3]);
        using var owner = system;
        var file = (await system.LoadAsync([path]))[0];
        var cursor = file.GetFile();
        var next = (await system.LoadAsync([path]))[0];
        Assert.Throws<ObjectDisposedException>(() => file.GetFile());
        Assert.Throws<ObjectDisposedException>(() => cursor.ReadBytes(1));
        Assert.Equal(1, next.CreateReader().ReadByte());
        system.Dispose();
        Assert.Empty(system.LoadedFiles);
        Assert.Throws<ObjectDisposedException>(() => system.LoadRelated(next, "side"));
        Assert.Throws<ObjectDisposedException>(() => system.LoadFile([path]));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => system.LoadAsync([path]));
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task CancelledStage_ReleasesMaterializedFilesAndRestoresHandler(Storage storage)
    {
        var stage = new CancelStage();
        IFileSystem.ErrorHandler handler = (_, _, _) => { };
        stage.OnError = handler;
        var (system, path) = Prepare(storage, [1, 2, 3], stage);
        using var owner = system;
        system.OnError = (_, _, _) => { };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => system.LoadAsync([path]));
        Assert.Empty(system.LoadedFiles);
        Assert.Same(handler, stage.OnError);
        Assert.Throws<ObjectDisposedException>(() => stage.Opened!.GetFile());
        if (storage == Storage.ZipDisk) Assert.Single(_temp.GetFiles());
    }

    private sealed class CancelStage : VirtualFileTransform
    {
        public override string Name => "Cancel";
        public IVirtualFileInfo? Opened { get; private set; }

        protected override void Transform(IVirtualFileInfo fileInfo, List<IVirtualFileInfo> transformedFiles)
        {
            Opened = fileInfo;
            fileInfo.GetFile();
            throw new OperationCanceledException();
        }
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task Open_ConcurrentReadersHaveIndependentCursors(Storage storage)
    {
        var (system, path) = Prepare(storage, [1, 2, 3, 4]);
        using var owner = system;
        var file = (await system.LoadAsync([path]))[0];
        await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Task.Run(() =>
        {
            var cursor = file.GetFile();
            cursor.Position = i % 4;
            Assert.Equal(i % 4 + 1, cursor.ReadBytes(1)[0]);
            Assert.Equal(0x01020304, file.CreateReader().ReadInt32());
        })));
        if (storage == Storage.ZipDisk) Assert.Equal(2, _temp.GetFiles().Length);
    }
}

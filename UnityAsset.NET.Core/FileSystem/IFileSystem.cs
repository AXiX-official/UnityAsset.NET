namespace UnityAsset.NET.FileSystem
{
    public interface IFileSystem : IDisposable
    {
        public delegate void ErrorHandler(string filePath, Exception ex, string errorMessage);
        public ErrorHandler? OnError { get; set; }

        /// <summary>Snapshot of logical results from the current load, including subsequent additions.</summary>
        public List<IVirtualFileInfo> LoadedFiles { get; }

        /// <summary>Replaces the previous load and applies configured transforms in order after enumeration.</summary>
        public Task<List<IVirtualFileInfo>> LoadAsync(List<string> paths, IProgress<LoadProgress>? progress = null);

        public Task<List<IVirtualFileInfo>> LoadDirectoryAsync(string directoryPath, IProgress<LoadProgress>? progress = null)
        {
            string[] filePaths = Directory.GetFiles(directoryPath, "*", SearchOption.AllDirectories);
            return LoadAsync(filePaths.ToList(), progress);
        }

        /// <summary>Releases owned storage and removes all results. The file system can be reused.</summary>
        public void Clear();
        void IDisposable.Dispose() => Clear();

        /// <summary>Adds exact locators without running batch transforms or expanding containers.</summary>
        public List<IVirtualFileInfo> LoadFile(List<string> paths);

        /// <summary>
        /// Adds a raw companion by leaf name relative to the anchor's path. Returns an empty list if absent.
        /// Directory components and wildcards are not accepted.
        /// </summary>
        public IReadOnlyList<IVirtualFileInfo> LoadRelated(IVirtualFileInfo anchor, string fileName);
    }
}
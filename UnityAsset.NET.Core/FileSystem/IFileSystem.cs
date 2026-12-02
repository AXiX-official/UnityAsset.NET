namespace UnityAsset.NET.FileSystem
{
    public interface IFileSystem : IDisposable
    {
        public delegate void ErrorHandler(string filePath, Exception ex, string errorMessage);
        public ErrorHandler? OnError { get; set; }
        public List<IVirtualFileInfo> LoadedFiles { get; }
        public Task<List<IVirtualFileInfo>> LoadAsync(List<string> paths, IProgress<LoadProgress>? progress = null);
        public Task<List<IVirtualFileInfo>> LoadDirectoryAsync(string directoryPath, IProgress<LoadProgress>? progress = null)
        {
            string[] filePaths = Directory.GetFiles(directoryPath, "*", SearchOption.AllDirectories);
            return LoadAsync(filePaths.ToList(), progress);
        }
        public void Clear();
        void IDisposable.Dispose() => Clear();
        
        public List<IVirtualFileInfo> LoadFile(List<string> paths);

        public IReadOnlyList<IVirtualFileInfo> LoadRelated(IVirtualFileInfo anchor, string fileName);
    }
}
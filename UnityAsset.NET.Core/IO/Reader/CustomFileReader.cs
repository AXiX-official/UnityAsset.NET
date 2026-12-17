using UnityAsset.NET.FileSystem;

namespace UnityAsset.NET.IO.Reader
{
    /// <summary>
    /// Opens a private file cursor. Reads borrow in-memory content when available, otherwise
    /// use a reusable window or read large requests directly into the destination.
    /// </summary>
    public class CustomFileReader : BufferedReader
    {
        private readonly IVirtualFile _data;
        private byte[]? _storage;
        private int _windowCapacity;
        private readonly bool _sourceInMem;

        public CustomFileReader(IVirtualFileInfo fileInfo, Endianness endian = Endianness.BigEndian,
            int bufferSize = 8192) : base(endian)
        {
            if (bufferSize <= 0) throw new ArgumentOutOfRangeException(nameof(bufferSize));
            _data = fileInfo.GetFile();
            _windowCapacity = bufferSize;
            Position = _data.Position;
            if (_data is IInMemoryFile inMem)
            {
                _sourceInMem = true;
                SetBuffer(0, inMem.Content);
            }
        }

        public override long Length => _data.Length;

        internal void LimitWindowSize(ulong length)
        {
            if (_sourceInMem || length == 0) return;
            _windowCapacity = (int)Math.Min(length, (ulong)_windowCapacity);
        }

        private protected override void LoadBuffer(long position)
        {
            _storage ??= new byte[_windowCapacity];
            _data.Position = position;
            // A failed read can still overwrite bytes in the previous window.
            SetBuffer(position, default);
            int count = (int)_data.Read(_storage, 0, (uint)_storage.Length);
            if (count == 0) throw new EndOfStreamException();
            SetBuffer(position, _storage.AsMemory(0, count));
        }

        public override int Read(Span<byte> buffer, int offset, int count)
        {
            if (_sourceInMem || count < _windowCapacity)
                return base.Read(buffer, offset, count);

            IReader.ValidCount(buffer.Length, offset, count, nameof(offset), nameof(count));

            int target = (int)Math.Min(count, Length - Position);
            if (target == 0) return 0;
            _data.Position = Position;
            int direct = 0;
            while (direct < target)
            {
                int n = (int)_data.Read(buffer, (uint)(offset + direct), (uint)(target - direct));
                if (n == 0) throw new EndOfStreamException();
                direct += n;
                Position += n;
            }
            return direct;
        }

        public override ReadOnlySpan<byte> ReadSpan(int count) =>
            count > BufferRemaining ? ReadBytes(count) : base.ReadSpan(count);
    }

    /// <summary>Opens independent cursors through the supplied virtual file and forwards its known range mappings.</summary>
    public class CustomFileReaderProvider : IReaderProvider, IReaderRangeProvider
    {
        public readonly IVirtualFileInfo FileInfo;

        public CustomFileReaderProvider(IVirtualFileInfo fileInfo)
        {
            FileInfo = fileInfo;
        }

        public IReader CreateReader(Endianness endian = Endianness.BigEndian) => FileInfo.CreateReader(endian);

        public bool TryGetReadRange(ulong offset, ulong length, out ReaderRange range)
        {
            if (FileInfo is IReaderRangeProvider provider)
                return provider.TryGetReadRange(offset, length, out range);
            range = default;
            return false;
        }
    }
}
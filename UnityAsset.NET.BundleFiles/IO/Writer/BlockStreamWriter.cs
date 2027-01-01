using SevenZip.Compression.LZMA;
using UnityAsset.NET.BundleFiles;

namespace UnityAsset.NET.IO.Writer
{
    // Only used for Bundle block Serializing
    public abstract class BlockStreamWriter : IWriter, IDisposable
    {
        public static long InMemorySizeLimit = 64 * 1024 * 1024; //64MB
        protected bool IsMemoryStream = true;
        protected readonly CompressionType CompressionType;
        protected readonly int ChunkSize;
        protected Stream Stream;
        private bool _finished;
        public readonly List<StorageBlockInfo> BlockInfos = new();
        private long _alignBeginOffset;
        protected readonly bool AlignBlock;

        protected BlockStreamWriter(CompressionType compressionType, int chunkSize, bool alignBlock = false)
        {
            CompressionType = compressionType;
            ChunkSize = chunkSize;
            Stream = new MemoryStream();
            Endian = Endianness.BigEndian;
            AlignBlock = alignBlock;
        }

        protected static int AlignChunkSize(int chunkSize) =>
            chunkSize > int.MaxValue - 15 ? int.MaxValue - 15 : (chunkSize + 15) & ~15;

        public static BlockStreamWriter GetBlockWriter(CompressionType compressionType, int? chunkSize = null, bool alignBlock = false)
        {
            if (chunkSize is <= 0)
                throw new ArgumentOutOfRangeException(nameof(chunkSize), "A block size must be positive.");

            var defaultChunkSize = chunkSize
                                   ?? (compressionType == CompressionType.Lzma ? Int32.MaxValue : Setting.DefaultChunkSize);
            return compressionType switch
            {
                CompressionType.None => new NoneCompressionBlockStreamWriter(compressionType, defaultChunkSize, alignBlock),
                CompressionType.Lz4 => new Lz4CompressionBlockStreamWriter(compressionType, defaultChunkSize, alignBlock),
                CompressionType.Lz4HC => new Lz4CompressionBlockStreamWriter(compressionType, defaultChunkSize, alignBlock),
                CompressionType.Lzma => new LzmaCompressionBlockStreamWriter(compressionType, defaultChunkSize, alignBlock),
                _ => throw new ArgumentOutOfRangeException(nameof(compressionType), compressionType, null)
            };
        }

        public void SetAlignBegin()
        {
            _alignBeginOffset = Position;
        }

        # region ISeek

        public virtual long Position
        {
            get => throw new NotImplementedException();
            set => throw new NotImplementedException();
        }

        public long Length => throw new NotImplementedException();

        #endregion

        void IWriter.Align(uint alignment)
        {
            if (alignment == 0)
                throw new ArgumentOutOfRangeException(nameof(alignment));

            var offset = (Position - _alignBeginOffset) % alignment;
            if (offset != 0)
            {
                var step = alignment - offset;
                ((IWriter)this).WriteBytes(0, (ulong)step);
            }
        }

        # region IWriter

        public Endianness Endian { get; set; }
        public abstract void WriteByte(byte value);
        public abstract void WriteBytes(ReadOnlySpan<byte> bytes);
        public abstract ulong WriteBytes(IReader reader);
        public abstract void WriteStream(Stream stream);

        # endregion

        public virtual void Finish()
        {
            _finished = true;
        }

        protected abstract void CheckMemoryLimit();

        public virtual void Dispose()
        {
            Stream.Dispose();
        }

        public Stream GetDataStream()
        {
            if (!_finished)
                throw new InvalidOperationException("Call Finish() first");

            Stream.Position = 0;
            return Stream;
        }
    }

    public class NoneCompressionBlockStreamWriter : BlockStreamWriter
    {
        public NoneCompressionBlockStreamWriter(CompressionType compressionType, int chunkSize, bool alignBlock = false)
            : base(compressionType, alignBlock ? AlignChunkSize(chunkSize) : chunkSize, alignBlock)
        {

        }

        public override long Position
        {
            get => Stream.Position;
            set => throw new NotImplementedException();
        }

        public override void WriteByte(byte value)
        {
            Stream.WriteByte(value);
            CheckMemoryLimit();
        }

        public override void WriteBytes(ReadOnlySpan<byte> bytes)
        {
            Stream.Write(bytes);
            CheckMemoryLimit();
        }

        public override ulong WriteBytes(IReader reader)
        {
            var pos = Stream.Position;
            var bufferLength = Math.Min(8196, reader.Length);
            var tempBuffer = new byte[bufferLength];
            while (reader.Remaining > 0)
            {
                var bytesRead = reader.Read(tempBuffer, 0, (int)bufferLength);
                Stream.Write(tempBuffer, 0, bytesRead);
                CheckMemoryLimit();
            }

            return (ulong)(Stream.Position - pos);
        }

        public override void WriteStream(Stream stream)
        {
            stream.CopyTo(Stream);
            CheckMemoryLimit();
        }

        public override void Finish()
        {
            var totalSize = Stream.Length;
            while (totalSize > 0)
            {
                var chunkSize = Math.Min(totalSize, ChunkSize);
                BlockInfos.Add(new StorageBlockInfo((uint)chunkSize, (uint)chunkSize, (StorageBlockFlags)CompressionType.None, AlignBlock ? checked((ulong)(Stream.Position - totalSize)) : null));
                totalSize -= chunkSize;
            }

            base.Finish();
        }

        protected override void CheckMemoryLimit()
        {
            if (IsMemoryStream && Stream.Length >= InMemorySizeLimit)
            {
                var path = Setting.CreateBlockSpillFile();
                var newStream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite, 4096,
                    FileOptions.DeleteOnClose);
                Stream.Position = 0;
                Stream.CopyTo(newStream);
                Stream.Dispose();
                Stream = newStream;
                IsMemoryStream = false;
            }
        }
    }

    public class Lz4CompressionBlockStreamWriter : BlockStreamWriter
    {
        private readonly byte[] _buffer;
        private int _bufferPos;
        private int BuffRemaining => ChunkSize - _bufferPos;
        private long _position;

        public Lz4CompressionBlockStreamWriter(CompressionType compressionType, int chunkSize, bool alignBlock = false)
            : base(compressionType, chunkSize, alignBlock)
        {
            _buffer = new byte[ChunkSize];
        }

        public override long Position
        {
            get => _position;
            set => throw new NotImplementedException();
        }

        public override void WriteByte(byte value)
        {
            if (BuffRemaining == 0)
                FlushBlock();
            _buffer[_bufferPos++] = value;
            _position++;
        }

        public override void WriteBytes(ReadOnlySpan<byte> bytes)
        {
            int offset = 0;
            var remaining = bytes.Length;
            while (remaining > 0)
            {
                int toCopy = Math.Min(remaining, BuffRemaining);
                bytes.Slice(offset, toCopy)
                    .CopyTo(_buffer.AsSpan(_bufferPos, toCopy));

                offset += toCopy;
                remaining -= toCopy;
                _bufferPos += toCopy;

                if (BuffRemaining == 0)
                {
                    FlushBlock();
                }
            }

            _position += bytes.Length;
        }

        public override ulong WriteBytes(IReader reader)
        {
            ulong totalBytesRead = 0;
            while (reader.Remaining > 0)
            {
                var bytesRead = reader.Read(_buffer, _bufferPos, BuffRemaining);
                _position += bytesRead;
                _bufferPos += bytesRead;
                totalBytesRead += (uint)bytesRead;

                if (BuffRemaining == 0)
                {
                    FlushBlock();
                }
            }

            return totalBytesRead;
        }

        public override void WriteStream(Stream stream)
        {
            while (stream.Position < stream.Length)
            {
                var bytesRead = stream.Read(_buffer, _bufferPos, BuffRemaining);
                _position += bytesRead;
                _bufferPos += bytesRead;

                if (BuffRemaining == 0)
                {
                    FlushBlock();
                }
            }
        }

        private void FlushBlock()
        {
            var compressed = Compression.CompressToStream(_buffer.AsSpan(0, _bufferPos), CompressionType);

            var blockStart = (ulong)Stream.Position;
            
            if (compressed.Length < ChunkSize)
            {
                compressed.CopyTo(Stream);
                BlockInfos.Add(new StorageBlockInfo((uint)_bufferPos, (uint)compressed.Length, (StorageBlockFlags)CompressionType));
            }
            else
            {
                Stream.Write(_buffer, 0, ChunkSize);
                BlockInfos.Add(new StorageBlockInfo((uint)ChunkSize, (uint)ChunkSize, (StorageBlockFlags)CompressionType.None));
            }

            if (AlignBlock)
            {
                BlockInfos[^1].Offset = blockStart;
                var pad = (16 - (int)(Stream.Position % 16)) % 16;
                for (var i = 0; i < pad; i++) Stream.WriteByte(0);
            }

            CheckMemoryLimit();

            _bufferPos = 0;
        }

        public override void Finish()
        {
            if (_bufferPos > 0)
                FlushBlock();
            base.Finish();
        }

        protected override void CheckMemoryLimit()
        {
            if (IsMemoryStream && Stream.Length >= InMemorySizeLimit)
            {
                var path = Setting.CreateBlockSpillFile();
                var newStream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite, 4096,
                    FileOptions.DeleteOnClose);
                Stream.Position = 0;
                Stream.CopyTo(newStream);
                Stream.Dispose();
                Stream = newStream;
                IsMemoryStream = false;
            }
        }
    }

    public class LzmaCompressionBlockStreamWriter : BlockStreamWriter
    {
        private Stream _bufferStream;
        private long BuffRemaining => ChunkSize - _bufferStream.Position;
        private bool _isBufferInMemory = true;
        private long _position;

        public LzmaCompressionBlockStreamWriter(CompressionType compressionType, int chunkSize, bool alignBlock)
            : base(compressionType, alignBlock ? AlignChunkSize(chunkSize) : chunkSize, alignBlock)
        {
            _bufferStream = new MemoryStream();
        }

        public override long Position
        {
            get => _position;
            set => throw new NotImplementedException();
        }

        public override void WriteByte(byte value)
        {
            if (BuffRemaining == 0)
                FlushBlock();
            _bufferStream.WriteByte(value);
            _position++;
            CheckMemoryLimit();
        }

        public override void WriteBytes(ReadOnlySpan<byte> bytes)
        {
            int offset = 0;
            var remaining = bytes.Length;
            while (remaining > 0)
            {
                int toCopy = (int)Math.Min(remaining, BuffRemaining);
                _bufferStream.Write(bytes.Slice(offset, toCopy));
                CheckMemoryLimit();

                offset += toCopy;
                remaining -= toCopy;

                if (BuffRemaining == 0)
                {
                    FlushBlock();
                }
            }

            _position += bytes.Length;
        }

        public override ulong WriteBytes(IReader reader)
        {
            var bufferLength = Math.Min(8196, reader.Length);
            var tempBuffer = new byte[bufferLength];
            var totalBytesRead = 0;
            while (reader.Remaining > 0)
            {
                var bytesRead = reader.Read(tempBuffer, 0, (int)bufferLength);
                WriteBytes(tempBuffer.AsSpan(0, bytesRead));
                CheckMemoryLimit();
                totalBytesRead += bytesRead;
            }

            return (ulong)totalBytesRead;
        }

        public override void WriteStream(Stream stream)
        {
            var bufferLength = Math.Min(8196, stream.Length);
            var tempBuffer = new byte[bufferLength];
            while (stream.Position < stream.Length)
            {
                var bytesRead = stream.Read(tempBuffer, 0, (int)bufferLength);
                WriteBytes(tempBuffer.AsSpan(0, bytesRead));
                CheckMemoryLimit();
            }
        }

        private void FlushBlock()
        {
            var encoder = new Encoder();
            using var compressedStream = new MemoryStream();
            encoder.WriteCoderProperties(compressedStream);
            _bufferStream.Position = 0;
            encoder.Code(_bufferStream, compressedStream, -1, -1, null);

            BlockInfos.Add(new StorageBlockInfo((uint)_bufferStream.Length, (uint)compressedStream.Length,
                (StorageBlockFlags)CompressionType.Lzma, AlignBlock ? checked((ulong)Stream.Position) : null));

            compressedStream.Position = 0;
            compressedStream.CopyTo(Stream);

            if (AlignBlock)
            {
                var pad = (16 - (int)(Stream.Position % 16)) % 16;
                for (var i = 0; i < pad; i++) Stream.WriteByte(0);
            }

            _bufferStream = new MemoryStream();
            _isBufferInMemory = true;
        }

        public override void Finish()
        {
            if (_bufferStream.Length > 0)
                FlushBlock();
            base.Finish();
        }

        protected override void CheckMemoryLimit()
        {
            if (_isBufferInMemory && _bufferStream.Length >= InMemorySizeLimit)
            {
                var path = Setting.CreateBlockSpillFile();
                var newStream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite, 4096,
                    FileOptions.DeleteOnClose);
                _bufferStream.Position = 0;
                _bufferStream.CopyTo(newStream);
                _bufferStream.Dispose();
                _bufferStream = newStream;
                _isBufferInMemory = false;
            }

            if (IsMemoryStream && !_isBufferInMemory)
            {
                var path = Setting.CreateBlockSpillFile();
                var newStream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite, 4096,
                    FileOptions.DeleteOnClose);
                Stream.Position = 0;
                Stream.CopyTo(newStream);
                Stream.Dispose();
                Stream = newStream;
                IsMemoryStream = false;
            }
        }

        public override void Dispose()
        {
            base.Dispose();
            _bufferStream.Dispose();
        }
    }
}
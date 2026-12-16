using UnityAsset.NET.Files;

namespace UnityAsset.NET.IO
{
    /// <summary>
    /// A reusable source of independent readers. Multiple callers can create and use readers concurrently.
    /// </summary>
    public interface IReaderProvider : IFile
    {
        /// <summary>
        /// Opens an independent reader at position zero with the requested byte order.
        /// </summary>
        public IReader CreateReader(Endianness endian = Endianness.BigEndian);

        ulong IFile.WriteBytes(IWriter writer)
        {
            return writer.WriteBytes(CreateReader());
        }
    }
}
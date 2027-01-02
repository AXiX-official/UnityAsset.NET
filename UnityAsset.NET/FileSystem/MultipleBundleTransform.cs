using UnityAsset.NET.BundleFiles;
using UnityAsset.NET.IO;
using UnityAsset.NET.IO.Reader;

namespace UnityAsset.NET.FileSystem;

/// <summary>
/// Splits contiguous UnityFS bundles using their declared sizes. Each result borrows a bounded
/// view of the input and keeps its path for related-file lookup. A corrupt tail is reported
/// at its logical offset, retaining the complete entries before it. The UnityFS header fields
/// through the flags must fit in the first 256 bytes of each entry.
/// </summary>
public sealed class MultipleBundleTransform : VirtualFileTransform
{
    // Bound lookahead even when a corrupt header lacks string terminators.
    private const int ProbeSize = 256;

    /// <summary>
    /// Inspects up to 256 raw bytes at the next entry and returns its byte transform, or null for plain data.
    /// The prefix may include bytes beyond a small entry. The transform is applied at entry-relative
    /// offsets both for probing the header and for subsequent reads of this entry.
    /// </summary>
    public delegate IByteTransform? EntryDecoder(ReadOnlySpan<byte> prefix, long offset);

    private readonly Predicate<IVirtualFileInfo>? _matches;
    private readonly EntryDecoder? _decoder;

    /// <summary>
    /// By default examines bundles and unclassified files, or all files when a decoder is provided.
    /// An unrecognized first signature passes through unchanged. A plain single bundle keeps its name.
    /// </summary>
    public MultipleBundleTransform(Predicate<IVirtualFileInfo>? matches = null, EntryDecoder? decoder = null)
    {
        _matches = matches;
        _decoder = decoder;
    }

    public override string Name => "MultipleBundle";

    protected override void Transform(IVirtualFileInfo fileInfo, List<IVirtualFileInfo> transformedFiles)
    {
        var matches = _matches?.Invoke(fileInfo)
            ?? (_decoder != null || fileInfo.FileType is FileType.BundleFile or FileType.Unknown);
        if (!matches)
        {
            transformedFiles.Add(fileInfo);
            return;
        }

        var file = fileInfo.GetFile();
        var probe = new byte[ProbeSize];
        long offset = 0;
        while (offset < file.Length)
        {
            try
            {
                var remaining = file.Length - offset;
                var prefix = probe.AsSpan(0, (int)Math.Min(remaining, ProbeSize));
                file.Position = offset;
                file.ReadExactly(prefix);
                var decoder = _decoder?.Invoke(prefix, offset);
                decoder?.Apply(prefix, 0);
                if (!prefix.StartsWith("UnityFS\0"u8))
                {
                    if (offset == 0 && decoder == null) break;
                    throw new InvalidDataException("Expected a UnityFS signature.");
                }

                var reader = new MemoryReader(probe.AsMemory(0, prefix.Length));
                var header = Header.Parse(reader);
                var size = header.Size;
                var minimum = header.NeedAlign() ? Align.AlignUp(reader.Position, 16) : reader.Position;
                if (size < minimum || size > remaining || header.CompressedBlocksInfoSize > size - minimum)
                    throw new InvalidDataException($"Invalid UnityFS size {size} with {remaining} bytes remaining.");

                bool single = offset == 0 && size == file.Length;
                IVirtualFileInfo entry = single ? fileInfo : new SliceFileInfo(fileInfo, offset, size);
                if (decoder != null)
                    entry = new TransformedFileInfo(entry, decoder);

                var name = single ? fileInfo.Name : $"{fileInfo.Name}_{offset:X8}";
                transformedFiles.Add(entry.FileType == FileType.BundleFile
                    ? entry
                    : new DeclaredFileInfo(entry, name, fileInfo.Path, FileType.BundleFile));
                offset += size;
            }
            catch (Exception error) when (error is InvalidDataException or IOException or FormatException or OverflowException)
            {
                var message = $"Invalid bundle at offset 0x{offset:X} in {fileInfo.Path}: {error.Message}";
                OnError?.Invoke(fileInfo.Path, error, message);
                break;
            }
        }

        if (transformedFiles.Count == 0)
            transformedFiles.Add(fileInfo);
    }
}
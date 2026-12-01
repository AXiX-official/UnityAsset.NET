namespace UnityAsset.NET.IO;

/// <summary>
/// Optional, explicit mapping from a provider's logical byte range to another provider's logical content.
/// A wrapper may delegate only when it knows that the requested bytes retain that mapping. Unknown wrappers
/// terminate the mapping; callers must not inspect their implementation to guess an underlying source.
/// </summary>
public interface IReaderRangeProvider
{
    /// <summary>
    /// Maps a complete, in-bounds range, or returns false when no such mapping is available.
    /// An endpoint returns itself as <see cref="ReaderRange.Source"/>. Empty ranges are valid.
    /// </summary>
    bool TryGetReadRange(ulong offset, ulong length, out ReaderRange range);
}

/// <summary>A byte range in the logical, uncompressed coordinate space of <see cref="Source"/>.</summary>
public readonly struct ReaderRange
{
    public IReaderProvider Source { get; }
    public ulong Offset { get; }
    public ulong Length { get; }

    public ReaderRange(IReaderProvider source, ulong offset, ulong length)
    {
        Source = source ?? throw new ArgumentNullException(nameof(source));
        Offset = offset;
        Length = length;
    }
}

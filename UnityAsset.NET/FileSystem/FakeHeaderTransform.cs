namespace UnityAsset.NET.FileSystem;

/// <summary>
/// Removes a caller-identified prefix and classifies the remaining logical bytes.
/// The entire suffix is retained, including any subsequent bundles.
/// </summary>
public sealed class FakeHeaderTransform : VirtualFileTransform
{
    private readonly Func<IVirtualFileInfo, long> _getLength;

    /// <summary>Applies a fixed prefix length only to files selected by the caller.</summary>
    public FakeHeaderTransform(long length, Predicate<IVirtualFileInfo> matches)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentNullException.ThrowIfNull(matches);
        _getLength = file => matches(file) ? length : 0;
    }

    /// <summary>
    /// Returns the prefix length for each input. Zero passes the input through unchanged.
    /// Negative lengths, out-of-bounds offsets and empty suffixes are reported as failures.
    /// </summary>
    public FakeHeaderTransform(Func<IVirtualFileInfo, long> getLength)
        => _getLength = getLength ?? throw new ArgumentNullException(nameof(getLength));

    public override string Name => "FakeHeader";

    protected override void Transform(IVirtualFileInfo fileInfo, List<IVirtualFileInfo> transformedFiles)
    {
        var length = _getLength(fileInfo);
        if (length == 0)
        {
            transformedFiles.Add(fileInfo);
            return;
        }
        if (length < 0 || length >= fileInfo.Length)
            throw new InvalidDataException($"Invalid prefix length {length} for a {fileInfo.Length}-byte file.");

        var suffix = new SliceFileInfo(fileInfo, length, fileInfo.Length - length);
        transformedFiles.Add(new DeclaredFileInfo(suffix, fileInfo.Name, fileInfo.Path, FileTypeHelper.GetFileType(suffix)));
    }
}
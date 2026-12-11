using UnityAsset.NET.IO;
using UnityAsset.NET.IO.Reader;

namespace UnityAsset.NET.FileSystem;

/// <summary>Optional implementation base; roots supply their metadata explicitly.</summary>
public abstract class VirtualFileInfo : IVirtualFileInfo
{
    public abstract string Path { get; }
    public abstract string Name { get; }
    public abstract long Length { get; }
    public abstract FileType FileType { get; }
    public virtual IVirtualFileInfo? Source => null;
    public abstract IVirtualFile GetFile();
    public virtual IReader CreateReader(Endianness endian = Endianness.BigEndian) => new CustomFileReader(this, endian);
}

/// <summary>Non-owning decorator. Views borrow the source shared by their siblings.</summary>
public abstract class DecoratedFileInfo : VirtualFileInfo
{
    protected DecoratedFileInfo(IVirtualFileInfo source) => Source = source ?? throw new ArgumentNullException(nameof(source));
    public override IVirtualFileInfo Source { get; }
    public override string Path => Source.Path;
    public override string Name => Source.Name;
    public override long Length => Source.Length;
    public override FileType FileType => Source.FileType;
}

/// <summary>A reusable file window. Its bytes need not have the same format as the containing file.</summary>
public sealed class SliceFileInfo : DecoratedFileInfo, IReaderRangeProvider
{
    public SliceFileInfo(IVirtualFileInfo source, long offset, long length) : base(source)
    {
        SliceFile.ValidateRange(source.Length, offset, length);
        Offset = offset;
        Length = length;
    }

    public long Offset { get; }
    public override long Length { get; }
    public override FileType FileType => FileType.Unknown;
    public override IVirtualFile GetFile()
    {
        var source = Source.GetFile();
        if (source is IInMemoryFile inMem && (ulong)Offset + (ulong)Length <= (ulong)inMem.Content.Length)
            return new InMemorySlice(inMem.Content.Slice((int)Offset, (int)Length));

        return new SliceFile(source, Offset, Length);
    }

    public bool TryGetReadRange(ulong offset, ulong length, out ReaderRange range)
    {
        if (offset <= (ulong)Length && length <= (ulong)Length - offset && Source is IReaderRangeProvider provider)
            return provider.TryGetReadRange((ulong)Offset + offset, length, out range);
        range = default;
        return false;
    }
}

/// <summary>Declares metadata without changing bytes. Path is a locator, not equality or ownership.</summary>
public sealed class DeclaredFileInfo : DecoratedFileInfo, IReaderRangeProvider
{
    public DeclaredFileInfo(IVirtualFileInfo source, string name, string path, FileType type) : base(source)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Path = path ?? throw new ArgumentNullException(nameof(path));
        FileType = type;
    }

    public override string Name { get; }
    public override string Path { get; }
    public override FileType FileType { get; }
    public override IVirtualFile GetFile() => Source.GetFile();
    public override IReader CreateReader(Endianness endian = Endianness.BigEndian) => Source.CreateReader(endian);

    public bool TryGetReadRange(ulong offset, ulong length, out ReaderRange range)
    {
        if (offset <= (ulong)Length && length <= (ulong)Length - offset && Source is IReaderRangeProvider provider)
            return provider.TryGetReadRange(offset, length, out range);
        range = default;
        return false;
    }
}

namespace UnityAsset.NET.IO;

public static class Align
{
    public static int Padding(int position, uint alignment)
    {
        if (position < 0)
            throw new ArgumentOutOfRangeException(nameof(position), "Position cannot be negative.");

        return checked((int)PaddingCore(position, alignment));
    }

    public static uint Padding(uint position, uint alignment) =>
        (uint)PaddingCore(position, alignment);

    public static long Padding(long position, uint alignment)
    {
        if (position < 0)
            throw new ArgumentOutOfRangeException(nameof(position), "Position cannot be negative.");

        return PaddingCore(position, alignment);
    }

    public static ulong Padding(ulong position, uint alignment) =>
        PaddingCore(position, alignment);

    public static int AlignUp(int value, uint alignment)
    {
        if (value < 0)
            throw new ArgumentOutOfRangeException(nameof(value), "Value cannot be negative.");

        return checked((int)(value + PaddingCore(value, alignment)));
    }

    public static uint AlignUp(uint value, uint alignment) =>
        checked((uint)(value + PaddingCore((ulong)value, alignment)));

    public static long AlignUp(long value, uint alignment)
    {
        if (value < 0)
            throw new ArgumentOutOfRangeException(nameof(value), "Value cannot be negative.");

        return checked(value + PaddingCore(value, alignment));
    }

    public static ulong AlignUp(ulong value, uint alignment) =>
        checked(value + PaddingCore(value, alignment));

    private static long PaddingCore(long position, uint alignment)
    {
        if (alignment == 0)
            throw new ArgumentOutOfRangeException(nameof(alignment), "Alignment must be greater than 0.");

        var remainder = position % alignment;
        return remainder == 0 ? 0 : alignment - remainder;
    }

    private static ulong PaddingCore(ulong position, uint alignment)
    {
        if (alignment == 0)
            throw new ArgumentOutOfRangeException(nameof(alignment), "Alignment must be greater than 0.");

        var remainder = position % alignment;
        return remainder == 0 ? 0 : alignment - remainder;
    }
}
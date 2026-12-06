using UnityAsset.NET.IO;

namespace UnityAsset.NET.Types.PreDefined;

/// <summary>Bulk IO for generated vectors of plain, unpadded structs with a native memory layout.</summary>
public static class PredefinedArrayExtensions
{
    public static T[] ReadStructArray<T>(this IReader reader, Func<IReader, T> readElement)
        where T : unmanaged, IUnityObject =>
        (reader.Endian == Endianness.LittleEndian) == BitConverter.IsLittleEndian
            ? reader.ReadArrayBlock<T>()
            : reader.ReadArrayWithAlign(readElement, false);

    public static void WriteStructArray<T>(this IWriter writer, T[] values) where T : unmanaged, IUnityObject
    {
        if ((writer.Endian == Endianness.LittleEndian) == BitConverter.IsLittleEndian)
            writer.WriteArrayBlock(values);
        else
            writer.WriteArrayWithAlign(values, static (w, v) => v.Write(w), false);
    }
}

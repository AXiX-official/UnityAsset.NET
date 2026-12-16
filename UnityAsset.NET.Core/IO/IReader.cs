using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace UnityAsset.NET.IO
{
    /// <summary>
    /// A seekable binary cursor with mutable position and byte order.
    /// For concurrent reads, use a separate reader per caller from the same <see cref="IReaderProvider"/>.
    /// </summary>
    public interface IReader : ISeek
    {
        /// <summary>
        /// Advances to a multiple of <paramref name="alignment"/> bytes relative to this reader's start.
        /// An aligned position stays unchanged. If the boundary lies past the logical end, stops at the end.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="alignment"/> is zero.</exception>
        public void Align(uint alignment)
        {
            if (alignment == 0)
                throw new ArgumentOutOfRangeException(nameof(alignment));

            var position = Position;
            var offset = position % alignment;
            if (offset != 0)
                Position = position + Math.Min(alignment - offset, Length - position);
        }

        /// <summary>
        /// Byte order for subsequent multibyte values.
        /// </summary>
        public Endianness Endian { get; set; }
        
        /// <summary>Bytes from the cursor to the logical end. Zero at EOF.</summary>
        public long Remaining => Length - Position;

        /// <summary>
        /// Reads the smaller of <paramref name="count"/> and <see cref="Remaining"/> into
        /// <paramref name="buffer"/> at <paramref name="offset"/>. Advances by the number of bytes read
        /// and leaves the rest of the buffer untouched.
        /// </summary>
        /// <returns>The number of bytes read.</returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="offset"/> is outside <paramref name="buffer"/>, <paramref name="count"/> is negative, or
        /// the requested range exceeds the buffer. The position and buffer remain unchanged.
        /// </exception>
        /// <exception cref="EndOfStreamException">The source ends before its declared length.</exception>
        public int Read(Span<byte> buffer, int offset, int count);

        /// <summary>Reads one byte and advances by one.</summary>
        /// <exception cref="EndOfStreamException">At the logical end, the position stays unchanged.</exception>
        public byte ReadByte();
        
        /// <summary>Reads one signed byte and advances by one.</summary>
        /// <exception cref="EndOfStreamException">At the logical end, the position stays unchanged.</exception>
        public sbyte ReadSByte() => unchecked((sbyte)ReadByte());

        /// <summary>Reads exactly <paramref name="count"/> bytes into a caller-owned array.</summary>
        /// <exception cref="ArgumentOutOfRangeException">A negative count consumes nothing.</exception>
        /// <exception cref="EndOfStreamException">
        /// A count exceeding <see cref="Remaining"/> is rejected before any bytes are consumed.
        /// </exception>
        public byte[] ReadBytes(int count);

        /// <summary>Reads exactly <paramref name="count"/> bytes as a read-only span, copying if necessary.</summary>
        /// <remarks>
        /// The span may borrow a reusable buffer. Consume it before the next read or repositioning
        /// on this reader and while the source remains valid. Use <see cref="ReadBytes"/> to keep a copy.
        /// </remarks>
        /// <exception cref="ArgumentOutOfRangeException">A negative count consumes nothing.</exception>
        /// <exception cref="EndOfStreamException">
        /// A count exceeding <see cref="Remaining"/> is rejected before any bytes are consumed.
        /// </exception>
        public ReadOnlySpan<byte> ReadSpan(int count);

        /// <summary>Reads exactly buffer.Length bytes into <paramref name="buffer"/>.</summary>
        /// <exception cref="EndOfStreamException">
        /// If the buffer exceeds <see cref="Remaining"/>, the position and buffer remain unchanged.
        /// If the underlying source ends unexpectedly during the read, a prefix may already have been copied and consumed.
        /// </exception>
        public void ReadExactly(Span<byte> buffer)
        {
            if (buffer.IsEmpty)
                return;
            if (buffer.Length > Remaining)
                throw new EndOfStreamException();

            var total = 0;
            while (total < buffer.Length)
            {
                var read = Read(buffer, total, buffer.Length - total);
                if (read == 0)
                    throw new EndOfStreamException();
                total += read;
            }
        }

        /// <summary>Reads one byte. Zero is false and every other value is true.</summary>
        public bool ReadBoolean() => ReadByte() != 0;
        public sbyte ReadInt8() => unchecked((sbyte)ReadByte());
        public byte ReadUInt8() => ReadByte();
        public short ReadInt16();
        public ushort ReadUInt16();
        public int ReadInt32();
        public uint ReadUInt32();
        public long ReadInt64();
        public ulong ReadUInt64();
        /// <summary>Reads an IEEE 754 binary32 value in the current byte order, preserving its bit pattern.</summary>
        public float ReadSingle();
        /// <summary>Reads an IEEE 754 binary64 value in the current byte order, preserving its bit pattern.</summary>
        public double ReadDouble();
        
        /// <summary>
        /// Reads a UTF-8 string through its first zero byte, without alignment.
        /// Invalid UTF-8 is decoded with replacement characters.
        /// </summary>
        /// <param name="result">The decoded string without the terminator on success, otherwise null.</param>
        /// <param name="maxlength">Maximum bytes to scan, including the terminator.</param>
        /// <returns>
        /// True if the terminator was consumed. If the scan limit or the logical end is reached first,
        /// returns false and leaves the position unchanged. A zero limit always returns false.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxlength"/> is negative.</exception>
        /// <exception cref="EndOfStreamException">The underlying source ends before its declared length.</exception>
        public bool TryReadNullTerminatedString([NotNullWhen(true)] out string? result, int maxlength = int.MaxValue);

        /// <summary>
        /// Reads an Int32 byte count in the current byte order, decodes that many UTF-8 bytes,
        /// then aligns to 4 even for an empty string. Embedded zeros are data.
        /// Invalid UTF-8 is decoded with replacement characters.
        /// </summary>
        /// <exception cref="EndOfStreamException">
        /// An incomplete prefix consumes nothing. A negative count or one exceeding the remaining
        /// bytes consumes only the prefix.
        /// </exception>
        public string ReadSizedString()
        {
            var length = ReadInt32();
            if (length < 0 || length > Remaining)
                throw new EndOfStreamException(
                    $"A size prefix of {length} bytes cannot be read with {Remaining} bytes left.");

            var value = length == 0 ? string.Empty : Encoding.UTF8.GetString(ReadSpan(length));
            Align(4);
            return value;
        }

        private int ReadCollectionCount()
        {
            var count = ReadInt32();
            if (count < 0)
                throw new EndOfStreamException($"Negative collection count {count} at position {Position - 4}.");
            return count;
        }

        /// <summary>Reads exactly <paramref name="count"/> elements in sequence without a count prefix.</summary>
        public List<T> ReadList<T>(int count, Func<IReader, T> constructor)
        {
            ArrayBounds.Count(this, count, "list");
            var list = new List<T>(count);
            for (var i = 0; i < count; i++)
                list.Add(constructor(this));
            return list;
        }

        /// <summary>Reads an Int32 count followed by that many elements.</summary>
        public List<T> ReadList<T>(Func<IReader, T> constructor) => ReadList(ReadCollectionCount(), constructor);

        /// <summary>Reads the specified elements, optionally aligning to 4 after each, including the last.</summary>
        public List<T> ReadListWithAlign<T>(int count, Func<IReader, T> constructor, bool requiresAlign)
        {
            ArrayBounds.Count(this, count, "list");
            var list = new List<T>(count);
            for (var i = 0; i < count; i++)
            {
                list.Add(constructor(this));
                if (requiresAlign)
                    Align(4);
            }

            return list;
        }

        /// <summary>Reads a count-prefixed list, optionally aligning to 4 after each element.</summary>
        public List<T> ReadListWithAlign<T>(Func<IReader, T> constructor, bool requiresAlign) =>
            ReadListWithAlign(ReadCollectionCount(), constructor, requiresAlign);

        /// <summary>Reads exactly <paramref name="count"/> elements in sequence without a count prefix.</summary>
        public T[] ReadArray<T>(int count, Func<IReader, T> constructor)
        {
            ArrayBounds.Count(this, count, "vector");
            var array = new T[count];
            for (var i = 0; i < count; i++)
                array[i] = constructor(this);
            return array;
        }

        /// <summary>Reads an Int32 count followed by that many elements.</summary>
        public T[] ReadArray<T>(Func<IReader, T> constructor) => ReadArray(ReadCollectionCount(), constructor);

        /// <summary>Reads the specified elements, optionally aligning to 4 after each, including the last.</summary>
        public T[] ReadArrayWithAlign<T>(int count, Func<IReader, T> constructor, bool requiresAlign)
        {
            ArrayBounds.Count(this, count, "vector");
            var array = new T[count];
            for (var i = 0; i < count; i++)
            {
                array[i] = constructor(this);
                if (requiresAlign)
                    Align(4);
            }

            return array;
        }

        /// <summary>Reads a count-prefixed array, optionally aligning to 4 after each element.</summary>
        public T[] ReadArrayWithAlign<T>(Func<IReader, T> constructor, bool requiresAlign) =>
            ReadArrayWithAlign(ReadCollectionCount(), constructor, requiresAlign);

        /// <summary>
        /// Reads a packed block without a count prefix or alignment. Each element occupies sizeof(T) bytes.
        /// </summary>
        /// <remarks>
        /// Byte order applies to each whole element. For structs requiring per-field conversion, use
        /// an element reader instead. Boolean elements follow <see cref="ReadBoolean"/>.
        /// </remarks>
        /// <exception cref="InvalidDataException">The complete block cannot fit in a single byte span.</exception>
        public T[] ReadArrayBlock<T>(int count) where T : unmanaged
        {
            if (count == 0)
                return Array.Empty<T>();

            var elementSize = Unsafe.SizeOf<T>();
            ArrayBounds.Elements(this, count, elementSize, "vector");

            var byteCount = (long)count * elementSize;
            if (byteCount > int.MaxValue)
                throw new InvalidDataException(
                    $"A vector of {count} × {elementSize} byte(s) is {byteCount} bytes, more than one read can span.");

            var values = new T[count];
            var bytes = MemoryMarshal.AsBytes(values.AsSpan());
            ReadExactly(bytes);

            if (typeof(T) == typeof(bool))
            {
                // A raw nonzero byte such as 0x80 can compare unequal to true in a bool array.
                int i = 0;
#if NET8_0_OR_GREATER
                i = bytes.IndexOfAnyExcept((byte)0, (byte)1);
                if (i < 0)
                    return values;
#endif
                for (; i < bytes.Length; i++)
                    bytes[i] = bytes[i] == 0 ? (byte)0 : (byte)1;
            }
            else if (elementSize > 1 && (Endian == Endianness.LittleEndian) != BitConverter.IsLittleEndian)
            {
                ElementSwap.Reverse(values.AsSpan(), elementSize);
            }

            return values;
        }

        /// <summary>Reads an Int32 element count followed by a packed block in the current byte order.</summary>
        /// <inheritdoc cref="ReadArrayBlock{T}(int)" path="/remarks"/>
        public T[] ReadArrayBlock<T>() where T : unmanaged => ReadArrayBlock<T>(ReadCollectionCount());

        /// <summary>
        /// Reads ordered pairs, preserving duplicate keys. Key alignment runs before the value.
        /// Either value or pair alignment pads to 4 after each entry, including the last.
        /// </summary>
        public (TK, TV)[] ReadPairArrayWithAlign<TK, TV>(int count, Func<IReader, TK> keyReader,
            Func<IReader, TV> valueReader, bool keyRequiresAlign, bool valueRequiresAlign, bool pairRequiresAlign)
        {
            ArrayBounds.Count(this, count, "map");

            var pairs = new (TK, TV)[count];
            for (var index = 0; index < count; index++)
            {
                var key = keyReader(this);
                if (keyRequiresAlign)
                    Align(4);
                var value = valueReader(this);
                pairs[index] = (key, value);
                if (valueRequiresAlign || pairRequiresAlign)
                    Align(4);
            }

            return pairs;
        }

        /// <summary>Reads a count followed by ordered pairs. Key padding precedes the value. Value or pair padding follows it.</summary>
        public (TK, TV)[] ReadPairArrayWithAlign<TK, TV>(Func<IReader, TK> keyReader,
            Func<IReader, TV> valueReader, bool keyRequiresAlign, bool valueRequiresAlign, bool pairRequiresAlign) =>
            ReadPairArrayWithAlign(ReadCollectionCount(), keyReader, valueReader, keyRequiresAlign, valueRequiresAlign,
                pairRequiresAlign);

        /// <summary>
        /// Reads ordered pairs with sized, 4-byte-aligned string keys. Duplicate keys are preserved.
        /// Either value or pair alignment pads to 4 after each entry, including the last.
        /// </summary>
        public (string, TV)[] ReadStringKeyedPairArrayWithAlign<TV>(int count, Func<IReader, TV> valueReader,
            bool valueRequiresAlign, bool pairRequiresAlign)
        {
            ArrayBounds.Elements(this, count, 4, "map");

            var pairs = new (string, TV)[count];
            for (var index = 0; index < count; index++)
            {
                var key = ReadSizedString();
                var value = valueReader(this);
                pairs[index] = (key, value);
                if (valueRequiresAlign || pairRequiresAlign)
                    Align(4);
            }

            return pairs;
        }

        /// <summary>Reads a count followed by ordered pairs with sized string keys. Duplicate keys are preserved.</summary>
        public (string, TV)[] ReadStringKeyedPairArrayWithAlign<TV>(Func<IReader, TV> valueReader,
            bool valueRequiresAlign, bool pairRequiresAlign) =>
            ReadStringKeyedPairArrayWithAlign(ReadCollectionCount(), valueReader, valueRequiresAlign, pairRequiresAlign);

        /// <summary>
        /// Reads length-prefixed strings. Each string already aligns to 4.
        /// </summary>
        public string[] ReadSizedStringArray(int count, bool requiresAlign)
        {
            // Every element carries at least its four-byte length prefix.
            ArrayBounds.Elements(this, count, 4, "string vector");

            var values = new string[count];
            for (var index = 0; index < count; index++)
            {
                values[index] = ReadSizedString();
                if (requiresAlign)
                    Align(4);
            }

            return values;
        }

        /// <summary>Reads a count followed by individually length-prefixed and 4-byte-aligned UTF-8 strings.</summary>
        public string[] ReadSizedStringArray(bool requiresAlign) => ReadSizedStringArray(ReadCollectionCount(), requiresAlign);

        /// <summary>Reads one key and value, optionally aligning to four immediately after each.</summary>
        public (TK, TV) ReadPairWithAlign<TK, TV>(Func<IReader, TK> keyConstructor,
            Func<IReader, TV> valueConstructor, bool keyRequiresAlign, bool valueRequiresAlign) where TK : notnull
        {
            var key = keyConstructor(this);
            if (keyRequiresAlign)
                Align(4);
            var value = valueConstructor(this);
            if (valueRequiresAlign)
                Align(4);
            return (key, value);
        }

        /// <summary>Fills an existing array in order without reading a count prefix.</summary>
        /// <remarks>
        /// If fewer than one byte per slot remains, neither the cursor nor the destination changes.
        /// If an element callback throws, completed slots stay written and the cursor is not restored.
        /// </remarks>
        public void ReadFixedArray<T>(in T[] array, Func<IReader, T> constructor) where T : struct
        {
            ArrayBounds.Count(this, array.Length, "fixed array");
            for (var i = 0; i < array.Length; i++)
                array[i] = constructor(this);
        }

        public static void ValidCount(int length, int offset, int count, string offsetName, string countName)
        {
            if (offset < 0 || offset > length)
                throw new ArgumentOutOfRangeException(offsetName);
            if (count < 0 || count > length - offset)
                throw new ArgumentOutOfRangeException(countName);
        }
    }
    
    internal static class ElementSwap
    {
        public static void Reverse<T>(Span<T> values, int elementSize) where T : unmanaged
        {
            if (elementSize == 1)
                return;

#if NET8_0_OR_GREATER
            // Use the runtime's bulk swap for common widths, including floating-point bit patterns.
            switch (elementSize)
            {
                case 2:
                    var words = MemoryMarshal.Cast<T, short>(values);
                    BinaryPrimitives.ReverseEndianness(words, words);
                    return;
                case 4:
                    var ints = MemoryMarshal.Cast<T, int>(values);
                    BinaryPrimitives.ReverseEndianness(ints, ints);
                    return;
                case 8:
                    var longs = MemoryMarshal.Cast<T, long>(values);
                    BinaryPrimitives.ReverseEndianness(longs, longs);
                    return;
            }
#endif
            var bytes = MemoryMarshal.AsBytes(values);
            for (var offset = 0; offset < bytes.Length; offset += elementSize)
                for (int left = offset, right = offset + elementSize - 1; left < right; left++, right--)
                    (bytes[left], bytes[right]) = (bytes[right], bytes[left]);
        }
    }
}
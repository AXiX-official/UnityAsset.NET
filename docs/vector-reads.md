# Packed vector reads

Generated Roslyn readers use `IReader.ReadArrayBlock<T>` for contiguous elements whose in-memory and serialized layouts match. The helper validates the count and byte length, then fills the returned array through `ReadExactly`. This saves a payload-sized temporary buffer on readers that have to assemble a span, including file readers and reads that cross compressed bundle blocks.

A local Release measurement on Windows x64 (.NET 10.0.12) used a little-endian `CustomFileReader` over a memory-backed file. Each pass reset the cursor and read 32,768 `int` values 512 times. The first pass warmed the JIT. Median elapsed time over the next eight passes went from 3.97 ms at `633ab2d` to 3.02 ms with the direct read. Allocations per pass fell from 134,242,344 to 67,121,192 bytes. This measures the packed-vector operation in isolation.

NodeData uses the same helper for contiguous numeric elements and homogeneous runs of struct components. Elements with individual alignment still use their scalar readers. For the Unity 2021.3.45f1 TPK layout of `Mesh.m_IndexBuffer`, a buffered reader parsing 256 synthetic 32 KiB index buffers allocated 8 MiB per pass, down from 16 MiB. Median elapsed time fell from 1.60 ms to 0.80 ms.

# NodeData byte-vector reads

Unity's `Font.m_FontData` uses a vector of `char` and `AnimatorController.m_BoolValues` uses a vector of `bool`. Both occupy one byte per element on disk. NodeData exposes each vector as an `object[]` containing boxed bytes or booleans. Reading every element through the general node reader used to allocate a box per slot. The unpadded path now reads the bytes together and fills the slots from immutable scalar boxes. A nonzero boolean byte decodes to `true`. An element with its own alignment flag still uses the per-element reader.

The table shows local Windows x64 Release measurements using .NET 10.0.12 and the two field layouts from TinyStudio's TPK for Unity 2021.3.45f1. Each sample read 256 vectors of 32,768 synthetic elements through `CustomFileReader` with an 8 KiB buffer backed by a `MemoryFileInfo`. The input used a little-endian count and pseudorandom bytes with seed 42. Both builds used the same reader assembly. Timings cover `NodeData.ReadValue` with the cursor reset before each call, taking the median of ten samples after one warm-up. Allocation is per sample, measured on the calling thread.

| Field | Before | After | Before allocation | After allocation |
| --- | ---: | ---: | ---: | ---: |
| `Font.m_FontData` | 268.5 ms | 15.4 ms | 256 MiB | 72 MiB |
| `AnimatorController.m_BoolValues` | 261.2 ms | 18.3 ms | 256 MiB | 72 MiB |

The command-line asset benchmark measures how often an actual corpus exercises these paths.

# File-reader windows for small assets

Opening an `AssetReader` for a loose serialized file creates an independent buffered cursor. Previously each cursor allocated 8 KiB before learning the size of the asset. A file containing many small objects consequently allocated a new 8 KiB window for each one and fetched neighboring bytes into that window.

`SlicedReader` now passes the slice length to the buffered cursor before it reads. The cursor allocates on its first refill and caps its window at the smaller of the configured capacity and the slice length. It retains its existing seek, partial-read and EOF behavior.

In a Windows x64 Release run on .NET 10.0.12, one loose serialized file contained 4,096 objects of 264 bytes each. Each timed pass used a new asset reader and the Roslyn session factory for every object, with the packed-vector optimization already applied. Reducing the window lowered allocations from 35,652,160 to 3,179,072 bytes per pass. Median time across 11 passes after warm-up fell from 9.94 ms to 6.99 ms.

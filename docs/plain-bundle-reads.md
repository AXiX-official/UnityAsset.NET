# Reading stored UnityFS blocks

A UnityFS bundle can store its payload in consecutive uncompressed blocks. In the per-object benchmark, opening an asset cursor previously read the entire intersecting block into an input buffer and copied it to a second buffer. A subsequent cursor repeated the work. A four-byte field can therefore cause a full 128 KiB block read.

`BlockReaderProvider` checks the storage table once. When every block uses `CompressionType.None` and the stored sizes equal the uncompressed sizes, the logical payload offsets are also physical offsets in the source. Each new cursor can read a bounded slice directly. Its length excludes any trailing directory. Nested serialized-file and asset slices constrain the underlying file reader's read-ahead window to their lengths. On a counting source, reading four bytes across two 128 KiB blocks requests four bytes.

A mix of stored and compressed blocks retains block lookup, decompression and cache reuse. Inconsistent sizes take that same path. When the source ends inside an otherwise stored layout, complete earlier blocks stay readable and the incomplete block raises the usual end-of-stream error on access. The provider continues to map asset ranges to the original block indices in every mode.

The `StoredBundleReaderTests` regression suite checks source bytes read, cross-block reads in both byte orders, independent cursors, trailing data, short reads, mixed compression and a virtual payload larger than 2 GiB. To measure object parsing on real data, point the command-line benchmark at a directory of uncompressed UnityFS bundles.

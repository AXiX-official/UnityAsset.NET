# Resolving a TPK class catalog

When a serialized file omits its type trees, the session resolves its Unity version in the TPK database. Building the first catalog for a version visits the child indices of each reachable node. The interner now fills the child array directly and shares an empty array among leaves. The per-database index cache still reuses previously visited subtrees.

The TinyStudio `uncompressed.tpk` supplied 323 release roots for Unity `2021.3.45f1`. A local Windows x64 Release run (.NET 10.0.12) reopened the catalog and cleared the representation cache before each measurement, then timed only `GetRootTypeNodes`. After one warm-up, median time over ten fresh resolutions went from 2.47 ms at `633ab2d` to 2.05 ms with the new loop. Managed allocations on the calling thread fell from 2,142,232 to 1,330,872 bytes per resolution. Root names and hashes were verified against the original catalog.

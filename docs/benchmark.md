# Comparing the asset parsing backends

AssetParse loads a directory recursively and materializes every asset once per pass. Run the three executables on the same machine against the same directory. Each run prints the backend built into the executable and a SHA-256 fingerprint of its input.

## Build

Run these commands from the UnityAsset.NET repository root with the .NET 10 SDK. The NativeAOT build also needs the native linker and SDK for the target platform, such as Visual Studio's Desktop development with C++ workload on Windows. Use a separate intermediate directory per mode so builds with different compiler flags can coexist.

```powershell
$project = 'benchmarks/AssetParse/AssetParse.csproj'
dotnet publish $project -c Release -p:UnityAssetTargetFramework=net10.0 -p:UnityAssetNodeData=false --artifacts-path ../ua-build/roslyn -o ../ua-bin/roslyn
dotnet publish $project -c Release -p:UnityAssetTargetFramework=net10.0 -p:UnityAssetNodeData=true --artifacts-path ../ua-build/node -o ../ua-bin/node
dotnet publish $project -c Release -r win-x64 -p:UnityAssetTargetFramework=net10.0 -p:UnityAssetNodeData=true -p:PublishAot=true --artifacts-path ../ua-build/aot -o ../ua-bin/aot
```

For Linux x64, build on Linux with `-r linux-x64` and invoke the native executable as `../ua-bin/aot/AssetParse`.

## Supply a corpus and run

Use a directory containing the runner's serialized files, UnityFS bundles or ZIP/APK archives, including their dependencies. Keep build output, reports and the TPK outside the directory. For AzurPromilia, supply the asset directory for the build being measured. TinyStudio's game profile supplies the fallback revision, UnityCN key and signature. Use the revision appropriate for your input and, for encrypted bundles, set `UNITYASSET_BENCH_CN_KEY` and `UNITYASSET_BENCH_CN_SIGNATURE` in the environment to the corresponding profile values.

```powershell
$corpus = 'D:/datasets/AzurPromilia/assets'
$options = @('--assets', $corpus, '--iterations', '9', '--tpk', 'D:/type-trees/uncompressed.tpk', '--unity-version', '2022.3.62f3')
dotnet ../ua-bin/roslyn/AssetParse.dll @options
dotnet ../ua-bin/node/AssetParse.dll @options
../ua-bin/aot/AssetParse.exe @options
```

Files carrying their own type trees and Unity revision can be measured with just `--assets DIRECTORY`. For a smoke check, Python 3 can generate a small serialized file with an embedded tree in a new directory. Its single synthetic layout contains an integer and a counted float array. The following commands exercise the same parse operation on all three backends.

```powershell
python benchmarks/make-smoke-corpus.py ../ua-smoke --objects 4096
dotnet ../ua-bin/roslyn/AssetParse.dll --assets ../ua-smoke
dotnet ../ua-bin/node/AssetParse.dll --assets ../ua-smoke
../ua-bin/aot/AssetParse.exe --assets ../ua-smoke
```

To measure the same serialized bytes through the bundle reader, generate a separate corpus with `python benchmarks/make-smoke-corpus.py ../ua-smoke-bundle --objects 4096 --bundle` and pass that directory to each executable.

## Interpreting the output

| Output | Measurement |
| --- | --- |
| `load_ms` | Session loading, including file metadata, type catalog and any compilation. |
| `roslyn_compile_ms` | First call to the Roslyn registry's `LoadTypes` in this process, including reference discovery, code generation, compilation, assembly loading and constructor binding. This is part of `load_ms`. Both NodeData builds report `n/a`. |
| `warmup_ms` | One complete pass to exercise constructors, JIT code and file/block caches. |
| `parse_ms`, `median_parse_ms` | Per-pass elapsed times after warm-up and their median. Each pass opens a fresh asset reader and calls the session factory. This includes payload reads, any required decompression and object construction. |
| `allocated_bytes` | Managed bytes allocated on the synchronous parse thread during that pass. |
| `corpus_sha256` | SHA-256 over ordered relative paths and file content hashes. Hashing takes place after timing. |

Both JIT runs and the AOT run traverse serialized files in ordinal name order and assets in path ID order. The factory uses the regular backend dispatch, including hand-written types and the shared MonoBehaviour parser. Consequently the proportion of generated types in the corpus affects the timing. The harness bypasses the weak cache on `Asset.Value` so every timed pass reads each object again. Malformed inputs, missing types, duplicate file names and parse errors terminate the run with a nonzero exit.

Match the corpus hash, type and asset counts, declared payload bytes and consumed bytes before comparing medians. Keep the SDK, target, options and TPK fixed. For a before/after comparison on revisions that predate AssetParse, apply the benchmark commit (driver, smoke generator and session timer) to a checkout of the earlier revision, then use the same build and run commands on each checkout with separate output directories. Run each executable several times in fresh processes and alternate their order to reduce the influence of OS caches and background work. Record both revision IDs and the reported runtime and RID alongside the individual samples.

## Reference measurements

The loose-file smoke corpus above contains 4,096 objects. Every backend consumed 1,081,344 payload bytes and reported the same corpus SHA-256, `339E2DE5C487D8240555608E3CE8A4F6F4CCC9BC906CBF6C9EB90649D97C42C1`. The table compares baseline `633ab2d` with the optimizations through `e5dc24f` on Windows x64, .NET 10.0.12, SDK 10.0.401, Release. Each cell reports the median of three fresh processes, each with one warm-up and fifteen measured passes.

| Backend | Baseline per pass | Optimized per pass | Allocated bytes per pass, before → after |
| --- | ---: | ---: | ---: |
| Runtime Roslyn | 9.029 ms | 7.280 ms | 36,798,464 → 3,178,496 |
| Runtime NodeData | 10.123 ms | 8.465 ms | 37,683,200 → 4,096,000 |
| NativeAOT NodeData | 8.708 ms | 6.752 ms | 37,453,824 → 3,833,856 |

Median first Roslyn compilation took 1,113 ms at baseline and 1,110 ms after optimization. NativeAOT had the shortest warm parse time on this loose-file fixture. AzurPromilia measurements require the runner's own assets.

The `--bundle` fixture places the identical serialized file into 128 KiB stored UnityFS blocks. Its corpus SHA-256 was `A73CA66A27C6E5853A780220AF7E9444701D8EEB9DD1709F481C20B33448AB46`. The same workload, run protocol and consumed payload count gave the following measurements for `633ab2d` and `7c66483`.

| Backend | Baseline per pass | Optimized per pass | Allocated bytes per pass, before → after |
| --- | ---: | ---: | ---: |
| Runtime Roslyn | 148.912 ms | 9.855 ms | 568,018,008 → 3,670,016 |
| Runtime NodeData | 240.989 ms | 10.612 ms | 568,563,368 → 4,587,520 |
| NativeAOT NodeData | 283.608 ms | 7.241 ms | 568,437,888 → 4,325,376 |

For these bundled runs the median first Roslyn compilation was 1,090 ms at baseline and 1,354 ms after optimization. The warm-path improvement came from avoiding repeated reads of entire stored blocks.

Individual changes have measurements for [packed vector reads](vector-reads.md), [interpreted char and bool vectors](node-data-byte-vectors.md), [buffered file windows](file-reader-windows.md), [stored UnityFS blocks](plain-bundle-reads.md) and [TPK tree construction](tpk-loading.md).

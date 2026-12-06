using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using UnityAsset.NET;
using UnityAsset.NET.BundleFiles;
using UnityAsset.NET.Files.SerializedFiles;
using UnityAsset.NET.FileSystem.ZipFileSystem;
using UnityAsset.NET.Types;

internal static class Program
{
    private const string Usage =
        "AssetParse --assets DIRECTORY [--iterations N] [--tpk FILE] [--unity-version REVISION]";

    public static async Task<int> Main(string[] args)
    {
        if (args is ["--help"] or ["-h"])
        {
            Console.WriteLine(Usage);
            return 0;
        }
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            var options = Options.Parse(args);
            await Run(options);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    private static async Task Run(Options options)
    {
        var files = Directory.EnumerateFiles(options.Directory, "*", SearchOption.AllDirectories)
            .OrderBy(path => path.Replace(Path.DirectorySeparatorChar, '/'), StringComparer.Ordinal).ToArray();
        if (files.Length == 0)
            throw new InvalidDataException("The asset directory is empty.");

        if (Environment.GetEnvironmentVariable("UNITYASSET_BENCH_CN_SIGNATURE") is { Length: > 0 } signature)
            UnityCN.Signature = signature;
        var settings = new UnitySessionOptions
        {
            TpkFilePath = options.Tpk,
            DefaultUnityVersion = options.UnityVersion,
            UnityCnKey = Environment.GetEnvironmentVariable("UNITYASSET_BENCH_CN_KEY")
        };
        using var fileSystem = new ZipFileSystem(onError: (_, error, message) => throw new IOException(message, error));
        using var manager = new AssetManager(fileSystem, options: settings);
        var loadStart = Stopwatch.GetTimestamp();
        await manager.LoadAsync(files.ToList());
        var load = Stopwatch.GetElapsedTime(loadStart);
        var assets = manager.LoadedFiles.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => pair.Value).OfType<SerializedFile>()
            .SelectMany(file => file.Assets.OrderBy(asset => asset.PathId)).ToArray();
        if (assets.Length == 0)
            throw new InvalidDataException("No assets were loaded. Supply serialized files or UnityFS bundles.");

#if UNITYASSET_NODEDATA
        var backend = RuntimeFeature.IsDynamicCodeSupported ? "runtime-nodedata" : "aot-nodedata";
#else
        const string backend = "runtime-roslyn";
#endif
        Console.WriteLine($"backend={backend} runtime={RuntimeInformation.FrameworkDescription} rid={RuntimeInformation.RuntimeIdentifier}");
        Console.WriteLine($"input_files={files.Length} types={manager.LoadedTypes.Count} assets={assets.Length} payload_bytes={assets.Sum(a => a.Size)}");
        Console.WriteLine($"load_ms={load.TotalMilliseconds:F3}");
        Console.WriteLine($"roslyn_compile_ms={manager.LastCompilationTime?.TotalMilliseconds.ToString("F3") ?? "n/a"}");

        var factory = manager.Factory ?? throw new InvalidOperationException("Missing session factory.");
        var expected = ParsePass(factory, assets);
        Console.WriteLine($"warmup_ms={expected.Elapsed.TotalMilliseconds:F3} consumed_bytes={expected.BytesRead}");
        var times = new double[options.Iterations];
        for (var i = 0; i < times.Length; ++i)
        {
            var result = ParsePass(factory, assets);
            if (result.BytesRead != expected.BytesRead)
                throw new InvalidDataException($"Iteration {i + 1} consumed a different number of bytes from warm-up.");
            times[i] = result.Elapsed.TotalMilliseconds;
            Console.WriteLine($"iteration={i + 1} parse_ms={times[i]:F3} allocated_bytes={result.Allocated}");
        }
        Array.Sort(times);
        var median = (times[(times.Length - 1) / 2] + times[times.Length / 2]) / 2;
        Console.WriteLine($"median_parse_ms={median:F3}");
        // Hash after the measured passes so verification cannot pre-warm the file system.
        Console.WriteLine($"corpus_sha256={HashCorpus(options.Directory, files)}");
    }

    private static (TimeSpan Elapsed, long BytesRead, long Allocated) ParsePass(UnityObjectFactory factory, Asset[] assets)
    {
        long consumed = 0;
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        foreach (var asset in assets)
        {
            try
            {
                var reader = asset.DataReader;
                // Asset.Value has a weak cache. A fresh reader and factory call execute the constructor on every pass.
                var value = factory.Create(asset.Type, reader);
                consumed += reader.Position;
                GC.KeepAlive(value);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                throw new InvalidDataException($"Failed to parse {asset.TypeName} at path ID {asset.PathId}.", error);
            }
        }
        return (Stopwatch.GetElapsedTime(start), consumed, GC.GetAllocatedBytesForCurrentThread() - allocated);
    }

    private static string HashCorpus(string directory, string[] paths)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var path in paths)
        {
            var relative = Path.GetRelativePath(directory, path).Replace(Path.DirectorySeparatorChar, '/');
            hash.AppendData(Encoding.UTF8.GetBytes(relative));
            hash.AppendData([0]);
            using var input = File.OpenRead(path);
            hash.AppendData(SHA256.HashData(input));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private sealed record Options(string Directory, int Iterations, string? Tpk, string? UnityVersion)
    {
        internal static Options Parse(string[] args)
        {
            string? directory = null, tpk = null, version = null;
            var iterations = 5;
            for (var i = 0; i < args.Length; i += 2)
            {
                if (i + 1 == args.Length)
                    throw new ArgumentException(Usage);
                var value = args[i + 1];
                switch (args[i])
                {
                    case "--assets": directory = Path.GetFullPath(value); break;
                    case "--tpk": tpk = Path.GetFullPath(value); break;
                    case "--unity-version": version = value; break;
                    case "--iterations" when int.TryParse(value, out iterations) && iterations > 0: break;
                    default: throw new ArgumentException(Usage);
                }
            }
            if (directory == null)
                throw new ArgumentException(Usage);
            if (tpk != null && !File.Exists(tpk))
                throw new FileNotFoundException("TPK file does not exist.", tpk);
            return new Options(directory, iterations, tpk, version);
        }
    }
}

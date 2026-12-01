namespace UnityAsset.NET
{
    public static class Setting
    {
        /// <summary>Chunk size used when writing compressed bundles.</summary>
        public static Int32 DefaultChunkSize = 0x00020000;

        /// <summary>UnityCN key used when a bundle is opened without one.</summary>
        public static string? DefaultUnityCNKey = null;

        /// <summary>Revision assumed for a file that declares none.</summary>
        public static string DefaultUnityVerion = "2019.4.40f1";

        /// <summary>Type tree database used for stripped files.</summary>
        public static string DefaultTpkFilePath = "./uncompressed.tpk";

        /// <summary>Budget for the decompressed block cache.</summary>
        public static long DefaultBlockCacheSize = 2L * 1024 * 1024 * 1024;

        /// <summary>
        /// Largest archive entry that is materialised in memory.
        /// </summary>
        public static int ZipSpillThreshold = 64 * 1024 * 1024;

        /// <summary>
        /// Where a spilled archive entry is written.
        /// </summary>
        public static string ZipSpillDirectory = Path.Combine(Path.GetTempPath(), "UnityAsset.NET", "zip");
    }
}

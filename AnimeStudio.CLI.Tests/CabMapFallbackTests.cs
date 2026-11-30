using AnimeStudio;

// --fallback_cab_map takes several maps (Endfield needs the Bundle, InitBundle and Persistent maps
// to resolve every cross-chunk mesh). Each fallback only adds CABs that the primary map and the
// earlier fallbacks do not have, and keeps its own source root.
static class CabMapFallbackTests
{
    public static void Run()
    {
        var root = Path.Combine(Path.GetTempPath(), $"animestudio-cabmap-{Guid.NewGuid():N}");
        var previousMapName = AssetsHelper.MapName;
        try
        {
            var maps = Path.Combine(root, "maps");
            Directory.CreateDirectory(maps);
            var primaryRoot = Path.Combine(root, "bundle");
            var initRoot = Path.Combine(root, "init");
            var persistentRoot = Path.Combine(root, "persistent");
            WriteMap(Path.Combine(maps, "primary.bin"), primaryRoot, ("CAB-a", "a.chk", 10));
            WriteMap(Path.Combine(maps, "init.bin"), initRoot, ("CAB-a", "shadow.chk", 11), ("CAB-b", "b.chk", 20));
            WriteMap(Path.Combine(maps, "persistent.bin"), persistentRoot, ("CAB-b", "shadow.chk", 21), ("CAB-c", "c.chk", 30));

            AssetsHelper.MapName = maps;
            Expect(AssetsHelper.LoadCABMapInternal("primary"), "primary map loads");
            Expect(AssetsHelper.LoadCABMapFallback(Path.Combine(maps, "init.bin")), "first fallback loads");
            Expect(AssetsHelper.LoadCABMapFallback(Path.Combine(maps, "persistent.bin")), "second fallback loads");

            ExpectLocation("CAB-a", Path.Combine(primaryRoot, "a.chk"), 10, "primary entry wins");
            ExpectLocation("CAB-b", Path.Combine(initRoot, "b.chk"), 20, "first fallback wins over the second");
            ExpectLocation("CAB-c", Path.Combine(persistentRoot, "c.chk"), 30, "second fallback fills the remaining CAB");
            Expect(!AssetsHelper.TryGetCABLocation("CAB-missing", out _, out _), "unknown CAB stays unresolved");
            Console.WriteLine("CAB map fallback tests passed.");
        }
        finally
        {
            AssetsHelper.MapName = previousMapName;
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private static void WriteMap(string path, string sourceRoot, params (string Cab, string Path, long Offset)[] entries)
    {
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write(sourceRoot);
        writer.Write(entries.Length);
        foreach (var (cab, file, offset) in entries)
        {
            writer.Write(cab);
            writer.Write(file);
            writer.Write(offset);
            writer.Write(0);
        }
    }

    private static void ExpectLocation(string cab, string expectedPath, long expectedOffset, string name)
    {
        Expect(AssetsHelper.TryGetCABLocation(cab, out var path, out var offset), name + ": resolved");
        Expect(string.Equals(Path.GetFullPath(expectedPath), path, StringComparison.OrdinalIgnoreCase) && offset == expectedOffset,
            $"{name}: got {path}@{offset}");
    }

    private static void Expect(bool condition, string name)
    {
        if (!condition)
            throw new InvalidOperationException(name);
    }
}

using System.Runtime.InteropServices;

// The committed native libraries are built locally by build-native.ps1. Each must load as an
// x64 module next to the managed assemblies and export every entry point the P/Invoke
// declarations bind to, or the first call at runtime fails with EntryPointNotFoundException.
static class NativeLibraryTests
{
    private static readonly (string Library, string[] Exports)[] Expected =
    [
        ("AnimeStudio.ACL.DB.dll", ["DecompressTracks", "Dispose"]),
        ("AnimeStudio.ACL.MHY.dll", ["DecompressClip", "Dispose"]),
        ("AnimeStudio.ACL.SR.dll", ["DecompressClip", "Dispose"]),
        ("AnimeStudio.ACL.ZZZ.dll", ["DecompressTracks", "Dispose"]),
        ("AnimeStudio.ACL.ZZZV2.dll", ["DecompressTracksZZZ", "GetLastDecompressError", "GetLastDecompressInfo", "Dispose"]),
        ("AnimeStudio.HLSLDecompiler.dll", ["Decompile"]),
        ("AnimeStudio.Ooz.dll", ["Ooz_Decompress"]),
    ];

    public static void Run()
    {
        foreach (var (library, exports) in Expected)
        {
            var path = Path.Combine(AppContext.BaseDirectory, library);
            if (!NativeLibrary.TryLoad(path, out var handle))
                throw new InvalidOperationException($"{library} does not load from {AppContext.BaseDirectory}");
            try
            {
                foreach (var export in exports)
                {
                    if (!NativeLibrary.TryGetExport(handle, export, out _))
                        throw new InvalidOperationException($"{library} does not export {export}");
                }
            }
            finally
            {
                NativeLibrary.Free(handle);
            }
        }
        Console.WriteLine("Native library export tests passed.");
    }
}

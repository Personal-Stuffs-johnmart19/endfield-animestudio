using System;
using System.IO;
using System.Linq;

namespace AnimeStudio.Il2Cpp
{
    /// <summary>Target platform of an IL2CPP binary.</summary>
    public enum Il2CppPlatform
    {
        Windows,
        Android,
    }

    /// <summary>
    /// The IL2CPP binary and metadata of one game build, plus what is needed to read them.
    /// </summary>
    public sealed class Il2CppInputs
    {
        public Il2CppInputs(string binaryPath, string metadataPath, Il2CppPlatform platform, string? gameDataPath, string? unityPlayerPath)
        {
            BinaryPath = binaryPath;
            MetadataPath = metadataPath;
            Platform = platform;
            GameDataPath = gameDataPath;
            UnityPlayerPath = unityPlayerPath;
        }

        /// <summary>GameAssembly.dll or libil2cpp.so.</summary>
        public string BinaryPath { get; }

        /// <summary>global-metadata.dat, possibly in the Endfield Android wrapping.</summary>
        public string MetadataPath { get; }

        public Il2CppPlatform Platform { get; }

        /// <summary>The *_Data folder, used to read the Unity version from globalgamemanagers.</summary>
        public string? GameDataPath { get; }

        /// <summary>UnityPlayer.dll, the fallback source of the Unity version on Windows.</summary>
        public string? UnityPlayerPath { get; }

        /// <summary>
        /// Resolves a game folder, a binary file or a metadata file into an input pair.
        /// <paramref name="metadataPath"/> overrides the metadata location found next to the binary.
        /// </summary>
        public static Il2CppInputs Locate(string path, string? metadataPath = null)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("No game folder or IL2CPP binary given.", nameof(path));

            path = Path.GetFullPath(path);
            if (File.Exists(path))
            {
                var name = Path.GetFileName(path);
                if (name.Equals("global-metadata.dat", StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("Pass the IL2CPP binary (GameAssembly.dll or libil2cpp.so) or the game folder; the metadata is found next to it or given with --metadata.");

                var platform = name.EndsWith(".so", StringComparison.OrdinalIgnoreCase) ? Il2CppPlatform.Android : Il2CppPlatform.Windows;
                var folder = Path.GetDirectoryName(path)!;
                var meta = metadataPath ?? FindMetadata(folder) ?? throw new FileNotFoundException($"No global-metadata.dat found for {path}; pass it with --metadata.");
                return new Il2CppInputs(path, Path.GetFullPath(meta), platform, FindDataFolder(folder), FindUnityPlayer(folder));
            }

            if (!Directory.Exists(path))
                throw new FileNotFoundException($"{path} is neither a file nor a folder.");

            var gameAssembly = Path.Combine(path, "GameAssembly.dll");
            if (File.Exists(gameAssembly))
            {
                var meta = metadataPath ?? FindMetadata(path) ?? throw new FileNotFoundException($"No *_Data/il2cpp_data/Metadata/global-metadata.dat under {path}; pass it with --metadata.");
                return new Il2CppInputs(gameAssembly, Path.GetFullPath(meta), Il2CppPlatform.Windows, FindDataFolder(path), FindUnityPlayer(path));
            }

            var so = FindFile(path, "libil2cpp.so");
            if (so != null)
            {
                var meta = metadataPath ?? FindFile(path, "global-metadata.dat") ?? throw new FileNotFoundException($"No global-metadata.dat under {path}; pass it with --metadata.");
                return new Il2CppInputs(so, Path.GetFullPath(meta), Il2CppPlatform.Android, null, null);
            }

            throw new FileNotFoundException($"{path} contains neither GameAssembly.dll nor libil2cpp.so.");
        }

        private static string? FindMetadata(string folder)
        {
            var direct = Path.Combine(folder, "global-metadata.dat");
            if (File.Exists(direct))
                return direct;

            var data = FindDataFolder(folder);
            if (data == null)
                return null;

            var meta = Path.Combine(data, "il2cpp_data", "Metadata", "global-metadata.dat");
            return File.Exists(meta) ? meta : null;
        }

        private static string? FindDataFolder(string folder)
        {
            if (!Directory.Exists(folder))
                return null;

            return Directory.EnumerateDirectories(folder, "*_Data", SearchOption.TopDirectoryOnly)
                .Where(d => Directory.Exists(Path.Combine(d, "il2cpp_data")) || File.Exists(Path.Combine(d, "globalgamemanagers")))
                .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
        }

        private static string? FindUnityPlayer(string folder)
        {
            var player = Path.Combine(folder, "UnityPlayer.dll");
            return File.Exists(player) ? player : null;
        }

        private static string? FindFile(string root, string fileName)
            => Directory.EnumerateFiles(root, fileName, new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 6, IgnoreInaccessible = true })
                .OrderBy(p => p.Length)
                .ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
    }
}

using AnimeStudio.Packages.Manifests;

namespace AnimeStudio.Packages.Download;

/// <summary>Versioned package paths that can be opened directly in AnimeStudio.</summary>
public static class AnimeStudioLayout
{
    private const string MetadataSuffix = "/il2cpp_data/Metadata/global-metadata.dat";

    public static IReadOnlyList<FileEntry> SelectWindowsFiles(FileManifest manifest)
    {
        if (manifest.Kind != ManifestKind.GameFiles || !manifest.Files.Any(f => Same(f.Path, "GameAssembly.dll")))
            throw new InvalidDataException("AnimeStudio base inputs require the Windows game_files manifest and GameAssembly.dll.");

        var dataFolders = manifest.Files.Where(f => f.Path.EndsWith(MetadataSuffix, StringComparison.OrdinalIgnoreCase))
            .Select(f => f.Path[..^MetadataSuffix.Length])
            .Where(folder => !folder.Contains('/') && folder.EndsWith("_Data", StringComparison.OrdinalIgnoreCase) &&
                manifest.Files.Any(f => f.Path.StartsWith(folder + "/StreamingAssets/VFS/", StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (dataFolders.Length != 1)
            throw new InvalidDataException("The package does not identify one data folder with both IL2CPP metadata and VFS content.");

        var data = dataFolders[0];
        var files = manifest.Files.Where(f => Same(f.Path, "GameAssembly.dll") || Same(f.Path, "UnityPlayer.dll") ||
            Same(f.Path, data + MetadataSuffix) || Same(f.Path, data + "/globalgamemanagers") ||
            // Built-in meshes and shaders that bundle renderers reference.
            Same(f.Path, data + "/Resources/unity default resources") || Same(f.Path, data + "/Resources/unity_builtin_extra") ||
            f.Path.StartsWith(data + "/StreamingAssets/", StringComparison.OrdinalIgnoreCase)).ToArray();
        foreach (var file in files) CheckMd5(file);
        return files;
    }

    public static string ResourceFolder(string root, string channel, string platform, FileManifest manifest) =>
        Path.Combine(root, "resource-vfs", DownloadLayout.Safe(channel), DownloadLayout.Safe(platform),
            DownloadLayout.Safe(manifest.Name), DownloadLayout.Safe(manifest.Version));

    public static IReadOnlyList<FileEntry> SelectResourceFiles(FileManifest manifest, IEnumerable<FileEntry> selected)
    {
        if (manifest.Kind != ManifestKind.ResourceIndex || manifest.Name is not ("main" or "initial"))
            throw new InvalidDataException("A resource view requires an initial or main resource index.");
        var files = manifest.Files.Where(f => IsVfsFile(f.Path)).ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);
        var requests = new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in selected)
        {
            if (!files.TryGetValue(entry.Path, out var file)) continue;
            requests[file.Path] = file;
            if (!Same(file.Extension, ".chk")) continue;
            var end = file.Path.LastIndexOf('/');
            var start = file.Path.LastIndexOf('/', end - 1);
            var blockMetadata = file.Path[..(end + 1)] + file.Path[(start + 1)..end] + ".blc";
            if (!files.TryGetValue(blockMetadata, out var metadata))
                throw new InvalidDataException($"This resource index has {file.Path} but omits {blockMetadata}. Choose an index with matching block metadata.");
            requests[metadata.Path] = metadata;
        }
        return requests.Values.OrderBy(f => f.Path, StringComparer.Ordinal).ToArray();
    }

    public static List<DownloadRequest> ForResourceView(string root, string channel, string platform,
        FileManifest manifest, IEnumerable<FileEntry> selected)
    {
        var directory = ResourceFolder(root, channel, platform, manifest);
        return SelectResourceFiles(manifest, selected).Select(file =>
        {
            CheckMd5(file);
            return new DownloadRequest(manifest.UrlOf(file), DownloadLayout.SafeRelative(directory, file.Path), file.Size, file.Md5, file.Path);
        }).ToList();
    }

    private static bool IsVfsFile(string path)
    {
        var parts = path.Split('/');
        return parts.Length == 3 && Same(parts[0], "VFS") && parts[1].Length == 8 && parts[1].All(Uri.IsHexDigit) &&
            (Same(parts[2], parts[1] + ".blc") || Same(Path.GetExtension(parts[2]), ".chk"));
    }

    private static bool Same(string first, string second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private static void CheckMd5(FileEntry file)
    {
        if (file.Md5 is not { Length: 32 } || !file.Md5.All(Uri.IsHexDigit))
            throw new InvalidDataException($"No valid MD5 for {file.Path}.");
    }
}

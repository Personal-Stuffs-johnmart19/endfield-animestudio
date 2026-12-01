using System.Globalization;
using System.Text;
using System.Text.Json;
using AnimeStudio.Packages.Crypto;
using AnimeStudio.Packages.Download;
using AnimeStudio.Packages.Manifests;

namespace AnimeStudio.Packages.Online;

/// <summary>How the local hot update relates to the newest resource release the CDN serves for the build.</summary>
public enum ReleaseRelation
{
    /// <summary>No local resource index to compare.</summary>
    Unknown,
    /// <summary>The local index is the served release.</summary>
    Same,
    /// <summary>The local hot update is an older release, which the CDN no longer serves.</summary>
    Older,
    /// <summary>The local hot update is newer than the release served for the selected version.</summary>
    Newer,
    /// <summary>The local index lists other files than the served release (an unlabelled other release).</summary>
    Different,
}

/// <summary>The local resource index compared with the served release.</summary>
/// <param name="LocalVersion">Version recorded by the local index, when it records one.</param>
/// <param name="ReleaseVersion">Version of the served release (main bundle).</param>
/// <param name="Relation">Relation.</param>
/// <param name="LocalFiles">Files the local index lists.</param>
/// <param name="MatchingFiles">Of those, files the served release lists with the same MD5.</param>
/// <param name="Message">Explanation for the user.</param>
public sealed record LocalReleaseComparison(string? LocalVersion, string? ReleaseVersion, ReleaseRelation Relation, int LocalFiles, int MatchingFiles, string Message);

/// <summary>A folder holding the release's block metadata (<c>VFS/&lt;block&gt;/&lt;block&gt;.blc</c>) for comparisons.</summary>
/// <param name="Folder">The folder (holds <c>VFS/</c>).</param>
/// <param name="ResourceVersion">Combined resource version.</param>
/// <param name="MainVersion">Version of the main bundle.</param>
/// <param name="Blocks">Blocks with metadata.</param>
public sealed record ReleaseMetadataFolder(string Folder, string? ResourceVersion, string? MainVersion, int Blocks);

public sealed partial class MissingFilesResolver
{
    /// <summary>Folder below the build's cache folder that holds install files fetched from the game package.</summary>
    public const string PackageFolderName = "package";

    /// <summary>Folder below the build's cache folder that holds the release's block metadata for comparisons.</summary>
    public const string ReleaseFolderName = ".release";

    /// <summary>The IL2CPP inputs (and the player files they are read with) that the PC package provides.</summary>
    public static IReadOnlyList<string> Il2CppInstallFiles { get; } =
        ["GameAssembly.dll", "UnityPlayer.dll", "*_Data/il2cpp_data/Metadata/global-metadata.dat", "*_Data/globalgamemanagers"];

    /// <summary>
    /// Downloads the release's metadata of every block (MD5 and size checked) into <c>{cache}/.release</c>, for
    /// <see cref="CompareReleaseAsync"/>. The extractor never reads this folder.
    /// </summary>
    public async Task<ReleaseMetadataFolder> StageReleaseMetadataAsync(GameSource source, string cacheFolder, CancellationToken cancellationToken = default, HttpClient? http = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(cacheFolder);
        var release = await LoadReleaseAsync(source, cancellationToken).ConfigureAwait(false);
        if (release.Package == null)
            throw new InvalidDataException($"The {source.Server} launcher does not list version {source.Version}.");
        var folder = Path.Combine(Path.GetFullPath(cacheFolder), ReleaseFolderName);
        var requests = release.ResourceFiles
            .Where(f => IsOwnMetadata(f.Key))
            .Select(f => new DownloadRequest(f.Value.Item2.UrlOf(f.Value.Item1), DownloadLayout.SafeRelative(folder, f.Key), f.Value.Item1.Size,
                string.IsNullOrEmpty(f.Value.Item1.Md5) ? null : f.Value.Item1.Md5, f.Key))
            .ToList();
        // Metadata of blocks the release no longer has would make the comparison wrong.
        if (Directory.Exists(folder))
        {
            var wanted = requests.Select(r => Path.GetFullPath(r.DestinationPath)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var stale in Directory.EnumerateFiles(folder, "*.blc", SearchOption.AllDirectories).Where(f => !wanted.Contains(Path.GetFullPath(f))))
                File.Delete(stale);
        }
        if (requests.Count > 0)
        {
            using var engine = new DownloadEngine(new DownloadOptions { MaxConcurrency = 8, VerifyMd5 = true, MinFreeBytes = 1L << 30 }, http);
            var results = await engine.RunAsync(requests, null, cancellationToken).ConfigureAwait(false);
            if (results.FirstOrDefault(r => r.Outcome is not (DownloadOutcome.Completed or DownloadOutcome.AlreadyPresent)) is { } failed)
                throw new InvalidDataException($"The release metadata {failed.Request.Name} could not be fetched: {failed.Error ?? failed.Outcome.ToString()}");
        }
        return new ReleaseMetadataFolder(folder, release.ResVersion, release.MainVersion, requests.Count);
    }

    /// <summary>
    /// Compares the local resource index (<c>index_main.json</c> and <c>index_initial.json</c> next to <c>VFS/</c> in
    /// <paramref name="assetsFolders"/>) with the release the CDN serves for the build.
    /// </summary>
    public async Task<LocalReleaseComparison> CompareReleaseAsync(GameSource source, IEnumerable<string> assetsFolders, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(assetsFolders);
        var release = await LoadReleaseAsync(source, cancellationToken).ConfigureAwait(false);
        var releaseVersion = release.MainVersion;
        var index = assetsFolders.Select(ReadLocalIndex).FirstOrDefault(i => i != null);
        if (index == null)
            return new LocalReleaseComparison(null, releaseVersion, ReleaseRelation.Unknown, 0, 0,
                "No local resource index (index_main.json next to VFS); blocks are compared by their metadata only.");
        var matching = index.Value.Files.Count(f => release.ResourceFiles.TryGetValue(f.Key, out var r) && string.Equals(r.Item1.Md5, f.Value, StringComparison.OrdinalIgnoreCase));
        var served = $"the newest {source} release {releaseVersion}";
        var relation = index.Value.Version is { Length: > 0 } local && releaseVersion != null
            ? CompareResourceVersions(local, releaseVersion) switch { < 0 => ReleaseRelation.Older, > 0 => ReleaseRelation.Newer, _ => ReleaseRelation.Same }
            : matching == index.Value.Files.Count && matching == release.ResourceFiles.Count(f => !IsOwnMetadata(f.Key)) ? ReleaseRelation.Same : ReleaseRelation.Different;
        var message = relation switch
        {
            ReleaseRelation.Same => $"The local hot update is {served}.",
            ReleaseRelation.Older => $"The local hot update {index.Value.Version} is older than {served}. The CDN serves only the newest release of each version, " +
                                     $"so {index.Value.Version} can no longer be downloaded; adopt {releaseVersion} for the blocks that differ.",
            ReleaseRelation.Newer => $"The local hot update {index.Value.Version} is newer than {served}; select the game version it belongs to.",
            _ => $"The local resource index matches {matching:N0} of its {index.Value.Files.Count:N0} files with {served}: the local hot update is another release, " +
                 $"which the CDN no longer serves; adopt {releaseVersion} for the blocks that differ.",
        };
        return new LocalReleaseComparison(index.Value.Version is { Length: > 0 } v ? v : null, releaseVersion, relation, index.Value.Files.Count, matching, message);
    }

    /// <summary>Compares resource versions such as <c>12190603-5</c>; unparsable versions compare as equal.</summary>
    public static int CompareResourceVersions(string a, string b)
    {
        static (long, long)? Parse(string v)
        {
            var parts = v.Split('-');
            return parts.Length == 2 && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var build) &&
                   long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var revision) ? (build, revision) : null;
        }
        return Parse(a) is { } x && Parse(b) is { } y ? x.CompareTo(y) : 0;
    }

    private static (string? Version, Dictionary<string, string> Files)? ReadLocalIndex(string assetsFolder)
    {
        var main = Path.Combine(assetsFolder, "index_main.json");
        if (!File.Exists(main))
            return null;
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? version = null;
        foreach (var name in new[] { "index_main.json", "index_initial.json" })
        {
            var path = Path.Combine(assetsFolder, name);
            if (!File.Exists(path))
                continue;
            try
            {
                var json = Encoding.UTF8.GetString(ManifestCodecs.DecodeResourceIndex(File.ReadAllBytes(path)));
                using (var doc = JsonDocument.Parse(json))
                    if (name == "index_main.json" && doc.RootElement.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String)
                        version = v.GetString();
                foreach (var entry in ManifestParser.ParseResourceIndexJson(json))
                    files[entry.Path] = entry.Md5;
            }
            catch (Exception e) when (e is FormatException or JsonException or InvalidDataException or KeyNotFoundException or InvalidOperationException)
            {
                // An unreadable index is the same as none.
                return null;
            }
        }
        return (version, files);
    }

    /// <summary>
    /// Plans install files of the build's PC package (for example the IL2CPP inputs) into <c>{cache}/package/</c>, a
    /// folder laid out like the install. A path may start with <c>*_Data/</c> for the player data folder.
    /// </summary>
    public async Task<MissingFilesPlan> PlanPackageFilesAsync(GameSource source, IReadOnlyCollection<string> installPaths, string cacheFolder, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(installPaths);
        cacheFolder = Path.GetFullPath(cacheFolder);
        NeededFile Needed(string path) => new($"{PackageFolderName}/{path}", null, "Package");
        if (!source.HasPackageFiles)
        {
            const string reason = "The launcher distributes only the PC build; take Android IL2CPP files (libil2cpp.so, global-metadata.dat) from the APK.";
            return new MissingFilesPlan { Source = source, CacheFolder = cacheFolder, Available = [], Unavailable = installPaths.Select(p => new UnavailableFile(Needed(p), reason)).ToList() };
        }
        var release = await LoadReleaseAsync(source, cancellationToken).ConfigureAwait(false);
        var available = new List<OnlineFile>();
        var unavailable = new List<UnavailableFile>();
        foreach (var pattern in installPaths)
        {
            var entry = release.GameFiles?.Files.FirstOrDefault(f => MatchesInstallPath(f.Path, pattern));
            if (entry == null || release.GameFiles == null)
                unavailable.Add(new UnavailableFile(Needed(pattern), release.Package == null
                    ? $"The {source.Server} launcher does not list version {source.Version}."
                    : $"The {source} install file list has no {pattern}."));
            else
            {
                var needed = Needed(entry.Path);
                available.Add(new OnlineFile(needed with { Size = entry.Size }, entry, release.GameFiles.UrlOf(entry), "game_files", DownloadLayout.SafeRelative(cacheFolder, needed.Path)));
            }
        }
        return new MissingFilesPlan { Source = source, CacheFolder = cacheFolder, ResourceVersion = release.ResVersion, Available = available, Unavailable = unavailable, Notes = release.Notes };
    }

    private static bool MatchesInstallPath(string path, string pattern)
    {
        path = ManifestParser.NormalizePath(path);
        if (!pattern.StartsWith("*_Data/", StringComparison.Ordinal))
            return path.Equals(pattern, StringComparison.OrdinalIgnoreCase);
        var slash = path.IndexOf('/');
        return slash > 0 && path[..slash].EndsWith("_Data", StringComparison.OrdinalIgnoreCase) &&
               path[(slash + 1)..].Equals(pattern["*_Data/".Length..], StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Deletes the given files from the cache folder only (chunks no metadata in use lists, or adopted block metadata to
    /// return to the local metadata). Files outside the cache, or that are not chunks or block metadata, are refused.
    /// </summary>
    /// <returns>The deleted files and their total size.</returns>
    public static (IReadOnlyList<string> Deleted, long Bytes) DeleteFromCache(string cacheFolder, IEnumerable<string> files)
    {
        ArgumentNullException.ThrowIfNull(cacheFolder);
        ArgumentNullException.ThrowIfNull(files);
        var root = Path.GetFullPath(cacheFolder);
        var deleted = new List<string>();
        long bytes = 0;
        foreach (var file in files.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!IsInside(file, root) || string.Equals(file, root, StringComparison.OrdinalIgnoreCase))
                throw new ProtectedPathException($"{file} is not inside the missing-file cache {root}; nothing outside the cache is deleted.");
            if (!(file.EndsWith(".chk", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".blc", StringComparison.OrdinalIgnoreCase)))
                throw new ProtectedPathException($"{file} is not a chunk or block metadata file.");
            var info = new FileInfo(file);
            if (!info.Exists)
                continue;
            bytes += info.Length;
            info.Delete();
            deleted.Add(file);
        }
        return (deleted, bytes);
    }
}

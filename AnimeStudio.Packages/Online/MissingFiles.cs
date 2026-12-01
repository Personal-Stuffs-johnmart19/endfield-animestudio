using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AnimeStudio.Packages.Api;
using AnimeStudio.Packages.Cache;
using AnimeStudio.Packages.Download;
using AnimeStudio.Packages.History;
using AnimeStudio.Packages.Manifests;

namespace AnimeStudio.Packages.Online;

/// <summary>A file the extractor needs but did not find locally.</summary>
/// <param name="Path">Slash separated path below the assets folder, for example <c>VFS/42A8FCA6/0527.chk</c>.</param>
/// <param name="Size">Size the local metadata records, when known.</param>
/// <param name="Layer">Local folder whose metadata lists it (<c>Persistent</c> or <c>StreamingAssets</c>).</param>
public sealed record NeededFile(string Path, long? Size, string Layer);

/// <summary>A needed file that the official CDN serves for the selected build.</summary>
/// <param name="Needed">What the extractor asked for.</param>
/// <param name="Entry">The CDN manifest entry (path, published size and MD5).</param>
/// <param name="Url">Download URL.</param>
/// <param name="Origin">Manifest it came from: <c>resources/main</c>, <c>resources/initial</c> or <c>game_files</c>.</param>
/// <param name="Destination">Where it is stored in the cache.</param>
public sealed record OnlineFile(NeededFile Needed, FileEntry Entry, string Url, string Origin, string Destination);

/// <summary>A needed file the CDN cannot provide, with the reason.</summary>
/// <param name="Needed">What the extractor asked for.</param>
/// <param name="Reason">Why it is not available or did not verify.</param>
public sealed record UnavailableFile(NeededFile Needed, string Reason);

/// <summary>What the CDN can provide for a list of missing files.</summary>
public sealed class MissingFilesPlan
{
    /// <summary>Selected build.</summary>
    public required GameSource Source { get; init; }
    /// <summary>Cache folder the files are stored in (holds <c>VFS/</c>).</summary>
    public required string CacheFolder { get; init; }
    /// <summary>Resource version the CDN serves for the build, when the resource lists were read.</summary>
    public string? ResourceVersion { get; init; }
    /// <summary>Files the CDN serves.</summary>
    public required IReadOnlyList<OnlineFile> Available { get; init; }
    /// <summary>Files it does not serve.</summary>
    public required IReadOnlyList<UnavailableFile> Unavailable { get; init; }
    /// <summary>Notes about lists that could not be read, and about block metadata taken from the resource release.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
    /// <summary>
    /// The resource release's metadata of each block whose local metadata names chunks the release replaced. Fetching
    /// it (into the cache, where the extractor uses it in place of the local metadata) resolves those chunks.
    /// </summary>
    public IReadOnlyList<OnlineFile> ReplacedBlockMetadata { get; init; } = [];
    /// <summary>Block metadata files included in <see cref="Available"/> (the update layer of replaced blocks).</summary>
    public int MetadataFiles => Available.Count(f => f.Needed.Path.EndsWith(".blc", StringComparison.OrdinalIgnoreCase));
    /// <summary>Total published size of <see cref="Available"/>.</summary>
    public long AvailableBytes => Available.Sum(f => f.Entry.Size);
    /// <summary>Download requests (size and MD5 checked) for every available file.</summary>
    public IReadOnlyList<DownloadRequest> Requests => Available
        .Select(f => new DownloadRequest(f.Url, f.Destination, f.Entry.Size, string.IsNullOrEmpty(f.Entry.Md5) ? null : f.Entry.Md5, f.Entry.Path))
        .ToList();

    /// <summary>One line summary, for example <c>Missing files: 24 available online (457.5 MiB), 0 not available</c>.</summary>
    public string Summary =>
        $"Missing files: {Available.Count:N0} available online ({Format.Bytes(AvailableBytes)}), {Unavailable.Count:N0} not available" +
        (MetadataFiles > 0 ? $"; {MetadataFiles:N0} of them are block metadata from the resource release" : "");
}

/// <summary>Outcome of downloading a plan.</summary>
/// <param name="Verified">Files downloaded (or already cached) whose size and MD5 match the published values.</param>
/// <param name="Failed">Files that failed to download or verify, with the reason; failed files are removed from the cache.</param>
/// <param name="Canceled">Whether the run was cancelled.</param>
public sealed record MissingFilesDownload(IReadOnlyList<OnlineFile> Verified, IReadOnlyList<UnavailableFile> Failed, bool Canceled)
{
    /// <summary>Every file is verified.</summary>
    public bool Complete => Failed.Count == 0 && !Canceled;
}

/// <summary>
/// Finds which locally missing files the public, unauthenticated CDN serves for an exact build and downloads them
/// into a cache folder outside the game installation. Every download is checked against the published size and MD5
/// before it is kept; nothing is ever written into the game folder.
/// </summary>
/// <param name="api">Launcher API client.</param>
/// <param name="manifests">Manifest loader (with its cache).</param>
/// <param name="versionIndexPath">The package browser's saved version index.</param>
public sealed partial class MissingFilesResolver(LauncherApiClient api, ManifestService manifests, string versionIndexPath)
{
    /// <summary>Name of the receipt written into the cache folder.</summary>
    public const string ReceiptName = "missing-files.json";

    /// <summary>Creates a resolver that uses the packages root's manifest cache and version index.</summary>
    public static MissingFilesResolver CreateDefault(LauncherApiClient api, CacheStore? cache)
    {
        ArgumentNullException.ThrowIfNull(api);
        return new MissingFilesResolver(api, new ManifestService(api, cache), Path.Combine(DownloadLayout.DefaultRoot, "version-index.json"));
    }

    /// <summary>Plans which <paramref name="needed"/> files the CDN can provide for <paramref name="source"/>.</summary>
    public async Task<MissingFilesPlan> PlanAsync(GameSource source, IReadOnlyCollection<NeededFile> needed, string cacheFolder, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(needed);
        ArgumentNullException.ThrowIfNull(cacheFolder);
        cacheFolder = Path.GetFullPath(cacheFolder);
        if (needed.Count == 0)
            return new MissingFilesPlan { Source = source, CacheFolder = cacheFolder, Available = [], Unavailable = [] };

        var release = await LoadReleaseAsync(source, cancellationToken).ConfigureAwait(false);
        if (release.Package == null)
        {
            var reason = $"The {source.Server} launcher does not list version {source.Version}. Refresh the version list in the package browser, or choose a listed version.";
            return new MissingFilesPlan
            {
                Source = source, CacheFolder = cacheFolder, Available = [],
                Unavailable = needed.Select(n => new UnavailableFile(n, reason)).ToList(), Notes = [reason],
            };
        }

        var notes = new List<string>(release.Notes);
        var resourceFiles = release.ResourceFiles;
        var packageFiles = release.PackageFiles;
        var resVersion = release.ResVersion;

        // Blocks the build's resource release updates: a chunk of such a block that the release does not list was
        // replaced, and the local metadata naming it is an older base layer read without its update.
        var updatedBlocks = resourceFiles.Keys.Select(BlockDirectory).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var available = new List<OnlineFile>();
        var unavailable = new List<UnavailableFile>();
        var replacedMetadata = new Dictionary<string, OnlineFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in needed)
        {
            var path = ManifestParser.NormalizePath(file.Path);
            var candidates = new List<(FileEntry Entry, FileManifest Manifest, string Origin)>();
            if (resourceFiles.TryGetValue(path, out var resource))
                candidates.Add(resource);
            if (packageFiles.TryGetValue(path, out var packaged))
                candidates.Add(packaged);
            // The layer whose metadata lists the file decides which list is tried first.
            if (file.Layer.Equals("StreamingAssets", StringComparison.OrdinalIgnoreCase))
                candidates.Reverse();
            var match = candidates.FirstOrDefault(c => file.Size is not { } size || c.Entry.Size == size);
            if (match.Entry != null)
                available.Add(new OnlineFile(file, match.Entry, match.Manifest.UrlOf(match.Entry), match.Origin, DownloadLayout.SafeRelative(cacheFolder, path)));
            else if (candidates.Count > 0)
                unavailable.Add(new UnavailableFile(file,
                    $"The CDN lists it with {candidates[0].Entry.Size:N0} bytes but the local metadata expects {file.Size:N0}; the local files belong to a different build."));
            else if (BlockDirectory(path) is { } block && updatedBlocks.Contains(block))
            {
                var metadataPath = $"VFS/{block}/{block}.blc";
                var hasMetadata = resourceFiles.TryGetValue(metadataPath, out var metadata);
                if (hasMetadata && !replacedMetadata.ContainsKey(metadataPath))
                    replacedMetadata[metadataPath] = new OnlineFile(new NeededFile(metadataPath, null, "Persistent"), metadata.Item1,
                        metadata.Item2.UrlOf(metadata.Item1), metadata.Item3, DownloadLayout.SafeRelative(cacheFolder, metadataPath));
                unavailable.Add(new UnavailableFile(file, $"Replaced: the {source} resource release{(resVersion == null ? "" : " " + resVersion)} updates block {block} " +
                    "and no longer serves this chunk; the local metadata naming it is an older base layer. " +
                    (hasMetadata ? "The release's metadata of the block replaces it when missing files are resolved."
                                 : "The release lists no metadata for the block; read this folder together with its update folder (--fallback-assets).")));
            }
            else
                unavailable.Add(new UnavailableFile(file, $"Not listed by the {source} CDN" + (resVersion == null ? "." : $" (resources {resVersion}).")));
        }
        return new MissingFilesPlan
        {
            Source = source, CacheFolder = cacheFolder, ResourceVersion = resVersion,
            Available = available, Unavailable = unavailable, Notes = notes, ReplacedBlockMetadata = [.. replacedMetadata.Values],
        };
    }

    /// <summary>Folder (holding <c>VFS/</c>) where block metadata is staged while missing files are resolved.</summary>
    public static string StagingFolder(string cacheFolder) => Path.Combine(cacheFolder, ".staging");

    /// <summary>
    /// Resolves missing files the way the game's hot update does. Plans the missing chunks; when the local metadata of
    /// a block names chunks the build's resource release replaced, stages that release's metadata of the block (small,
    /// MD5 checked), asks <paramref name="findMissing"/> again with it, and repeats until nothing new is replaced. The
    /// result lists the staged metadata and every chunk still needed, ready for <see cref="DownloadAsync"/>. Nothing is
    /// written into the cache itself until then.
    /// </summary>
    /// <param name="source">Selected build.</param>
    /// <param name="findMissing">Missing files of the local input read with the given extra layers (each holding <c>VFS/</c>; the first wins).</param>
    /// <param name="cacheFolder">Cache folder of the build.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <param name="localVersion">
    /// The version detected in the local files, or null when it cannot be detected. Block metadata is taken from the
    /// release only when it is null or equals the selected version, so blocks of two builds are never mixed.
    /// </param>
    /// <param name="adoptBlocks">
    /// Blocks whose metadata is taken from the release even though the local metadata is complete (the local files are
    /// another resource release, or the block exists only on the CDN); see <see cref="CompareReleaseAsync"/>.
    /// </param>
    public async Task<MissingFilesPlan> ResolveAsync(GameSource source, Func<IReadOnlyList<string>, IReadOnlyCollection<NeededFile>> findMissing,
        string cacheFolder, CancellationToken cancellationToken = default, string? localVersion = null, IReadOnlyCollection<string>? adoptBlocks = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(findMissing);
        ArgumentNullException.ThrowIfNull(cacheFolder);
        cacheFolder = Path.GetFullPath(cacheFolder);
        var staging = StagingFolder(cacheFolder);
        // Metadata staged by an earlier check is stale: each resolution starts from the local files and the cache.
        if (Directory.Exists(staging))
            Directory.Delete(staging, recursive: true);
        var sameBuild = localVersion == null || localVersion == source.Version;
        var mixNote = $"The local files are version {localVersion}, not {source.Version}: block metadata is not taken from the {source.Version} release so that blocks of two builds are not mixed. Select version {localVersion} to resolve these.";
        var staged = new Dictionary<string, OnlineFile>(StringComparer.OrdinalIgnoreCase);
        var notes = new List<string>();

        async Task StageAsync(OnlineFile file, string why)
        {
            var bytes = await api.GetBytesAsync(new Uri(file.Url), string.IsNullOrEmpty(file.Entry.Md5) ? null : file.Entry.Md5, cancellationToken).ConfigureAwait(false);
            if (bytes.LongLength != file.Entry.Size)
                throw new InvalidDataException($"{file.Entry.Path}: {bytes.LongLength:N0} bytes, the release lists {file.Entry.Size:N0}.");
            var target = DownloadLayout.SafeRelative(staging, file.Entry.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await File.WriteAllBytesAsync(target, bytes, cancellationToken).ConfigureAwait(false);
            staged[file.Entry.Path] = file;
            notes.Add($"Block {BlockDirectory(file.Entry.Path)}: {why}, so the release's metadata of the block is used.");
        }

        if (adoptBlocks is { Count: > 0 })
        {
            if (!sameBuild)
                notes.Add(mixNote);
            else
            {
                var release = await LoadReleaseAsync(source, cancellationToken).ConfigureAwait(false);
                foreach (var block in adoptBlocks.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    var path = $"VFS/{block}/{block}.blc";
                    if (release.ResourceFiles.TryGetValue(path, out var metadata))
                        await StageAsync(new OnlineFile(new NeededFile(path, null, "Persistent"), metadata.Item1, metadata.Item2.UrlOf(metadata.Item1), metadata.Item3,
                            DownloadLayout.SafeRelative(cacheFolder, path)), "adopting the release").ConfigureAwait(false);
                    else
                        notes.Add($"Block {block}: the {source} release lists no metadata for it; it keeps the local metadata.");
                }
            }
        }

        for (var round = 0; ; round++)
        {
            var needed = findMissing(staged.Count > 0 ? [staging, cacheFolder] : [cacheFolder]);
            var plan = await PlanAsync(source, needed, cacheFolder, cancellationToken).ConfigureAwait(false);
            var missingMetadata = plan.Available.Where(f => IsOwnMetadata(f.Entry.Path)).ToList();
            var fresh = plan.ReplacedBlockMetadata.Select(f => (File: f, Why: "the local metadata names chunks the resource release replaced"))
                .Concat(missingMetadata.Select(f => (File: f, Why: "its metadata file is missing locally")))
                .Where(m => !staged.ContainsKey(m.File.Entry.Path))
                .DistinctBy(m => m.File.Entry.Path, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (!sameBuild || fresh.Count == 0 || round == 6)
            {
                var unavailable = plan.Unavailable.ToList();
                var chunks = plan.Available.Where(f => !IsOwnMetadata(f.Entry.Path)).ToList();
                if (!sameBuild && (fresh.Count > 0 || missingMetadata.Count > 0))
                {
                    notes.Add(mixNote);
                    unavailable.AddRange(missingMetadata.Select(f => new UnavailableFile(f.Needed, mixNote)));
                }
                // Staged metadata that the cache already holds, verified, needs no download.
                var metadata = new List<OnlineFile>();
                foreach (var file in staged.Values)
                    if (await VerifyAsync(file, cancellationToken).ConfigureAwait(false) != null)
                        metadata.Add(file);
                return new MissingFilesPlan
                {
                    Source = plan.Source, CacheFolder = plan.CacheFolder, ResourceVersion = plan.ResourceVersion,
                    Available = [.. metadata, .. chunks], Unavailable = unavailable, Notes = [.. notes, .. plan.Notes],
                    ReplacedBlockMetadata = sameBuild ? [.. staged.Values, .. fresh.Select(f => f.File)] : plan.ReplacedBlockMetadata,
                };
            }
            foreach (var (file, why) in fresh)
                await StageAsync(file, why).ConfigureAwait(false);
        }
    }

    /// <summary>Whether a path is a block's own metadata file, <c>VFS/&lt;block&gt;/&lt;block&gt;.blc</c>.</summary>
    internal static bool IsOwnMetadata(string path)
    {
        var parts = ManifestParser.NormalizePath(path).Split('/');
        return parts.Length == 3 && parts[0].Equals("VFS", StringComparison.OrdinalIgnoreCase) &&
               parts[2].Equals(parts[1] + ".blc", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Resource (hot update) lists: the files of the Persistent layer, keyed by <c>VFS/…</c> path.</summary>
    private async Task<(Dictionary<string, (FileEntry, FileManifest, string)> Files, string? ResVersion, string? MainVersion)> LoadResourceFilesAsync(
        GameSource source, string packagePath, List<string> notes, CancellationToken ct)
    {
        var files = new Dictionary<string, (FileEntry, FileManifest, string)>(StringComparer.OrdinalIgnoreCase);
        var suffix = UrlTools.VersionFolderSuffix(packagePath, source.Version);
        if (suffix == null)
        {
            notes.Add("The package path has no version folder; the resource lists were not read.");
            return (files, null, null);
        }
        try
        {
            var json = await api.GetStringAsync(LauncherApiClient.BuildResourcesUri(source.Channel, source.ResourcePlatform, source.Version, suffix), ct).ConfigureAwait(false);
            var resources = JsonSerializer.Deserialize<GameResourcesResponse>(json, ApiJson.Options);
            foreach (var bundle in resources?.Resources ?? [])
            {
                var manifest = await manifests.LoadResourceIndexAsync(bundle, ct).ConfigureAwait(false);
                foreach (var entry in manifest.Files)
                    files.TryAdd(ManifestParser.NormalizePath(entry.Path), (entry, manifest, "resources/" + bundle.Name));
            }
            return (files, resources?.ResVersion, resources?.Resources.FirstOrDefault(b => b.Name == "main")?.Version);
        }
        catch (Exception e) when (e is LauncherApiException or JsonException or InvalidDataException or HttpRequestException or FormatException)
        {
            notes.Add($"The resource lists could not be read: {e.Message}");
            return (files, null, null);
        }
    }

    /// <summary>The install file list (PC only): its StreamingAssets VFS files keyed by <c>VFS/…</c> path, and the whole list.</summary>
    private async Task<(Dictionary<string, (FileEntry, FileManifest, string)> Files, FileManifest? Manifest)> LoadPackageFilesAsync(
        GameSource source, (string FilePath, string? GameFilesMd5) package, List<string> notes, CancellationToken ct)
    {
        var files = new Dictionary<string, (FileEntry, FileManifest, string)>(StringComparer.OrdinalIgnoreCase);
        if (!source.HasPackageFiles)
            return (files, null);
        try
        {
            var manifest = await manifests.LoadGameFilesAsync(source.Version, package.FilePath, package.GameFilesMd5, ct).ConfigureAwait(false);
            foreach (var entry in manifest.Files)
                if (AssetsRelative(entry.Path) is { } relative)
                    files.TryAdd(relative, (entry, manifest, "game_files"));
            return (files, manifest);
        }
        catch (Exception e) when (e is LauncherApiException or JsonException or InvalidDataException or HttpRequestException or System.Security.Cryptography.CryptographicException)
        {
            notes.Add($"The install file list could not be read: {e.Message}");
            return (files, null);
        }
    }

    /// <summary>What the launcher and CDN publish for one build, read once per resolver.</summary>
    private sealed record Release(
        (string FilePath, string? GameFilesMd5)? Package,
        Dictionary<string, (FileEntry, FileManifest, string)> ResourceFiles,
        Dictionary<string, (FileEntry, FileManifest, string)> PackageFiles,
        FileManifest? GameFiles,
        string? ResVersion,
        string? MainVersion,
        List<string> Notes);

    private readonly Dictionary<string, Release> _releases = new(StringComparer.Ordinal);

    private async Task<Release> LoadReleaseAsync(GameSource source, CancellationToken ct)
    {
        var key = $"{source.Server}|{source.Platform}|{source.Version}";
        if (_releases.TryGetValue(key, out var cached))
            return cached;
        var package = await FindPackageAsync(source, ct).ConfigureAwait(false);
        Release release;
        if (package == null)
            release = new Release(null, new(StringComparer.OrdinalIgnoreCase), new(StringComparer.OrdinalIgnoreCase), null, null, null, []);
        else
        {
            var notes = new List<string>();
            var (resourceFiles, resVersion, mainVersion) = await LoadResourceFilesAsync(source, package.Value.FilePath, notes, ct).ConfigureAwait(false);
            var (packageFiles, gameFiles) = await LoadPackageFilesAsync(source, package.Value, notes, ct).ConfigureAwait(false);
            release = new Release(package, resourceFiles, packageFiles, gameFiles, resVersion, mainVersion, notes);
        }
        _releases[key] = release;
        return release;
    }

    /// <summary>The launcher's full package of the exact build: the saved version index entry, else the live response.</summary>
    private async Task<(string FilePath, string? GameFilesMd5)?> FindPackageAsync(GameSource source, CancellationToken ct)
    {
        if (File.Exists(versionIndexPath))
        {
            var index = await VersionIndex.LoadAsync(versionIndexPath, ct).ConfigureAwait(false);
            if (index.Find(source.Channel.Key, source.Version) is { FilePath: { Length: > 0 } filePath } entry)
                return (filePath, entry.GameFilesMd5);
        }
        var latest = await api.GetLatestGameAsync(source.Channel, null, ct).ConfigureAwait(false);
        return latest.Version == source.Version && latest.Package?.FilePath is { Length: > 0 } livePath
            ? (livePath, latest.Package.GameFilesMd5)
            : null;
    }

    /// <summary>Versions of the server's full packages that the package browser has listed, plus the live one, newest first.</summary>
    public async Task<IReadOnlyList<string>> KnownVersionsAsync(string server, CancellationToken cancellationToken = default)
    {
        var channel = new GameSource(server, "pc", "0.0").Channel;
        var versions = new HashSet<string>(StringComparer.Ordinal);
        if (File.Exists(versionIndexPath))
        {
            var index = await VersionIndex.LoadAsync(versionIndexPath, cancellationToken).ConfigureAwait(false);
            versions.UnionWith(index.Entries
                .Where(e => e.Channel == channel.Key && e.Kind == PackageKind.Full && !string.IsNullOrEmpty(e.FilePath))
                .Select(e => e.Version));
        }
        try
        {
            versions.Add((await api.GetLatestGameAsync(channel, null, cancellationToken).ConfigureAwait(false)).Version);
        }
        catch (Exception e) when (e is LauncherApiException or JsonException or HttpRequestException)
        {
            // Offline: the saved list is still useful.
        }
        return versions.Where(GameSource.IsVersion).OrderByDescending(v => v, VersionComparer.Instance).ToList();
    }

    /// <summary>
    /// Downloads every available file of <paramref name="plan"/> into its cache folder, then checks each file's size and
    /// MD5 against the published values. Files that fail are deleted so they are never used.
    /// </summary>
    /// <param name="plan">The plan.</param>
    /// <param name="protectedRoots">Folders nothing may be written into (the game installation).</param>
    /// <param name="progress">Optional progress.</param>
    /// <param name="cancellationToken">Cancellation; partial data is kept and resumed next time.</param>
    /// <param name="http">Optional HTTP client (tests).</param>
    public static async Task<MissingFilesDownload> DownloadAsync(MissingFilesPlan plan, IEnumerable<string> protectedRoots,
        IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default, HttpClient? http = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(protectedRoots);
        if (plan.Available.Count == 0)
            return new MissingFilesDownload([], [], false);
        var roots = protectedRoots.Select(Path.GetFullPath).ToList();
        if (roots.FirstOrDefault(root => IsInside(plan.CacheFolder, root)) is { } inside)
            throw new ProtectedPathException($"The missing-file cache {plan.CacheFolder} is inside the protected folder {inside}. Choose a cache outside the game installation.");
        var options = new DownloadOptions { MaxConcurrency = 8, VerifyMd5 = true, MinFreeBytes = 1L << 30, ProtectedRoots = roots };
        Directory.CreateDirectory(plan.CacheFolder);
        // Metadata staged while resolving is moved in; the engine then verifies it like any other file.
        foreach (var file in plan.Available.Where(f => f.Needed.Path.EndsWith(".blc", StringComparison.OrdinalIgnoreCase)))
        {
            var stagedCopy = DownloadLayout.SafeRelative(StagingFolder(plan.CacheFolder), file.Entry.Path);
            if (!File.Exists(stagedCopy))
                continue;
            Directory.CreateDirectory(Path.GetDirectoryName(file.Destination)!);
            File.Copy(stagedCopy, file.Destination, overwrite: true);
        }
        using var engine = new DownloadEngine(options, http);
        var results = await engine.RunAsync(plan.Requests, progress, cancellationToken).ConfigureAwait(false);
        // The staged copies have been moved in (or failed and are fetched again next time).
        var stagingFolder = StagingFolder(plan.CacheFolder);
        if (Directory.Exists(stagingFolder))
            Directory.Delete(stagingFolder, recursive: true);

        var verified = new List<OnlineFile>();
        var failed = new List<UnavailableFile>();
        var canceled = false;
        foreach (var (file, result) in plan.Available.Zip(results))
        {
            if (result.Outcome == DownloadOutcome.Canceled)
            {
                canceled = true;
                failed.Add(new UnavailableFile(file.Needed, "Download cancelled; it resumes next time."));
                continue;
            }
            var downloaded = result.Outcome is DownloadOutcome.Completed or DownloadOutcome.AlreadyPresent;
            var issue = downloaded ? await VerifyAsync(file, cancellationToken).ConfigureAwait(false) : result.Error ?? result.Outcome.ToString();
            if (issue == null)
                verified.Add(file);
            else
            {
                if (downloaded && File.Exists(file.Destination))
                    File.Delete(file.Destination);
                failed.Add(new UnavailableFile(file.Needed, issue));
            }
        }
        await WriteReceiptAsync(plan, verified, CancellationToken.None).ConfigureAwait(false);
        return new MissingFilesDownload(verified, failed, canceled);
    }

    /// <summary>Null when the cached file has the published size and MD5, else the problem.</summary>
    public static async Task<string?> VerifyAsync(OnlineFile file, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        var info = new FileInfo(file.Destination);
        if (!info.Exists)
            return "The downloaded file is missing.";
        if (info.Length != file.Entry.Size)
            return $"Size {info.Length:N0} differs from the published {file.Entry.Size:N0}.";
        if (string.IsNullOrEmpty(file.Entry.Md5))
            return "The CDN publishes no MD5 for this file, so it cannot be verified.";
        var md5 = await Hashing.Md5HexAsync(file.Destination, null, cancellationToken).ConfigureAwait(false);
        return md5.Equals(file.Entry.Md5, StringComparison.OrdinalIgnoreCase) ? null : $"MD5 {md5} differs from the published {file.Entry.Md5}.";
    }

    /// <summary>The <c>VFS/&lt;block&gt;</c> directory of a <c>VFS/&lt;block&gt;/&lt;file&gt;</c> path, or null.</summary>
    private static string? BlockDirectory(string path)
    {
        var parts = path.Split('/');
        return parts.Length == 3 && parts[0].Equals("VFS", StringComparison.OrdinalIgnoreCase) ? parts[1] : null;
    }

    /// <summary>The path below the assets folder (<c>VFS/…</c>) of an install file, or null when it is not a VFS file.</summary>
    public static string? AssetsRelative(string installPath)
    {
        ArgumentNullException.ThrowIfNull(installPath);
        const string marker = "/StreamingAssets/";
        var normalized = "/" + ManifestParser.NormalizePath(installPath);
        var at = normalized.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (at < 0) return null;
        var relative = normalized[(at + marker.Length)..];
        return relative.StartsWith("VFS/", StringComparison.OrdinalIgnoreCase) ? relative : null;
    }

    private static bool IsInside(string path, string root)
    {
        var relative = Path.GetRelativePath(root, path);
        return relative == "." || (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }

    private static async Task WriteReceiptAsync(MissingFilesPlan plan, IReadOnlyList<OnlineFile> verified, CancellationToken ct)
    {
        var path = Path.Combine(plan.CacheFolder, ReceiptName);
        var rows = new SortedDictionary<string, ReceiptFile>(StringComparer.OrdinalIgnoreCase);
        if (File.Exists(path))
        {
            try
            {
                var previous = JsonSerializer.Deserialize<Receipt>(await File.ReadAllTextAsync(path, ct).ConfigureAwait(false));
                foreach (var row in previous?.Files ?? [])
                    if (File.Exists(DownloadLayout.SafeRelative(plan.CacheFolder, row.Path)))
                        rows[row.Path] = row;
            }
            catch (JsonException)
            {
                // A damaged receipt is rewritten from the files verified now.
            }
        }
        var now = DateTimeOffset.UtcNow;
        foreach (var file in verified)
        {
            var relative = ManifestParser.NormalizePath(file.Needed.Path);
            rows[relative] = new ReceiptFile(relative, file.Entry.Size, file.Entry.Md5, UrlTools.WithoutQuery(file.Url), file.Origin, now);
        }
        var receipt = new Receipt(plan.Source.Server, plan.Source.Platform, plan.Source.Version, plan.ResourceVersion, [.. rows.Values]);
        var temp = path + ".tmp";
        await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(receipt, ReceiptJson), new UTF8Encoding(false), ct).ConfigureAwait(false);
        File.Move(temp, path, overwrite: true);
    }

    private static readonly JsonSerializerOptions ReceiptJson = new() { WriteIndented = true };

    private sealed record Receipt(
        [property: JsonPropertyName("server")] string Server,
        [property: JsonPropertyName("platform")] string Platform,
        [property: JsonPropertyName("version")] string Version,
        [property: JsonPropertyName("res_version")] string? ResVersion,
        [property: JsonPropertyName("files")] List<ReceiptFile> Files);

    private sealed record ReceiptFile(
        [property: JsonPropertyName("path")] string Path,
        [property: JsonPropertyName("size")] long Size,
        [property: JsonPropertyName("md5")] string Md5,
        [property: JsonPropertyName("url")] string Url,
        [property: JsonPropertyName("origin")] string Origin,
        [property: JsonPropertyName("verified_at")] DateTimeOffset VerifiedAt);
}

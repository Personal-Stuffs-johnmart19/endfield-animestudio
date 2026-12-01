using AnimeStudio.Packages.History;
using AnimeStudio.Packages.Manifests;

namespace AnimeStudio.Packages.Download;

/// <summary>One file to download.</summary>
/// <param name="Url">Source URL.</param>
/// <param name="DestinationPath">Final local path.</param>
/// <param name="ExpectedSize">Size in bytes, when known (enables chunking and resume).</param>
/// <param name="ExpectedMd5">MD5 to verify, when known.</param>
/// <param name="DisplayName">Name for progress output.</param>
public sealed record DownloadRequest(string Url, string DestinationPath, long? ExpectedSize, string? ExpectedMd5, string? DisplayName = null)
{
    /// <summary>Name used in messages.</summary>
    public string Name => DisplayName ?? Path.GetFileName(DestinationPath);
}

/// <summary>Engine settings.</summary>
public sealed class DownloadOptions
{
    /// <summary>Maximum concurrent HTTP transfers (chunks), default 16.</summary>
    public int MaxConcurrency { get; init; } = 16;
    /// <summary>Range size per chunk.</summary>
    public long ChunkSize { get; init; } = 16L << 20;
    /// <summary>Retries per chunk for transient errors.</summary>
    public int MaxAttempts { get; init; } = 8;
    /// <summary>Free space that must remain on the target drive after the download, default 25 GB.</summary>
    public long MinFreeBytes { get; init; } = 25L * 1024 * 1024 * 1024;
    /// <summary>Verify MD5 when the request has one.</summary>
    public bool VerifyMd5 { get; init; } = true;
    /// <summary>Folders that must never be written to (game installs, launcher folders).</summary>
    public IReadOnlyList<string> ProtectedRoots { get; init; } = [];
    /// <summary>Timeout for one chunk attempt (response headers).</summary>
    public TimeSpan ChunkTimeout { get; init; } = TimeSpan.FromMinutes(10);
    /// <summary>Maximum time to wait for the next bytes on an open stream before treating the connection as stalled and retrying.</summary>
    public TimeSpan ReadStallTimeout { get; init; } = TimeSpan.FromSeconds(45);
    /// <summary>Skip preflight inside RunAsync when the caller has already run it.</summary>
    public bool SkipPreflight { get; init; }
}

/// <summary>Outcome of one file.</summary>
public enum DownloadOutcome
{
    /// <summary>Downloaded and verified.</summary>
    Completed,
    /// <summary>Already present and verified.</summary>
    AlreadyPresent,
    /// <summary>Failed; see error.</summary>
    Failed,
    /// <summary>Cancelled; partial data kept for resume.</summary>
    Canceled,
}

/// <summary>Result of one file.</summary>
/// <param name="Request">The request.</param>
/// <param name="Outcome">Outcome.</param>
/// <param name="Md5">Verified MD5, when computed.</param>
/// <param name="Error">Error text.</param>
public sealed record DownloadResult(DownloadRequest Request, DownloadOutcome Outcome, string? Md5, string? Error);

/// <summary>Aggregate progress snapshot.</summary>
/// <param name="TotalBytes">Bytes in the job (known sizes).</param>
/// <param name="DoneBytes">Bytes written or already present.</param>
/// <param name="FilesTotal">Files in the job.</param>
/// <param name="FilesDone">Files finished (any outcome).</param>
/// <param name="FilesFailed">Files failed.</param>
/// <param name="BytesPerSecond">Recent throughput.</param>
/// <param name="Paused">Whether the job is paused.</param>
/// <param name="Stage">Short status text (current file and stage).</param>
public sealed record DownloadProgress(long TotalBytes, long DoneBytes, int FilesTotal, int FilesDone, int FilesFailed, double BytesPerSecond, bool Paused, string Stage);

/// <summary>Thrown when the target drive would drop below the free-space floor.</summary>
public sealed class InsufficientDiskSpaceException(string message) : IOException(message);

/// <summary>Thrown when a destination is inside a protected folder.</summary>
public sealed class ProtectedPathException(string message) : UnauthorizedAccessException(message);

/// <summary>Folder layout: <c>{root}/{channel}/{platform}/{version}/...</c>.</summary>
public static class DownloadLayout
{
    /// <summary>Default root from <see cref="ToolSettings"/> (settings file, ENDFIELD_PACKAGES_ROOT, local app data).</summary>
    public static string DefaultRoot => ToolSettings.Load().EffectiveRoot;

    /// <summary>Default protected folders from <see cref="ToolSettings"/> (configured game folder and extra folders).</summary>
    public static IReadOnlyList<string> DefaultProtectedRoots => ToolSettings.Load().EffectiveProtectedFolders;

    /// <summary>Source folder names under the root.</summary>
    public const string PackagesSource = "game-packages", FilesSource = "game-files", ResourcesSource = "resources";

    /// <summary>Relative (slash separated) folder of a package entry inside the game-packages source.</summary>
    public static string EntryRelative(VersionIndexEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var kind = entry.Kind switch { PackageKind.Full => "full", PackageKind.Predownload => "predownload-from-" + Safe(entry.FromVersion ?? "unknown"), _ => "patch-from-" + Safe(entry.FromVersion ?? "unknown") };
        return string.Join('/', Safe(entry.Channel), Safe(entry.Platform), Safe(entry.Version), kind);
    }

    /// <summary>Folder of one version of loose files.</summary>
    public static string VersionFolder(string root, string channel, string platform, string version) =>
        Path.Combine(root, FilesSource, Safe(channel), Safe(platform), Safe(version));

    /// <summary>Requests for every volume of an index entry.</summary>
    public static List<DownloadRequest> ForEntry(string root, VersionIndexEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var dir = Path.Combine(root, PackagesSource, EntryRelative(entry).Replace('/', Path.DirectorySeparatorChar));
        return entry.Parts.Select(p => new DownloadRequest(p.Url, Path.Combine(dir, Safe(p.FileName)), p.Size > 0 ? p.Size : null,
            string.IsNullOrEmpty(p.Md5) ? null : p.Md5, p.FileName)).ToList();
    }

    /// <summary>Requests for loose files of a manifest, kept in their relative folders.</summary>
    public static List<DownloadRequest> ForFiles(string root, string channel, string platform, FileManifest manifest, IEnumerable<FileEntry> files)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(files);
        if (manifest.Kind == ManifestKind.GameFiles)
        {
            var dir = VersionFolder(root, channel, platform, manifest.Version);
            return files.Select(f => new DownloadRequest(manifest.UrlOf(f), SafeRelative(dir, f.Path), f.Size, NullIfEmpty(f.Md5), f.Path)).ToList();
        }
        return files.Select(f => new DownloadRequest(manifest.UrlOf(f),
            SafeRelative(Path.Combine(root, ResourcesSource), ResourceRelative(channel, platform, manifest.Name, manifest.Version, f)),
            f.Size, NullIfEmpty(f.Md5), f.Path)).ToList();
    }

    /// <summary>Relative path of a resource file inside the resources source: region/platform/category/bundle/version/path.</summary>
    public static string ResourceRelative(string region, string platform, string bundle, string version, FileEntry file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return string.Join('/', Safe(region), Safe(platform), VfsCategories.Of(file), Safe(bundle), Safe(version)) + "/" + file.Path;
    }

    private static string? NullIfEmpty(string s) => string.IsNullOrEmpty(s) ? null : s;

    /// <summary>Combines a base folder and a manifest path, rejecting traversal outside the base.</summary>
    public static string SafeRelative(string baseDir, string relative)
    {
        ArgumentNullException.ThrowIfNull(relative);
        var full = Path.GetFullPath(Path.Combine(baseDir, relative.Replace('/', Path.DirectorySeparatorChar)));
        var root = Path.GetFullPath(baseDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException($"Manifest path escapes the target folder: {relative}");
        return full;
    }

    /// <summary>The deepest folder that contains every destination, where a batch receipt belongs.</summary>
    public static string CommonFolder(IEnumerable<string> destinations)
    {
        ArgumentNullException.ThrowIfNull(destinations);
        string[]? common = null;
        foreach (var destination in destinations)
        {
            var parts = Path.GetDirectoryName(Path.GetFullPath(destination))!.TrimEnd(Path.DirectorySeparatorChar)
                .Split(Path.DirectorySeparatorChar);
            if (common is null) { common = parts; continue; }
            var shared = 0;
            while (shared < common.Length && shared < parts.Length &&
                string.Equals(common[shared], parts[shared], StringComparison.OrdinalIgnoreCase)) shared++;
            if (shared == 0) throw new InvalidDataException("Download destinations do not share a drive.");
            common = common[..shared];
        }
        if (common is null) throw new ArgumentException("No download destinations.", nameof(destinations));
        var folder = string.Join(Path.DirectorySeparatorChar, common);
        return common.Length == 1 ? folder + Path.DirectorySeparatorChar : folder;
    }

    /// <summary>Replaces characters that are invalid in file names.</summary>
    public static string Safe(string s)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var segment = new string(s.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        if (segment is "" or "." or "..") throw new InvalidDataException($"Invalid package folder name: {s}");
        return segment;
    }
}

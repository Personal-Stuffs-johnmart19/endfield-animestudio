using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using AnimeStudio.Packages.Api;
using AnimeStudio.Packages.Download;
using AnimeStudio.Packages.Manifests;

namespace AnimeStudio.Packages.Install;

/// <summary>One staged file to install into a game folder.</summary>
/// <param name="SourcePath">Verified file path in the packages staging folder.</param>
/// <param name="TargetPath">Final destination path inside the game folder.</param>
/// <param name="RelativeTarget">Relative path inside the game folder (used for backup layout).</param>
/// <param name="ExpectedSize">Expected size in bytes, when known.</param>
/// <param name="ExpectedMd5">Expected MD5 hex, when known.</param>
public sealed record InstallApplyItem(string SourcePath, string TargetPath, string RelativeTarget, long? ExpectedSize, string? ExpectedMd5);

/// <summary>Raw encoded resource index to update inside <c>*_Data/Persistent</c>.</summary>
/// <param name="BundleName">Bundle name (e.g. <c>main</c>, <c>initial</c>).</param>
/// <param name="IndexUrl">CDN URL of the raw encoded <c>index_*.json</c>.</param>
/// <param name="TargetPath">Destination path under <c>*_Data/Persistent/index_*.json</c>.</param>
/// <param name="RelativeTarget">Relative path inside the game folder for backup.</param>
/// <param name="Version">Bundle resource version (e.g. <c>12190603-5</c>) stamped into the index when CDN leaves <c>version</c> null.</param>
public sealed record ResourceIndexUpdate(string BundleName, string IndexUrl, string TargetPath, string RelativeTarget, string? Version = null);

/// <summary>Progress snapshot while applying files to a game folder.</summary>
/// <param name="Done">Files applied so far.</param>
/// <param name="Total">Total files to apply.</param>
/// <param name="CurrentFile">Current file being copied or backed up.</param>
public sealed record InstallApplyProgress(int Done, int Total, string CurrentFile);

/// <summary>Result of applying staged downloads to a game folder.</summary>
/// <param name="Applied">Files copied into the game folder.</param>
/// <param name="BackedUp">Existing files backed up before overwrite.</param>
/// <param name="IndexesUpdated">Number of <c>Persistent/index_*.json</c> files updated.</param>
/// <param name="BackupDirectory">Backup folder path, or null when no existing files were overwritten.</param>
public sealed record InstallApplyResult(int Applied, int BackedUp, int IndexesUpdated, string? BackupDirectory);

/// <summary>
/// Safely applies verified staged downloads into an Endfield game folder:
/// checks that the game is closed, verifies every staged source file before touching the install,
/// backs up any overwritten files under <c>{root}/backups/{timestamp}</c>, copies atomically via temp file,
/// and updates <c>*_Data/Persistent/index_*.json</c> when requested.
/// </summary>
public static class InstallApplier
{
    /// <summary>Returns true when an Endfield game process appears to be running.</summary>
    public static bool IsGameRunning()
    {
        try
        {
            return Process.GetProcessesByName("Endfield").Length > 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or PlatformNotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Finds the <c>*_Data</c> directory of a game installation.</summary>
    public static string DataDirectory(string gameRoot)
    {
        ArgumentNullException.ThrowIfNull(gameRoot);
        return Directory.EnumerateDirectories(gameRoot, "*_Data").FirstOrDefault() ?? Path.Combine(gameRoot, "Endfield_Data");
    }

    /// <summary>Maps a resource (VFS) <see cref="DownloadRequest"/> to an <see cref="InstallApplyItem"/> targeting <c>*_Data/Persistent</c>.</summary>
    public static InstallApplyItem ForResourceGap(string gameRoot, DownloadRequest stagedRequest, FileEntry entry)
    {
        ArgumentNullException.ThrowIfNull(gameRoot);
        ArgumentNullException.ThrowIfNull(stagedRequest);
        ArgumentNullException.ThrowIfNull(entry);
        var persistent = Path.Combine(DataDirectory(gameRoot), "Persistent");
        var target = DownloadLayout.SafeRelative(persistent, entry.Path);
        var rel = Path.GetRelativePath(gameRoot, target);
        return new InstallApplyItem(stagedRequest.DestinationPath, target, rel, entry.Size, string.IsNullOrEmpty(entry.Md5) ? null : entry.Md5);
    }

    /// <summary>Maps a <c>game_files</c> <see cref="DownloadRequest"/> to an <see cref="InstallApplyItem"/> targeting the game root.</summary>
    public static InstallApplyItem ForGameFileGap(string gameRoot, DownloadRequest stagedRequest, FileEntry entry)
    {
        ArgumentNullException.ThrowIfNull(gameRoot);
        ArgumentNullException.ThrowIfNull(stagedRequest);
        ArgumentNullException.ThrowIfNull(entry);
        var target = DownloadLayout.SafeRelative(gameRoot, entry.Path);
        var rel = Path.GetRelativePath(gameRoot, target);
        return new InstallApplyItem(stagedRequest.DestinationPath, target, rel, entry.Size, string.IsNullOrEmpty(entry.Md5) ? null : entry.Md5);
    }

    /// <summary>Creates a <see cref="ResourceIndexUpdate"/> targeting <c>*_Data/Persistent/index_{bundle}.json</c>.</summary>
    public static ResourceIndexUpdate ForResourceIndex(string gameRoot, ResourceBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(gameRoot);
        ArgumentNullException.ThrowIfNull(bundle);
        var persistent = Path.Combine(DataDirectory(gameRoot), "Persistent");
        var fileName = UrlTools.FileNameOf(bundle.IndexUrl);
        if (string.IsNullOrEmpty(fileName)) fileName = $"index_{bundle.Name}.json";
        var target = DownloadLayout.SafeRelative(persistent, fileName);
        var rel = Path.GetRelativePath(gameRoot, target);
        return new ResourceIndexUpdate(bundle.Name, bundle.IndexUrl, target, rel, bundle.Version);
    }

    /// <summary>
    /// Applies verified staged files into <paramref name="gameRoot"/> with automatic backup of overwritten files.
    /// </summary>
    public static async Task<InstallApplyResult> ApplyAsync(
        string gameRoot,
        string backupRoot,
        IReadOnlyList<InstallApplyItem> items,
        IReadOnlyList<ResourceIndexUpdate>? indexUpdates = null,
        LauncherApiClient? api = null,
        bool checkGameRunning = true,
        IProgress<InstallApplyProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(gameRoot);
        ArgumentNullException.ThrowIfNull(backupRoot);
        ArgumentNullException.ThrowIfNull(items);

        gameRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(gameRoot));
        backupRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(backupRoot));
        EnsureNoReparsePoint(gameRoot);
        if (!ToolSettings.LooksLikeGameFolder(gameRoot))
            throw new InvalidDataException($"Target does not look like a valid Endfield game folder: {gameRoot}");
        EnsureGameClosed(checkGameRunning);
        if (indexUpdates is { Count: > 0 } && api is null)
            throw new ArgumentNullException(nameof(api), "A client is required to fetch requested resource indexes.");

        var paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var targets = new HashSet<string>(paths);
        string ValidateTarget(string target, string relative)
        {
            var expected = Inside(gameRoot, relative);
            if (!Path.IsPathFullyQualified(target) || !paths.Equals(Path.GetFullPath(target), expected))
                throw new InvalidDataException($"Install target is not part of the confirmed game folder: {target}");
            if (!targets.Add(expected))
                throw new InvalidDataException($"Duplicate install target: {relative}");
            EnsureNoReparsePoint(expected);
            if (Directory.Exists(expected))
                throw new InvalidDataException($"Install target is a directory: {expected}");
            return expected;
        }

        var files = items.Select(item => (Item: item, Target: ValidateTarget(item.TargetPath, item.RelativeTarget))).ToList();
        var roots = InstallScanner.ResourceRoots(gameRoot);
        var updates = new List<(ResourceIndexUpdate Update, string Target)>();
        foreach (var update in indexUpdates ?? [])
        {
            if (update.BundleName is not ("main" or "initial"))
                throw new InvalidDataException($"Unknown resource index bundle: {update.BundleName}");
            var target = ValidateTarget(update.TargetPath, update.RelativeTarget);
            if (!paths.Equals(target, Inside(roots[0], $"index_{update.BundleName}.json")))
                throw new InvalidDataException($"Resource index must target Persistent/index_{update.BundleName}.json.");
            updates.Add((update, target));
        }

        cancellationToken.ThrowIfCancellationRequested();
        var operationId = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N");
        var stageDir = Path.Combine(backupRoot, ".install-stage-" + operationId);
        var backupDir = Path.Combine(backupRoot, "backups", operationId);
        if (IsWithin(gameRoot, stageDir, paths) || IsWithin(gameRoot, backupDir, paths))
            throw new InvalidDataException("Install staging and backups must be outside the game folder.");
        EnsureNoReparsePoint(stageDir);
        EnsureNoReparsePoint(backupDir);

        var staged = new Dictionary<string, PreparedFile>(paths);
        try
        {
            Directory.CreateDirectory(stageDir);
            foreach (var (item, target) in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var snapshot = Path.Combine(stageDir, staged.Count.ToString(CultureInfo.InvariantCulture));
                await CopyFileAsync(item.SourcePath, snapshot, cancellationToken).ConfigureAwait(false);
                if (!await FileMatchesAsync(snapshot, item.ExpectedSize, item.ExpectedMd5, cancellationToken).ConfigureAwait(false))
                    throw new InvalidDataException($"Staged file failed size or MD5 verification: {item.RelativeTarget}");
                staged.Add(target, new PreparedFile(snapshot, target, item.RelativeTarget));
            }

            foreach (var (update, target) in updates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var bytes = await api!.GetBytesAsync(new Uri(update.IndexUrl), null, cancellationToken).ConfigureAwait(false);
                var decoded = Crypto.ManifestCodecs.DecodeResourceIndex(bytes);
                if (JsonNode.Parse(decoded) is not JsonObject obj)
                    throw new InvalidDataException($"Invalid {update.BundleName} resource index.");
                if (!string.IsNullOrEmpty(update.Version))
                {
                    var actualVersion = obj["version"]?.GetValue<string>();
                    if (string.IsNullOrEmpty(actualVersion))
                    {
                        obj["version"] = update.Version;
                        bytes = Crypto.ManifestCodecs.EncodeResourceIndex(Encoding.UTF8.GetBytes(obj.ToJsonString()));
                    }
                    else if (!string.Equals(actualVersion, update.Version, StringComparison.Ordinal))
                        throw new InvalidDataException($"Resource index version changed from {update.Version} to {actualVersion}. Scan again.");
                }
                var snapshot = Path.Combine(stageDir, staged.Count.ToString(CultureInfo.InvariantCulture));
                await File.WriteAllBytesAsync(snapshot, bytes, cancellationToken).ConfigureAwait(false);
                staged.Add(target, new PreparedFile(snapshot, target, update.RelativeTarget));
            }

            var indexTargets = new HashSet<string>(paths);
            foreach (var bundle in new[] { "main", "initial" })
            {
                var indexName = $"index_{bundle}.json";
                foreach (var root in roots)
                    indexTargets.Add(Inside(root, indexName));
                await ValidateIndexAsync(bundle, indexName, roots, staged, cancellationToken).ConfigureAwait(false);
            }

            // Take backups before replacing anything, so failed preparation leaves the game untouched.
            var backups = new Dictionary<string, string>(paths);
            foreach (var file in staged.Values)
            {
                cancellationToken.ThrowIfCancellationRequested();
                EnsureNoReparsePoint(file.Target);
                if (!File.Exists(file.Target)) continue;
                var backup = Inside(backupDir, file.Relative);
                Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                await CopyFileAsync(file.Target, backup, cancellationToken).ConfigureAwait(false);
                backups.Add(file.Target, backup);
            }

            cancellationToken.ThrowIfCancellationRequested();
            EnsureGameClosed(checkGameRunning);
            var applied = new List<PreparedFile>(staged.Count);
            try
            {
                foreach (var file in staged.Values.OrderBy(file => indexTargets.Contains(file.Target)))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    EnsureNoReparsePoint(file.Target);
                    progress?.Report(new InstallApplyProgress(applied.Count, staged.Count, file.Relative));
                    await CopyAtomicAsync(file.Source, file.Target, cancellationToken).ConfigureAwait(false);
                    applied.Add(file);
                    progress?.Report(new InstallApplyProgress(applied.Count, staged.Count, file.Relative));
                }
                cancellationToken.ThrowIfCancellationRequested();
            }
            catch (Exception failure)
            {
                var errors = new List<Exception>();
                for (var i = applied.Count - 1; i >= 0; i--)
                {
                    var file = applied[i];
                    try
                    {
                        EnsureNoReparsePoint(file.Target);
                        if (backups.TryGetValue(file.Target, out var backup))
                            await CopyAtomicAsync(backup, file.Target, CancellationToken.None).ConfigureAwait(false);
                        else
                            File.Delete(file.Target);
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    {
                        errors.Add(error);
                    }
                }
                if (errors.Count != 0)
                    throw new AggregateException($"Install rollback was incomplete. Backups are under {backupDir}.", [failure, .. errors]);
                throw;
            }
            return new InstallApplyResult(files.Count, backups.Count, updates.Count, backups.Count > 0 ? backupDir : null);
        }
        finally
        {
            // This unique, previously checked staging directory only contains files created by this operation.
            try
            {
                EnsureNoReparsePoint(stageDir);
                if (Directory.Exists(stageDir))
                {
                    foreach (var snapshot in Directory.EnumerateFiles(stageDir)) File.Delete(snapshot);
                    Directory.Delete(stageDir);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    private sealed record PreparedFile(string Source, string Target, string Relative);

    private static string Inside(string root, string relative)
    {
        if (string.IsNullOrEmpty(relative) || Path.IsPathRooted(relative) ||
            relative.Split('/', '\\').Any(part => part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') ||
                part.Contains(':') || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            throw new InvalidDataException($"Invalid relative install path: {relative}");
        return DownloadLayout.SafeRelative(root, relative);
    }

    private static bool IsWithin(string root, string path, StringComparer comparer)
    {
        var relative = Path.GetRelativePath(root, path);
        return !Path.IsPathRooted(relative) && !comparer.Equals(relative, "..") &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private static void EnsureNoReparsePoint(string path)
    {
        for (string? component = path; component is not null; component = Path.GetDirectoryName(component))
        {
            FileAttributes attributes;
            try { attributes = File.GetAttributes(component); }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { continue; }
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException($"Install paths cannot use junctions, mount points, or symbolic links: {component}");
        }
    }

    private static void EnsureGameClosed(bool checkGameRunning)
    {
        if (checkGameRunning && IsGameRunning())
            throw new IOException("Endfield is currently running. Close the game before installing files into the game folder.");
    }

    private static async Task<bool> FileMatchesAsync(string path, long? size, string? md5, CancellationToken ct)
    {
        if (!File.Exists(path)) return false;
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 18,
            FileOptions.SequentialScan | FileOptions.Asynchronous);
        if (size is { } expected && expected != input.Length) return false;
        if (string.IsNullOrEmpty(md5)) return true;
        var digest = Convert.ToHexString(await System.Security.Cryptography.MD5.HashDataAsync(input, ct).ConfigureAwait(false));
        return string.Equals(digest, md5, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task ValidateIndexAsync(string bundle, string indexName, IReadOnlyList<string> roots,
        IReadOnlyDictionary<string, PreparedFile> staged, CancellationToken ct)
    {
        var (index, replacingIndex) = FindEffectiveSource(indexName, roots, staged);
        if (index is null) return;
        if (!replacingIndex && !staged.Keys.Any(target => roots.Any(root =>
                target.StartsWith(Path.Combine(root, "VFS") + Path.DirectorySeparatorChar,
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)))) return;

        var bytes = await File.ReadAllBytesAsync(index, ct).ConfigureAwait(false);
        foreach (var entry in ManifestParser.ParseEncodedResourceIndex(bytes))
        {
            ct.ThrowIfCancellationRequested();
            if (!replacingIndex && !roots.Any(root => staged.ContainsKey(Inside(root, entry.Path)))) continue;
            var (local, stagedReference) = FindEffectiveSource(entry.Path, roots, staged);
            // A retained index only needs to recheck references this operation would change.
            // Publishing a new index requires all incoming references, including optional packs.
            if (!replacingIndex && !stagedReference) continue;
            if (local is null || !await FileMatchesAsync(local, entry.Size, entry.Md5, ct).ConfigureAwait(false))
                throw new InvalidDataException(replacingIndex
                    ? $"Cannot update the {bundle} resource index: {entry.Path} is missing or differs. Stage every referenced file before replacing the index."
                    : $"Cannot replace {entry.Path} while retaining the {bundle} resource index that references its original data.");
        }
    }

    private static (string? Source, bool Staged) FindEffectiveSource(string relative, IReadOnlyList<string> roots,
        IReadOnlyDictionary<string, PreparedFile> staged)
    {
        foreach (var root in roots)
        {
            var path = Inside(root, relative);
            EnsureNoReparsePoint(path);
            if (staged.TryGetValue(path, out var file)) return (file.Source, true);
            if (File.Exists(path)) return (path, false);
        }
        return (null, false);
    }

    private static async Task CopyFileAsync(string source, string target, CancellationToken ct)
    {
        await using var src = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 18,
            FileOptions.SequentialScan | FileOptions.Asynchronous);
        await using var dst = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 18, FileOptions.Asynchronous);
        await src.CopyToAsync(dst, 1 << 18, ct).ConfigureAwait(false);
    }

    private static async Task CopyAtomicAsync(string sourcePath, string targetPath, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        var tmp = targetPath + ".apply-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await CopyFileAsync(sourcePath, tmp, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            File.Move(tmp, targetPath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tmp)) File.Delete(tmp);
            throw;
        }
    }
}

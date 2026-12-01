using AnimeStudio.Packages.Manifests;

namespace AnimeStudio.Packages.Install;

/// <summary>State of one server-listed file in a local install.</summary>
public enum InstallFileState
{
    /// <summary>Present with the listed size (and MD5 when hashed).</summary>
    Present,
    /// <summary>Not found in any searched folder.</summary>
    Missing,
    /// <summary>Found with a different size or MD5.</summary>
    Different,
}

/// <summary>One compared file.</summary>
/// <param name="Entry">Server entry.</param>
/// <param name="Category">Category (VFS type name or "game-files").</param>
/// <param name="State">State.</param>
/// <param name="LocalPath">Where it was found, if anywhere.</param>
public sealed record InstallFile(FileEntry Entry, string Category, InstallFileState State, string? LocalPath);

/// <summary>Totals for one category.</summary>
/// <param name="Category">Category name.</param>
/// <param name="Files">Listed files.</param>
/// <param name="Bytes">Listed bytes.</param>
/// <param name="Present">Present files.</param>
/// <param name="Missing">Missing files.</param>
/// <param name="Different">Files with a different size or MD5.</param>
/// <param name="MissingBytes">Bytes to fetch (missing + different).</param>
public sealed record InstallCategory(string Category, int Files, long Bytes, int Present, int Missing, int Different, long MissingBytes);

/// <summary>Result of comparing an install with server manifests.</summary>
public sealed class InstallReport
{
    /// <summary>Compared files.</summary>
    public required IReadOnlyList<InstallFile> Files { get; init; }

    /// <summary>Totals per category, largest gap first.</summary>
    public IReadOnlyList<InstallCategory> Categories => Files.GroupBy(f => f.Category)
        .Select(g => new InstallCategory(g.Key, g.Count(), g.Sum(f => f.Entry.Size), g.Count(f => f.State == InstallFileState.Present),
            g.Count(f => f.State == InstallFileState.Missing), g.Count(f => f.State == InstallFileState.Different),
            g.Where(f => f.State != InstallFileState.Present).Sum(f => f.Entry.Size)))
        .OrderByDescending(c => c.MissingBytes).ThenBy(c => c.Category, StringComparer.Ordinal).ToList();

    /// <summary>Files that are missing or different.</summary>
    public IEnumerable<InstallFile> Gaps => Files.Where(f => f.State != InstallFileState.Present);
}

/// <summary>
/// Compares a game folder with server manifests. It only reads the folder: nothing is created, changed or
/// deleted there. Downloads for the gaps go to the packages folder, never into the install.
/// </summary>
public static class InstallScanner
{
    /// <summary>
    /// Folders searched for resource (VFS) files, in order: the persistent download folder, then the shipped
    /// StreamingAssets folder. Resource index names start with <c>VFS/</c>.
    /// </summary>
    public static IReadOnlyList<string> ResourceRoots(string gameRoot)
    {
        ArgumentNullException.ThrowIfNull(gameRoot);
        var data = Directory.EnumerateDirectories(gameRoot, "*_Data").FirstOrDefault() ?? Path.Combine(gameRoot, "Endfield_Data");
        return [Path.Combine(data, "Persistent"), Path.Combine(data, "StreamingAssets")];
    }

    /// <summary>Compares resource index entries with the install.</summary>
    public static async Task<InstallReport> CompareResourcesAsync(string gameRoot, IEnumerable<FileEntry> serverFiles, bool hash, CancellationToken cancellationToken = default)
    {
        var roots = ResourceRoots(gameRoot);
        return await CompareAsync(serverFiles, VfsCategories.Of, e => roots.Select(r => Path.Combine(r, e.Path.Replace('/', Path.DirectorySeparatorChar))), hash, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Compares a package's game_files with the install root.</summary>
    public static async Task<InstallReport> CompareGameFilesAsync(string gameRoot, IEnumerable<FileEntry> serverFiles, bool hash, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(gameRoot);
        return await CompareAsync(serverFiles, CategoryOfGameFile, e => [Path.Combine(gameRoot, e.Path.Replace('/', Path.DirectorySeparatorChar))], hash, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Coarse category of a game_files path.</summary>
    public static string CategoryOfGameFile(FileEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var p = entry.Path;
        if (p.Contains("/StreamingAssets/VFS/", StringComparison.OrdinalIgnoreCase)) return "game-files/vfs";
        var slash = p.IndexOf('/');
        return slash < 0 ? "game-files/root" : "game-files/" + p[..slash];
    }

    private static async Task<InstallReport> CompareAsync(IEnumerable<FileEntry> serverFiles, Func<FileEntry, string> category,
        Func<FileEntry, IEnumerable<string>> candidates, bool hash, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(serverFiles);
        var result = new List<InstallFile>();
        foreach (var e in serverFiles)
        {
            ct.ThrowIfCancellationRequested();
            InstallFile? found = null;
            foreach (var path in candidates(e))
            {
                var info = new FileInfo(path);
                if (!info.Exists) continue;
                var same = info.Length == e.Size;
                if (same && hash && e.Md5.Length == 32)
                    same = string.Equals(await Hashing.Md5HexAsync(path, null, ct).ConfigureAwait(false), e.Md5, StringComparison.OrdinalIgnoreCase);
                found = new InstallFile(e, category(e), same ? InstallFileState.Present : InstallFileState.Different, path);
                // A present Persistent file shadows StreamingAssets even when it needs repair.
                break;
            }
            result.Add(found ?? new InstallFile(e, category(e), InstallFileState.Missing, null));
        }
        return new InstallReport { Files = result };
    }
}

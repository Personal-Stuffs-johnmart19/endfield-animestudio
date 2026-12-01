using System.Text.Json.Serialization;

namespace AnimeStudio.Packages.Manifests;

/// <summary>Kind of change between two manifests.</summary>
public enum ChangeKind
{
    /// <summary>Only in the newer manifest.</summary>
    Added,
    /// <summary>Only in the older manifest.</summary>
    Removed,
    /// <summary>Same path, different content.</summary>
    Modified,
    /// <summary>Content kept but path changed (same MD5 and size).</summary>
    Moved,
}

/// <summary>One changed file.</summary>
/// <param name="Kind">Change kind.</param>
/// <param name="Path">Path in the newer manifest (older for removed files).</param>
/// <param name="Old">Old entry, if any.</param>
/// <param name="New">New entry, if any.</param>
public sealed record FileChange(
    [property: JsonPropertyName("kind")] ChangeKind Kind,
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("old")] FileEntry? Old,
    [property: JsonPropertyName("new")] FileEntry? New)
{
    /// <summary>Size delta in bytes.</summary>
    [JsonPropertyName("size_delta")] public long SizeDelta => (New?.Size ?? 0) - (Old?.Size ?? 0);
}

/// <summary>Result of <see cref="ManifestDiff.Compare"/>.</summary>
public sealed class ManifestDiffResult
{
    /// <summary>Changes sorted by path.</summary>
    [JsonPropertyName("changes")] public required IReadOnlyList<FileChange> Changes { get; init; }
    /// <summary>Files present and identical in both.</summary>
    [JsonPropertyName("unchanged")] public int Unchanged { get; init; }

    /// <summary>Count by kind.</summary>
    public int Count(ChangeKind kind) => Changes.Count(c => c.Kind == kind);

    /// <summary>Bytes a client would need to fetch to go from old to new by loose files (added + modified).</summary>
    [JsonPropertyName("bytes_to_fetch")] public long BytesToFetch => Changes.Where(c => c.Kind is ChangeKind.Added or ChangeKind.Modified).Sum(c => c.New!.Size);

    /// <summary>Entries of the newer manifest that must be fetched (added + modified).</summary>
    public IEnumerable<FileEntry> FilesToFetch() => Changes.Where(c => c.Kind is ChangeKind.Added or ChangeKind.Modified).Select(c => c.New!);
}

/// <summary>Compares two file manifests.</summary>
public static class ManifestDiff
{
    /// <summary>
    /// Compares by path (ordinal). Removed and added entries that share MD5 and size are reported once as
    /// <see cref="ChangeKind.Moved"/> when <paramref name="detectMoves"/> is true.
    /// </summary>
    public static ManifestDiffResult Compare(IEnumerable<FileEntry> older, IEnumerable<FileEntry> newer, bool detectMoves = true)
    {
        ArgumentNullException.ThrowIfNull(older);
        ArgumentNullException.ThrowIfNull(newer);
        var oldMap = ToMap(older);
        var newMap = ToMap(newer);
        var changes = new List<FileChange>();
        var unchanged = 0;
        var added = new List<FileEntry>();
        foreach (var (path, n) in newMap)
        {
            if (!oldMap.TryGetValue(path, out var o)) { added.Add(n); continue; }
            if (o.Size == n.Size && string.Equals(o.Md5, n.Md5, StringComparison.OrdinalIgnoreCase)) unchanged++;
            else changes.Add(new FileChange(ChangeKind.Modified, path, o, n));
        }
        var removed = oldMap.Where(kv => !newMap.ContainsKey(kv.Key)).Select(kv => kv.Value).ToList();

        if (detectMoves && removed.Count > 0 && added.Count > 0)
        {
            var pool = removed.GroupBy(Key).ToDictionary(g => g.Key, g => new Queue<FileEntry>(g.OrderBy(e => e.Path, StringComparer.Ordinal)));
            var stillAdded = new List<FileEntry>();
            foreach (var a in added.OrderBy(e => e.Path, StringComparer.Ordinal))
            {
                if (a.Md5.Length > 0 && pool.TryGetValue(Key(a), out var q) && q.Count > 0)
                {
                    var from = q.Dequeue();
                    changes.Add(new FileChange(ChangeKind.Moved, a.Path, from, a));
                }
                else stillAdded.Add(a);
            }
            added = stillAdded;
            removed = pool.Values.SelectMany(q => q).ToList();
        }

        changes.AddRange(added.Select(a => new FileChange(ChangeKind.Added, a.Path, null, a)));
        changes.AddRange(removed.Select(r => new FileChange(ChangeKind.Removed, r.Path, r, null)));
        changes.Sort((x, y) => StringComparer.Ordinal.Compare(x.Path, y.Path));
        return new ManifestDiffResult { Changes = changes, Unchanged = unchanged };
    }

    private static string Key(FileEntry e) => e.Md5.ToLowerInvariant() + ":" + e.Size.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static Dictionary<string, FileEntry> ToMap(IEnumerable<FileEntry> entries)
    {
        var map = new Dictionary<string, FileEntry>(StringComparer.Ordinal);
        foreach (var e in entries) map[e.Path] = e; // last wins on duplicates
        return map;
    }
}

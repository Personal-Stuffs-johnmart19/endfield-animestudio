using System.Text;
using System.Text.RegularExpressions;

namespace AnimeStudio.Packages.Manifests;

/// <summary>Filter for manifest entries. All set criteria must match.</summary>
public sealed class ManifestFilter
{
    private Regex[]? _globs;
    private HashSet<string>? _ext;

    /// <summary>Case-insensitive substring of the path.</summary>
    public string? Search { get; init; }

    /// <summary>Glob patterns over the full path (<c>*</c> within a segment, <c>**</c> across segments, <c>?</c> one char). Any may match.</summary>
    public IReadOnlyList<string> Globs { get; init; } = [];

    /// <summary>Extensions (with or without dot). Any may match.</summary>
    public IReadOnlyList<string> Extensions { get; init; } = [];

    /// <summary>Path prefix (folder), slash separated.</summary>
    public string? Prefix { get; init; }

    /// <summary>True when no criteria are set.</summary>
    public bool IsEmpty => string.IsNullOrEmpty(Search) && Globs.Count == 0 && Extensions.Count == 0 && string.IsNullOrEmpty(Prefix);

    /// <summary>Tests one entry.</summary>
    public bool Matches(FileEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!string.IsNullOrEmpty(Prefix) && !entry.Path.StartsWith(ManifestParser.NormalizePath(Prefix).TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrEmpty(Search) && entry.Path.IndexOf(Search, StringComparison.OrdinalIgnoreCase) < 0) return false;
        if (Extensions.Count > 0)
        {
            _ext ??= new HashSet<string>(Extensions.Select(e => e.StartsWith('.') ? e.ToLowerInvariant() : "." + e.ToLowerInvariant()), StringComparer.Ordinal);
            if (!_ext.Contains(entry.Extension)) return false;
        }
        if (Globs.Count > 0)
        {
            _globs ??= Globs.Select(GlobToRegex).ToArray();
            if (!_globs.Any(g => g.IsMatch(entry.Path))) return false;
        }
        return true;
    }

    /// <summary>Applies the filter.</summary>
    public IEnumerable<FileEntry> Apply(IEnumerable<FileEntry> entries) => IsEmpty ? entries : entries.Where(Matches);

    /// <summary>Converts a glob to an anchored, case-insensitive regex.</summary>
    public static Regex GlobToRegex(string glob)
    {
        ArgumentNullException.ThrowIfNull(glob);
        var g = ManifestParser.NormalizePath(glob);
        var sb = new StringBuilder("^");
        for (var i = 0; i < g.Length; i++)
        {
            var c = g[i];
            if (c == '*')
            {
                if (i + 1 < g.Length && g[i + 1] == '*')
                {
                    i++;
                    if (i + 1 < g.Length && g[i + 1] == '/') { i++; sb.Append("(?:.*/)?"); }
                    else sb.Append(".*");
                }
                else sb.Append("[^/]*");
            }
            else if (c == '?') sb.Append("[^/]");
            else sb.Append(Regex.Escape(c.ToString()));
        }
        sb.Append('$');
        return new Regex(sb.ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }
}

/// <summary>A folder in a manifest tree.</summary>
public sealed class ManifestTreeNode
{
    private readonly SortedDictionary<string, ManifestTreeNode> _children = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<FileEntry> _files = [];

    internal ManifestTreeNode(string name, string fullPath)
    {
        Name = name;
        FullPath = fullPath;
    }

    /// <summary>Folder name (empty for the root).</summary>
    public string Name { get; }
    /// <summary>Slash separated path from the root.</summary>
    public string FullPath { get; }
    /// <summary>Sub-folders sorted by name.</summary>
    public IEnumerable<ManifestTreeNode> Folders => _children.Values;
    /// <summary>Files directly in this folder, sorted by name.</summary>
    public IReadOnlyList<FileEntry> Files => _files;
    /// <summary>Total size of everything below.</summary>
    public long TotalSize { get; private set; }
    /// <summary>Number of files below.</summary>
    public int FileCount { get; private set; }

    /// <summary>All files below this folder.</summary>
    public IEnumerable<FileEntry> AllFiles() => _files.Concat(_children.Values.SelectMany(c => c.AllFiles()));

    /// <summary>Builds a tree from entries.</summary>
    public static ManifestTreeNode Build(IEnumerable<FileEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var root = new ManifestTreeNode("", "");
        foreach (var e in entries)
        {
            var node = root;
            node.Add(e.Size);
            var parts = e.Path.Split('/');
            for (var i = 0; i < parts.Length - 1; i++)
            {
                if (!node._children.TryGetValue(parts[i], out var child))
                {
                    child = new ManifestTreeNode(parts[i], node.FullPath.Length == 0 ? parts[i] : node.FullPath + "/" + parts[i]);
                    node._children[parts[i]] = child;
                }
                node = child;
                node.Add(e.Size);
            }
            node._files.Add(e);
        }
        root.SortFiles();
        return root;
    }

    private void Add(long size)
    {
        TotalSize += size;
        FileCount++;
    }

    private void SortFiles()
    {
        _files.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        foreach (var c in _children.Values) c.SortFiles();
    }
}

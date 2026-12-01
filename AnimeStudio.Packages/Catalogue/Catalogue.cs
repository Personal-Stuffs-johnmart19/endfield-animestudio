using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AnimeStudio.Packages.Api;
using AnimeStudio.Packages.Manifests;

namespace AnimeStudio.Packages.Catalogue;

/// <summary>Catalogue source names. Each is also the top folder for its downloads.</summary>
public static class CatalogueSources
{
    /// <summary>Full and patch package volumes plus their manifests.</summary>
    public const string GamePackages = "game-packages";
    /// <summary>Loose files listed by each full package's game_files.</summary>
    public const string GameFiles = "game-files";
    /// <summary>In-game resource (VFS hot-update) indexes, files and patches per platform.</summary>
    public const string Resources = "resources";
    /// <summary>Launcher installers and update archives.</summary>
    public const string Launcher = "launcher";
    /// <summary>Launcher page content: banners, announcements, backgrounds, protocol and legal documents.</summary>
    public const string LauncherContent = "launcher-content";
    /// <summary>Public SKPORT web map API snapshots and their images.</summary>
    public const string SkportMap = "skport-map";
    /// <summary>Official site news and notices (web-news CMS), raw and normalized.</summary>
    public const string News = "news";
    /// <summary>Files archive.org captured on the game and launcher CDNs (older and beta builds).</summary>
    public const string ArchiveOrg = "archive-org";

    /// <summary>All sources in crawl order.</summary>
    public static IReadOnlyList<string> All { get; } = [GamePackages, GameFiles, Resources, Launcher, LauncherContent, SkportMap, News, ArchiveOrg];
}

/// <summary>Kind of a catalogue item.</summary>
public enum ItemKind
{
    /// <summary>Archive volume of a package or patch.</summary>
    Volume,
    /// <summary>Loose file from a manifest.</summary>
    File,
    /// <summary>Manifest or index document.</summary>
    Manifest,
    /// <summary>Binary diff inside a resource patch.</summary>
    PatchDiff,
    /// <summary>Installer or launcher archive.</summary>
    Installer,
    /// <summary>JSON returned by a public API (saved as a snapshot during the crawl).</summary>
    ApiSnapshot,
    /// <summary>Image, video or other media linked from content.</summary>
    Media,
    /// <summary>Web document (protocol, legal text).</summary>
    Document,
}

/// <summary>Remote check of one item.</summary>
public sealed class ItemCheck
{
    /// <summary>HTTP status, null when the request failed.</summary>
    [JsonPropertyName("status")] public int? Status { get; set; }
    /// <summary>Content-Length (or full size from Content-Range).</summary>
    [JsonPropertyName("size")] public long? Size { get; set; }
    /// <summary>ETag without quotes.</summary>
    [JsonPropertyName("etag")] public string? ETag { get; set; }
    /// <summary>True when 2xx and size/checksum metadata agree with the listing.</summary>
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    /// <summary>Whether the ETag is an MD5 that matches the listed MD5 (null when not comparable).</summary>
    [JsonPropertyName("md5_matches_etag")] public bool? Md5MatchesETag { get; set; }
    /// <summary>Problem description.</summary>
    [JsonPropertyName("error")] public string? Error { get; set; }
    /// <summary>When checked.</summary>
    [JsonPropertyName("at")] public DateTimeOffset At { get; set; }
}

/// <summary>Local state of one item under the download root.</summary>
public enum LocalState
{
    /// <summary>Not downloaded.</summary>
    Missing,
    /// <summary>Partial download present (resumable).</summary>
    Partial,
    /// <summary>Present with the listed size (and MD5 when hashed).</summary>
    UpToDate,
    /// <summary>Present but size or MD5 differs.</summary>
    Corrupt,
}

/// <summary>One downloadable or inspectable thing.</summary>
public sealed class CatalogueItem
{
    /// <summary>Source name (see <see cref="CatalogueSources"/>).</summary>
    [JsonPropertyName("source")] public string Source { get; set; } = "";
    /// <summary>Slash separated tree path inside the source; also the relative download path.</summary>
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    /// <summary>URL.</summary>
    [JsonPropertyName("url")] public string Url { get; set; } = "";
    /// <summary>Kind.</summary>
    [JsonPropertyName("kind")] public ItemKind Kind { get; set; }
    /// <summary>Listed size.</summary>
    [JsonPropertyName("size")] public long? Size { get; set; }
    /// <summary>Listed MD5.</summary>
    [JsonPropertyName("md5")] public string? Md5 { get; set; }
    /// <summary>Free-form note (version, date, origin).</summary>
    [JsonPropertyName("note")] public string? Note { get; set; }
    /// <summary>Remote check result.</summary>
    [JsonPropertyName("check")] public ItemCheck? Check { get; set; }
    /// <summary>Local state at the last recheck.</summary>
    [JsonPropertyName("local")] public LocalState? Local { get; set; }

    /// <summary>Unique key.</summary>
    [JsonIgnore] public string Key => Source + "|" + Path;

    /// <summary>As a manifest entry for tree views and filters (path includes the source).</summary>
    public FileEntry ToEntry() => new(Source + "/" + Path, Size ?? Check?.Size ?? 0, Md5 ?? "");
}

/// <summary>Per-source summary.</summary>
public sealed class SourceSummary
{
    /// <summary>Source name.</summary>
    [JsonPropertyName("source")] public string Source { get; set; } = "";
    /// <summary>Items listed.</summary>
    [JsonPropertyName("items")] public int Items { get; set; }
    /// <summary>Listed bytes.</summary>
    [JsonPropertyName("bytes")] public long Bytes { get; set; }
    /// <summary>Items that passed the check.</summary>
    [JsonPropertyName("available")] public int Available { get; set; }
    /// <summary>Items checked.</summary>
    [JsonPropertyName("checked")] public int Checked { get; set; }
    /// <summary>Bytes of available items.</summary>
    [JsonPropertyName("available_bytes")] public long AvailableBytes { get; set; }
    /// <summary>Crawl notes and errors.</summary>
    [JsonPropertyName("notes")] public List<string> Notes { get; set; } = [];
}

/// <summary>Everything found in one crawl.</summary>
public sealed class CatalogueDocument
{
    /// <summary>Format tag.</summary>
    [JsonPropertyName("format")] public string Format { get; set; } = "endfield-package-catalogue-v1";
    /// <summary>Crawl identifier (UTC timestamp).</summary>
    [JsonPropertyName("run_id")] public string RunId { get; set; } = "";
    /// <summary>Crawl start.</summary>
    [JsonPropertyName("crawled_at")] public DateTimeOffset CrawledAt { get; set; }
    /// <summary>Crawl and check completed.</summary>
    [JsonPropertyName("complete")] public bool Complete { get; set; }
    /// <summary>Per-source summaries.</summary>
    [JsonPropertyName("sources")] public List<SourceSummary> Sources { get; set; } = [];
    /// <summary>Items.</summary>
    [JsonPropertyName("items")] public List<CatalogueItem> Items { get; set; } = [];

    /// <summary>Recomputes per-source counts from items, keeping notes.</summary>
    public void Summarise()
    {
        foreach (var name in CatalogueSources.All.Concat(Items.Select(i => i.Source)).Distinct())
        {
            var s = Sources.FirstOrDefault(x => x.Source == name);
            if (s is null) Sources.Add(s = new SourceSummary { Source = name });
            var items = Items.Where(i => i.Source == name).ToList();
            s.Items = items.Count;
            s.Bytes = items.Sum(i => i.Size ?? 0);
            s.Checked = items.Count(i => i.Check is not null);
            s.Available = items.Count(i => i.Check?.Ok == true);
            s.AvailableBytes = items.Where(i => i.Check?.Ok == true).Sum(i => i.Size ?? i.Check?.Size ?? 0);
        }
    }

    /// <summary>Loads a catalogue, or null when missing.</summary>
    public static async Task<CatalogueDocument?> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path)) return null;
        await using var s = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<CatalogueDocument>(s, JsonOptions, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Saves atomically.</summary>
    public async Task SaveAsync(string path, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
        var tmp = path + ".tmp";
        await using (var s = File.Create(tmp))
            await JsonSerializer.SerializeAsync(s, this, JsonOptions, cancellationToken).ConfigureAwait(false);
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Serializer options.</summary>
    public static JsonSerializerOptions JsonOptions { get; } = new(ApiJson.Options) { WriteIndented = false, Converters = { new JsonStringEnumConverter() } };
}

/// <summary>Difference between two crawls.</summary>
public sealed class CatalogueDiff
{
    /// <summary>Items new in this crawl.</summary>
    public List<CatalogueItem> Added { get; } = [];
    /// <summary>Items no longer listed.</summary>
    public List<CatalogueItem> Removed { get; } = [];
    /// <summary>Items whose URL, size or MD5 changed (new version of the item).</summary>
    public List<CatalogueItem> Changed { get; } = [];
    /// <summary>Items that were available before and fail now.</summary>
    public List<CatalogueItem> NoLongerAvailable { get; } = [];

    /// <summary>Compares the previous and current crawl by key.</summary>
    public static CatalogueDiff Compare(CatalogueDocument? previous, CatalogueDocument current)
    {
        ArgumentNullException.ThrowIfNull(current);
        var diff = new CatalogueDiff();
        var old = new Dictionary<string, CatalogueItem>(StringComparer.Ordinal);
        foreach (var i in previous?.Items ?? []) old[i.Key] = i;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in current.Items)
        {
            seen.Add(item.Key);
            if (!old.TryGetValue(item.Key, out var o)) { diff.Added.Add(item); continue; }
            if (UrlTools.WithoutQuery(o.Url) != UrlTools.WithoutQuery(item.Url) || o.Size != item.Size ||
                !string.Equals(o.Md5 ?? "", item.Md5 ?? "", StringComparison.OrdinalIgnoreCase))
                diff.Changed.Add(item);
            if (o.Check?.Ok == true && item.Check is { Ok: false }) diff.NoLongerAvailable.Add(item);
        }
        diff.Removed.AddRange(old.Values.Where(o => !seen.Contains(o.Key)));
        return diff;
    }
}

/// <summary>Writes the human-readable recheck report.</summary>
public static class CatalogueReport
{
    /// <summary>Builds a Markdown report.</summary>
    public static string Build(CatalogueDocument doc, CatalogueDiff diff, CatalogueDocument? previous)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(diff);
        var sb = new StringBuilder();
        sb.AppendLine($"# Endfield public content catalogue {doc.RunId}");
        sb.AppendLine();
        sb.AppendLine($"Crawled {doc.CrawledAt:yyyy-MM-dd HH:mm} UTC. Previous crawl: {previous?.RunId ?? "none"}. Complete: {(doc.Complete ? "yes" : "no")}.");
        sb.AppendLine();
        sb.AppendLine("| Source | Items | Listed size | Checked | Available | Available size | Local up to date | Local missing | Local corrupt |");
        sb.AppendLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");
        foreach (var s in doc.Sources)
        {
            var items = doc.Items.Where(i => i.Source == s.Source).ToList();
            sb.AppendLine($"| {s.Source} | {s.Items} | {Download.Format.Bytes(s.Bytes)} | {s.Checked} | {s.Available} | {Download.Format.Bytes(s.AvailableBytes)} | " +
                          $"{items.Count(i => i.Local == LocalState.UpToDate)} | {items.Count(i => i.Local is LocalState.Missing or LocalState.Partial)} | {items.Count(i => i.Local == LocalState.Corrupt)} |");
        }
        sb.AppendLine();
        foreach (var s in doc.Sources.Where(s => s.Notes.Count > 0))
        {
            sb.AppendLine($"## Notes: {s.Source}");
            foreach (var n in s.Notes) sb.AppendLine("- " + n);
            sb.AppendLine();
        }
        sb.AppendLine("## Changes since the previous crawl");
        sb.AppendLine();
        sb.AppendLine($"Added {diff.Added.Count}, removed {diff.Removed.Count}, changed {diff.Changed.Count}, no longer available {diff.NoLongerAvailable.Count}.");
        Section(sb, "Added", diff.Added);
        Section(sb, "Removed", diff.Removed);
        Section(sb, "Changed", diff.Changed);
        Section(sb, "No longer available", diff.NoLongerAvailable);
        var failures = doc.Items.Where(i => i.Check is { Ok: false }).ToList();
        sb.AppendLine();
        sb.AppendLine($"## Unavailable items ({failures.Count})");
        foreach (var g in failures.GroupBy(f => (f.Source, Error: f.Check!.Error ?? f.Check.Status?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?")).OrderByDescending(g => g.Count()).Take(40))
            sb.AppendLine($"- {g.Key.Source}: {g.Count()} x {g.Key.Error} (e.g. `{g.First().Path}`)");
        return sb.ToString();
    }

    private static void Section(StringBuilder sb, string title, List<CatalogueItem> items)
    {
        if (items.Count == 0) return;
        sb.AppendLine();
        sb.AppendLine($"### {title} ({items.Count})");
        foreach (var g in items.GroupBy(i => i.Source))
        {
            sb.AppendLine($"- {g.Key}: {g.Count()}");
            foreach (var i in g.Take(25)) sb.AppendLine($"  - `{i.Path}`");
            if (g.Count() > 25) sb.AppendLine($"  - ... {g.Count() - 25} more");
        }
    }
}

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AnimeStudio.Packages.Api;

namespace AnimeStudio.Packages.History;

/// <summary>Full package or patch.</summary>
public enum PackageKind
{
    /// <summary>Full install package.</summary>
    Full,
    /// <summary>Patch from <see cref="VersionIndexEntry.FromVersion"/>.</summary>
    Patch,
    /// <summary>Pre-download of an upcoming version (<c>pre_patch</c>), offered before release.</summary>
    Predownload,
}

/// <summary>Result of the last availability check of an entry.</summary>
public sealed class AvailabilityStatus
{
    /// <summary>True when every volume answered 2xx with the expected size.</summary>
    [JsonPropertyName("available")] public bool Available { get; set; }
    /// <summary>When the check ran.</summary>
    [JsonPropertyName("checked_at")] public DateTimeOffset CheckedAt { get; set; }
    /// <summary>Volumes that answered as expected.</summary>
    [JsonPropertyName("parts_ok")] public int PartsOk { get; set; }
    /// <summary>Volumes checked.</summary>
    [JsonPropertyName("parts_checked")] public int PartsChecked { get; set; }
    /// <summary>Whether the per-file manifest (game_files or patch.json) answered 2xx.</summary>
    [JsonPropertyName("manifest_ok")] public bool? ManifestOk { get; set; }
    /// <summary>First failure, e.g. "403 on ...zip.001".</summary>
    [JsonPropertyName("note")] public string? Note { get; set; }
}

/// <summary>One downloadable package or patch, as seen in API responses.</summary>
public sealed class VersionIndexEntry
{
    /// <summary>Channel key (see <see cref="KnownChannels"/>).</summary>
    [JsonPropertyName("channel")] public string Channel { get; set; } = "";
    /// <summary>Kind.</summary>
    [JsonPropertyName("kind")] public PackageKind Kind { get; set; }
    /// <summary>Target version.</summary>
    [JsonPropertyName("version")] public string Version { get; set; } = "";
    /// <summary>Source version for patches.</summary>
    [JsonPropertyName("from_version")] public string? FromVersion { get; set; }
    /// <summary>Platform folder on the CDN.</summary>
    [JsonPropertyName("platform")] public string Platform { get; set; } = "Windows";
    /// <summary>Earliest time this entry was observed in any source.</summary>
    [JsonPropertyName("first_seen")] public DateTimeOffset? FirstSeen { get; set; }
    /// <summary>Latest time this entry was observed.</summary>
    [JsonPropertyName("last_seen")] public DateTimeOffset? LastSeen { get; set; }
    /// <summary>Download size in bytes.</summary>
    [JsonPropertyName("download_size")] public long DownloadSize { get; set; }
    /// <summary>Unpacked size in bytes.</summary>
    [JsonPropertyName("installed_size")] public long InstalledSize { get; set; }
    /// <summary>Loose file tree base URL (full packages).</summary>
    [JsonPropertyName("file_path")] public string? FilePath { get; set; }
    /// <summary>MD5 of the game_files manifest (full packages).</summary>
    [JsonPropertyName("game_files_md5")] public string? GameFilesMd5 { get; set; }
    /// <summary>Volumes.</summary>
    [JsonPropertyName("parts")] public List<PackPart> Parts { get; set; } = [];
    /// <summary>patch.json URL (v2 patches).</summary>
    [JsonPropertyName("patch_info_url")] public string? PatchInfoUrl { get; set; }
    /// <summary>patch.json MD5.</summary>
    [JsonPropertyName("patch_info_md5")] public string? PatchInfoMd5 { get; set; }
    /// <summary>verify_files URL (v2 patches).</summary>
    [JsonPropertyName("verify_files_url")] public string? VerifyFilesUrl { get; set; }
    /// <summary>verify_files MD5.</summary>
    [JsonPropertyName("verify_files_md5")] public string? VerifyFilesMd5 { get; set; }
    /// <summary>Archive key served with the patch.</summary>
    [JsonPropertyName("cd_key")] public string? CdKey { get; set; }
    /// <summary>Where the entry was seen: live-api, community-archive, wayback.</summary>
    [JsonPropertyName("sources")] public SortedSet<string> Sources { get; set; } = new(StringComparer.Ordinal);
    /// <summary>True when volume URLs carry a signed, expiring query (China CDN).</summary>
    [JsonPropertyName("signed_urls")] public bool SignedUrls { get; set; }
    /// <summary>Last availability check.</summary>
    [JsonPropertyName("availability")] public AvailabilityStatus? Availability { get; set; }

    /// <summary>Stable identity used to merge observations.</summary>
    [JsonIgnore] public string Id => string.Join('|', Channel, Kind, FromVersion ?? "", Version,
        Parts.Count > 0 ? UrlTools.WithoutQuery(Parts[0].Url) : UrlTools.WithoutQuery(FilePath ?? ""));

    /// <summary>Short label, e.g. "1.7.2" or "1.6.4 -> 1.7.2".</summary>
    [JsonIgnore] public string Label => Kind switch { PackageKind.Patch => $"{FromVersion} -> {Version}", PackageKind.Predownload => $"{FromVersion} => {Version} (pre)", _ => Version };

    /// <summary>Builds a full-package entry from a response.</summary>
    public static VersionIndexEntry? FromFull(string channel, GameLatestResponse rsp, DateTimeOffset seen, string source)
    {
        ArgumentNullException.ThrowIfNull(rsp);
        var pkg = rsp.Package;
        if (pkg is null || (pkg.Packs.Count == 0 && string.IsNullOrEmpty(pkg.Url))) return null;
        var parts = pkg.Packs.Count > 0 ? pkg.Packs : [new PackPart { Url = pkg.Url, Md5 = pkg.Md5, Size = pkg.PackageSize }];
        var e = new VersionIndexEntry
        {
            Channel = channel, Kind = PackageKind.Full, Version = rsp.Version, FirstSeen = seen, LastSeen = seen,
            DownloadSize = pkg.DownloadSize, InstalledSize = pkg.TotalSize, FilePath = pkg.FilePath, GameFilesMd5 = pkg.GameFilesMd5,
            Parts = parts.Select(Clone).ToList(), Platform = UrlTools.PlatformOf(pkg.FilePath),
        };
        e.SignedUrls = e.Parts.Any(p => p.Url.Contains('?', StringComparison.Ordinal));
        e.Sources.Add(source);
        return e;
    }

    /// <summary>Builds a patch entry from a response, if it carries one.</summary>
    public static VersionIndexEntry? FromPatch(string channel, GameLatestResponse rsp, DateTimeOffset seen, string source)
    {
        ArgumentNullException.ThrowIfNull(rsp);
        var p = rsp.Patch;
        if (p is null || string.IsNullOrEmpty(rsp.RequestVersion) || (p.Parts.Count == 0 && string.IsNullOrEmpty(p.Md5))) return null;
        var parts = p.Parts.Count > 0 ? p.Parts : [new PackPart { Url = p.Url, Md5 = p.Md5, Size = p.PackageSize }];
        var e = new VersionIndexEntry
        {
            Channel = channel, Kind = PackageKind.Patch, Version = rsp.Version, FromVersion = rsp.RequestVersion,
            FirstSeen = seen, LastSeen = seen, DownloadSize = p.DownloadSize, InstalledSize = p.TotalSize,
            Parts = parts.Select(Clone).ToList(), PatchInfoUrl = p.PatchInfoUrl, PatchInfoMd5 = p.PatchInfoMd5,
            VerifyFilesUrl = p.VerifyFilesUrl, VerifyFilesMd5 = p.VerifyFilesMd5, CdKey = p.CdKey,
            Platform = UrlTools.PlatformOf(parts[0].Url),
        };
        e.SignedUrls = e.Parts.Any(x => x.Url.Contains('?', StringComparison.Ordinal));
        e.Sources.Add(source);
        return e;
    }

    /// <summary>Builds a pre-download entry from a response's <c>pre_patch</c>, when the server offers one.</summary>
    public static VersionIndexEntry? FromPrePatch(string channel, GameLatestResponse rsp, DateTimeOffset seen, string source)
    {
        ArgumentNullException.ThrowIfNull(rsp);
        if (rsp.PrePatch is not { ValueKind: System.Text.Json.JsonValueKind.Object } pre) return null;
        var p = pre.Deserialize<PatchPackage>(ApiJson.Options);
        if (p is null || (p.Parts.Count == 0 && string.IsNullOrEmpty(p.Md5))) return null;
        var target = pre.TryGetProperty("version", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString()! : "next";
        var parts = p.Parts.Count > 0 ? p.Parts : [new PackPart { Url = p.Url, Md5 = p.Md5, Size = p.PackageSize }];
        var e = new VersionIndexEntry
        {
            Channel = channel, Kind = PackageKind.Predownload, Version = target, FromVersion = rsp.Version, FirstSeen = seen, LastSeen = seen,
            DownloadSize = p.DownloadSize, InstalledSize = p.TotalSize, Parts = parts.Select(Clone).ToList(), PatchInfoUrl = p.PatchInfoUrl,
            PatchInfoMd5 = p.PatchInfoMd5, VerifyFilesUrl = p.VerifyFilesUrl, VerifyFilesMd5 = p.VerifyFilesMd5, CdKey = p.CdKey,
            Platform = UrlTools.PlatformOf(parts[0].Url),
        };
        e.SignedUrls = e.Parts.Any(x => x.Url.Contains('?', StringComparison.Ordinal));
        e.Sources.Add(source);
        return e;
    }

    private static PackPart Clone(PackPart p) => new() { Url = p.Url, Md5 = p.Md5, Size = p.Size };

    /// <summary>Folds another observation of the same entry into this one.</summary>
    public void Merge(VersionIndexEntry other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (other.FirstSeen is { } f && (FirstSeen is null || f < FirstSeen)) FirstSeen = f;
        if (other.LastSeen is { } l && (LastSeen is null || l > LastSeen))
        {
            LastSeen = l;
            // newest observation wins for URLs: signed URLs are only valid when fresh
            Parts = other.Parts;
            SignedUrls = other.SignedUrls;
            PatchInfoUrl = other.PatchInfoUrl ?? PatchInfoUrl;
            VerifyFilesUrl = other.VerifyFilesUrl ?? VerifyFilesUrl;
        }
        Sources.UnionWith(other.Sources);
        Availability = other.Availability ?? Availability;
    }
}

/// <summary>Record of a discovery source run.</summary>
public sealed class SourceRun
{
    /// <summary>Source name.</summary>
    [JsonPropertyName("source")] public string Source { get; set; } = "";
    /// <summary>When it ran.</summary>
    [JsonPropertyName("at")] public DateTimeOffset At { get; set; }
    /// <summary>Outcome summary.</summary>
    [JsonPropertyName("result")] public string Result { get; set; } = "";
}

/// <summary>Persisted history of every version, package and patch discovered.</summary>
public sealed class VersionIndex
{
    /// <summary>Format tag.</summary>
    [JsonPropertyName("format")] public string Format { get; set; } = "endfield-package-version-index-v1";
    /// <summary>Last update time.</summary>
    [JsonPropertyName("updated_at")] public DateTimeOffset UpdatedAt { get; set; }
    /// <summary>Source runs, newest last.</summary>
    [JsonPropertyName("source_runs")] public List<SourceRun> SourceRuns { get; set; } = [];
    /// <summary>Entries.</summary>
    [JsonPropertyName("entries")] public List<VersionIndexEntry> Entries { get; set; } = [];

    /// <summary>Adds or merges an entry.</summary>
    public void Upsert(VersionIndexEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var existing = Entries.FirstOrDefault(e => e.Id == entry.Id);
        if (existing is null) Entries.Add(entry);
        else existing.Merge(entry);
    }

    /// <summary>Versions known for a channel, newest first.</summary>
    public IReadOnlyList<string> VersionsOf(string channel) =>
        Entries.Where(e => e.Channel == channel)
            .SelectMany(e => e.FromVersion is null ? [e.Version] : new[] { e.Version, e.FromVersion })
            .Distinct(StringComparer.Ordinal).OrderByDescending(v => v, VersionComparer.Instance).ToList();

    /// <summary>Entries sorted by channel, version (newest first), kind and source version.</summary>
    public IEnumerable<VersionIndexEntry> Sorted() =>
        Entries.OrderBy(e => Array.FindIndex(KnownChannels.All.ToArray(), c => c.Key == e.Channel))
            .ThenByDescending(e => e.Version, VersionComparer.Instance)
            .ThenBy(e => e.Kind)
            .ThenByDescending(e => e.FromVersion ?? "", VersionComparer.Instance);

    /// <summary>Finds the newest observation of a full package or patch.</summary>
    public VersionIndexEntry? Find(string channel, string version, string? fromVersion = null) =>
        Entries.Where(e => e.Channel == channel && e.Version == version &&
                           (fromVersion is null ? e.Kind == PackageKind.Full : e.Kind is PackageKind.Patch or PackageKind.Predownload && e.FromVersion == fromVersion))
            .OrderByDescending(e => e.LastSeen).FirstOrDefault();

    /// <summary>Loads an index file, or returns an empty index when missing.</summary>
    public static async Task<VersionIndex> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path)) return new VersionIndex();
        await using var s = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<VersionIndex>(s, JsonOptions, cancellationToken).ConfigureAwait(false) ?? new VersionIndex();
    }

    /// <summary>Saves atomically.</summary>
    public async Task SaveAsync(string path, CancellationToken cancellationToken = default)
    {
        UpdatedAt = DateTimeOffset.UtcNow;
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(this, JsonOptions), new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Serializer options for the index.</summary>
    public static JsonSerializerOptions JsonOptions { get; } = new(ApiJson.Options) { Converters = { new JsonStringEnumConverter() } };
}

/// <summary>Compares dotted numeric versions (1.10.0 &gt; 1.9.3); non-numeric parts compare ordinally.</summary>
public sealed class VersionComparer : IComparer<string>
{
    /// <summary>Shared instance.</summary>
    public static VersionComparer Instance { get; } = new();

    /// <inheritdoc />
    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;
        var a = x.Split('.', '-');
        var b = y.Split('.', '-');
        for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            if (i >= a.Length) return -1;
            if (i >= b.Length) return 1;
            var na = long.TryParse(a[i], NumberStyles.None, CultureInfo.InvariantCulture, out var va);
            var nb = long.TryParse(b[i], NumberStyles.None, CultureInfo.InvariantCulture, out var vb);
            var c = na && nb ? va.CompareTo(vb) : string.CompareOrdinal(a[i], b[i]);
            if (c != 0) return c;
        }
        return 0;
    }
}

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AnimeStudio.Packages.Api;
using AnimeStudio.Packages.Download;
using AnimeStudio.Packages.History;
using AnimeStudio.Packages.Manifests;

namespace AnimeStudio.Packages.Catalogue;

/// <summary>What to crawl.</summary>
public sealed class CrawlOptions
{
    /// <summary>Sources to crawl (default all).</summary>
    public IReadOnlyList<string> Sources { get; init; } = CatalogueSources.All;
    /// <summary>Game channels.</summary>
    public IReadOnlyList<ChannelProfile> Channels { get; init; } = KnownChannels.All;
    /// <summary>Resource platforms.</summary>
    public IReadOnlyList<string> Platforms { get; init; } = ResourcePlatforms.All;
    /// <summary>Enumerate files of historical resource roots too (large); otherwise only their index and patch documents.</summary>
    public bool HistoricalResourceFiles { get; init; }
    /// <summary>
    /// VFS categories listed for historical resource roots even without <see cref="HistoricalResourceFiles"/>:
    /// tables, JSON data and hotfix payloads, so table and hotfix changes can be followed across versions.
    /// </summary>
    public IReadOnlyList<string> HistoricalCategories { get; init; } = ["table", "json-data", "ifix-patch", "lua", "hotfix-audio"];
    /// <summary>Use the public community archive of past API responses.</summary>
    public bool UseCommunityArchive { get; init; } = true;
    /// <summary>Use archive.org snapshots.</summary>
    public bool UseWayback { get; init; } = true;
    /// <summary>Languages for the official news crawl.</summary>
    public IReadOnlyList<string> NewsLanguages { get; init; } = ["en-us"];
    /// <summary>Launcher page languages (Global); China uses zh-cn.</summary>
    public IReadOnlyList<string> Languages { get; init; } =
        ["de-de", "en-us", "es-mx", "fr-fr", "id-id", "it-it", "ja-jp", "ko-kr", "pt-br", "ru-ru", "th-th", "vi-vn", "zh-cn", "zh-tw"];
    /// <summary>Folder for API JSON snapshots.</summary>
    public required string SnapshotDirectory { get; init; }
    /// <summary>Version index file.</summary>
    public required string VersionIndexPath { get; init; }
    /// <summary>Optional SQLite cache for manifests.</summary>
    public Cache.CacheStore? Cache { get; init; }
}

/// <summary>
/// Crawls every public source into a <see cref="CatalogueDocument"/>. Every URL comes from an API response,
/// a manifest, the public community archive, archive.org or a link compiled into the official launcher;
/// no CDN path is guessed and no authenticated endpoint is called.
/// </summary>
public sealed class CatalogueCrawler(LauncherApiClient api, CrawlOptions options, IDiscoveryLog? log = null)
{
    private const string ArchiveRawRoot = "https://raw.githubusercontent.com/daydreamer-json/ak-endfield-api-archive/archive/output/akEndfield/launcher/";
    private const string ZonaiBase = "https://zonai.skport.com/web/v1/game/endfield/map/";

    private readonly Dictionary<string, CatalogueItem> _items = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SourceSummary> _summaries = new(StringComparer.Ordinal);

    /// <summary>Crawls the selected sources.</summary>
    public async Task<CatalogueDocument> CrawlAsync(string runId, CancellationToken cancellationToken = default)
    {
        var started = DateTimeOffset.UtcNow;
        var want = new HashSet<string>(options.Sources, StringComparer.OrdinalIgnoreCase);
        VersionIndex? index = null;
        if (want.Contains(CatalogueSources.GamePackages) || want.Contains(CatalogueSources.GameFiles))
            index = await RefreshVersionIndexAsync(cancellationToken).ConfigureAwait(false);
        if (want.Contains(CatalogueSources.GamePackages)) AddPackages(index!);
        if (want.Contains(CatalogueSources.GameFiles)) await AddGameFilesAsync(index!, cancellationToken).ConfigureAwait(false);
        if (want.Contains(CatalogueSources.Resources)) await AddResourcesAsync(cancellationToken).ConfigureAwait(false);
        if (want.Contains(CatalogueSources.Launcher)) await AddLauncherAsync(cancellationToken).ConfigureAwait(false);
        if (want.Contains(CatalogueSources.LauncherContent)) await AddLauncherContentAsync(cancellationToken).ConfigureAwait(false);
        if (want.Contains(CatalogueSources.SkportMap)) await AddSkportMapAsync(cancellationToken).ConfigureAwait(false);
        if (want.Contains(CatalogueSources.News)) await AddNewsAsync(cancellationToken).ConfigureAwait(false);
        if (want.Contains(CatalogueSources.ArchiveOrg) && options.UseWayback) await AddArchiveOrgAsync(cancellationToken).ConfigureAwait(false);

        var doc = new CatalogueDocument
        {
            RunId = runId, CrawledAt = started,
            Items = _items.Values.OrderBy(i => i.Source, StringComparer.Ordinal).ThenBy(i => i.Path, StringComparer.Ordinal).ToList(),
            Sources = _summaries.Values.ToList(),
        };
        doc.Summarise();
        return doc;
    }

    private void Note(string source, string message)
    {
        if (!_summaries.TryGetValue(source, out var s)) _summaries[source] = s = new SourceSummary { Source = source };
        s.Notes.Add(message);
        log?.Info($"[{source}] {message}");
    }

    private void Add(CatalogueItem item)
    {
        item.Path = string.Join('/', item.Path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(DownloadLayout.Safe));
        if (_items.TryGetValue(item.Key, out var existing))
        {
            existing.Check ??= item.Check;
            return;
        }
        _items[item.Key] = item;
    }

    // ---------------- game packages ----------------

    private async Task<VersionIndex> RefreshVersionIndexAsync(CancellationToken ct)
    {
        var index = await VersionIndex.LoadAsync(options.VersionIndexPath, ct).ConfigureAwait(false);
        var discovery = new VersionDiscovery(api, log);
        if (options.UseCommunityArchive) await discovery.AddCommunityArchiveAsync(index, options.Channels, ct).ConfigureAwait(false);
        await discovery.AddLiveAsync(index, options.Channels, ct).ConfigureAwait(false);
        if (options.UseWayback) await discovery.AddWaybackAsync(index, ct).ConfigureAwait(false);
        await index.SaveAsync(options.VersionIndexPath, ct).ConfigureAwait(false);
        foreach (var run in index.SourceRuns.TakeLast(options.UseWayback ? 3 : 2)) Note(CatalogueSources.GamePackages, $"{run.Source}: {run.Result}");
        return index;
    }

    private void AddPackages(VersionIndex index)
    {
        var channels = options.Channels.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var e in index.Sorted().Where(e => channels.Contains(e.Channel)))
        {
            var dir = DownloadLayout.EntryRelative(e);
            var note = $"{e.Label}; first seen {e.FirstSeen:yyyy-MM-dd}; sources {string.Join(',', e.Sources)}{(e.SignedUrls ? "; signed URL" : "")}";
            foreach (var p in e.Parts)
                Add(new CatalogueItem { Source = CatalogueSources.GamePackages, Path = dir + "/" + p.FileName, Url = p.Url, Kind = ItemKind.Volume, Size = p.Size, Md5 = NullIfEmpty(p.Md5), Note = note });
            if (e.Kind == PackageKind.Full && !string.IsNullOrEmpty(e.FilePath))
                Add(new CatalogueItem { Source = CatalogueSources.GamePackages, Path = dir + "/game_files", Url = UrlTools.Combine(UrlTools.WithoutQuery(e.FilePath), "game_files"), Kind = ItemKind.Manifest, Md5 = NullIfEmpty(e.GameFilesMd5), Note = "encrypted per-file manifest" });
            if (!string.IsNullOrEmpty(e.PatchInfoUrl))
                Add(new CatalogueItem { Source = CatalogueSources.GamePackages, Path = dir + "/patch.json", Url = e.PatchInfoUrl, Kind = ItemKind.Manifest, Md5 = NullIfEmpty(e.PatchInfoMd5), Note = "v2 patch file list" });
            if (!string.IsNullOrEmpty(e.VerifyFilesUrl))
                Add(new CatalogueItem { Source = CatalogueSources.GamePackages, Path = dir + "/verify_files", Url = e.VerifyFilesUrl, Kind = ItemKind.Manifest, Md5 = NullIfEmpty(e.VerifyFilesMd5), Note = "encrypted verify list" });
        }
    }

    private async Task AddGameFilesAsync(VersionIndex index, CancellationToken ct)
    {
        var svc = new ManifestService(api, options.Cache);
        var channels = options.Channels.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        var fulls = index.Sorted().Where(e => e.Kind == PackageKind.Full && channels.Contains(e.Channel) && !string.IsNullOrEmpty(e.FilePath))
            .GroupBy(e => UrlTools.WithoutQuery(e.FilePath!)).Select(g => g.OrderByDescending(e => e.LastSeen).First());
        foreach (var e in fulls)
        {
            try
            {
                var m = await svc.LoadGameFilesAsync(e.Version, e.FilePath!, e.GameFilesMd5, ct).ConfigureAwait(false);
                var dir = string.Join('/', e.Channel, e.Platform, e.Version);
                foreach (var f in m.Files)
                    Add(new CatalogueItem { Source = CatalogueSources.GameFiles, Path = dir + "/" + f.Path, Url = m.UrlOf(f), Kind = ItemKind.File, Size = f.Size, Md5 = NullIfEmpty(f.Md5) });
                Note(CatalogueSources.GameFiles, $"{e.Channel} {e.Version}: {m.Files.Count} files, {Format.Bytes(m.TotalSize)}");
            }
            catch (Exception ex) when (ex is LauncherApiException or InvalidDataException or System.Security.Cryptography.CryptographicException)
            {
                Note(CatalogueSources.GameFiles, $"{e.Channel} {e.Version}: game_files unavailable ({ex.Message})");
            }
        }
    }

    // ---------------- resources ----------------

    private sealed record ResourceRoot(string Region, string Platform, string Bundle, string Version, string Path, string Origin, DateTimeOffset? Seen);

    private async Task AddResourcesAsync(CancellationToken ct)
    {
        var roots = new Dictionary<string, ResourceRoot>(StringComparer.Ordinal);
        var live = new HashSet<string>(StringComparer.Ordinal);
        foreach (var ch in options.Channels.GroupBy(c => c.Region).Select(g => g.First()))
        {
            var region = ch.Region == LauncherRegion.China ? "cn" : "global";
            GameLatestResponse latest;
            try
            {
                var latestJson = await api.GetLatestGameRawAsync(ch, null, ct).ConfigureAwait(false);
                await SaveSnapshotAsync("game-api", $"{ch.Key}/get_latest.json", Encoding.UTF8.GetBytes(latestJson), ct, LauncherApiClient.BuildGameLatestUri(ch, null).ToString()).ConfigureAwait(false);
                latest = JsonSerializer.Deserialize<GameLatestResponse>(latestJson, ApiJson.Options)
                         ?? throw new LauncherApiException("get_latest returned an empty body");
            }
            catch (LauncherApiException ex) { Note(CatalogueSources.Resources, $"{region}: get_latest failed ({ex.Message})"); continue; }
            foreach (var platform in options.Platforms)
            {
                try
                {
                    var resJson = await api.GetLatestResourcesRawAsync(ch, platform, latest, ct).ConfigureAwait(false);
                    await SaveSnapshotAsync("game-api", $"{ch.Key}/{platform}/get_latest_resources.json", Encoding.UTF8.GetBytes(resJson), ct, "get_latest_resources:" + ch.Key + "/" + platform).ConfigureAwait(false);
                    var res = JsonSerializer.Deserialize<GameResourcesResponse>(resJson, ApiJson.Options)
                              ?? throw new LauncherApiException("get_latest_resources returned an empty body");
                    foreach (var b in res.Resources)
                    {
                        var r = new ResourceRoot(region, platform, b.Name, b.Version, b.Path, "live-api", DateTimeOffset.UtcNow);
                        roots[UrlTools.WithoutQuery(b.Path)] = r;
                        live.Add(UrlTools.WithoutQuery(b.Path));
                    }
                    Note(CatalogueSources.Resources, $"{region} {platform}: live res_version {res.ResVersion}");
                }
                catch (LauncherApiException ex)
                {
                    Note(CatalogueSources.Resources, $"{region} {platform}: get_latest_resources failed ({ex.Message})");
                }
            }
            if (!options.UseCommunityArchive) continue;
            foreach (var platform in options.Platforms)
            {
                var url = new Uri($"{ArchiveRawRoot}game_resources/{ch.ArchiveDirectory}/{platform}/all.json");
                try
                {
                    var json = await api.GetStringAsync(url, ct).ConfigureAwait(false);
                    using var doc = JsonDocument.Parse(json);
                    var n = 0;
                    foreach (var rec in doc.RootElement.EnumerateArray())
                    {
                        if (!rec.TryGetProperty("rsp", out var rsp) || !rsp.TryGetProperty("resources", out var list)) continue;
                        DateTimeOffset? seen = rec.TryGetProperty("updatedAt", out var u) && DateTimeOffset.TryParse(u.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;
                        foreach (var b in list.EnumerateArray())
                        {
                            var path = b.GetProperty("path").GetString() ?? "";
                            var key = UrlTools.WithoutQuery(path);
                            if (path.Length == 0 || roots.ContainsKey(key)) continue;
                            roots[key] = new ResourceRoot(region, platform, b.GetProperty("name").GetString() ?? "", b.GetProperty("version").GetString() ?? "", path, "community-archive", seen);
                            n++;
                        }
                    }
                    Note(CatalogueSources.Resources, $"{region} {platform}: {n} historical resource roots from the community archive");
                }
                catch (Exception ex) when (ex is LauncherApiException or JsonException or KeyNotFoundException)
                {
                    Note(CatalogueSources.Resources, $"{region} {platform}: community archive unavailable ({ex.Message})");
                }
            }
        }

        var svc = new ManifestService(api, options.Cache);
        foreach (var r in roots.Values.OrderBy(r => r.Region).ThenBy(r => r.Platform).ThenByDescending(r => r.Version, VersionComparer.Instance))
        {
            var dir = string.Join('/', r.Region, r.Platform, "index", r.Bundle, r.Version);
            var bundle = new ResourceBundle { Name = r.Bundle, Version = r.Version, Path = r.Path };
            var note = $"{r.Origin}; seen {r.Seen:yyyy-MM-dd}";
            Add(new CatalogueItem { Source = CatalogueSources.Resources, Path = dir + "/" + UrlTools.FileNameOf(bundle.IndexUrl), Url = bundle.IndexUrl, Kind = ItemKind.Manifest, Note = note + "; obfuscated index" });
            Add(new CatalogueItem { Source = CatalogueSources.Resources, Path = dir + "/patch.json", Url = UrlTools.Combine(r.Path, "patch.json"), Kind = ItemKind.Manifest, Note = note + "; resource patch list" });
            var isLive = live.Contains(UrlTools.WithoutQuery(r.Path));
            var everything = isLive || options.HistoricalResourceFiles;
            if (!everything && options.HistoricalCategories.Count == 0) continue;
            try
            {
                var m = await svc.LoadResourceIndexAsync(bundle, ct).ConfigureAwait(false);
                var decoded = Encoding.UTF8.GetBytes(m.ToJson());
                await SaveSnapshotAsync(CatalogueSources.Resources, dir + "/index_" + r.Bundle + ".decoded.json", decoded, ct).ConfigureAwait(false);
                Add(new CatalogueItem { Source = CatalogueSources.Resources, Path = dir + "/index_" + r.Bundle + ".decoded.json", Url = "local:decoded", Kind = ItemKind.ApiSnapshot, Size = decoded.Length,
                    Md5 = Hashing.Md5Hex(decoded), Check = new ItemCheck { Ok = true, Status = 200, Size = decoded.Length, At = DateTimeOffset.UtcNow }, Note = "decoded index (normalized)" });
                foreach (var f in m.Files.Where(f => everything || options.HistoricalCategories.Contains(VfsCategories.Of(f), StringComparer.OrdinalIgnoreCase)))
                    Add(new CatalogueItem { Source = CatalogueSources.Resources, Path = DownloadLayout.ResourceRelative(r.Region, r.Platform, r.Bundle, r.Version, f), Url = m.UrlOf(f), Kind = ItemKind.File, Size = f.Size, Md5 = NullIfEmpty(f.Md5), Note = f.Type is { } ty ? "VFS type " + ty.ToString(CultureInfo.InvariantCulture) : null });
                if (isLive) Note(CatalogueSources.Resources, $"{dir}: {m.Files.Count} files, {Format.Bytes(m.TotalSize)}");
            }
            catch (Exception ex) when (ex is LauncherApiException or InvalidDataException or FormatException or JsonException)
            {
                Note(CatalogueSources.Resources, $"{dir}: index unavailable ({ex.Message})");
            }
            if (!everything) continue;
            try
            {
                var bytes = await api.GetBytesAsync(new Uri(UrlTools.Combine(r.Path, "patch.json")), null, ct).ConfigureAwait(false);
                var patch = PatchInfoDocument.Parse(Encoding.UTF8.GetString(bytes));
                foreach (var f in patch.Files)
                    foreach (var d in f.Deltas ?? [])
                        Add(new CatalogueItem { Source = CatalogueSources.Resources, Path = string.Join('/', r.Region, r.Platform, "patch-diffs", r.Bundle, r.Version, "Patch", d.Patch), Url = UrlTools.Combine(r.Path, "Patch/" + d.Patch), Kind = ItemKind.PatchDiff, Size = d.PatchSize, Note = $"diff {d.BaseFile} -> {f.Name}" });
            }
            catch (Exception ex) when (ex is LauncherApiException or JsonException)
            {
                Note(CatalogueSources.Resources, $"{dir}: no resource patch.json ({ex.Message})");
            }
        }
    }

    // ---------------- launcher ----------------

    private static readonly (string Region, string AppCode, int Channel, int Sub, string ArchiveDir, string[] Apps)[] LauncherTargets =
    [
        ("global", "TiaytKBUIEdoEwRT", 6, 6, "6", ["EndField", "Official"]),
        ("global-epic", "BBWoqCzuZ2bZ1Dro", 6, 801, "801", ["EndField"]),
        ("cn", "abYeZZ16BPluCFyT", 1, 1, "1", ["EndField", "Arknights", "Official"]),
    ];

    private async Task AddLauncherAsync(CancellationToken ct)
    {
        foreach (var t in LauncherTargets)
        {
            var apiBase = t.Region.StartsWith("cn", StringComparison.Ordinal) ? KnownChannels.ChinaApiBase : KnownChannels.GlobalApiBase;
            foreach (var app in t.Apps)
            {
                var q = $"appcode={t.AppCode}&channel={t.Channel}&sub_channel={t.Sub}";
                await TryLauncherRecordAsync(t.Region, app, new Uri(apiBase, $"launcher/get_latest?{q}&target_app={app}"), ct).ConfigureAwait(false);
                await TryLauncherRecordAsync(t.Region, app, new Uri(apiBase, $"launcher/get_latest_launcher?{q}&ta={app.ToLowerInvariant()}"), ct).ConfigureAwait(false);
                if (!options.UseCommunityArchive) continue;
                foreach (var kind in new[] { "launcher", "launcherExe" })
                {
                    try
                    {
                        var json = await api.GetStringAsync(new Uri($"{ArchiveRawRoot}{kind}/{app}/{t.ArchiveDir}/all.json"), ct).ConfigureAwait(false);
                        using var doc = JsonDocument.Parse(json);
                        foreach (var rec in doc.RootElement.EnumerateArray())
                            if (rec.TryGetProperty("rsp", out var rsp)) AddLauncherRecord(t.Region, app, rsp, "community-archive");
                    }
                    catch (Exception ex) when (ex is LauncherApiException or JsonException)
                    {
                        if (ex is not LauncherApiException { Status: System.Net.HttpStatusCode.NotFound })
                            Note(CatalogueSources.Launcher, $"{t.Region} {app} {kind}: archive unavailable ({ex.Message})");
                    }
                }
            }
        }
    }

    private async Task TryLauncherRecordAsync(string region, string app, Uri uri, CancellationToken ct)
    {
        try
        {
            var json = await api.GetStringAsync(uri, ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            AddLauncherRecord(region, app, doc.RootElement, "live-api");
        }
        catch (Exception ex) when (ex is LauncherApiException or JsonException)
        {
            Note(CatalogueSources.Launcher, $"{region} {app}: {uri.AbsolutePath} failed ({ex.Message})");
        }
    }

    private void AddLauncherRecord(string region, string app, JsonElement rsp, string origin)
    {
        var version = rsp.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "";
        if (rsp.TryGetProperty("zip_package_url", out var zip) && zip.GetString() is { Length: > 0 } zipUrl)
        {
            Add(new CatalogueItem
            {
                Source = CatalogueSources.Launcher, Path = $"{region}/{app}/{version}/{UrlTools.FileNameOf(zipUrl)}", Url = zipUrl, Kind = ItemKind.Installer,
                Size = Long(rsp, "package_size"), Md5 = rsp.TryGetProperty("md5", out var m) ? NullIfEmpty(m.GetString()) : null, Note = $"launcher update archive; {origin}",
            });
        }
        if (rsp.TryGetProperty("exe_url", out var exe) && exe.GetString() is { Length: > 0 } exeUrl)
        {
            Add(new CatalogueItem
            {
                Source = CatalogueSources.Launcher, Path = $"{region}/{app}/{version}/{UrlTools.FileNameOf(exeUrl)}", Url = exeUrl, Kind = ItemKind.Installer,
                Size = Long(rsp, "exe_size"), Note = $"launcher installer; {origin}",
            });
        }
    }

    // ---------------- launcher content ----------------

    private static readonly string[] WebKinds = ["get_banner", "get_announcement", "get_main_bg_image", "get_sidebar", "get_single_ent"];

    private static readonly string[] GlobalDocs =
        ["launcher/overview_of_changes", "launcher/privacy_policy", "launcher/terms_of_service", "privacy_policy", "terms_of_service"];

    private static readonly string[] ChinaDocs =
        ["children_privacy", "launcher/overview_of_changes", "launcher/privacy", "launcher/service", "privacy", "registration"];

    private async Task AddLauncherContentAsync(CancellationToken ct)
    {
        foreach (var ch in new[] { KnownChannels.GlobalOfficial, KnownChannels.ChinaOfficial }.Where(c => options.Channels.Any(o => o.Region == c.Region)))
        {
            var region = ch.Region == LauncherRegion.China ? "cn" : "global";
            var languages = ch.Region == LauncherRegion.China ? ["zh-cn"] : options.Languages;
            foreach (var lang in languages)
            {
                foreach (var kind in WebKinds)
                {
                    var body = new JsonObject
                    {
                        ["proxy_reqs"] = new JsonArray(new JsonObject
                        {
                            ["kind"] = kind,
                            [kind + "_req"] = new JsonObject
                            {
                                ["appcode"] = ch.GameAppCode, ["channel"] = ch.Channel.ToString(CultureInfo.InvariantCulture),
                                ["sub_channel"] = ch.SubChannel.ToString(CultureInfo.InvariantCulture), ["language"] = lang, ["platform"] = "Windows",
                            },
                        }),
                    };
                    await SnapshotPostAsync(CatalogueSources.LauncherContent, $"{region}/{lang}/{kind}.json", new Uri(ch.ApiBase, "proxy/web/batch_proxy"), body, ct).ConfigureAwait(false);
                }
                var protocol = new JsonObject
                {
                    ["proxy_reqs"] = new JsonArray(new JsonObject
                    {
                        ["kind"] = "get_protocol",
                        ["get_protocol_req"] = new JsonObject
                        {
                            ["appcode"] = ch.LauncherAppCode, ["channel"] = ch.Channel.ToString(CultureInfo.InvariantCulture),
                            ["sub_channel"] = ch.SubChannel.ToString(CultureInfo.InvariantCulture), ["language"] = lang, ["dataVersion"] = "",
                        },
                    }),
                };
                await SnapshotPostAsync(CatalogueSources.LauncherContent, $"{region}/{lang}/get_protocol.json", new Uri(ch.ApiBase, "proxy/batch_proxy"), protocol, ct).ConfigureAwait(false);
                if (ch.Region == LauncherRegion.Global)
                    foreach (var d in GlobalDocs)
                        Add(new CatalogueItem { Source = CatalogueSources.LauncherContent, Path = $"{region}/{lang}/docs/{d.Replace('/', '_')}.html", Url = $"https://user.gryphline.com/{lang}/protocol/plain/{d}", Kind = ItemKind.Document, Note = "link compiled into the launcher" });
            }
            if (ch.Region == LauncherRegion.China)
                foreach (var d in ChinaDocs)
                    Add(new CatalogueItem { Source = CatalogueSources.LauncherContent, Path = $"cn/zh-cn/docs/{d.Replace('/', '_')}.html", Url = $"https://user.hypergryph.com/protocol/plain/{d}", Kind = ItemKind.Document, Note = "link compiled into the launcher" });
        }
    }

    private async Task SnapshotPostAsync(string source, string path, Uri uri, JsonObject body, CancellationToken ct)
    {
        string text;
        var check = new ItemCheck { At = DateTimeOffset.UtcNow };
        try
        {
            text = await api.PostJsonAsync(uri, body.ToJsonString(), ct).ConfigureAwait(false);
            check.Status = 200;
            check.Ok = true;
        }
        catch (LauncherApiException ex)
        {
            check.Status = ex.Status is { } s ? (int)s : null;
            check.Error = ex.Message;
            Add(new CatalogueItem { Source = source, Path = path, Url = uri + "#" + path, Kind = ItemKind.ApiSnapshot, Check = check });
            return;
        }
        var bytes = Encoding.UTF8.GetBytes(text);
        check.Size = bytes.Length;
        await SaveSnapshotAsync(source, path, bytes, ct, uri + "#" + path).ConfigureAwait(false);
        Add(new CatalogueItem { Source = source, Path = path, Url = uri + "#" + path, Kind = ItemKind.ApiSnapshot, Size = bytes.Length, Md5 = Hashing.Md5Hex(bytes), Check = check, Note = "POST " + uri.AbsolutePath });
        AddMediaFrom(source, path, text);
    }

    private async Task<string?> SnapshotGetAsync(string source, string path, Uri uri, CancellationToken ct)
    {
        var check = new ItemCheck { At = DateTimeOffset.UtcNow };
        try
        {
            var bytes = await api.GetBytesAsync(uri, null, ct).ConfigureAwait(false);
            check.Status = 200;
            check.Ok = true;
            check.Size = bytes.Length;
            await SaveSnapshotAsync(source, path, bytes, ct, uri.ToString()).ConfigureAwait(false);
            Add(new CatalogueItem { Source = source, Path = path, Url = uri.ToString(), Kind = ItemKind.ApiSnapshot, Size = bytes.Length, Md5 = Hashing.Md5Hex(bytes), Check = check });
            var text = Encoding.UTF8.GetString(bytes);
            AddMediaFrom(source, path, text);
            return text;
        }
        catch (LauncherApiException ex)
        {
            check.Status = ex.Status is { } s ? (int)s : null;
            check.Error = ex.Message;
            Add(new CatalogueItem { Source = source, Path = path, Url = uri.ToString(), Kind = ItemKind.ApiSnapshot, Check = check });
            return null;
        }
    }

    private async Task SaveSnapshotAsync(string source, string path, byte[] bytes, CancellationToken ct, string? url = null)
    {
        var file = DownloadLayout.SafeRelative(Path.Combine(options.SnapshotDirectory, source), path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllBytesAsync(file, bytes, ct).ConfigureAwait(false);
        options.Cache?.PutSnapshot(source, path, url ?? ("local:" + source + "/" + path), bytes);
    }

    private static readonly string[] MediaExtensions = [".png", ".jpg", ".jpeg", ".webp", ".gif", ".mp4", ".webm", ".mov", ".mp3", ".ogg", ".wav", ".flac", ".svg"];

    /// <summary>Adds every media URL found in a JSON document (with a sibling md5 when present).</summary>
    internal void AddMediaFrom(string source, string snapshotPath, string json)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(json); }
        catch (JsonException) { return; }
        var slash = snapshotPath.LastIndexOf('/');
        var folder = slash >= 0 ? snapshotPath[..slash] : "";
        foreach (var (url, md5) in FindMedia(root))
        {
            var u = new Uri(url);
            Add(new CatalogueItem
            {
                Source = source, Path = $"{folder}/media/{u.Host}{u.AbsolutePath}", Url = url, Kind = ItemKind.Media, Md5 = md5,
                Note = "linked from " + snapshotPath,
            });
        }
    }

    internal static IEnumerable<(string Url, string? Md5)> FindMedia(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                var md5 = obj["md5"] is JsonValue mv && mv.TryGetValue<string>(out var m) ? m : null;
                foreach (var (_, value) in obj)
                {
                    if (value is JsonValue jv && jv.TryGetValue<string>(out var s) && IsMedia(s)) yield return (s, md5);
                    else foreach (var r in FindMedia(value)) yield return r;
                }
                break;
            case JsonArray arr:
                foreach (var v in arr)
                    foreach (var r in FindMedia(v)) yield return r;
                break;
            case JsonValue val when val.TryGetValue<string>(out var str) && IsMedia(str):
                yield return (str, null);
                break;
        }
    }

    private static bool IsMedia(string s)
    {
        if (!s.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || !Uri.TryCreate(s, UriKind.Absolute, out var u)) return false;
        return MediaExtensions.Any(e => u.AbsolutePath.EndsWith(e, StringComparison.OrdinalIgnoreCase));
    }

    // ---------------- SKPORT map ----------------

    private async Task AddSkportMapAsync(CancellationToken ct)
    {
        const string src = CatalogueSources.SkportMap;
        var tree = await SnapshotGetAsync(src, "map/tree.json", new Uri(ZonaiBase + "tree"), ct).ConfigureAwait(false);
        await SnapshotGetAsync(src, "map/catalog.json", new Uri(ZonaiBase + "catalog"), ct).ConfigureAwait(false);
        await SnapshotGetAsync(src, "map/bulletin.json", new Uri(ZonaiBase + "bulletin"), ct).ConfigureAwait(false);
        if (tree is null) { Note(src, "map tree unavailable"); return; }
        var levels = new List<(string Map, string Level)>();
        using (var doc = JsonDocument.Parse(tree))
        {
            if (doc.RootElement.TryGetProperty("data", out var data) && data.TryGetProperty("maps", out var maps))
                foreach (var map in maps.EnumerateArray())
                    if (map.TryGetProperty("levels", out var lv))
                        foreach (var level in lv.EnumerateArray())
                            levels.Add((map.GetProperty("id").GetString()!, level.GetProperty("id").GetString()!));
        }
        foreach (var (map, level) in levels)
            await SnapshotGetAsync(src, $"map/marks/{map}/{level}.json", new Uri($"{ZonaiBase}mark/list?mapId={Uri.EscapeDataString(map)}&levelId={Uri.EscapeDataString(level)}"), ct).ConfigureAwait(false);
        Note(src, $"{levels.Count} levels listed by map/tree");
        await WriteNormalizedMarksAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Joins every saved mark with its template and catalog category into one flat list.</summary>
    private async Task WriteNormalizedMarksAsync(CancellationToken ct)
    {
        const string src = CatalogueSources.SkportMap;
        var dir = Path.Combine(options.SnapshotDirectory, src, "map");
        var catalogPath = Path.Combine(dir, "catalog.json");
        var category = new Dictionary<string, (string Main, string Sub)>(StringComparer.Ordinal);
        if (File.Exists(catalogPath))
        {
            using var cat = JsonDocument.Parse(await File.ReadAllTextAsync(catalogPath, ct).ConfigureAwait(false));
            if (cat.RootElement.TryGetProperty("data", out var data) && data.TryGetProperty("mainTypes", out var mains))
                foreach (var main in mains.EnumerateArray())
                    foreach (var sub in main.TryGetProperty("subTypes", out var subs) ? subs.EnumerateArray() : default)
                        foreach (var t in sub.TryGetProperty("templateIds", out var ids) ? ids.EnumerateArray() : default)
                            category[t.GetString() ?? ""] = (main.GetProperty("name").GetString() ?? "", sub.GetProperty("name").GetString() ?? "");
        }
        var rows = new JsonArray();
        var marksDir = Path.Combine(dir, "marks");
        if (!Directory.Exists(marksDir)) return;
        foreach (var file in Directory.EnumerateFiles(marksDir, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(file, ct).ConfigureAwait(false));
            if (!doc.RootElement.TryGetProperty("data", out var data)) continue;
            var templates = new Dictionary<string, string>(StringComparer.Ordinal);
            if (data.TryGetProperty("markTemplates", out var tpl) && tpl.ValueKind == JsonValueKind.Array)
                foreach (var t in tpl.EnumerateArray()) templates[t.GetProperty("id").GetString() ?? ""] = t.GetProperty("name").GetString() ?? "";
            if (!data.TryGetProperty("marks", out var marks) || marks.ValueKind != JsonValueKind.Array) continue;
            foreach (var m in marks.EnumerateArray())
            {
                var templateId = m.GetProperty("templateId").GetString() ?? "";
                category.TryGetValue(templateId, out var c);
                var pos = m.GetProperty("pos");
                rows.Add(new JsonObject
                {
                    ["id"] = m.GetProperty("id").GetString(),
                    ["map_id"] = m.TryGetProperty("mapId", out var mp) ? mp.GetString() : null,
                    ["level_id"] = m.TryGetProperty("levelId", out var lv) ? lv.GetString() : null,
                    ["region_id"] = m.TryGetProperty("regionId", out var rg) && rg.ValueKind == JsonValueKind.Number ? rg.GetInt64() : null,
                    ["template_id"] = templateId,
                    ["template"] = templates.GetValueOrDefault(templateId),
                    ["main_type"] = c.Main,
                    ["sub_type"] = c.Sub,
                    ["x"] = pos.TryGetProperty("x", out var x) ? x.GetDouble() : null,
                    ["y"] = pos.TryGetProperty("y", out var y) ? y.GetDouble() : null,
                    ["z"] = pos.TryGetProperty("z", out var z) ? z.GetDouble() : null,
                });
            }
        }
        var bytes = Encoding.UTF8.GetBytes(rows.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        await SaveSnapshotAsync(src, "normalized/marks.json", bytes, ct).ConfigureAwait(false);
        Add(new CatalogueItem { Source = src, Path = "normalized/marks.json", Url = "local:normalized", Kind = ItemKind.ApiSnapshot, Size = bytes.Length, Md5 = Hashing.Md5Hex(bytes),
            Check = new ItemCheck { Ok = true, Status = 200, Size = bytes.Length, At = DateTimeOffset.UtcNow }, Note = "normalized: one row per mark with template and category" });
        var byType = rows.OfType<JsonObject>().GroupBy(r => (string?)r["main_type"] + " / " + (string?)r["sub_type"] + " / " + (string?)r["template"])
            .OrderByDescending(g => g.Count()).Take(15).Select(g => $"{g.Key}: {g.Count()}");
        Note(src, $"{rows.Count} marks normalized; top templates: {string.Join("; ", byType)}");
    }

    // ---------------- archive.org captures of the CDNs ----------------

    private static readonly string[] ArchivedHosts =
        ["beyond.hg-cdn.com", "beyond.hycdn.cn", "launcher.hg-cdn.com", "launcher.hycdn.cn", "launcher-rule.hg-cdn.com"];

    /// <summary>
    /// Lists every file archive.org captured with status 200 on the game and launcher CDNs (including
    /// closed-beta builds that were publicly archived). Each capture gives two items: the original URL (is the
    /// CDN still serving it?) and the archive.org raw copy.
    /// </summary>
    private async Task AddArchiveOrgAsync(CancellationToken ct)
    {
        const string src = CatalogueSources.ArchiveOrg;
        foreach (var host in ArchivedHosts)
        {
            List<string[]> rows;
            try
            {
                var text = await api.GetStringAsync(new Uri($"https://web.archive.org/cdx/search/cdx?url={host}/*&output=json&fl=timestamp,original,statuscode,length&filter=statuscode:200&collapse=urlkey&limit=10000"), ct).ConfigureAwait(false);
                rows = VersionDiscovery.ParseCdx(text);
            }
            catch (Exception ex) when (ex is LauncherApiException or JsonException)
            {
                Note(src, $"{host}: CDX unavailable ({ex.Message})");
                continue;
            }
            var n = 0;
            foreach (var row in rows)
            {
                if (!Uri.TryCreate(row[1].Replace("http://", "https://", StringComparison.OrdinalIgnoreCase), UriKind.Absolute, out var original) || original.AbsolutePath.Length <= 1) continue;
                var name = UrlTools.FileNameOf(original.AbsolutePath);
                if (name.Length == 0 || name.StartsWith("logo.png", StringComparison.OrdinalIgnoreCase)) continue;
                var rel = host + Uri.UnescapeDataString(original.AbsolutePath);
                var note = $"captured {row[0][..8]}; archived length {(row.Length > 3 ? row[3] : "?")}";
                Add(new CatalogueItem { Source = src, Path = "cdn-now/" + rel, Url = original.GetLeftPart(UriPartial.Path), Kind = KindOf(name), Note = note + "; original URL" });
                Add(new CatalogueItem { Source = src, Path = "wayback/" + rel, Url = $"https://web.archive.org/web/{row[0]}id_/{row[1]}", Kind = KindOf(name), Note = note + "; archive.org copy" });
                n++;
            }
            Note(src, $"{host}: {n} archived files");
        }
    }

    private static ItemKind KindOf(string name) =>
        name.Contains(".zip", StringComparison.OrdinalIgnoreCase) ? ItemKind.Volume
        : name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".apk", StringComparison.OrdinalIgnoreCase) ? ItemKind.Installer
        : name.EndsWith("_patch", StringComparison.OrdinalIgnoreCase) ? ItemKind.PatchDiff
        : ItemKind.File;

    // ---------------- official news ----------------

    private const string NewsBase = "https://web-news.gryphline.com/api/bulletin";
    private const string NewsCode = "arknights_endfield_official";

    private async Task AddNewsAsync(CancellationToken ct)
    {
        const string src = CatalogueSources.News;
        foreach (var lang in options.NewsLanguages)
        {
            var normalized = new JsonArray();
            var total = int.MaxValue;
            var seen = 0;
            for (var page = 1; seen < total && page <= 500; page++)
            {
                var text = await SnapshotGetAsync(src, $"{lang}/list/page-{page:D3}.json", new Uri($"{NewsBase}?lang={lang}&code={NewsCode}&page={page}&pageSize=20"), ct).ConfigureAwait(false);
                if (text is null) break;
                using var doc = JsonDocument.Parse(text);
                if (!doc.RootElement.TryGetProperty("data", out var data) || !data.TryGetProperty("list", out var list) || list.GetArrayLength() == 0) break;
                total = data.TryGetProperty("total", out var t) && t.ValueKind == JsonValueKind.Number ? t.GetInt32() : total;
                foreach (var entry in list.EnumerateArray())
                {
                    seen++;
                    var cid = entry.GetProperty("cid").GetString() ?? "";
                    var detail = await SnapshotGetAsync(src, $"{lang}/detail/{cid}.json", new Uri($"{NewsBase}/{Uri.EscapeDataString(cid)}?lang={lang}&code={NewsCode}"), ct).ConfigureAwait(false);
                    string? body = null;
                    if (detail is not null)
                    {
                        using var d = JsonDocument.Parse(detail);
                        if (d.RootElement.TryGetProperty("data", out var dd) && dd.TryGetProperty("data", out var html)) body = StripHtml(html.GetString() ?? "");
                    }
                    var ts = entry.TryGetProperty("displayTime", out var dt) && dt.ValueKind == JsonValueKind.Number ? dt.GetInt64() : 0;
                    normalized.Add(new JsonObject
                    {
                        ["cid"] = cid,
                        ["tab"] = entry.TryGetProperty("tab", out var tab) ? tab.GetString() : null,
                        ["title"] = entry.TryGetProperty("title", out var title) ? title.GetString() : null,
                        ["display_time_utc"] = ts > 0 ? DateTimeOffset.FromUnixTimeSeconds(ts).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) : null,
                        ["url"] = $"https://endfield.gryphline.com/{lang}/news/{cid}",
                        ["date_ranges"] = new JsonArray(FindDateRanges(body ?? "").Select(r => (JsonNode)JsonValue.Create(r)!).ToArray()),
                        ["text"] = body,
                    });
                }
            }
            var bytes = Encoding.UTF8.GetBytes(normalized.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            await SaveSnapshotAsync(src, $"normalized/news-{lang}.json", bytes, ct).ConfigureAwait(false);
            Add(new CatalogueItem { Source = src, Path = $"normalized/news-{lang}.json", Url = "local:normalized", Kind = ItemKind.ApiSnapshot, Size = bytes.Length, Md5 = Hashing.Md5Hex(bytes),
                Check = new ItemCheck { Ok = true, Status = 200, Size = bytes.Length, At = DateTimeOffset.UtcNow }, Note = "normalized: one row per article with text and detected date ranges" });
            Note(src, $"{lang}: {normalized.Count} articles (server total {(total == int.MaxValue ? "?" : total.ToString(CultureInfo.InvariantCulture))})");
        }
    }

    /// <summary>Converts article HTML to plain text.</summary>
    internal static string StripHtml(string html)
    {
        var text = System.Text.RegularExpressions.Regex.Replace(html, "<br\\s*/?>|</p>|</li>|</h[1-6]>|</tr>", "\n", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        text = System.Text.RegularExpressions.Regex.Replace(text, "<[^>]+>", "");
        text = System.Net.WebUtility.HtmlDecode(text);
        return System.Text.RegularExpressions.Regex.Replace(text, "\n{3,}", "\n\n").Trim();
    }

    /// <summary>Finds "YYYY/MM/DD HH:MM - YYYY/MM/DD HH:MM" style ranges (event, banner and pass periods) in article text.</summary>
    internal static IEnumerable<string> FindDateRanges(string text)
    {
        var re = new System.Text.RegularExpressions.Regex(
            "(\\d{4}[/.-]\\d{1,2}[/.-]\\d{1,2}(?:\\s*\\(?\\w{0,9}\\)?)?\\s*\\d{1,2}:\\d{2}(?::\\d{2})?)\\s*(?:-|~|–|to)\\s*((?:\\d{4}[/.-])?\\d{1,2}[/.-]\\d{1,2}(?:\\s*\\(?\\w{0,9}\\)?)?\\s*\\d{1,2}:\\d{2}(?::\\d{2})?)(\\s*\\(UTC[+-]?\\d{0,2}\\))?",
            System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
        return re.Matches(text).Select(m => m.Value.Trim()).Distinct(StringComparer.Ordinal).ToList();

    }

    private static long? Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v)
            ? v.ValueKind == JsonValueKind.Number ? v.GetInt64() : long.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? l : null
            : null;

    private static string? NullIfEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s.ToLowerInvariant();
}

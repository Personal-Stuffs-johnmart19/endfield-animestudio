using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AnimeStudio.Packages.Api;
using AnimeStudio.Packages.Download;
using AnimeStudio.Packages.History;
using AnimeStudio.Packages.Http;

namespace AnimeStudio.Packages.Catalogue;

/// <summary>Checks catalogue items against the server with HEAD (or a 1-byte range GET when HEAD is refused).</summary>
public sealed partial class CatalogueChecker(HttpClient http, int maxConcurrency = 16)
{
    [GeneratedRegex("^[0-9a-f]{32}$", RegexOptions.IgnoreCase)]
    private static partial Regex Md5Pattern();

    /// <summary>Checks one item.</summary>
    public async Task<ItemCheck> CheckAsync(CatalogueItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        var check = new ItemCheck { At = DateTimeOffset.UtcNow };
        try
        {
            using var head = await PoliteHttp.SendAsync(http, () => new HttpRequestMessage(HttpMethod.Head, item.Url),
                HttpCompletionOption.ResponseHeadersRead, 6, TimeSpan.FromSeconds(60), cancellationToken).ConfigureAwait(false);
            if (head.StatusCode is HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented)
            {
                using var ranged = await PoliteHttp.SendAsync(http, () =>
                {
                    var r = new HttpRequestMessage(HttpMethod.Get, item.Url);
                    r.Headers.Range = new RangeHeaderValue(0, 0);
                    return r;
                }, HttpCompletionOption.ResponseHeadersRead, 6, TimeSpan.FromSeconds(60), cancellationToken).ConfigureAwait(false);
                Fill(check, ranged);
            }
            else Fill(check, head);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            check.Error = ex.Message;
            return check;
        }

        var ok = check.Status is >= 200 and < 300;
        if (!ok) check.Error ??= "HTTP " + check.Status?.ToString(CultureInfo.InvariantCulture);
        if (ok && item.Size is { } size && check.Size is { } got && size != got)
        {
            ok = false;
            check.Error = $"size {got} != listed {size}";
        }
        if (item.Md5 is { Length: 32 } md5 && check.ETag is { } etag && Md5Pattern().IsMatch(etag))
        {
            check.Md5MatchesETag = string.Equals(md5, etag, StringComparison.OrdinalIgnoreCase);
            if (ok && check.Md5MatchesETag == false)
            {
                ok = false;
                check.Error = $"ETag {etag} != listed MD5 {md5}";
            }
        }
        check.Ok = ok;
        return check;
    }

    private static void Fill(ItemCheck check, HttpResponseMessage rsp)
    {
        check.Status = (int)rsp.StatusCode;
        check.ETag = rsp.Headers.ETag?.Tag.Trim('"');
        check.Size = rsp.Content.Headers.ContentRange?.Length ?? rsp.Content.Headers.ContentLength;
    }

    /// <summary>Checks many items with bounded concurrency, calling <paramref name="onChecked"/> as each completes.</summary>
    public async Task CheckAllAsync(IReadOnlyList<CatalogueItem> items, Func<CatalogueItem, Task> onChecked, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(onChecked);
        await Parallel.ForEachAsync(items, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, maxConcurrency), CancellationToken = cancellationToken },
            async (item, ct) =>
            {
                item.Check = await CheckAsync(item, ct).ConfigureAwait(false);
                await onChecked(item).ConfigureAwait(false);
            }).ConfigureAwait(false);
    }
}

/// <summary>Maps catalogue items to local files under the download root.</summary>
public static class CatalogueLocal
{
    /// <summary>Local path of an item: <c>{root}/{source}/{path}</c>.</summary>
    public static string PathOf(string root, CatalogueItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return DownloadLayout.SafeRelative(Path.Combine(root, item.Source), item.Path);
    }

    /// <summary>Determines the local state of an item; hashes when <paramref name="hash"/> is set and an MD5 is listed.</summary>
    public static async Task<LocalState> StateOfAsync(string root, CatalogueItem item, bool hash, CancellationToken cancellationToken = default)
    {
        var path = PathOf(root, item);
        if (!File.Exists(path)) return File.Exists(path + ".part") ? LocalState.Partial : LocalState.Missing;
        var expected = item.Size ?? (item.Kind == ItemKind.ApiSnapshot ? null : item.Check?.Size);
        if (expected is { } size && new FileInfo(path).Length != size) return LocalState.Corrupt;
        if (hash && item.Md5 is { Length: 32 } md5)
        {
            var actual = await Hashing.Md5HexAsync(path, null, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(actual, md5, StringComparison.OrdinalIgnoreCase)) return LocalState.Corrupt;
        }
        return LocalState.UpToDate;
    }

    /// <summary>Download requests for items (API snapshots are skipped: the crawl already saved them).</summary>
    public static List<DownloadRequest> Requests(string root, IEnumerable<CatalogueItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return items.Where(i => i.Kind != ItemKind.ApiSnapshot)
            .Select(i => new DownloadRequest(i.Url, PathOf(root, i), i.Size ?? i.Check?.Size, i.Md5, i.Source + "/" + i.Path))
            .ToList();
    }
}

/// <summary>Progress of a recheck.</summary>
/// <param name="Stage">crawl, check, local, report.</param>
/// <param name="Done">Items done in this stage.</param>
/// <param name="Total">Items in this stage.</param>
public sealed record RecheckProgress(string Stage, int Done, int Total);

/// <summary>Options for <see cref="RecheckRunner"/>.</summary>
public sealed class RecheckOptions
{
    /// <summary>Download root; the catalogue lives in <c>{root}/catalogue</c>.</summary>
    public required string Root { get; init; }
    /// <summary>Crawl options (snapshot directory and version index are derived from the root when null).</summary>
    public CrawlOptions? Crawl { get; init; }
    /// <summary>Remote check concurrency (default 16).</summary>
    public int Concurrency { get; init; } = 16;
    /// <summary>Resume an interrupted run instead of starting a new crawl.</summary>
    public bool Resume { get; init; } = true;
    /// <summary>Hash local files when comparing (slow for packages).</summary>
    public bool HashLocal { get; init; }
    /// <summary>Skip the remote check (crawl, diff and local compare only).</summary>
    public bool SkipRemoteCheck { get; init; }
}

/// <summary>Result of a recheck.</summary>
/// <param name="Catalogue">The new catalogue.</param>
/// <param name="Diff">Changes since the previous catalogue.</param>
/// <param name="CataloguePath">Where the catalogue JSON was written.</param>
/// <param name="ReportPath">Where the Markdown report was written.</param>
public sealed record RecheckResult(CatalogueDocument Catalogue, CatalogueDiff Diff, string CataloguePath, string ReportPath);

/// <summary>
/// Re-crawls every source, checks every listed item, diffs against the last catalogue and compares with local
/// downloads. Interrupted runs resume from <c>catalogue/pending</c>: the crawl result and each check are saved as they finish.
/// </summary>
public sealed class RecheckRunner(RecheckOptions options, IDiscoveryLog? log = null)
{
    private string Dir => Path.Combine(options.Root, "catalogue");
    private string PendingDir => Path.Combine(Dir, "pending");
    private string CurrentPath => Path.Combine(Dir, "catalogue.json");

    /// <summary>Default crawl options for a root.</summary>
    public static CrawlOptions DefaultCrawl(string root) => new()
    {
        SnapshotDirectory = root,
        VersionIndexPath = Path.Combine(root, "version-index.json"),
    };

    /// <summary>Runs the recheck.</summary>
    public async Task<RecheckResult> RunAsync(IProgress<RecheckProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(PendingDir);
        var crawlPath = Path.Combine(PendingDir, "crawl.json");
        var checksPath = Path.Combine(PendingDir, "checks.jsonl");
        using var cache = new Cache.CacheStore(Cache.CacheStore.DefaultPath(options.Root));
        using var http = PoliteHttp.CreateClient(options.Concurrency);
        using var api = new LauncherApiClient(http);

        CatalogueDocument? doc = options.Resume ? await CatalogueDocument.LoadAsync(crawlPath, cancellationToken).ConfigureAwait(false) : null;
        if (doc is null)
        {
            File.Delete(checksPath);
            progress?.Report(new RecheckProgress("crawl", 0, 1));
            var baseCrawl = options.Crawl ?? DefaultCrawl(options.Root);
            var crawl = baseCrawl.Cache is not null ? baseCrawl : new CrawlOptions
            {
                Sources = baseCrawl.Sources,
                Channels = baseCrawl.Channels,
                Platforms = baseCrawl.Platforms,
                HistoricalResourceFiles = baseCrawl.HistoricalResourceFiles,
                HistoricalCategories = baseCrawl.HistoricalCategories,
                UseCommunityArchive = baseCrawl.UseCommunityArchive,
                UseWayback = baseCrawl.UseWayback,
                NewsLanguages = baseCrawl.NewsLanguages,
                Languages = baseCrawl.Languages,
                SnapshotDirectory = baseCrawl.SnapshotDirectory,
                VersionIndexPath = baseCrawl.VersionIndexPath,
                Cache = cache,
            };
            doc = await new CatalogueCrawler(api, crawl, log).CrawlAsync(DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture), cancellationToken).ConfigureAwait(false);
            await doc.SaveAsync(crawlPath, cancellationToken).ConfigureAwait(false);
            progress?.Report(new RecheckProgress("crawl", 1, 1));
        }
        else log?.Info($"resuming run {doc.RunId} ({doc.Items.Count} items)");

        var byKey = doc.Items.ToDictionary(i => i.Key, StringComparer.Ordinal);
        if (File.Exists(checksPath))
        {
            foreach (var line in await File.ReadAllLinesAsync(checksPath, cancellationToken).ConfigureAwait(false))
            {
                var tab = line.IndexOf('\t');
                if (tab <= 0) continue;
                try
                {
                    if (byKey.TryGetValue(line[..tab], out var item))
                        item.Check = JsonSerializer.Deserialize<ItemCheck>(line[(tab + 1)..], CatalogueDocument.JsonOptions);
                }
                catch (JsonException)
                {
                    // a torn last line from an interrupted run: that item is simply checked again
                }
            }
        }

        if (!options.SkipRemoteCheck)
        {
            var todo = doc.Items.Where(i => i.Kind != ItemKind.ApiSnapshot && (i.Check is null || i.Check.At < doc.CrawledAt)).ToList();
            var done = 0;
            var writeLock = new SemaphoreSlim(1, 1);
            await using var writer = new StreamWriter(checksPath, append: true, new UTF8Encoding(false));
            var checker = new CatalogueChecker(http, options.Concurrency);
            await checker.CheckAllAsync(todo, async item =>
            {
                await writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    await writer.WriteLineAsync(item.Key + "\t" + JsonSerializer.Serialize(item.Check, CatalogueDocument.JsonOptions)).ConfigureAwait(false);
                    if (++done % 200 == 0) await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
                finally { writeLock.Release(); }
                if (done % 50 == 0 || done == todo.Count) progress?.Report(new RecheckProgress("check", done, todo.Count));
            }, cancellationToken).ConfigureAwait(false);
            await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        var n = 0;
        foreach (var item in doc.Items)
        {
            item.Local = await CatalogueLocal.StateOfAsync(options.Root, item, options.HashLocal, cancellationToken).ConfigureAwait(false);
            if (++n % 1000 == 0) progress?.Report(new RecheckProgress("local", n, doc.Items.Count));
        }

        var previous = await CatalogueDocument.LoadAsync(CurrentPath, cancellationToken).ConfigureAwait(false);
        if (previous is not null)
        {
            // A run limited to some sources keeps the other sources' items (and their last check) from the previous catalogue.
            var crawled = doc.Items.Select(i => i.Source).Concat((options.Crawl ?? DefaultCrawl(options.Root)).Sources).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var carried = previous.Items.Where(i => !crawled.Contains(i.Source)).ToList();
            foreach (var item in carried) item.Local = await CatalogueLocal.StateOfAsync(options.Root, item, options.HashLocal, cancellationToken).ConfigureAwait(false);
            doc.Items.AddRange(carried);
            doc.Sources.AddRange(previous.Sources.Where(s => !crawled.Contains(s.Source) && doc.Sources.All(d => d.Source != s.Source)));
        }
        doc.Complete = !options.SkipRemoteCheck;
        doc.Summarise();
        var diff = CatalogueDiff.Compare(previous, doc);
        if (previous is not null)
        {
            var history = Path.Combine(Dir, "history");
            Directory.CreateDirectory(history);
            File.Move(CurrentPath, Path.Combine(history, $"catalogue-{previous.RunId}.json"), overwrite: true);
        }
        await doc.SaveAsync(CurrentPath, cancellationToken).ConfigureAwait(false);
        cache.SaveCatalogue(doc);
        var versionPath = (options.Crawl ?? DefaultCrawl(options.Root)).VersionIndexPath;
        await cache.ImportVersionIndexJsonIfNewerAsync(versionPath, cancellationToken).ConfigureAwait(false);
        var report = Path.Combine(Dir, $"report-{doc.RunId}.md");
        var text = CatalogueReport.Build(doc, diff, previous);
        await File.WriteAllTextAsync(report, text, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(Dir, "report.md"), text, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
        Directory.Delete(PendingDir, recursive: true);
        progress?.Report(new RecheckProgress("report", 1, 1));
        return new RecheckResult(doc, diff, CurrentPath, report);
    }
}

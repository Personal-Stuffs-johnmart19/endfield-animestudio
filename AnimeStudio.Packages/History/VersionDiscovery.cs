using System.Globalization;
using System.Text.Json;
using System.Web;
using AnimeStudio.Packages.Api;

namespace AnimeStudio.Packages.History;

/// <summary>Progress messages from discovery.</summary>
public interface IDiscoveryLog
{
    /// <summary>Reports one line.</summary>
    void Info(string message);
}

/// <summary>
/// Builds the version history from public sources only: the live launcher API (including patch offers for older
/// versions), the public community archive of past API responses, and archive.org snapshots of the API. It
/// never guesses CDN paths: every URL comes from an API response.
/// </summary>
public sealed class VersionDiscovery(LauncherApiClient api, IDiscoveryLog? log = null)
{
    /// <summary>Source tag for live API responses.</summary>
    public const string LiveSource = "live-api";
    /// <summary>Source tag for the community response archive.</summary>
    public const string ArchiveSource = "community-archive";
    /// <summary>Source tag for archive.org snapshots.</summary>
    public const string WaybackSource = "wayback";

    /// <summary>Raw-file root of the public archive of launcher API responses (daydreamer-json/ak-endfield-api-archive, archive branch).</summary>
    public static string CommunityArchiveRoot { get; set; } =
        "https://raw.githubusercontent.com/daydreamer-json/ak-endfield-api-archive/archive/output/akEndfield/launcher/game/";

    /// <summary>
    /// Queries the live API for the latest package of each channel, then asks for a patch from every version
    /// already known for that channel (the launcher's own update request), oldest last.
    /// </summary>
    public async Task<int> AddLiveAsync(VersionIndex index, IEnumerable<ChannelProfile> channels, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(index);
        var added = 0;
        foreach (var ch in channels)
        {
            var now = DateTimeOffset.UtcNow;
            GameLatestResponse latest;
            try
            {
                latest = await api.GetLatestGameAsync(ch, null, cancellationToken).ConfigureAwait(false);
            }
            catch (LauncherApiException ex)
            {
                log?.Info($"{ch.Key}: live get_latest failed: {ex.Message}");
                continue;
            }
            if (VersionIndexEntry.FromFull(ch.Key, latest, now, LiveSource) is { } full) { index.Upsert(full); added++; }
            if (VersionIndexEntry.FromPrePatch(ch.Key, latest, now, LiveSource) is { } pre) { index.Upsert(pre); added++; log?.Info($"{ch.Key}: pre-download {pre.Label}"); }
            log?.Info($"{ch.Key}: live latest {latest.Version}");

            var tried = new HashSet<string>(StringComparer.Ordinal) { latest.Version };
            var queue = new Queue<string>(index.VersionsOf(ch.Key).Where(v => VersionComparer.Instance.Compare(v, latest.Version) < 0));
            while (queue.Count > 0)
            {
                var from = queue.Dequeue();
                if (!tried.Add(from)) continue;
                GameLatestResponse rsp;
                try
                {
                    rsp = await api.GetLatestGameAsync(ch, from, cancellationToken).ConfigureAwait(false);
                }
                catch (LauncherApiException ex)
                {
                    log?.Info($"{ch.Key}: live get_latest version={from} failed: {ex.Message}");
                    continue;
                }
                if (VersionIndexEntry.FromPatch(ch.Key, rsp, DateTimeOffset.UtcNow, LiveSource) is { } patch)
                {
                    index.Upsert(patch);
                    added++;
                    log?.Info($"{ch.Key}: live patch {patch.Label} ({patch.Parts.Count} parts)");
                }
                else log?.Info($"{ch.Key}: no patch offered from {from}");
            }
        }
        index.SourceRuns.Add(new SourceRun { Source = LiveSource, At = DateTimeOffset.UtcNow, Result = $"{added} observations" });
        return added;
    }

    /// <summary>Imports a community archive file (<c>all.json</c> or <c>all_patch.json</c>) already downloaded.</summary>
    public static int ImportArchiveRecords(VersionIndex index, ChannelProfile channel, string json)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(channel);
        using var doc = JsonDocument.Parse(json);
        var added = 0;
        foreach (var rec in doc.RootElement.EnumerateArray())
        {
            if (!rec.TryGetProperty("rsp", out var rspEl) || rspEl.ValueKind != JsonValueKind.Object) continue;
            var seen = rec.TryGetProperty("updatedAt", out var u) && DateTimeOffset.TryParse(u.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
                ? t : DateTimeOffset.MinValue;
            var rsp = rspEl.Deserialize<GameLatestResponse>(ApiJson.Options);
            if (rsp is null) continue;
            if (string.IsNullOrEmpty(rsp.RequestVersion) && rec.TryGetProperty("req", out var req) && req.TryGetProperty("version", out var rv))
                rsp.RequestVersion = rv.GetString() ?? "";
            if (VersionIndexEntry.FromFull(channel.Key, rsp, seen, ArchiveSource) is { } full) { index.Upsert(full); added++; }
            if (VersionIndexEntry.FromPatch(channel.Key, rsp, seen, ArchiveSource) is { } patch) { index.Upsert(patch); added++; }
            if (VersionIndexEntry.FromPrePatch(channel.Key, rsp, seen, ArchiveSource) is { } pre) { index.Upsert(pre); added++; }
        }
        return added;
    }

    /// <summary>Downloads and imports the community archive for each channel.</summary>
    public async Task<int> AddCommunityArchiveAsync(VersionIndex index, IEnumerable<ChannelProfile> channels, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(index);
        var added = 0;
        foreach (var ch in channels)
        {
            foreach (var file in new[] { "all.json", "all_patch.json" })
            {
                var uri = new Uri(CommunityArchiveRoot + ch.ArchiveDirectory + "/" + file);
                try
                {
                    var json = await api.GetStringAsync(uri, cancellationToken).ConfigureAwait(false);
                    var n = ImportArchiveRecords(index, ch, json);
                    added += n;
                    log?.Info($"{ch.Key}: community archive {file}: {n} observations");
                }
                catch (Exception ex) when (ex is LauncherApiException or JsonException)
                {
                    log?.Info($"{ch.Key}: community archive {file} unavailable: {ex.Message}");
                }
            }
        }
        index.SourceRuns.Add(new SourceRun { Source = ArchiveSource, At = DateTimeOffset.UtcNow, Result = $"{added} observations" });
        return added;
    }

    /// <summary>
    /// Imports archive.org snapshots of <c>get_latest</c>. Each snapshot is mapped to a channel by the
    /// appcode and sub_channel in its original query string.
    /// </summary>
    public async Task<int> AddWaybackAsync(VersionIndex index, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(index);
        var added = 0;
        var result = "ok";
        foreach (var host in new[] { "launcher.gryphline.com", "launcher.hypergryph.com" })
        {
            var cdx = new Uri($"https://web.archive.org/cdx/search/cdx?url={host}/api/game/get_latest*&output=json&fl=timestamp,original,statuscode&filter=statuscode:200&collapse=digest&limit=500");
            List<string[]> rows;
            try
            {
                var text = await api.GetStringAsync(cdx, cancellationToken).ConfigureAwait(false);
                rows = ParseCdx(text);
            }
            catch (Exception ex) when (ex is LauncherApiException or JsonException)
            {
                log?.Info($"wayback {host}: unavailable ({ex.Message})");
                result = "unavailable for " + host;
                continue;
            }
            log?.Info($"wayback {host}: {rows.Count} snapshots");
            foreach (var row in rows)
            {
                var channel = MatchChannel(row[1]);
                if (channel is null) continue;
                var seen = DateTimeOffset.ParseExact(row[0], "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
                try
                {
                    var body = await api.GetStringAsync(new Uri($"https://web.archive.org/web/{row[0]}id_/{row[1]}"), cancellationToken).ConfigureAwait(false);
                    var rsp = JsonSerializer.Deserialize<GameLatestResponse>(body, ApiJson.Options);
                    if (rsp is null) continue;
                    if (VersionIndexEntry.FromFull(channel.Key, rsp, seen, WaybackSource) is { } full) { index.Upsert(full); added++; }
                    if (VersionIndexEntry.FromPatch(channel.Key, rsp, seen, WaybackSource) is { } patch) { index.Upsert(patch); added++; }
                }
                catch (Exception ex) when (ex is LauncherApiException or JsonException)
                {
                    log?.Info($"wayback snapshot {row[0]} skipped: {ex.Message}");
                }
            }
        }
        index.SourceRuns.Add(new SourceRun { Source = WaybackSource, At = DateTimeOffset.UtcNow, Result = $"{added} observations; {result}" });
        return added;
    }

    /// <summary>Parses the archive.org CDX JSON table (first row is the header).</summary>
    public static List<string[]> ParseCdx(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (string.IsNullOrWhiteSpace(json)) return [];
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.EnumerateArray().Skip(1)
            .Select(r => r.EnumerateArray().Select(c => c.GetString() ?? "").ToArray())
            .Where(r => r.Length >= 2).ToList();
    }

    /// <summary>Maps a get_latest URL to a known channel by appcode and sub_channel.</summary>
    public static ChannelProfile? MatchChannel(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        var q = url.IndexOf('?');
        if (q < 0) return null;
        var query = HttpUtility.ParseQueryString(url[(q + 1)..]);
        var app = query["appcode"];
        var sub = query["sub_channel"] ?? query["channel"];
        return KnownChannels.All.FirstOrDefault(c => c.GameAppCode == app && c.SubChannel.ToString(CultureInfo.InvariantCulture) == sub);
    }
}

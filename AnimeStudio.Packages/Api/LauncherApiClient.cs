using System.Globalization;
using System.Net;
using System.Text.Json;
using AnimeStudio.Packages.Http;

namespace AnimeStudio.Packages.Api;

/// <summary>Raised when the launcher API or CDN returns an unexpected status.</summary>
public sealed class LauncherApiException(string message, HttpStatusCode? status = null) : Exception(message)
{
    /// <summary>HTTP status, when one was received.</summary>
    public HttpStatusCode? Status { get; } = status;
}

/// <summary>Result of a HEAD probe.</summary>
/// <param name="Url">Probed URL.</param>
/// <param name="Status">HTTP status, or null when the request failed.</param>
/// <param name="ContentLength">Content-Length, when present.</param>
/// <param name="ETag">ETag without quotes (the CDN uses the MD5 for simple uploads).</param>
/// <param name="AcceptRanges">True when the server advertises byte ranges.</param>
/// <param name="Error">Network error text, when the request failed.</param>
public sealed record HeadResult(string Url, HttpStatusCode? Status, long? ContentLength, string? ETag, bool AcceptRanges, string? Error)
{
    /// <summary>True for a 2xx answer.</summary>
    public bool Ok => Status is { } s && (int)s is >= 200 and < 300;
}

/// <summary>
/// Client for the public launcher endpoints. Metadata requests are serialised (one at a time) with a minimum
/// spacing so that exploring does not hammer the API or CDN.
/// </summary>
public sealed class LauncherApiClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsClient;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly TimeSpan _spacing;
    private DateTimeOffset _last = DateTimeOffset.MinValue;

    /// <summary>Creates a client. Pass an <see cref="HttpClient"/> to share connections, or null to create one.</summary>
    public LauncherApiClient(HttpClient? http = null, TimeSpan? requestSpacing = null)
    {
        _http = http ?? PoliteHttp.CreateClient(4);
        _ownsClient = http is null;
        _spacing = requestSpacing ?? TimeSpan.FromMilliseconds(750);
    }

    /// <summary>Builds the <c>get_latest</c> URL. <paramref name="fromVersion"/> asks for a patch from that version.</summary>
    public static Uri BuildGameLatestUri(ChannelProfile channel, string? fromVersion)
    {
        ArgumentNullException.ThrowIfNull(channel);
        var query = new List<KeyValuePair<string, string>>
        {
            new("appcode", channel.GameAppCode),
            new("launcher_appcode", channel.LauncherAppCode),
            new("channel", channel.Channel.ToString(CultureInfo.InvariantCulture)),
            new("sub_channel", channel.SubChannel.ToString(CultureInfo.InvariantCulture)),
            new("launcher_sub_channel", channel.LauncherSubChannel.ToString(CultureInfo.InvariantCulture)),
        };
        if (!string.IsNullOrWhiteSpace(fromVersion)) query.Add(new("version", fromVersion));
        return new Uri(channel.ApiBase, "game/get_latest?" + Encode(query));
    }

    /// <summary>Builds the <c>get_latest_resources</c> URL.</summary>
    public static Uri BuildResourcesUri(ChannelProfile channel, string platform, string version, string randomSuffix)
    {
        ArgumentNullException.ThrowIfNull(channel);
        var query = new List<KeyValuePair<string, string>>
        {
            new("appcode", channel.GameAppCode),
            new("game_version", UrlTools.MajorMinor(version)),
            new("version", version),
            new("platform", platform),
            new("rand_str", randomSuffix),
        };
        return new Uri(channel.ApiBase, "game/get_latest_resources?" + Encode(query));
    }

    private static string Encode(IEnumerable<KeyValuePair<string, string>> pairs) =>
        string.Join('&', pairs.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));

    /// <summary>Latest full package, plus a patch when <paramref name="fromVersion"/> is an older served version.</summary>
    public async Task<GameLatestResponse> GetLatestGameAsync(ChannelProfile channel, string? fromVersion = null, CancellationToken cancellationToken = default)
    {
        var json = await GetStringAsync(BuildGameLatestUri(channel, fromVersion), cancellationToken).ConfigureAwait(false);
        return JsonSerializer.Deserialize<GameLatestResponse>(json, ApiJson.Options)
               ?? throw new LauncherApiException("get_latest returned an empty body");
    }

    /// <summary>Raw JSON of <c>get_latest</c>, for recording.</summary>
    public Task<string> GetLatestGameRawAsync(ChannelProfile channel, string? fromVersion = null, CancellationToken cancellationToken = default) =>
        GetStringAsync(BuildGameLatestUri(channel, fromVersion), cancellationToken);

    /// <summary>Raw JSON of <c>get_latest_resources</c>, for recording.</summary>
    public Task<string> GetLatestResourcesRawAsync(ChannelProfile channel, string platform, GameLatestResponse latest, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(latest);
        var filePath = latest.Package?.FilePath ?? throw new LauncherApiException("Latest response has no package file_path");
        var suffix = UrlTools.VersionFolderSuffix(filePath, latest.Version)
                     ?? throw new LauncherApiException("Could not find the version folder suffix in file_path");
        return GetStringAsync(BuildResourcesUri(channel, platform, latest.Version, suffix), cancellationToken);
    }

    /// <summary>Resource bundle roots for a platform of the given package.</summary>
    public async Task<GameResourcesResponse> GetLatestResourcesAsync(ChannelProfile channel, string platform, GameLatestResponse latest, CancellationToken cancellationToken = default)
    {
        var json = await GetLatestResourcesRawAsync(channel, platform, latest, cancellationToken).ConfigureAwait(false);
        return JsonSerializer.Deserialize<GameResourcesResponse>(json, ApiJson.Options)
               ?? throw new LauncherApiException("get_latest_resources returned an empty body");
    }

    /// <summary>GET a small text document (API JSON).</summary>
    public async Task<string> GetStringAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        var bytes = await GetBytesAsync(uri, null, cancellationToken).ConfigureAwait(false);
        return System.Text.Encoding.UTF8.GetString(bytes);
    }

    /// <summary>GET a small binary document (manifest) and optionally check its MD5.</summary>
    public async Task<byte[]> GetBytesAsync(Uri uri, string? expectedMd5, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await SpaceAsync(cancellationToken).ConfigureAwait(false);
            using var response = await PoliteHttp.SendAsync(_http, () => new HttpRequestMessage(HttpMethod.Get, uri),
                HttpCompletionOption.ResponseContentRead, 6, TimeSpan.FromSeconds(60), cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new LauncherApiException($"GET {UrlTools.WithoutQuery(uri.ToString())} returned {(int)response.StatusCode}", response.StatusCode);
            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(expectedMd5))
            {
                var actual = Hashing.Md5Hex(bytes);
                if (!actual.Equals(expectedMd5, StringComparison.OrdinalIgnoreCase))
                    throw new LauncherApiException($"MD5 mismatch for {UrlTools.WithoutQuery(uri.ToString())}: expected {expectedMd5}, got {actual}");
            }
            return bytes;
        }
        finally
        {
            _last = DateTimeOffset.UtcNow;
            _gate.Release();
        }
    }

    /// <summary>POST a small JSON body to a public endpoint and return the JSON text.</summary>
    public async Task<string> PostJsonAsync(Uri uri, string json, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await SpaceAsync(cancellationToken).ConfigureAwait(false);
            using var response = await PoliteHttp.SendAsync(_http, () => new HttpRequestMessage(HttpMethod.Post, uri)
            {
                Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
            }, HttpCompletionOption.ResponseContentRead, 6, TimeSpan.FromSeconds(60), cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new LauncherApiException($"POST {uri.AbsolutePath} returned {(int)response.StatusCode}", response.StatusCode);
            return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _last = DateTimeOffset.UtcNow;
            _gate.Release();
        }
    }

    /// <summary>HEAD probe used to verify availability without downloading.</summary>
    public async Task<HeadResult> HeadAsync(string url, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(url);
        try
        {
            using var response = await PoliteHttp.SendAsync(_http, () => new HttpRequestMessage(HttpMethod.Head, url),
                HttpCompletionOption.ResponseHeadersRead, 4, TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
            var etag = response.Headers.ETag?.Tag.Trim('"');
            var ranges = response.Headers.AcceptRanges.Contains("bytes");
            return new HeadResult(UrlTools.WithoutQuery(url), response.StatusCode, response.Content.Headers.ContentLength, etag, ranges, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return new HeadResult(UrlTools.WithoutQuery(url), null, null, null, false, ex.Message);
        }
    }

    private async Task SpaceAsync(CancellationToken cancellationToken)
    {
        var wait = _last + _spacing - DateTimeOffset.UtcNow;
        if (wait > TimeSpan.Zero) await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _gate.Dispose();
        if (_ownsClient) _http.Dispose();
    }
}

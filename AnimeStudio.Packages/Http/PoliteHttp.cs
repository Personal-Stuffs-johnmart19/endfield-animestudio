using System.Net;
using System.Net.Http.Headers;

namespace AnimeStudio.Packages.Http;

/// <summary>Creates HTTP clients and sends requests with backoff on 429, 5xx and transient network errors.</summary>
public static class PoliteHttp
{
    /// <summary>Generic product token. It names the tool only and carries no user data.</summary>
    public const string UserAgent = "AnimeStudio-Packages/1.0 (+public package listing tool)";

    /// <summary>Creates a client with the tool User-Agent, automatic decompression and no cookies.</summary>
    public static HttpClient CreateClient(int maxConnectionsPerServer = 16)
    {
        var handler = new SocketsHttpHandler
        {
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            MaxConnectionsPerServer = Math.Max(1, maxConnectionsPerServer),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(20),
        };
        var client = new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        return client;
    }

    /// <summary>
    /// Creates a client tuned for raw binary file/range downloads: no automatic decompression (so
    /// <c>Accept-Encoding</c> never interferes with byte ranges or <c>Content-Length</c>) and pooled connections.
    /// </summary>
    public static HttpClient CreateDownloadClient(int maxConnectionsPerServer = 16)
    {
        var handler = new SocketsHttpHandler
        {
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.None,
            MaxConnectionsPerServer = Math.Max(4, maxConnectionsPerServer),
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
            ConnectTimeout = TimeSpan.FromSeconds(20),
            EnableMultipleHttp2Connections = true,
        };
        var client = new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        return client;
    }

    /// <summary>True for responses worth retrying.</summary>
    public static bool IsTransient(HttpStatusCode code) =>
        code == HttpStatusCode.TooManyRequests || code == HttpStatusCode.RequestTimeout || (int)code >= 500;

    /// <summary>Delay before attempt <paramref name="attempt"/> (1-based), honouring Retry-After.</summary>
    public static TimeSpan BackoffDelay(int attempt, RetryConditionHeaderValue? retryAfter, TimeSpan? maxDelay = null)
    {
        var cap = maxDelay ?? TimeSpan.FromSeconds(60);
        if (retryAfter?.Delta is { } delta) return delta < cap ? delta : cap;
        if (retryAfter?.Date is { } date)
        {
            var wait = date - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero) return wait < cap ? wait : cap;
        }
        var baseMs = Math.Min(cap.TotalMilliseconds, 500 * Math.Pow(2, Math.Min(attempt - 1, 10)));
        var jitter = Random.Shared.NextDouble() * 0.25 * baseMs;
        return TimeSpan.FromMilliseconds(Math.Min(cap.TotalMilliseconds, baseMs + jitter));
    }

    /// <summary>
    /// Sends a request built by <paramref name="factory"/>, retrying transient failures.
    /// The returned response has a success or non-transient status; the caller disposes it.
    /// </summary>
    public static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        Func<HttpRequestMessage> factory,
        HttpCompletionOption completion,
        int maxAttempts,
        TimeSpan perAttemptTimeout,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(factory);
        for (var attempt = 1; ; attempt++)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(perAttemptTimeout);
            HttpResponseMessage? response = null;
            try
            {
                using var request = factory();
                response = await client.SendAsync(request, completion, timeout.Token).ConfigureAwait(false);
                if (!IsTransient(response.StatusCode) || attempt >= maxAttempts) return response;
                var delay = BackoffDelay(attempt, response.Headers.RetryAfter);
                response.Dispose();
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested && attempt < maxAttempts &&
                                       (ex is HttpRequestException or IOException or TaskCanceledException))
            {
                response?.Dispose();
                await Task.Delay(BackoffDelay(attempt, null), cancellationToken).ConfigureAwait(false);
            }
        }
    }
}

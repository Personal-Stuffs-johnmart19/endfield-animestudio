using System.Buffers;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using AnimeStudio.Packages.Http;
using Microsoft.Win32.SafeHandles;

namespace AnimeStudio.Packages.Download;

/// <summary>
/// Parallel, resumable downloader. Large files are split into HTTP range chunks; all chunks of all files share
/// one concurrency limit. Partial data lives in <c>*.part</c> with a <c>*.part.json</c> chunk map, so an
/// interrupted or cancelled job resumes where it stopped. Files are verified by MD5 before being moved into place.
/// </summary>
public sealed class DownloadEngine : IDisposable
{
    private const int BufferBytes = 1 << 18; // 256 KiB
    private readonly DownloadOptions _options;
    private readonly HttpClient _http;
    private readonly bool _ownsClient;
    private readonly SemaphoreSlim _connections;
    private long _doneBytes;
    private long _totalBytes;
    private int _filesDone;
    private int _filesFailed;
    private int _filesTotal;
    private volatile string _stage = "";

    private sealed class RangeNotSupportedException() : Exception("Server returned 200 OK instead of 206 Partial Content");

    /// <summary>Creates an engine.</summary>
    public DownloadEngine(DownloadOptions? options = null, HttpClient? http = null)
    {
        _options = options ?? new DownloadOptions();
        if (_options.MaxConcurrency < 1) throw new ArgumentOutOfRangeException(nameof(options), "MaxConcurrency must be at least 1.");
        if (_options.ChunkSize < 64 * 1024) throw new ArgumentOutOfRangeException(nameof(options), "ChunkSize must be at least 64 KiB.");
        _http = http ?? PoliteHttp.CreateDownloadClient(_options.MaxConcurrency);
        _ownsClient = http is null;
        _connections = new SemaphoreSlim(_options.MaxConcurrency, _options.MaxConcurrency);
    }

    /// <summary>Pause switch for this engine.</summary>
    public PauseGate Pause { get; } = new();

    /// <summary>
    /// Checks protected folders and free space for a job without downloading anything.
    /// Returns the bytes still to download per drive root.
    /// </summary>
    public Dictionary<string, long> Preflight(IReadOnlyList<DownloadRequest> requests)
    {
        ArgumentNullException.ThrowIfNull(requests);
        var perDrive = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var normalizedRoots = _options.ProtectedRoots
            .Select(r => Path.GetFullPath(r).TrimEnd(Path.DirectorySeparatorChar))
            .ToArray();
        foreach (var r in requests)
        {
            var full = Path.GetFullPath(r.DestinationPath);
            foreach (var root in normalizedRoots)
            {
                var prefix = root + Path.DirectorySeparatorChar;
                if (full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
                    throw new ProtectedPathException($"Refusing to write inside protected folder {root}: {full}");
            }
            var remaining = RemainingBytes(r, full);
            var drive = Path.GetPathRoot(full) ?? full;
            perDrive[drive] = perDrive.GetValueOrDefault(drive) + remaining;
        }
        foreach (var (drive, need) in perDrive)
        {
            var free = new DriveInfo(drive).AvailableFreeSpace;
            if (free - need < _options.MinFreeBytes)
                throw new InsufficientDiskSpaceException(
                    $"Not enough space on {drive}: {Format.Bytes(free)} free, {Format.Bytes(need)} needed, and {Format.Bytes(_options.MinFreeBytes)} must stay free.");
        }
        return perDrive;
    }

    private static long RemainingBytes(DownloadRequest r, string full)
    {
        var size = r.ExpectedSize ?? 0;
        if (File.Exists(full) && new FileInfo(full).Length == size) return 0;
        var part = full + ".part";
        if (!File.Exists(part)) return size;
        var state = ChunkState.TryLoad(part + ".json");
        if (state is null || state.Size != size) return size;
        return Math.Max(0, size - state.CompletedBytes());
    }

    /// <summary>Runs a job. Throws on preflight failure; per-file failures are reported in the results.</summary>
    public async Task<IReadOnlyList<DownloadResult>> RunAsync(IReadOnlyList<DownloadRequest> requests, IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requests);
        if (!_options.SkipPreflight) Preflight(requests);
        _doneBytes = 0;
        _filesDone = 0;
        _filesFailed = 0;
        _filesTotal = requests.Count;
        _totalBytes = requests.Sum(r => r.ExpectedSize ?? 0);

        using var reporterCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var reporter = progress is null ? Task.CompletedTask : ReportLoopAsync(progress, reporterCts.Token);
        var results = new DownloadResult[requests.Count];
        try
        {
            // File-level parallelism matches the connection limit; chunk-level work shares the same semaphore.
            await Parallel.ForEachAsync(Enumerable.Range(0, requests.Count),
                new ParallelOptions { MaxDegreeOfParallelism = _options.MaxConcurrency, CancellationToken = CancellationToken.None },
                async (i, _) =>
                {
                    results[i] = await DownloadOneAsync(requests[i], cancellationToken).ConfigureAwait(false);
                    Interlocked.Increment(ref _filesDone);
                    if (results[i].Outcome == DownloadOutcome.Failed) Interlocked.Increment(ref _filesFailed);
                }).ConfigureAwait(false);
        }
        finally
        {
            await reporterCts.CancelAsync().ConfigureAwait(false);
            try { await reporter.ConfigureAwait(false); } catch (OperationCanceledException) { }
            progress?.Report(Snapshot(0));
        }
        return results;
    }

    private DownloadProgress Snapshot(double speed) =>
        new(Interlocked.Read(ref _totalBytes), Interlocked.Read(ref _doneBytes), _filesTotal, _filesDone, _filesFailed, speed, Pause.IsPaused, _stage);

    private async Task ReportLoopAsync(IProgress<DownloadProgress> progress, CancellationToken token)
    {
        var sw = Stopwatch.StartNew();
        long lastBytes = Interlocked.Read(ref _doneBytes);
        var lastTime = sw.Elapsed;
        double speed = 0;
        while (!token.IsCancellationRequested)
        {
            await Task.Delay(250, token).ConfigureAwait(false);
            var now = sw.Elapsed;
            var bytes = Interlocked.Read(ref _doneBytes);
            var dt = Math.Max(0.001, (now - lastTime).TotalSeconds);
            var inst = Math.Max(0, (bytes - lastBytes) / dt);
            speed = speed == 0 ? inst : speed * 0.75 + inst * 0.25;
            lastBytes = bytes;
            lastTime = now;
            progress.Report(Snapshot(Math.Max(0, speed)));
        }
    }

    private async Task<DownloadResult> DownloadOneAsync(DownloadRequest request, CancellationToken ct)
    {
        var final = Path.GetFullPath(request.DestinationPath);
        var part = final + ".part";
        var statePath = part + ".json";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(final)!);
            ct.ThrowIfCancellationRequested();

            if (File.Exists(final) && (request.ExpectedSize is null || new FileInfo(final).Length == request.ExpectedSize))
            {
                _stage = "checking " + request.Name;
                var existing = await VerifyAsync(final, request, countProgress: false, ct).ConfigureAwait(false);
                if (existing.ok)
                {
                    Interlocked.Add(ref _doneBytes, new FileInfo(final).Length);
                    return new DownloadResult(request, DownloadOutcome.AlreadyPresent, existing.md5, null);
                }
            }

            var size = request.ExpectedSize;
            var ranges = true;
            if (size is null)
            {
                _stage = "probing " + request.Name;
                (size, ranges) = await ProbeAsync(request.Url, ct).ConfigureAwait(false);
                if (size is { } s) Interlocked.Add(ref _totalBytes, s);
            }

            string? inlineMd5 = null;
            if (size is null || !ranges || size <= _options.ChunkSize)
            {
                inlineMd5 = await DownloadWholeAsync(request, part, statePath, size, ct).ConfigureAwait(false);
            }
            else
            {
                try
                {
                    await DownloadChunkedAsync(request, part, statePath, size.Value, ct).ConfigureAwait(false);
                }
                catch (RangeNotSupportedException)
                {
                    // Server ignored Range header (returned 200 OK): fall back cleanly to single-stream download.
                    File.Delete(statePath);
                    inlineMd5 = await DownloadWholeAsync(request, part, statePath, size, ct).ConfigureAwait(false);
                }
            }

            bool ok;
            string? md5;
            if (inlineMd5 is not null)
            {
                md5 = inlineMd5;
                ok = (!_options.VerifyMd5 || string.IsNullOrEmpty(request.ExpectedMd5) || string.Equals(inlineMd5, request.ExpectedMd5, StringComparison.OrdinalIgnoreCase))
                     && (request.ExpectedSize is null || new FileInfo(part).Length == request.ExpectedSize);
            }
            else
            {
                _stage = "verifying " + request.Name;
                (ok, md5) = await VerifyAsync(part, request, countProgress: false, ct).ConfigureAwait(false);
            }

            if (!ok)
            {
                File.Delete(part);
                File.Delete(statePath);
                return new DownloadResult(request, DownloadOutcome.Failed, md5, $"MD5 mismatch: expected {request.ExpectedMd5}, got {md5}; partial data discarded");
            }
            File.Move(part, final, overwrite: true);
            File.Delete(statePath);
            return new DownloadResult(request, DownloadOutcome.Completed, md5, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return new DownloadResult(request, DownloadOutcome.Canceled, null, "cancelled; partial data kept for resume");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or TaskCanceledException)
        {
            return new DownloadResult(request, DownloadOutcome.Failed, null, ex.Message);
        }
    }

    private async Task<(bool ok, string? md5)> VerifyAsync(string path, DownloadRequest request, bool countProgress, CancellationToken ct)
    {
        if (request.ExpectedSize is { } size && new FileInfo(path).Length != size) return (false, null);
        if (!_options.VerifyMd5 || string.IsNullOrEmpty(request.ExpectedMd5)) return (true, null);
        var md5 = await Hashing.Md5HexAsync(path, countProgress ? new Progress<long>(n => Interlocked.Add(ref _doneBytes, n)) : null, ct).ConfigureAwait(false);
        return (string.Equals(md5, request.ExpectedMd5, StringComparison.OrdinalIgnoreCase), md5);
    }

    private async Task<(long? size, bool ranges)> ProbeAsync(string url, CancellationToken ct)
    {
        await _connections.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var rsp = await PoliteHttp.SendAsync(_http, () => new HttpRequestMessage(HttpMethod.Head, url),
                HttpCompletionOption.ResponseHeadersRead, _options.MaxAttempts, TimeSpan.FromSeconds(60), ct).ConfigureAwait(false);
            if (!rsp.IsSuccessStatusCode) throw new HttpRequestException($"HEAD {UrlTools.WithoutQuery(url)} returned {(int)rsp.StatusCode}", null, rsp.StatusCode);
            return (rsp.Content.Headers.ContentLength, rsp.Headers.AcceptRanges.Contains("bytes"));
        }
        finally { _connections.Release(); }
    }

    private async Task<string?> DownloadWholeAsync(DownloadRequest request, string part, string statePath, long? size, CancellationToken ct)
    {
        File.Delete(statePath);
        var computeMd5 = _options.VerifyMd5 && !string.IsNullOrEmpty(request.ExpectedMd5);
        var buffer = ArrayPool<byte>.Shared.Rent(BufferBytes);
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                long written = 0;
                await _connections.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    await Pause.WaitAsync(ct).ConfigureAwait(false);
                    _stage = "downloading " + request.Name;
                    using var rsp = await PoliteHttp.SendAsync(_http, () => new HttpRequestMessage(HttpMethod.Get, request.Url),
                        HttpCompletionOption.ResponseHeadersRead, _options.MaxAttempts, _options.ChunkTimeout, ct).ConfigureAwait(false);
                    if (!rsp.IsSuccessStatusCode) throw new HttpRequestException($"GET {UrlTools.WithoutQuery(request.Url)} returned {(int)rsp.StatusCode}", null, rsp.StatusCode);
                    await using var src = await rsp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                    var fsBuffer = size is > 0 and < BufferBytes ? (int)Math.Max(4096, size.Value) : BufferBytes;
                    await using var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.Read, fsBuffer, FileOptions.Asynchronous);
                    using var md5 = computeMd5 ? IncrementalHash.CreateHash(HashAlgorithmName.MD5) : null;
                    int read;
                    while ((read = await ReadWithStallTimeoutAsync(src, buffer, ct).ConfigureAwait(false)) > 0)
                    {
                        await Pause.WaitAsync(ct).ConfigureAwait(false);
                        md5?.AppendData(buffer, 0, read);
                        await dst.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                        written += read;
                        Interlocked.Add(ref _doneBytes, read);
                    }
                    if (size is { } s && written != s) throw new IOException($"Short read: {written} of {s} bytes");
                    return md5 is not null ? Convert.ToHexString(md5.GetHashAndReset()).ToLowerInvariant() : null;
                }
                catch (Exception ex) when (attempt < _options.MaxAttempts && !ct.IsCancellationRequested && IsRetryable(ex))
                {
                    Interlocked.Add(ref _doneBytes, -written);
                    await Task.Delay(PoliteHttp.BackoffDelay(attempt, null), ct).ConfigureAwait(false);
                }
                catch
                {
                    Interlocked.Add(ref _doneBytes, -written);
                    throw;
                }
                finally { _connections.Release(); }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private async Task DownloadChunkedAsync(DownloadRequest request, string part, string statePath, long size, CancellationToken ct)
    {
        var state = ChunkState.TryLoad(statePath);
        if (state is null || state.Size != size || state.ChunkSize != _options.ChunkSize || state.Url != UrlTools.WithoutQuery(request.Url) || !File.Exists(part))
        {
            state = ChunkState.Create(UrlTools.WithoutQuery(request.Url), size, _options.ChunkSize);
            File.Delete(part);
        }
        var alreadyDone = state.CompletedBytes();
        Interlocked.Add(ref _doneBytes, alreadyDone);

        using var handle = File.OpenHandle(part, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, FileOptions.Asynchronous);
        if (RandomAccess.GetLength(handle) != size)
        {
            // Marking the .part file sparse on Windows NTFS avoids synchronous zero-fill stalls when parallel chunks write to high offsets.
            TrySetSparseWindows(handle);
            RandomAccess.SetLength(handle, size);
        }
        state.Save(statePath);
        var stateLock = new object();
        _stage = "downloading " + request.Name;

        var pending = Enumerable.Range(0, state.Done.Length).Where(i => !state.Done[i]).ToList();
        try
        {
            await Parallel.ForEachAsync(pending, new ParallelOptions { MaxDegreeOfParallelism = _options.MaxConcurrency, CancellationToken = ct },
                async (index, token) =>
                {
                    var start = index * state.ChunkSize;
                    var end = Math.Min(size, start + state.ChunkSize) - 1;
                    await DownloadRangeAsync(request.Url, handle, start, end, token).ConfigureAwait(false);
                    lock (stateLock)
                    {
                        state.Done[index] = true;
                        state.Save(statePath);
                    }
                }).ConfigureAwait(false);
        }
        catch (RangeNotSupportedException)
        {
            Interlocked.Add(ref _doneBytes, -alreadyDone);
            throw;
        }
    }

    private async Task DownloadRangeAsync(string url, SafeFileHandle handle, long start, long end, CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(BufferBytes);
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                long written = 0;
                await _connections.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    await Pause.WaitAsync(ct).ConfigureAwait(false);
                    using var rsp = await PoliteHttp.SendAsync(_http, () =>
                    {
                        var req = new HttpRequestMessage(HttpMethod.Get, url);
                        req.Headers.Range = new RangeHeaderValue(start, end);
                        return req;
                    }, HttpCompletionOption.ResponseHeadersRead, _options.MaxAttempts, _options.ChunkTimeout, ct).ConfigureAwait(false);
                    if (rsp.StatusCode == HttpStatusCode.OK)
                        throw new RangeNotSupportedException();
                    if (rsp.StatusCode != HttpStatusCode.PartialContent)
                        throw new HttpRequestException($"Range request for {UrlTools.WithoutQuery(url)} returned {(int)rsp.StatusCode}", null, rsp.StatusCode);
                    var cr = rsp.Content.Headers.ContentRange;
                    if (cr is null || cr.From != start || cr.To != end) throw new IOException("Server returned a different byte range than requested.");
                    await using var src = await rsp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                    var offset = start;
                    int read;
                    while ((read = await ReadWithStallTimeoutAsync(src, buffer, ct).ConfigureAwait(false)) > 0)
                    {
                        await Pause.WaitAsync(ct).ConfigureAwait(false);
                        if (offset + read > end + 1) throw new IOException("Server sent more data than requested.");
                        await RandomAccess.WriteAsync(handle, buffer.AsMemory(0, read), offset, ct).ConfigureAwait(false);
                        offset += read;
                        written += read;
                        Interlocked.Add(ref _doneBytes, read);
                    }
                    if (offset != end + 1) throw new IOException($"Short range: got {offset - start} of {end - start + 1} bytes");
                    return;
                }
                catch (Exception ex) when (attempt < _options.MaxAttempts && !ct.IsCancellationRequested && IsRetryable(ex))
                {
                    Interlocked.Add(ref _doneBytes, -written);
                    await Task.Delay(PoliteHttp.BackoffDelay(attempt, null), ct).ConfigureAwait(false);
                }
                catch
                {
                    Interlocked.Add(ref _doneBytes, -written);
                    throw;
                }
                finally { _connections.Release(); }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private async Task<int> ReadWithStallTimeoutAsync(Stream src, byte[] buffer, CancellationToken ct)
    {
        if (_options.ReadStallTimeout <= TimeSpan.Zero)
            return await src.ReadAsync(buffer, ct).ConfigureAwait(false);
        using var stallCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stallCts.CancelAfter(_options.ReadStallTimeout);
        try
        {
            return await src.ReadAsync(buffer, stallCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new IOException($"Download stalled (no data received for {_options.ReadStallTimeout.TotalSeconds:0}s)");
        }
    }

    private static void TrySetSparseWindows(SafeFileHandle handle)
    {
        if (!OperatingSystem.IsWindows()) return;
        const uint FsctlSetSparse = 0x000900C4;
        _ = NativeMethods.DeviceIoControl(handle, FsctlSetSparse, nint.Zero, 0, nint.Zero, 0, out _, nint.Zero);
    }

    private static class NativeMethods
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool DeviceIoControl(
            SafeFileHandle hDevice,
            uint dwIoControlCode,
            nint lpInBuffer,
            uint nInBufferSize,
            nint lpOutBuffer,
            uint nOutBufferSize,
            out uint lpBytesReturned,
            nint lpOverlapped);
    }

    private static bool IsRetryable(Exception ex) => ex switch
    {
        HttpRequestException h => h.StatusCode is null || PoliteHttp.IsTransient(h.StatusCode.Value),
        IOException => true,
        TaskCanceledException => true,
        _ => false,
    };

    /// <inheritdoc />
    public void Dispose()
    {
        _connections.Dispose();
        if (_ownsClient) _http.Dispose();
    }

    /// <summary>Persisted chunk map for resume.</summary>
    internal sealed class ChunkState
    {
        [JsonPropertyName("url")] public string Url { get; set; } = "";
        [JsonPropertyName("size")] public long Size { get; set; }
        [JsonPropertyName("chunk_size")] public long ChunkSize { get; set; }
        [JsonPropertyName("done")] public bool[] Done { get; set; } = [];

        public static ChunkState Create(string url, long size, long chunkSize) =>
            new() { Url = url, Size = size, ChunkSize = chunkSize, Done = new bool[(int)((size + chunkSize - 1) / chunkSize)] };

        public long CompletedBytes()
        {
            long total = 0;
            for (var i = 0; i < Done.Length; i++)
                if (Done[i]) total += Math.Min(ChunkSize, Size - i * ChunkSize);
            return total;
        }

        public static ChunkState? TryLoad(string path)
        {
            try
            {
                return File.Exists(path) ? JsonSerializer.Deserialize<ChunkState>(File.ReadAllText(path)) : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        public void Save(string path)
        {
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this));
            File.Move(tmp, path, overwrite: true);
        }
    }
}

/// <summary>Formatting helpers.</summary>
public static class Format
{
    /// <summary>Human readable byte count (binary units, invariant culture).</summary>
    public static string Bytes(long bytes)
    {
        string[] units = ["B", "KiB", "MiB", "GiB", "TiB"];
        double v = bytes;
        var u = 0;
        while (Math.Abs(v) >= 1024 && u < units.Length - 1) { v /= 1024; u++; }
        return v.ToString(u == 0 ? "0" : "0.00", System.Globalization.CultureInfo.InvariantCulture) + " " + units[u];
    }

    /// <summary>Human readable duration for ETA display.</summary>
    public static string Duration(TimeSpan span)
    {
        if (span < TimeSpan.Zero) return "--:--";
        if (span.TotalHours >= 1) return $"{(int)span.TotalHours}h {span.Minutes:D2}m {span.Seconds:D2}s";
        if (span.TotalMinutes >= 1) return $"{span.Minutes}m {span.Seconds:D2}s";
        return $"{Math.Max(0, span.Seconds)}s";
    }
}

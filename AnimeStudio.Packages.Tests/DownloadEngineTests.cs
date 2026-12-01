using System.Net;
using System.Net.Http.Headers;
using AnimeStudio.Packages.Download;

namespace AnimeStudio.Packages.Tests;

/// <summary>Exercises the engine against an in-memory handler (no network).</summary>
public class DownloadEngineTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "efpkg-dl-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        GC.SuppressFinalize(this);
    }

    private sealed class FakeCdn(byte[] data, int failFirstRanges = 0) : HttpMessageHandler
    {
        private int _fails = failFirstRanges;
        public int Requests;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Requests);
            if (Interlocked.Decrement(ref _fails) >= 0) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            var range = request.Headers.Range?.Ranges.Single();
            if (request.Method == HttpMethod.Head)
            {
                var head = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) };
                head.Content.Headers.ContentLength = data.Length;
                head.Headers.AcceptRanges.Add("bytes");
                return Task.FromResult(head);
            }
            if (range is null) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) });
            var from = range.From!.Value;
            var to = range.To!.Value;
            var slice = data.AsSpan((int)from, (int)(to - from + 1)).ToArray();
            var rsp = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(slice) };
            rsp.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, to, data.Length);
            return Task.FromResult(rsp);
        }
    }

    private static byte[] Data(int size)
    {
        var d = new byte[size];
        new Random(7).NextBytes(d);
        return d;
    }

    private DownloadOptions Options => new() { ChunkSize = 64 * 1024, MaxConcurrency = 4, MinFreeBytes = 0, MaxAttempts = 4 };

    [Fact]
    public async Task ChunkedDownloadVerifiesMd5AndRetriesTransientErrors()
    {
        var data = Data(300_000);
        var md5 = Hashing.Md5Hex(data);
        var cdn = new FakeCdn(data, failFirstRanges: 2);
        using var http = new HttpClient(cdn);
        using var engine = new DownloadEngine(Options, http);
        var target = Path.Combine(_dir, "a.bin");
        var results = await engine.RunAsync([new DownloadRequest("https://cdn.example/a.bin", target, data.Length, md5)]);
        Assert.Equal(DownloadOutcome.Completed, results[0].Outcome);
        Assert.Equal(data, await File.ReadAllBytesAsync(target));
        Assert.False(File.Exists(target + ".part"));
        Assert.False(File.Exists(target + ".part.json"));

        // second run finds the verified file
        var again = await engine.RunAsync([new DownloadRequest("https://cdn.example/a.bin", target, data.Length, md5)]);
        Assert.Equal(DownloadOutcome.AlreadyPresent, again[0].Outcome);
    }

    [Fact]
    public async Task Md5MismatchFailsAndDiscardsPartialData()
    {
        var data = Data(100_000);
        using var http = new HttpClient(new FakeCdn(data));
        using var engine = new DownloadEngine(Options, http);
        var target = Path.Combine(_dir, "b.bin");
        var results = await engine.RunAsync([new DownloadRequest("https://cdn.example/b.bin", target, data.Length, new string('0', 32))]);
        Assert.Equal(DownloadOutcome.Failed, results[0].Outcome);
        Assert.False(File.Exists(target));
        Assert.False(File.Exists(target + ".part"));
    }

    [Fact]
    public async Task ResumesFromChunkMap()
    {
        var data = Data(256 * 1024);
        var target = Path.Combine(_dir, "c.bin");
        Directory.CreateDirectory(_dir);
        // simulate an interrupted run: first two chunks written and recorded
        var part = target + ".part";
        var partial = new byte[data.Length];
        Array.Copy(data, partial, 128 * 1024);
        await File.WriteAllBytesAsync(part, partial);
        var state = DownloadEngine.ChunkState.Create("https://cdn.example/c.bin", data.Length, 64 * 1024);
        state.Done[0] = state.Done[1] = true;
        state.Save(part + ".json");

        var cdn = new FakeCdn(data);
        using var http = new HttpClient(cdn);
        using var engine = new DownloadEngine(Options, http);
        var results = await engine.RunAsync([new DownloadRequest("https://cdn.example/c.bin", target, data.Length, Hashing.Md5Hex(data))]);
        Assert.Equal(DownloadOutcome.Completed, results[0].Outcome);
        Assert.Equal(2, cdn.Requests);
        Assert.Equal(data, await File.ReadAllBytesAsync(target));
    }

    [Fact]
    public async Task CancelKeepsPartialDataAndPauseGateBlocks()
    {
        var gate = new PauseGate();
        gate.Pause();
        using var cts = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gate.WaitAsync(cts.Token));
        gate.Resume();
        await gate.WaitAsync(CancellationToken.None);

        var data = Data(200_000);
        using var http = new HttpClient(new FakeCdn(data));
        using var engine = new DownloadEngine(Options, http);
        engine.Pause.Pause();
        using var cancel = new CancellationTokenSource(200);
        var target = Path.Combine(_dir, "d.bin");
        var results = await engine.RunAsync([new DownloadRequest("https://cdn.example/d.bin", target, data.Length, null)], null, cancel.Token);
        Assert.Equal(DownloadOutcome.Canceled, results[0].Outcome);
        Assert.True(File.Exists(target + ".part.json"));
    }

    [Fact]
    public void PreflightRefusesProtectedFoldersAndLowSpace()
    {
        using var http = new HttpClient(new FakeCdn([]));
        var guarded = new DownloadEngine(new DownloadOptions { ProtectedRoots = [_dir], MinFreeBytes = 0 }, http);
        Assert.Throws<ProtectedPathException>(() => guarded.Preflight([new DownloadRequest("https://x/y", Path.Combine(_dir, "sub", "f"), 1, null)]));
        var greedy = new DownloadEngine(new DownloadOptions { MinFreeBytes = long.MaxValue / 2 }, http);
        Assert.Throws<InsufficientDiskSpaceException>(() => greedy.Preflight([new DownloadRequest("https://x/y", Path.Combine(_dir, "f"), 1, null)]));
        guarded.Dispose();
        greedy.Dispose();
    }

    [Fact]
    public async Task UnknownSizeUsesWholeDownload()
    {
        var data = Data(1000);
        using var http = new HttpClient(new FakeCdn(data));
        using var engine = new DownloadEngine(Options, http);
        var target = Path.Combine(_dir, "e.bin");
        var results = await engine.RunAsync([new DownloadRequest("https://cdn.example/e.bin", target, null, null)]);
        Assert.Equal(DownloadOutcome.Completed, results[0].Outcome);
        Assert.Equal(1000, new FileInfo(target).Length);
    }

    private sealed class NoRangeCdn(byte[] data) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) });
    }

    [Fact]
    public async Task ChunkedFallsBackToWholeWhenServerReturns200Ok()
    {
        var data = Data(200_000);
        var md5 = Hashing.Md5Hex(data);
        using var http = new HttpClient(new NoRangeCdn(data));
        using var engine = new DownloadEngine(Options, http);
        var target = Path.Combine(_dir, "fallback.bin");
        var results = await engine.RunAsync([new DownloadRequest("https://cdn.example/fallback.bin", target, data.Length, md5)]);
        Assert.Equal(DownloadOutcome.Completed, results[0].Outcome);
        Assert.Equal(md5, results[0].Md5);
        Assert.Equal(data, await File.ReadAllBytesAsync(target));
    }

    private sealed class StallingStream(TimeSpan stall) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => 1024;
        public override long Position { get; set; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(stall, cancellationToken);
            return 0;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class StallOnceCdn(byte[] data) : HttpMessageHandler
    {
        private int _calls;
        public int Calls => _calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _calls) == 1)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new StallingStream(TimeSpan.FromSeconds(10))) });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) });
        }
    }

    [Fact]
    public async Task StalledStreamTimesOutAndRetries()
    {
        var data = Data(4096);
        var md5 = Hashing.Md5Hex(data);
        var cdn = new StallOnceCdn(data);
        using var http = new HttpClient(cdn);
        var opts = new DownloadOptions { ChunkSize = 64 * 1024, MaxConcurrency = 2, MinFreeBytes = 0, MaxAttempts = 3, ReadStallTimeout = TimeSpan.FromMilliseconds(200) };
        using var engine = new DownloadEngine(opts, http);
        var target = Path.Combine(_dir, "stall.bin");
        var results = await engine.RunAsync([new DownloadRequest("https://cdn.example/stall.bin", target, data.Length, md5)]);
        Assert.Equal(DownloadOutcome.Completed, results[0].Outcome);
        Assert.Equal(md5, results[0].Md5);
        Assert.Equal(2, cdn.Calls);
    }
}

using System.Text.Json;
using AnimeStudio.Packages.Api;
using AnimeStudio.Packages.Catalogue;
using AnimeStudio.Packages.History;
using AnimeStudio.Packages.Install;
using AnimeStudio.Packages.Manifests;

namespace AnimeStudio.Packages.Tests;

public class InstallAndContentTests : IDisposable
{
    private readonly string _game = Path.Combine(Path.GetTempPath(), "efpkg-game-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_game)) Directory.Delete(_game, recursive: true);
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void NamesVfsCategories()
    {
        Assert.Equal("voice-japanese", VfsCategories.Name(103));
        Assert.Equal("lipsync-korean", VfsCategories.Name(108));
        Assert.Equal(VfsGroup.Voice, VfsCategories.Group(101));
        Assert.Equal("English", VfsCategories.Language(106));
        Assert.Equal("type-999", VfsCategories.Name(999));
        Assert.Equal("untyped", VfsCategories.Of(new FileEntry("VFS/A/B.chk", 1, "")));
    }

    [Fact]
    public void ResourceIndexKeepsType()
    {
        var files = ManifestParser.ParseResourceIndexJson("{\"files\":[{\"name\":\"VFS/E1E7D7CE/X.chk\",\"size\":5,\"md5\":\"m\",\"type\":101}]}");
        Assert.Equal(101, files[0].Type);
        Assert.Equal("voice-chinese", files[0].Category);
    }

    [Fact]
    public async Task ComparesInstallByCategoryWithoutWriting()
    {
        var persistent = Path.Combine(_game, "Endfield_Data", "Persistent", "VFS", "A1");
        var streaming = Path.Combine(_game, "Endfield_Data", "StreamingAssets", "VFS", "B2");
        Directory.CreateDirectory(persistent);
        Directory.CreateDirectory(streaming);
        await File.WriteAllBytesAsync(Path.Combine(persistent, "a.chk"), new byte[10]);
        await File.WriteAllBytesAsync(Path.Combine(streaming, "b.chk"), new byte[4]);
        var overridden = Path.Combine(_game, "Endfield_Data", "Persistent", "VFS", "B2");
        Directory.CreateDirectory(overridden);
        await File.WriteAllBytesAsync(Path.Combine(overridden, "b.chk"), new byte[3]);
        var before = Directory.GetFiles(_game, "*", SearchOption.AllDirectories).Length;

        FileEntry[] server =
        [
            new("VFS/A1/a.chk", 10, "", 101),
            new("VFS/B2/b.chk", 4, "", 12),
            new("VFS/C3/c.chk", 7, "", 103),
        ];
        var report = await InstallScanner.CompareResourcesAsync(_game, server, hash: false);
        Assert.Equal(InstallFileState.Present, report.Files[0].State);
        Assert.Equal(InstallFileState.Different, report.Files[1].State);
        Assert.Equal(Path.Combine(overridden, "b.chk"), report.Files[1].LocalPath);
        Assert.Equal(InstallFileState.Missing, report.Files[2].State);
        var jp = Assert.Single(report.Categories, c => c.Category == "voice-japanese");
        Assert.Equal(7, jp.MissingBytes);
        Assert.Equal(2, report.Gaps.Count());
        Assert.Equal(before, Directory.GetFiles(_game, "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public void CategorisesGameFiles()
    {
        Assert.Equal("game-files/vfs", InstallScanner.CategoryOfGameFile(new FileEntry("Endfield_Data/StreamingAssets/VFS/A/B.chk", 1, "")));
        Assert.Equal("game-files/root", InstallScanner.CategoryOfGameFile(new FileEntry("Endfield.exe", 1, "")));
        Assert.Equal("game-files/CefView", InstallScanner.CategoryOfGameFile(new FileEntry("CefView/x.dll", 1, "")));
    }

    [Fact]
    public void ExtractsNewsTextAndDateRanges()
    {
        var text = CatalogueCrawler.StripHtml("<p>Event Duration<br>2026/11/24 11:00 - 2026/12/15 03:59 (UTC-7)</p><p>Rates &amp; rules</p>");
        Assert.Contains("Rates & rules", text, StringComparison.Ordinal);
        var ranges = CatalogueCrawler.FindDateRanges(text).ToList();
        Assert.Single(ranges);
        Assert.StartsWith("2026/11/24 11:00 - 2026/12/15 03:59", ranges[0], StringComparison.Ordinal);
    }

    [Fact]
    public void ReadsPredownloadWhenServed()
    {
        const string json = "{\"version\":\"1.7.2\",\"pkg\":null,\"patch\":null,\"pre_patch\":{\"version\":\"1.8.0\",\"package_size\":\"5\",\"total_size\":\"9\",\"patches\":[{\"url\":\"https://cdn.example/p/x.zip.001\",\"md5\":\"aa\",\"package_size\":\"5\"}]}}";
        var rsp = JsonSerializer.Deserialize<GameLatestResponse>(json, ApiJson.Options)!;
        var e = VersionIndexEntry.FromPrePatch("global", rsp, DateTimeOffset.UnixEpoch, "live-api")!;
        Assert.Equal(PackageKind.Predownload, e.Kind);
        Assert.Equal("1.8.0", e.Version);
        Assert.Equal("1.7.2", e.FromVersion);
        Assert.Null(VersionIndexEntry.FromPrePatch("global", new GameLatestResponse(), DateTimeOffset.UnixEpoch, "x"));
    }

    private sealed class FixedBytesHandler(byte[] body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
    }

    [Fact]
    public async Task InstallApplierCopiesVerifiedFilesBacksUpOverwrittenAndUpdatesIndex()
    {
        var streaming = Path.Combine(_game, "Endfield_Data", "StreamingAssets");
        var persistent = Path.Combine(_game, "Endfield_Data", "Persistent");
        Directory.CreateDirectory(streaming);
        Directory.CreateDirectory(persistent);
        await File.WriteAllBytesAsync(Path.Combine(persistent, "index_main.json"), [1, 2, 3]);
        await File.WriteAllTextAsync(Path.Combine(_game, "config.txt"), "old-config");

        var staging = Path.Combine(_game + "-staging");
        try
        {
            Directory.CreateDirectory(staging);
            var stagedVfs = Path.Combine(staging, "new.chk");
            var stagedCfg = Path.Combine(staging, "config.txt");
            await File.WriteAllBytesAsync(stagedVfs, [10, 20, 30, 40]);
            await File.WriteAllTextAsync(stagedCfg, "new-config");

            var vfsEntry = new FileEntry("VFS/42A8FCA6/new.chk", 4, "", 18);
            var cfgEntry = new FileEntry("config.txt", 10, "");
            var items = new[]
            {
                InstallApplier.ForResourceGap(_game, new Download.DownloadRequest("https://cdn/new.chk", stagedVfs, 4, null), vfsEntry),
                InstallApplier.ForGameFileGap(_game, new Download.DownloadRequest("https://cdn/config.txt", stagedCfg, 10, null), cfgEntry),
            };
            var encodedIndex = Crypto.ManifestCodecs.EncodeResourceIndex(System.Text.Encoding.UTF8.GetBytes("{\"files\":[],\"version\":\"12190603-5\"}"));
            var bundle = new ResourceBundle { Name = "main", Version = "12190603-5", Path = "https://cdn.example/res/main" };
            var idxUpd = InstallApplier.ForResourceIndex(_game, bundle);

            using var http = new HttpClient(new FixedBytesHandler(encodedIndex));
            using var api = new LauncherApiClient(http, TimeSpan.Zero);
            var res = await InstallApplier.ApplyAsync(_game, staging, items, [idxUpd], api, checkGameRunning: false);

            Assert.Equal(2, res.Applied);
            Assert.Equal(2, res.BackedUp); // config.txt + old index_main.json
            Assert.Equal(1, res.IndexesUpdated);
            Assert.NotNull(res.BackupDirectory);
            Assert.Equal([10, 20, 30, 40], await File.ReadAllBytesAsync(Path.Combine(persistent, "VFS", "42A8FCA6", "new.chk")));
            Assert.Equal("new-config", await File.ReadAllTextAsync(Path.Combine(_game, "config.txt")));
            Assert.Equal("old-config", await File.ReadAllTextAsync(Path.Combine(res.BackupDirectory!, "config.txt")));
            Assert.Equal(encodedIndex, await File.ReadAllBytesAsync(Path.Combine(persistent, "index_main.json")));
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
    }

    [Fact]
    public async Task RejectsApplyTargetsFromDifferentScanBeforeTouchingEitherInstall()
    {
        Directory.CreateDirectory(Path.Combine(_game, "Endfield_Data", "StreamingAssets"));
        using var other = new TempDirectory();
        using var staging = new TempDirectory();
        Directory.CreateDirectory(Path.Combine(other.Root, "Endfield_Data", "StreamingAssets"));
        var source = Path.Combine(staging.Root, "config.txt");
        await File.WriteAllTextAsync(source, "new");
        var entry = new FileEntry("config.txt", 3, Hashing.Md5Hex("new"u8));
        var item = InstallApplier.ForGameFileGap(other.Root, new Download.DownloadRequest("https://cdn.example/config.txt", source, 3, entry.Md5), entry);

        await Assert.ThrowsAsync<InvalidDataException>(() => InstallApplier.ApplyAsync(_game, staging.Root, [item], checkGameRunning: false));

        Assert.False(File.Exists(item.TargetPath));
        Assert.False(File.Exists(Path.Combine(_game, entry.Path)));
    }

    [Fact]
    public async Task RejectsSameSizeCorruptedSourceBeforeApplyingAnyFiles()
    {
        Directory.CreateDirectory(Path.Combine(_game, "Endfield_Data", "StreamingAssets"));
        using var staging = new TempDirectory();
        var first = MakeApplyItem(staging.Root, "first.txt", "new"u8.ToArray(), "new"u8.ToArray());
        var corrupted = MakeApplyItem(staging.Root, "corrupt.txt", "bad"u8.ToArray(), "new"u8.ToArray());
        await File.WriteAllTextAsync(first.TargetPath, "old");

        await Assert.ThrowsAsync<InvalidDataException>(() => InstallApplier.ApplyAsync(_game, staging.Root, [first, corrupted], checkGameRunning: false));

        Assert.Equal("old", await File.ReadAllTextAsync(first.TargetPath));
        Assert.False(File.Exists(corrupted.TargetPath));
    }

    [Fact]
    public async Task RefusesFreshIndexWhenItsUnselectedRequiredFileIsMissing()
    {
        Directory.CreateDirectory(Path.Combine(_game, "Endfield_Data", "StreamingAssets"));
        using var staging = new TempDirectory();
        var item = MakeApplyItem(staging.Root, "Endfield_Data/Persistent/VFS/selected.chk", [1], [1]);
        var original = EncodeIndex(("VFS/previous.chk", [3]));
        var candidate = EncodeIndex(("VFS/selected.chk", [1]), ("VFS/unselected.chk", [2]));
        var update = InstallApplier.ForResourceIndex(_game, new ResourceBundle { Name = "main", Path = "https://cdn.example/main" });
        Directory.CreateDirectory(Path.GetDirectoryName(update.TargetPath)!);
        await File.WriteAllBytesAsync(update.TargetPath, original);
        using var http = new HttpClient(new FixedBytesHandler(candidate));
        using var api = new LauncherApiClient(http, TimeSpan.Zero);

        var failure = await Assert.ThrowsAsync<InvalidDataException>(() =>
            InstallApplier.ApplyAsync(_game, staging.Root, [item], [update], api, checkGameRunning: false));

        Assert.Contains("VFS/unselected.chk", failure.Message, StringComparison.Ordinal);
        Assert.Equal(original, await File.ReadAllBytesAsync(update.TargetPath));
        Assert.False(File.Exists(item.TargetPath));
    }

    [Fact]
    public async Task RetainedIndexAllowsAppendAndRejectsConflictingReplacement()
    {
        var streaming = Path.Combine(_game, "Endfield_Data", "StreamingAssets");
        Directory.CreateDirectory(Path.Combine(streaming, "VFS"));
        using var staging = new TempDirectory();
        var existing = Path.Combine(streaming, "VFS", "original.chk");
        await File.WriteAllBytesAsync(existing, [1]);
        await File.WriteAllBytesAsync(Path.Combine(streaming, "index_main.json"), EncodeIndex(("VFS/original.chk", [1])));
        var append = MakeApplyItem(staging.Root, "Endfield_Data/Persistent/VFS/append.chk", [3], [3]);
        var replacement = MakeApplyItem(staging.Root, "Endfield_Data/Persistent/VFS/original.chk", [2], [2]);

        var installed = await InstallApplier.ApplyAsync(_game, staging.Root, [append], checkGameRunning: false);
        Assert.Equal(1, installed.Applied);
        Assert.Equal([3], await File.ReadAllBytesAsync(append.TargetPath));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            InstallApplier.ApplyAsync(_game, staging.Root, [replacement], checkGameRunning: false));
        Assert.False(File.Exists(replacement.TargetPath));
        Assert.Equal([1], await File.ReadAllBytesAsync(existing));
    }

    [Fact]
    public async Task CancellationDuringCommitRestoresOverwrittenFiles()
    {
        Directory.CreateDirectory(Path.Combine(_game, "Endfield_Data", "StreamingAssets"));
        using var staging = new TempDirectory();
        using var cancel = new CancellationTokenSource();
        var first = MakeApplyItem(staging.Root, "first.txt", "new"u8.ToArray(), "new"u8.ToArray());
        var second = MakeApplyItem(staging.Root, "second.txt", "new"u8.ToArray(), "new"u8.ToArray());
        await File.WriteAllTextAsync(first.TargetPath, "old");
        var progress = new InlineProgress(p =>
        {
            if (p.Done == 1) cancel.Cancel();
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            InstallApplier.ApplyAsync(_game, staging.Root, [first, second], checkGameRunning: false, progress: progress, cancellationToken: cancel.Token));

        Assert.Equal("old", await File.ReadAllTextAsync(first.TargetPath));
        Assert.False(File.Exists(second.TargetPath));
    }

    private InstallApplyItem MakeApplyItem(string staging, string relative, byte[] file, byte[] expected)
    {
        var source = Path.Combine(staging, Path.GetFileName(relative));
        File.WriteAllBytes(source, file);
        var entry = new FileEntry(relative, expected.Length, Hashing.Md5Hex(expected));
        return InstallApplier.ForGameFileGap(_game, new Download.DownloadRequest("https://cdn.example/file", source, expected.Length, entry.Md5), entry);
    }

    private static byte[] EncodeIndex(params (string Path, byte[] Bytes)[] files) =>
        Crypto.ManifestCodecs.EncodeResourceIndex(JsonSerializer.SerializeToUtf8Bytes(new
        {
            files = files.Select(f => new { name = f.Path, size = f.Bytes.Length, md5 = Hashing.Md5Hex(f.Bytes) }),
        }));

    private sealed class TempDirectory : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("efpkg-install-").FullName;
        public void Dispose() => Directory.Delete(Root, recursive: true);
    }

    private sealed class InlineProgress(Action<InstallApplyProgress> callback) : IProgress<InstallApplyProgress>
    {
        public void Report(InstallApplyProgress value) => callback(value);
    }

}

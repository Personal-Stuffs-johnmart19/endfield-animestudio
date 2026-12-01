using System.Net;
using System.Text;
using AnimeStudio.Packages.Api;
using AnimeStudio.Packages.Cache;
using AnimeStudio.Packages.Catalogue;
using AnimeStudio.Packages.Crypto;
using AnimeStudio.Packages.History;
using AnimeStudio.Packages.Manifests;

namespace AnimeStudio.Packages.Tests;

public class CacheStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "efpkg-cache-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task CatalogueRoundTripFiltersAndUpdatesLocalStateAcrossReopen()
    {
        var dbPath = CacheStore.DefaultPath(_dir);
        var doc = new CatalogueDocument
        {
            RunId = "20261201-010203",
            CrawledAt = DateTimeOffset.UtcNow,
            Complete = true,
            Items =
            [
                new CatalogueItem { Source = CatalogueSources.GameFiles, Path = "global/Windows/1.0/a.dll", Url = "https://cdn/a.dll", Kind = ItemKind.File, Size = 1000, Md5 = "aaa", Local = LocalState.Missing, Check = new ItemCheck { Ok = true, Status = 200, Size = 1000, At = DateTimeOffset.UtcNow } },
                new CatalogueItem { Source = CatalogueSources.GameFiles, Path = "global/Windows/1.0/b.json", Url = "https://cdn/b.json", Kind = ItemKind.File, Size = 500, Md5 = "bbb", Local = LocalState.UpToDate, Check = new ItemCheck { Ok = false, Status = 404, Error = "HTTP 404", At = DateTimeOffset.UtcNow } },
                new CatalogueItem { Source = CatalogueSources.Resources, Path = "global/Windows/table/main/1.0/t.bin", Url = "https://cdn/t.bin", Kind = ItemKind.File, Size = 2000, Md5 = "ccc", Local = LocalState.Partial },
            ],
        };
        doc.Summarise();

        var jsonPath = Path.Combine(_dir, "catalogue", "catalogue.json");
        await doc.SaveAsync(jsonPath);

        using (var store = new CacheStore(dbPath))
        {
            Assert.True(await store.ImportCatalogueJsonIfNewerAsync(jsonPath));
            Assert.False(await store.ImportCatalogueJsonIfNewerAsync(jsonPath));

            var dlls = store.QueryCatalogue(new CatalogueQuery { Extensions = ["dll"] });
            Assert.Equal(1, dlls.TotalMatched);
            Assert.Equal("global/Windows/1.0/a.dll", dlls.Items[0].Path);

            var unavailable = store.QueryCatalogue(new CatalogueQuery { UnavailableOnly = true });
            Assert.Equal(1, unavailable.TotalMatched);
            Assert.Equal("HTTP 404", unavailable.Items[0].Check!.Error);

            var byPrefix = store.QueryCatalogue(new CatalogueQuery { PathPrefix = "resources/global/Windows" });
            Assert.Equal(1, byPrefix.TotalMatched);
            Assert.Equal(2000, byPrefix.TotalMatchedBytes);

            store.UpdateCatalogueLocalStates([(doc.Items[0].Key, LocalState.UpToDate)]);
        }

        // Reopen (simulates relaunch) and verify persisted state
        using (var reopened = new CacheStore(dbPath))
        {
            var upToDate = reopened.QueryCatalogue(new CatalogueQuery { LocalState = LocalState.UpToDate });
            Assert.Equal(2, upToDate.TotalMatched);
            var stats = reopened.GetStats();
            Assert.Equal(3, stats.CatalogueItems);
            Assert.Equal("20261201-010203", stats.CatalogueRunId);
        }
    }

    [Fact]
    public async Task VersionIndexPersistsAndImportsFromJson()
    {
        var dbPath = CacheStore.DefaultPath(_dir);
        var jsonPath = Path.Combine(_dir, "version-index.json");
        var index = new VersionIndex();
        index.Upsert(new VersionIndexEntry
        {
            Channel = "global",
            Kind = PackageKind.Full,
            Version = "1.7.2",
            Platform = "Windows",
            DownloadSize = 123456,
            FilePath = "https://cdn.example/1.7.2",
            Parts = [new PackPart { Url = "https://cdn.example/1.7.2.zip.001", Size = 123456, Md5 = "abc" }],
        });
        await index.SaveAsync(jsonPath);

        using var store = new CacheStore(dbPath);
        Assert.True(await store.ImportVersionIndexJsonIfNewerAsync(jsonPath));
        var loaded = store.LoadVersionIndex();
        Assert.Single(loaded.Entries);
        Assert.Equal("1.7.2", loaded.Entries[0].Version);
    }

    private sealed class CountingHandler(byte[] body) : HttpMessageHandler
    {
        public int Calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
        }
    }

    [Fact]
    public async Task ManifestServiceUsesCacheAndSupportsForceRefresh()
    {
        var plain = """{"path":"Endfield.exe","size":42,"md5":"00000000000000000000000000000001"}""";
        var encrypted = ManifestCodecs.EncryptLauncherManifest(Encoding.UTF8.GetBytes(plain));
        var md5 = Hashing.Md5Hex(encrypted);
        var handler = new CountingHandler(encrypted);

        using var http = new HttpClient(handler);
        using var api = new LauncherApiClient(http, TimeSpan.Zero);
        using var store = new CacheStore(CacheStore.DefaultPath(_dir));
        var svc = new ManifestService(api, store);

        var first = await svc.LoadGameFilesAsync("1.0.0", "https://cdn.example/pkg", md5);
        Assert.Single(first.Files);
        Assert.Equal(1, handler.Calls);

        // Second call hits SQLite cache — zero network calls!
        var second = await svc.LoadGameFilesAsync("1.0.0", "https://cdn.example/pkg", md5);
        Assert.Single(second.Files);
        Assert.Equal("Endfield.exe", second.Files[0].Path);
        Assert.Equal(1, handler.Calls);

        // Force refresh bypasses cache
        var refreshed = await svc.LoadGameFilesAsync("1.0.0", "https://cdn.example/pkg", md5, forceRefresh: true);
        Assert.Single(refreshed.Files);
        Assert.Equal(2, handler.Calls);

        // Install scan round-trip & ClearManifestCache
        store.PutInstallScan("scan1", "[1,2,3]");
        Assert.NotNull(store.TryGetInstallScan("scan1"));
        store.ClearManifestCache();
        Assert.Null(store.TryGetInstallScan("scan1"));
        Assert.Equal(0, store.GetStats().CachedManifests);
    }

    [Fact]
    public async Task ApiSnapshotsStoreQueryAndImportFromDisk()
    {
        var dbPath = CacheStore.DefaultPath(_dir);
        var diskDir = Path.Combine(_dir, CatalogueSources.SkportMap, "map");
        Directory.CreateDirectory(diskDir);
        await File.WriteAllTextAsync(Path.Combine(diskDir, "tree.json"), """{"code":0,"data":{"maps":[]}}""");

        using var store = new CacheStore(dbPath);
        store.PutSnapshot("game-api", "global/get_latest.json", "https://launcher.gryphline.com/api/game/get_latest", Encoding.UTF8.GetBytes("""{"version":"1.7.2"}"""));
        Assert.Equal(1, store.ImportDiskSnapshots(_dir));
        Assert.Equal(0, store.ImportDiskSnapshots(_dir)); // idempotent

        var all = store.ListSnapshots();
        Assert.Equal(2, all.Count);
        Assert.Equal(2, store.GetStats().Snapshots);

        var filtered = store.ListSnapshots(source: "game-api", search: "latest");
        Assert.Single(filtered);
        Assert.Equal("""{"version":"1.7.2"}""", store.GetSnapshotText(filtered[0].Key));

        var mapSnaps = store.ListSnapshots(source: CatalogueSources.SkportMap);
        Assert.Single(mapSnaps);
        Assert.Contains("maps", store.GetSnapshotText(mapSnaps[0].Key)!, StringComparison.Ordinal);
    }
}

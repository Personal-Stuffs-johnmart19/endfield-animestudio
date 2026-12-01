using System.Net;
using System.Text;
using AnimeStudio.Packages.Api;
using AnimeStudio.Packages.Cache;
using AnimeStudio.Packages.Download;
using AnimeStudio.Packages.History;
using AnimeStudio.Packages.Manifests;
using AnimeStudio.Packages.Online;

namespace AnimeStudio.Packages.Tests;

/// <summary>The missing-file lookup and download against an in-memory CDN (no network).</summary>
public class MissingFilesTests : IDisposable
{
    private const string PackagePath = "https://cdn.test/1.7/update/6/6/Windows/1.7.2_abcdef/files";
    private const string ResourcePath = "https://cdn.test/1.7/resource/Windows/main/100-1_xyz/files";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "efpkg-missing-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, byte[]> _served = new(StringComparer.Ordinal);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Serves the resource list for any get_latest_resources query and the bytes of the registered URLs.</summary>
    private sealed class FakeCdn(Dictionary<string, byte[]> files) : HttpMessageHandler
    {
        public List<string> Requested { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            lock (Requested) Requested.Add(url);
            if (url.Contains("/api/game/get_latest_resources?", StringComparison.Ordinal))
            {
                Assert.Contains("version=1.7.2", url, StringComparison.Ordinal);
                Assert.Contains("rand_str=abcdef", url, StringComparison.Ordinal);
                var json = $$"""{"resources":[{"name":"main","version":"100-1","path":"{{ResourcePath}}"}],"res_version":"main_100-1"}""";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
            }
            if (!files.TryGetValue(url, out var data))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            if (request.Method == HttpMethod.Head)
            {
                var head = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) };
                head.Content.Headers.ContentLength = data.Length;
                return Task.FromResult(head);
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) });
        }
    }

    private static byte[] Bytes(int size, int seed)
    {
        var data = new byte[size];
        new Random(seed).NextBytes(data);
        return data;
    }

    /// <summary>A resolver whose manifests come from a prefilled cache and whose version index lists 1.7.2.</summary>
    private async Task<(MissingFilesResolver Resolver, FakeCdn Cdn, HttpClient Http, LauncherApiClient Api, CacheStore Store)> CreateAsync(
        IEnumerable<FileEntry> resourceFiles, IEnumerable<FileEntry> packageFiles)
    {
        Directory.CreateDirectory(_dir);
        var indexPath = Path.Combine(_dir, "version-index.json");
        var index = new VersionIndex();
        index.Upsert(new VersionIndexEntry { Channel = "global", Kind = PackageKind.Full, Version = "1.7.2", FilePath = PackagePath, GameFilesMd5 = "00112233445566778899aabbccddeeff" });
        await index.SaveAsync(indexPath);
        var store = new CacheStore(Path.Combine(_dir, "cache.sqlite"));
        var bundle = new ResourceBundle { Name = "main", Version = "100-1", Path = ResourcePath };
        store.PutManifest($"resource_index|{bundle.IndexUrl}|100-1", new FileManifest(ManifestKind.ResourceIndex, "100-1", ResourcePath, resourceFiles) { Name = "main" });
        store.PutManifest($"game_files|{PackagePath}|00112233445566778899aabbccddeeff", new FileManifest(ManifestKind.GameFiles, "1.7.2", PackagePath, packageFiles), "00112233445566778899aabbccddeeff");
        var cdn = new FakeCdn(_served);
        var http = new HttpClient(cdn);
        var api = new LauncherApiClient(http, TimeSpan.Zero);
        return (new MissingFilesResolver(api, new ManifestService(api, store), indexPath), cdn, http, api, store);
    }

    [Fact]
    public void SourceValidatesKeysAndVersion()
    {
        Assert.Equal(["global", "global-epic", "global-gpg", "cn", "cn-bilibili"], GameSource.Servers);
        Assert.Same(KnownChannels.ChinaBilibili, new GameSource("cn-bilibili", "pc", "1.7.2").Channel);
        Assert.Same(KnownChannels.GlobalEpic, new GameSource("GLOBAL-EPIC", "pc", "1.7.2").Channel);
        var source = new GameSource("CN", "Android", " 1.7.2 ");
        Assert.Equal(("cn", "android", "1.7.2"), (source.Server, source.Platform, source.Version));
        Assert.Same(KnownChannels.ChinaOfficial, source.Channel);
        Assert.Equal("Android", source.ResourcePlatform);
        Assert.False(source.HasPackageFiles);
        Assert.True(new GameSource("global", "pc", "1.7.2").HasPackageFiles);
        Assert.Throws<ArgumentException>(() => new GameSource("jp", "pc", "1.7.2"));
        Assert.Throws<ArgumentException>(() => new GameSource("global", "ios", "1.7.2"));
        Assert.Throws<ArgumentException>(() => new GameSource("global", "pc", "latest"));
        Assert.Equal(Path.Combine(Path.GetFullPath("root"), "global", "pc", "1.7.2"), new GameSource("global", "pc", "1.7.2").CacheFolder("root"));
    }

    [Theory]
    [InlineData("Endfield_Data/StreamingAssets/VFS/AB12CD34/X.chk", "VFS/AB12CD34/X.chk")]
    [InlineData("Endfield_Data/StreamingAssets/Other/file.bin", null)]
    [InlineData("GameAssembly.dll", null)]
    public void InstallPathsMapToTheAssetsFolder(string installPath, string? expected) =>
        Assert.Equal(expected, MissingFilesResolver.AssetsRelative(installPath));

    [Fact]
    public async Task PlanMatchesByPathLayerAndSizeAndDownloadVerifiesMd5()
    {
        var hot = Bytes(70_000, 1);
        var shipped = Bytes(50_000, 2);
        var corrupt = Bytes(30_000, 3);
        var resourceFiles = new[]
        {
            new FileEntry("VFS/AAAA0001/HOT.chk", hot.Length, Hashing.Md5Hex(hot)),
            new FileEntry("VFS/AAAA0001/SIZE.chk", 999, Hashing.Md5Hex(hot)),
            new FileEntry("VFS/AAAA0001/BAD.chk", corrupt.Length, Hashing.Md5Hex(hot)),
        };
        var packageFiles = new[]
        {
            new FileEntry("Endfield_Data/StreamingAssets/VFS/BBBB0002/SHIP.chk", shipped.Length, Hashing.Md5Hex(shipped)),
            new FileEntry("GameAssembly.dll", 10, "ffffffffffffffffffffffffffffffff"),
        };
        _served[ResourcePath + "/VFS/AAAA0001/HOT.chk"] = hot;
        _served[ResourcePath + "/VFS/AAAA0001/BAD.chk"] = corrupt;
        _served[PackagePath + "/Endfield_Data/StreamingAssets/VFS/BBBB0002/SHIP.chk"] = shipped;
        var (resolver, cdn, http, api, store) = await CreateAsync(resourceFiles, packageFiles);
        using (http)
        using (api)
        using (store)
        {
            var cache = Path.Combine(_dir, "missing", "global", "pc", "1.7.2");
            var needed = new[]
            {
                new NeededFile("VFS/AAAA0001/HOT.chk", hot.Length, "Persistent"),
                new NeededFile("VFS/BBBB0002/SHIP.chk", shipped.Length, "StreamingAssets"),
                new NeededFile("VFS/AAAA0001/SIZE.chk", 1234, "Persistent"),
                new NeededFile("VFS/AAAA0001/GONE.chk", 10, "StreamingAssets"),
                new NeededFile("VFS/CCCC0003/NONE.chk", 10, "Persistent"),
                new NeededFile("VFS/AAAA0001/BAD.chk", corrupt.Length, "Persistent"),
            };
            var plan = await resolver.PlanAsync(new GameSource("global", "pc", "1.7.2"), needed, cache);

            Assert.Equal("main_100-1", plan.ResourceVersion);
            Assert.Equal(["VFS/AAAA0001/HOT.chk", "VFS/BBBB0002/SHIP.chk", "VFS/AAAA0001/BAD.chk"], plan.Available.Select(f => f.Needed.Path));
            Assert.Equal(["resources/main", "game_files", "resources/main"], plan.Available.Select(f => f.Origin));
            Assert.Equal(hot.Length + shipped.Length + corrupt.Length, plan.AvailableBytes);
            Assert.Equal(Path.Combine(cache, "VFS", "BBBB0002", "SHIP.chk"), plan.Available[1].Destination);
            Assert.Contains("different build", plan.Unavailable.Single(f => f.Needed.Path.EndsWith("SIZE.chk", StringComparison.Ordinal)).Reason, StringComparison.Ordinal);
            // A block the resource release updates no longer serves its replaced chunks: an older base layer read alone.
            Assert.StartsWith("Replaced: the global · pc · 1.7.2 resource release main_100-1 updates block AAAA0001",
                plan.Unavailable.Single(f => f.Needed.Path.EndsWith("GONE.chk", StringComparison.Ordinal)).Reason, StringComparison.Ordinal);
            Assert.StartsWith("Not listed", plan.Unavailable.Single(f => f.Needed.Path.EndsWith("NONE.chk", StringComparison.Ordinal)).Reason, StringComparison.Ordinal);
            Assert.StartsWith("Missing files: 3 available online", plan.Summary, StringComparison.Ordinal);

            var game = Path.Combine(_dir, "game");
            var result = await MissingFilesResolver.DownloadAsync(plan, [game], http: http);
            Assert.False(result.Complete);
            Assert.Equal(["VFS/AAAA0001/HOT.chk", "VFS/BBBB0002/SHIP.chk"], result.Verified.Select(f => f.Needed.Path));
            Assert.Equal(hot, await File.ReadAllBytesAsync(plan.Available[0].Destination));
            Assert.Equal(shipped, await File.ReadAllBytesAsync(plan.Available[1].Destination));
            Assert.Contains("MD5", result.Failed.Single().Reason, StringComparison.Ordinal);
            Assert.False(File.Exists(plan.Available[2].Destination));
            var receipt = await File.ReadAllTextAsync(Path.Combine(cache, MissingFilesResolver.ReceiptName));
            Assert.Contains("VFS/AAAA0001/HOT.chk", receipt, StringComparison.Ordinal);
            Assert.DoesNotContain("BAD.chk", receipt, StringComparison.Ordinal);
            Assert.False(Directory.Exists(game));
            Assert.Null(await MissingFilesResolver.VerifyAsync(plan.Available[0]));
        }
    }

    [Fact]
    public async Task ReplacedChunksResolveThroughTheReleaseBlockMetadata()
    {
        var metadata = Bytes(4_000, 4);
        var fresh = Bytes(60_000, 5);
        _served[ResourcePath + "/VFS/AAAA0001/AAAA0001.blc"] = metadata;
        _served[ResourcePath + "/VFS/AAAA0001/NEW.chk"] = fresh;
        var (resolver, cdn, http, api, store) = await CreateAsync(
            [new FileEntry("VFS/AAAA0001/AAAA0001.blc", metadata.Length, Hashing.Md5Hex(metadata)), new FileEntry("VFS/AAAA0001/NEW.chk", fresh.Length, Hashing.Md5Hex(fresh))], []);
        using (http)
        using (api)
        using (store)
        {
            var cache = Path.Combine(_dir, "missing", "global", "android", "1.7.2");
            var cachedMetadata = Path.Combine(cache, "VFS", "AAAA0001", "AAAA0001.blc");
            var asked = new List<string>();
            // Stands in for the extractor: the base layer names OLD.chk; with the release's block metadata (staged or
            // cached) the block names NEW.chk instead, which is missing until it is downloaded.
            IReadOnlyCollection<NeededFile> FindMissing(IReadOnlyList<string> layers)
            {
                asked.Add(string.Join("|", layers.Select(Path.GetFileName)));
                var withMetadata = layers.FirstOrDefault(l => File.Exists(Path.Combine(l, "VFS", "AAAA0001", "AAAA0001.blc")));
                if (withMetadata == null)
                    return [new NeededFile("VFS/AAAA0001/OLD.chk", 50, "StreamingAssets")];
                return File.Exists(Path.Combine(cache, "VFS", "AAAA0001", "NEW.chk")) ? [] : [new NeededFile("VFS/AAAA0001/NEW.chk", fresh.Length, "Persistent")];
            }

            var plan = await resolver.ResolveAsync(new GameSource("global", "android", "1.7.2"), FindMissing, cache);
            Assert.Equal(["1.7.2", ".staging|1.7.2"], asked);
            Assert.Empty(plan.Unavailable);
            Assert.Equal(["VFS/AAAA0001/AAAA0001.blc", "VFS/AAAA0001/NEW.chk"], plan.Available.Select(f => f.Entry.Path));
            Assert.Equal(1, plan.MetadataFiles);
            Assert.Contains("block metadata from the resource release", plan.Summary, StringComparison.Ordinal);
            Assert.Contains(plan.Notes, n => n.StartsWith("Block AAAA0001:", StringComparison.Ordinal));
            Assert.True(File.Exists(Path.Combine(MissingFilesResolver.StagingFolder(cache), "VFS", "AAAA0001", "AAAA0001.blc")));
            Assert.False(File.Exists(cachedMetadata), "nothing enters the cache before the download is accepted");

            var result = await MissingFilesResolver.DownloadAsync(plan, [Path.Combine(_dir, "game")], http: http);
            Assert.True(result.Complete);
            Assert.Equal(metadata, await File.ReadAllBytesAsync(cachedMetadata));
            Assert.Equal(fresh, await File.ReadAllBytesAsync(Path.Combine(cache, "VFS", "AAAA0001", "NEW.chk")));
            Assert.Single(cdn.Requested, u => u.EndsWith("AAAA0001.blc", StringComparison.Ordinal));

            Assert.False(Directory.Exists(MissingFilesResolver.StagingFolder(cache)), "staged copies are removed once moved in");

            asked.Clear();
            var again = await resolver.ResolveAsync(new GameSource("global", "android", "1.7.2"), FindMissing, cache);
            Assert.Empty(again.Available);
            Assert.Empty(again.Unavailable);
        }
    }

    [Fact]
    public async Task ReplacedChunksOfAnotherBuildAreNotResolved()
    {
        var metadata = Bytes(4_000, 6);
        _served[ResourcePath + "/VFS/AAAA0001/AAAA0001.blc"] = metadata;
        var (resolver, cdn, http, api, store) = await CreateAsync([new FileEntry("VFS/AAAA0001/AAAA0001.blc", metadata.Length, Hashing.Md5Hex(metadata))], []);
        using (http)
        using (api)
        using (store)
        {
            var cache = Path.Combine(_dir, "missing", "global", "pc", "1.7.2");
            var stale = Path.Combine(MissingFilesResolver.StagingFolder(cache), "VFS", "BBBB0002", "BBBB0002.blc");
            Directory.CreateDirectory(Path.GetDirectoryName(stale)!);
            await File.WriteAllTextAsync(stale, "stale");
            var plan = await resolver.ResolveAsync(new GameSource("global", "pc", "1.7.2"),
                _ => [new NeededFile("VFS/AAAA0001/OLD.chk", 50, "StreamingAssets")], cache, localVersion: "1.6.4");
            Assert.Empty(plan.Available);
            Assert.StartsWith("Replaced", plan.Unavailable.Single().Reason, StringComparison.Ordinal);
            Assert.Contains(plan.Notes, n => n.Contains("not mixed", StringComparison.Ordinal));
            Assert.DoesNotContain(cdn.Requested, u => u.EndsWith(".blc", StringComparison.Ordinal));
            Assert.False(File.Exists(stale), "metadata staged by an earlier check is discarded");
        }
    }

    [Fact]
    public async Task MissingMetadataAndAdoptedBlocksResolveThroughTheRelease()
    {
        var missingMetadata = Bytes(3_000, 7);
        var adopted = Bytes(2_000, 8);
        var chunk = Bytes(40_000, 9);
        _served[ResourcePath + "/VFS/DDDD0004/DDDD0004.blc"] = missingMetadata;
        _served[ResourcePath + "/VFS/EEEE0005/EEEE0005.blc"] = adopted;
        _served[ResourcePath + "/VFS/DDDD0004/C1.chk"] = chunk;
        var (resolver, cdn, http, api, store) = await CreateAsync(
        [
            new FileEntry("VFS/DDDD0004/DDDD0004.blc", missingMetadata.Length, Hashing.Md5Hex(missingMetadata)),
            new FileEntry("VFS/EEEE0005/EEEE0005.blc", adopted.Length, Hashing.Md5Hex(adopted)),
            new FileEntry("VFS/DDDD0004/C1.chk", chunk.Length, Hashing.Md5Hex(chunk)),
        ], []);
        using (http)
        using (api)
        using (store)
        {
            var cache = Path.Combine(_dir, "missing", "global", "pc", "1.7.2");
            // Stands in for the extractor: block DDDD0004 has a folder but no metadata; once its metadata is staged
            // it names C1.chk. Block EEEE0005 is complete locally and only changes because it is adopted.
            IReadOnlyCollection<NeededFile> FindMissing(IReadOnlyList<string> layers)
            {
                bool Has(string block) => layers.Any(l => File.Exists(Path.Combine(l, "VFS", block, block + ".blc")));
                return Has("DDDD0004") ? [new NeededFile("VFS/DDDD0004/C1.chk", chunk.Length, "Persistent")] : [new NeededFile("VFS/DDDD0004/DDDD0004.blc", null, "Persistent")];
            }
            var plan = await resolver.ResolveAsync(new GameSource("global", "pc", "1.7.2"), FindMissing, cache, adoptBlocks: ["eeee0005"]);
            Assert.Empty(plan.Unavailable);
            Assert.Equal(["VFS/EEEE0005/EEEE0005.blc", "VFS/DDDD0004/DDDD0004.blc", "VFS/DDDD0004/C1.chk"], plan.Available.Select(f => f.Entry.Path));
            Assert.Contains(plan.Notes, n => n.Contains("metadata file is missing locally", StringComparison.Ordinal));
            Assert.Contains(plan.Notes, n => n.Contains("adopting the release", StringComparison.Ordinal));

            var otherBuild = await resolver.ResolveAsync(new GameSource("global", "pc", "1.7.2"), FindMissing, cache, localVersion: "1.6.4", adoptBlocks: ["EEEE0005"]);
            Assert.Empty(otherBuild.Available);
            Assert.Contains("not mixed", otherBuild.Unavailable.Single().Reason, StringComparison.Ordinal);

            var result = await MissingFilesResolver.DownloadAsync(plan, [Path.Combine(_dir, "game")], http: http);
            Assert.True(result.Complete);
            Assert.Equal(adopted, await File.ReadAllBytesAsync(Path.Combine(cache, "VFS", "EEEE0005", "EEEE0005.blc")));

            var release = await resolver.StageReleaseMetadataAsync(new GameSource("global", "pc", "1.7.2"), cache, http: http);
            Assert.Equal(2, release.Blocks);
            Assert.Equal("100-1", release.MainVersion);
            Assert.Equal(missingMetadata, await File.ReadAllBytesAsync(Path.Combine(release.Folder, "VFS", "DDDD0004", "DDDD0004.blc")));
            var local = await resolver.CompareReleaseAsync(new GameSource("global", "pc", "1.7.2"), [Path.Combine(_dir, "no-index")]);
            Assert.Equal(ReleaseRelation.Unknown, local.Relation);
        }
    }

    [Fact]
    public async Task PackageFilesComeFromTheInstallList()
    {
        var binary = Bytes(5_000, 10);
        var metadata = Bytes(6_000, 11);
        _served[PackagePath + "/GameAssembly.dll"] = binary;
        _served[PackagePath + "/Endfield_Data/il2cpp_data/Metadata/global-metadata.dat"] = metadata;
        var (resolver, cdn, http, api, store) = await CreateAsync([],
        [
            new FileEntry("GameAssembly.dll", binary.Length, Hashing.Md5Hex(binary)),
            new FileEntry("Endfield_Data/il2cpp_data/Metadata/global-metadata.dat", metadata.Length, Hashing.Md5Hex(metadata)),
        ]);
        using (http)
        using (api)
        using (store)
        {
            var cache = Path.Combine(_dir, "missing", "global", "pc", "1.7.2");
            var plan = await resolver.PlanPackageFilesAsync(new GameSource("global", "pc", "1.7.2"), MissingFilesResolver.Il2CppInstallFiles, cache);
            Assert.Equal(["package/GameAssembly.dll", "package/Endfield_Data/il2cpp_data/Metadata/global-metadata.dat"], plan.Available.Select(f => f.Needed.Path));
            Assert.Equal(2, plan.Unavailable.Count);
            Assert.True((await MissingFilesResolver.DownloadAsync(plan, [Path.Combine(_dir, "game")], http: http)).Complete);
            Assert.Equal(metadata, await File.ReadAllBytesAsync(Path.Combine(cache, "package", "Endfield_Data", "il2cpp_data", "Metadata", "global-metadata.dat")));

            var android = await resolver.PlanPackageFilesAsync(new GameSource("global", "android", "1.7.2"), MissingFilesResolver.Il2CppInstallFiles, cache);
            Assert.Empty(android.Available);
            Assert.All(android.Unavailable, f => Assert.Contains("APK", f.Reason, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void ResourceVersionsCompareByBuildThenRevision()
    {
        Assert.True(MissingFilesResolver.CompareResourceVersions("12190603-5", "12286495-6") < 0);
        Assert.True(MissingFilesResolver.CompareResourceVersions("12286495-7", "12286495-6") > 0);
        Assert.Equal(0, MissingFilesResolver.CompareResourceVersions("12286495-6", "12286495-6"));
        Assert.Equal(0, MissingFilesResolver.CompareResourceVersions("unknown", "12286495-6"));
    }

    [Fact]
    public void CacheDeletionStaysInsideTheCache()
    {
        var cache = Path.Combine(_dir, "cache");
        var chunk = Path.Combine(cache, "VFS", "AAAA0001", "X.chk");
        Directory.CreateDirectory(Path.GetDirectoryName(chunk)!);
        File.WriteAllBytes(chunk, [1, 2, 3]);
        var outside = Path.Combine(_dir, "game", "VFS", "AAAA0001", "Y.chk");
        Directory.CreateDirectory(Path.GetDirectoryName(outside)!);
        File.WriteAllBytes(outside, [1]);
        var receipt = Path.Combine(cache, MissingFilesResolver.ReceiptName);
        File.WriteAllText(receipt, "{}");
        Assert.Throws<ProtectedPathException>(() => MissingFilesResolver.DeleteFromCache(cache, [outside]));
        Assert.Throws<ProtectedPathException>(() => MissingFilesResolver.DeleteFromCache(cache, [receipt]));
        Assert.True(File.Exists(outside));
        var (deleted, bytes) = MissingFilesResolver.DeleteFromCache(cache, [chunk, chunk + ".absent.chk"]);
        Assert.Equal([chunk], deleted);
        Assert.Equal(3, bytes);
        Assert.False(File.Exists(chunk));
    }

    [Fact]
    public async Task UnlistedVersionIsReportedWithoutDownloading()
    {
        var (resolver, cdn, http, api, store) = await CreateAsync([], []);
        using (http)
        using (api)
        using (store)
        {
            // The live response serves 1.7.2, so 1.5.0 is neither in the index nor live.
            _served["https://launcher.gryphline.com/api/game/get_latest?appcode=YDUTE5gscDZ229CW&launcher_appcode=TiaytKBUIEdoEwRT&channel=6&sub_channel=6&launcher_sub_channel=6"] =
                Encoding.UTF8.GetBytes($$$"""{"version":"1.7.2","pkg":{"file_path":"{{{PackagePath}}}"}}""");
            var plan = await resolver.PlanAsync(new GameSource("global", "pc", "1.5.0"), [new NeededFile("VFS/A/B.chk", 1, "Persistent")], Path.Combine(_dir, "c"));
            Assert.Empty(plan.Available);
            Assert.Contains("does not list version 1.5.0", plan.Unavailable.Single().Reason, StringComparison.Ordinal);
            Assert.DoesNotContain(cdn.Requested, u => u.Contains("get_latest_resources", StringComparison.Ordinal));
            Assert.Equal(["1.7.2"], await resolver.KnownVersionsAsync("global"));
        }
    }

    [Fact]
    public async Task CacheInsideTheGameFolderIsRefused()
    {
        var game = Path.Combine(_dir, "game");
        var plan = new MissingFilesPlan
        {
            Source = new GameSource("global", "pc", "1.7.2"),
            CacheFolder = Path.Combine(game, "cache"),
            Available = [new OnlineFile(new NeededFile("VFS/A/B.chk", 1, "Persistent"), new FileEntry("VFS/A/B.chk", 1, "00"), "https://cdn.test/x", "resources/main", Path.Combine(game, "cache", "VFS", "A", "B.chk"))],
            Unavailable = [],
        };
        await Assert.ThrowsAsync<ProtectedPathException>(() => MissingFilesResolver.DownloadAsync(plan, [game]));
        Assert.False(Directory.Exists(game));
    }
}

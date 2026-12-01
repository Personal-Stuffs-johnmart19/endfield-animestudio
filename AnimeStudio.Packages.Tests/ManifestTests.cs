using System.Text;
using System.Text.Json;
using AnimeStudio.Packages;
using AnimeStudio.Packages.Api;
using AnimeStudio.Packages.Crypto;
using AnimeStudio.Packages.Download;
using AnimeStudio.Packages.History;
using AnimeStudio.Packages.Manifests;

namespace AnimeStudio.Packages.Tests;

public class ManifestTests
{
    [Fact]
    public void AnimeStudioPackageUsesTheMatchingWindowsDataFolder()
    {
        var md5 = new string('a', 32);
        FileEntry[] files = [new("GameAssembly.dll", 1, md5), new("Endfield.exe", 1, md5),
            new("Endfield_Data/il2cpp_data/Metadata/global-metadata.dat", 1, md5),
            new("Endfield_Data/StreamingAssets/VFS/1234ABCD/1234ABCD.blc", 1, md5),
            new("Else_Data/other.bin", 1, md5),
            new("Endfield_Data/Resources/unity default resources", 1, md5),
            new("Endfield_Data/Resources/unity_builtin_extra", 1, md5),
            new("Endfield_Data/resources.assets", 1, md5)];
        var selected = AnimeStudioLayout.SelectWindowsFiles(new FileManifest(ManifestKind.GameFiles, "1.0.13", "https://example.test/files", files));
        Assert.Equal(5, selected.Count);
        Assert.Contains(files[0], selected);
        Assert.Contains(files[2], selected);
        Assert.Contains(files[3], selected);
        Assert.Contains(files[5], selected);
        Assert.Contains(files[6], selected);
    }

    [Fact]
    public void AnimeStudioResourceViewAddsMetadataFromTheSameVersion()
    {
        var md5 = new string('a', 32);
        var chunk = new FileEntry("VFS/1234ABCD/AABB.chk", 17, md5, 17);
        var metadata = new FileEntry("VFS/1234ABCD/1234ABCD.blc", 10, md5, 17);
        var manifest = new FileManifest(ManifestKind.ResourceIndex, "9-2", "https://example.test/files", [chunk, metadata]) { Name = "main" };
        var requests = AnimeStudioLayout.ForResourceView(Path.GetTempPath(), "global", "Windows", manifest, [chunk]);
        var expectedRoot = AnimeStudioLayout.ResourceFolder(Path.GetTempPath(), "global", "Windows", manifest);
        Assert.Equal(2, requests.Count);
        Assert.All(requests, request => Assert.StartsWith(Path.Combine(expectedRoot, "VFS", "1234ABCD"), request.DestinationPath));
        var missing = new FileManifest(ManifestKind.ResourceIndex, "9-1", "https://example.test/files", [chunk]) { Name = "main" };
        Assert.Throws<InvalidDataException>(() => AnimeStudioLayout.ForResourceView(Path.GetTempPath(), "global", "Windows", missing, [chunk]));
    }

    internal static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private const string GameFilesText =
        "{\"path\":\"Endfield.exe\",\"md5\":\"290cdecc0bc1800d6c9a17ee18372614\",\"size\":893912}\n" +
        "{\"path\":\"Endfield_Data/StreamingAssets/VFS/07A1BB91/07A1BB91.blc\",\"md5\":\"B19EF2D0CEE20A85E7BCCC9D6665684D\",\"size\":403}\n" +
        "{\"path\":\"Endfield_Data\\\\Plugins\\\\x86_64\\\\lib.dll\",\"md5\":\"07ebe4d5cef3301ccf07430f4c3e32d8\",\"size\":12240}\n" +
        "\t\t\n";

    [Fact]
    public void ParsesGameFilesJsonLines()
    {
        var files = ManifestParser.ParseGameFilesText(GameFilesText);
        Assert.Equal(3, files.Count);
        Assert.Equal("Endfield_Data/StreamingAssets/VFS/07A1BB91/07A1BB91.blc", files[1].Path);
        Assert.Equal("b19ef2d0cee20a85e7bccc9d6665684d", files[1].Md5);
        Assert.Equal("Endfield_Data/Plugins/x86_64/lib.dll", files[2].Path);
        Assert.Equal(".blc", files[1].Extension);
    }

    [Fact]
    public void DecryptsGameFilesRoundTrip()
    {
        var encrypted = ManifestCodecs.EncryptLauncherManifest(Encoding.UTF8.GetBytes(GameFilesText));
        Assert.Equal(0, encrypted.Length % 16);
        var files = ManifestParser.ParseEncryptedGameFiles(encrypted);
        Assert.Equal(3, files.Count);
    }

    [Fact]
    public void RejectsMalformedGameFiles()
    {
        Assert.Throws<InvalidDataException>(() => ManifestParser.ParseGameFilesText("{\"path\":\"a\"}\n"));
        Assert.Throws<InvalidDataException>(() => ManifestCodecs.DecryptLauncherManifest(new byte[15]));
    }

    [Fact]
    public void DecodesResourceIndexRoundTrip()
    {
        const string json = "{\"isInitial\":true,\"files\":[{\"index\":1,\"name\":\"VFS/1CDDBF1F/1CDDBF1F.blc\",\"hash\":\"ed59ec6f7487c1760b31d94a1d01904a\",\"size\":240,\"type\":4,\"md5\":\"ed59ec6f7487c1760b31d94a1d01904a\",\"urlPath\":null,\"manifest\":7},{\"index\":2,\"name\":\"VFS/1CDDBF1F/526F.chk\",\"hash\":null,\"size\":551951,\"type\":1,\"md5\":null,\"urlPath\":null,\"manifest\":7}]}";
        var encoded = ManifestCodecs.EncodeResourceIndex(Encoding.UTF8.GetBytes(json));
        var files = ManifestParser.ParseEncodedResourceIndex(encoded);
        Assert.Equal(2, files.Count);
        Assert.Equal(240, files[0].Size);
        Assert.Equal("", files[1].Md5);
    }

    [Fact]
    public void ParsesVerifyFiles()
    {
        const string json = "{\"move\":[{\"path\":\"DiscordChannel.dll\",\"md5\":\"b5f4721ba1db94f3eb311a7d8a3451ea\",\"size\":344456}],\"patch\":[]}\t\t";
        var v = ManifestParser.ParseVerifyFilesJson(json);
        Assert.Single(v["move"]);
        Assert.Empty(v["patch"]);
    }

    [Fact]
    public void ParsesLatestResponseWithPatch()
    {
        var rsp = JsonSerializer.Deserialize<GameLatestResponse>(Fixture("get_latest_patch.json"), ApiJson.Options)!;
        Assert.Equal("1.7.2", rsp.Version);
        Assert.Equal("1.6.4", rsp.RequestVersion);
        Assert.Equal(2, rsp.Package!.Packs.Count);
        Assert.Equal(1073741824, rsp.Package.Packs[0].Size);
        Assert.EndsWith(".zip.001", rsp.Package.Packs[0].FileName, StringComparison.Ordinal);
        Assert.EndsWith("/files/game_files", rsp.Package.GameFilesUrl, StringComparison.Ordinal);
        Assert.NotNull(rsp.Patch);
        Assert.Equal(2, rsp.Patch!.Parts.Count);
        Assert.EndsWith("/v2/patch.json", rsp.Patch.PatchInfoUrl, StringComparison.Ordinal);
        Assert.Equal("0JZrgEJ21r1lBwTl", UrlTools.VersionFolderSuffix(rsp.Package.FilePath, rsp.Version));
    }

    [Fact]
    public void ParsesResourcesResponse()
    {
        var rsp = JsonSerializer.Deserialize<GameResourcesResponse>(Fixture("get_latest_resources.json"), ApiJson.Options)!;
        Assert.Equal(2, rsp.Resources.Count);
        Assert.EndsWith("/files/index_main.json", rsp.Resources[0].IndexUrl, StringComparison.Ordinal);
    }

    [Fact]
    public void ParsesPatchInfo()
    {
        var doc = PatchInfoDocument.Parse(Fixture("patch_info.json"));
        Assert.Equal("1.7.2", doc.Version);
        Assert.Equal(2, doc.Files.Count(f => f.Action == PatchAction.Diff));
        Assert.Equal(2, doc.Files.Count(f => f.Action == PatchAction.Add));
        Assert.All(doc.Files.Where(f => f.Action == PatchAction.Diff), f => Assert.StartsWith("diff_1.7.2_1.6.4/", f.Deltas![0].Patch, StringComparison.Ordinal));
    }

    [Fact]
    public void BuildsGetLatestUriWithoutPersonalData()
    {
        var uri = LauncherApiClient.BuildGameLatestUri(KnownChannels.GlobalOfficial, "1.6.4");
        Assert.Equal("https://launcher.gryphline.com/api/game/get_latest?appcode=YDUTE5gscDZ229CW&launcher_appcode=TiaytKBUIEdoEwRT&channel=6&sub_channel=6&launcher_sub_channel=6&version=1.6.4", uri.ToString());
        Assert.StartsWith("https://launcher.hypergryph.com/api/", LauncherApiClient.BuildGameLatestUri(KnownChannels.ChinaOfficial, null).ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void FilterMatchesSearchExtensionGlobAndPrefix()
    {
        var files = ManifestParser.ParseGameFilesText(GameFilesText);
        Assert.Single(new ManifestFilter { Extensions = ["blc"] }.Apply(files));
        Assert.Equal(2, new ManifestFilter { Globs = ["Endfield_Data/**"] }.Apply(files).Count());
        Assert.Single(new ManifestFilter { Globs = ["*.exe"] }.Apply(files));
        Assert.Single(new ManifestFilter { Globs = ["**/*.dll"] }.Apply(files));
        Assert.Single(new ManifestFilter { Search = "VFS", Prefix = "Endfield_Data/StreamingAssets" }.Apply(files));
        Assert.Empty(new ManifestFilter { Search = "VFS", Extensions = [".dll"] }.Apply(files));
    }

    [Fact]
    public void BuildsTreeWithTotals()
    {
        var root = ManifestTreeNode.Build(ManifestParser.ParseGameFilesText(GameFilesText));
        Assert.Equal(3, root.FileCount);
        Assert.Single(root.Files);
        var data = Assert.Single(root.Folders);
        Assert.Equal("Endfield_Data", data.Name);
        Assert.Equal(2, data.FileCount);
        Assert.Equal(403 + 12240, data.TotalSize);
        Assert.Equal(2, data.AllFiles().Count());
    }

    [Fact]
    public void ExportsManifestJson()
    {
        var m = new FileManifest(ManifestKind.GameFiles, "1.7.2", "https://cdn.example/files", ManifestParser.ParseGameFilesText(GameFilesText));
        using var doc = JsonDocument.Parse(m.ToJson());
        Assert.Equal("GameFiles", doc.RootElement.GetProperty("kind").GetString());
        Assert.Equal(3, doc.RootElement.GetProperty("files").GetArrayLength());
        Assert.Equal("https://cdn.example/files/Endfield_Data/StreamingAssets/VFS/07A1BB91/07A1BB91.blc", m.UrlOf(m.Files.Single(f => f.Extension == ".blc")));
    }

    [Fact]
    public void ImportsCommunityArchiveRecords()
    {
        var index = new VersionIndex();
        var n = VersionDiscovery.ImportArchiveRecords(index, KnownChannels.GlobalOfficial, Fixture("archive_all_patch.json"));
        Assert.True(n >= 3);
        Assert.Contains(index.Entries, e => e.Kind == PackageKind.Full);
        var patch = Assert.Single(index.Entries, e => e.Kind == PackageKind.Patch);
        Assert.Equal(PackageKind.Patch, patch.Kind);
        Assert.False(string.IsNullOrEmpty(patch.FromVersion));
        Assert.NotEmpty(patch.Parts);
        Assert.All(patch.Parts, p => Assert.True(p.Size > 0));
        Assert.Contains(VersionDiscovery.ArchiveSource, patch.Sources);
        // importing again merges instead of duplicating
        VersionDiscovery.ImportArchiveRecords(index, KnownChannels.GlobalOfficial, Fixture("archive_all_patch.json"));
        Assert.Single(index.Entries, e => e.Kind == PackageKind.Patch);
    }

    [Fact]
    public void ComparesVersions()
    {
        var c = VersionComparer.Instance;
        Assert.True(c.Compare("1.10.0", "1.9.3") > 0);
        Assert.True(c.Compare("1.0.13", "1.0.14") < 0);
        Assert.Equal(0, c.Compare("1.7.2", "1.7.2"));
        Assert.True(c.Compare("1.7", "1.7.2") < 0);
    }

    [Fact]
    public void ParsesCdxAndMatchesChannel()
    {
        const string cdx = "[[\"timestamp\",\"original\",\"statuscode\"],[\"20260301000000\",\"https://launcher.gryphline.com/api/game/get_latest?appcode=YDUTE5gscDZ229CW&channel=6&sub_channel=801\",\"200\"]]";
        var rows = VersionDiscovery.ParseCdx(cdx);
        Assert.Single(rows);
        Assert.Equal("global-epic", VersionDiscovery.MatchChannel(rows[0][1])!.Key);
        Assert.Null(VersionDiscovery.MatchChannel("https://launcher.gryphline.com/api/game/get_latest?appcode=other&sub_channel=6"));
        Assert.Empty(VersionDiscovery.ParseCdx(""));
    }
}

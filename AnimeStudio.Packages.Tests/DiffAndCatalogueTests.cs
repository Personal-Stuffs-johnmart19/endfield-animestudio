using System.Text.Json.Nodes;
using AnimeStudio.Packages.Catalogue;
using AnimeStudio.Packages.Download;
using AnimeStudio.Packages.Manifests;

namespace AnimeStudio.Packages.Tests;

public class DiffAndCatalogueTests
{
    private static FileEntry E(string path, long size, string md5) => new(path, size, md5);

    [Fact]
    public void DiffClassifiesAddedRemovedModifiedMovedUnchanged()
    {
        var older = new[]
        {
            E("a.dll", 10, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"),
            E("b.dll", 20, "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"),
            E("old/c.chk", 30, "cccccccccccccccccccccccccccccccc"),
            E("gone.txt", 5, "dddddddddddddddddddddddddddddddd"),
        };
        var newer = new[]
        {
            E("a.dll", 10, "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"), // same content, case differs
            E("b.dll", 25, "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee"),
            E("new/c.chk", 30, "cccccccccccccccccccccccccccccccc"),
            E("fresh.bin", 7, "ffffffffffffffffffffffffffffffff"),
        };
        var d = ManifestDiff.Compare(older, newer);
        Assert.Equal(1, d.Unchanged);
        Assert.Equal(1, d.Count(ChangeKind.Modified));
        Assert.Equal(1, d.Count(ChangeKind.Moved));
        Assert.Equal(1, d.Count(ChangeKind.Added));
        Assert.Equal(1, d.Count(ChangeKind.Removed));
        var moved = Assert.Single(d.Changes, c => c.Kind == ChangeKind.Moved);
        Assert.Equal("old/c.chk", moved.Old!.Path);
        Assert.Equal(5, Assert.Single(d.Changes, c => c.Kind == ChangeKind.Modified).SizeDelta);
        Assert.Equal(25 + 7, d.BytesToFetch);
        Assert.Equal(["b.dll", "fresh.bin"], d.FilesToFetch().Select(f => f.Path).OrderBy(p => p, StringComparer.Ordinal));
    }

    [Fact]
    public void DiffWithoutMoveDetectionReportsAddAndRemove()
    {
        var d = ManifestDiff.Compare([E("x/a", 1, "11111111111111111111111111111111")], [E("y/a", 1, "11111111111111111111111111111111")], detectMoves: false);
        Assert.Equal(1, d.Count(ChangeKind.Added));
        Assert.Equal(1, d.Count(ChangeKind.Removed));
        Assert.Equal(0, d.Count(ChangeKind.Moved));
    }

    [Fact]
    public void DiffOfIdenticalManifestsIsEmpty()
    {
        var files = new[] { E("a", 1, "11111111111111111111111111111111"), E("b", 2, "") };
        var d = ManifestDiff.Compare(files, files);
        Assert.Empty(d.Changes);
        Assert.Equal(2, d.Unchanged);
    }

    [Fact]
    public void CatalogueDiffFindsNewRemovedChangedAndLostAvailability()
    {
        static CatalogueItem I(string path, long size, bool ok) => new()
        {
            Source = "game-files", Path = path, Url = "https://cdn.example/" + path + "?auth_key=x", Size = size,
            Check = new ItemCheck { Ok = ok, Status = ok ? 200 : 404 },
        };
        var prev = new CatalogueDocument { RunId = "1", Items = [I("a", 1, true), I("b", 2, true), I("c", 3, true)] };
        var cur = new CatalogueDocument { RunId = "2", Items = [I("a", 1, true), I("b", 5, true), I("c", 3, false), I("d", 4, true)] };
        var diff = CatalogueDiff.Compare(prev, cur);
        Assert.Equal("d", Assert.Single(diff.Added).Path);
        Assert.Empty(diff.Removed);
        Assert.Equal("b", Assert.Single(diff.Changed).Path);
        Assert.Equal("c", Assert.Single(diff.NoLongerAvailable).Path);
        Assert.Equal(4, CatalogueDiff.Compare(null, cur).Added.Count);
        cur.Summarise();
        var s = Assert.Single(cur.Sources, x => x.Source == "game-files");
        Assert.Equal(4, s.Items);
        Assert.Equal(3, s.Available);
    }

    [Fact]
    public void FindsMediaUrlsWithSiblingMd5()
    {
        var json = JsonNode.Parse("{\"banners\":[{\"url\":\"https://img.example/a/b.png\",\"md5\":\"3cf1d477a366fa236527fca86ce7914f\",\"jump_url\":\"https://site.example/news/1\"}],\"bg\":\"https://img.example/v.mp4?x=1\",\"txt\":\"http://insecure.example/c.png\"}");
        var media = Catalogue.CatalogueCrawler.FindMedia(json).ToList();
        Assert.Equal(2, media.Count);
        Assert.Contains(media, m => m.Url == "https://img.example/a/b.png" && m.Md5 == "3cf1d477a366fa236527fca86ce7914f");
        Assert.Contains(media, m => m.Url.StartsWith("https://img.example/v.mp4", StringComparison.Ordinal));
    }

    [Fact]
    public void LocalPathsStayInsideRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "efpkg-test-root");
        var item = new CatalogueItem { Source = "game-files", Path = "global/Windows/1.7.2/Endfield.exe" };
        Assert.StartsWith(Path.Combine(root, "game-files"), CatalogueLocal.PathOf(root, item), StringComparison.OrdinalIgnoreCase);
        Assert.Throws<InvalidDataException>(() => DownloadLayout.SafeRelative(root, "../escape.txt"));
    }

    [Fact]
    public void ReceiptFolderContainsEveryDestination()
    {
        var root = Path.Combine(Path.GetTempPath(), "efpkg-test-root", "1.0.13");
        var block = Path.Combine(root, "Endfield_Data", "StreamingAssets", "VFS", "06223FE2", "06223FE2.blc");
        var assembly = Path.Combine(root, "GameAssembly.dll");
        Assert.Equal(Path.GetDirectoryName(block), DownloadLayout.CommonFolder([block]));
        Assert.Equal(root, DownloadLayout.CommonFolder([block, assembly]));
        Assert.Equal(root, DownloadLayout.CommonFolder([block, Path.Combine(root.ToUpperInvariant(), "UnityPlayer.dll")]), ignoreCase: true);
        Assert.Throws<ArgumentException>(() => DownloadLayout.CommonFolder([]));
    }

    [Fact]
    public void GlobConversion()
    {
        Assert.Matches(ManifestFilter.GlobToRegex("Endfield_Data/**/*.json"), "Endfield_Data/a/b/c.json");
        Assert.Matches(ManifestFilter.GlobToRegex("Endfield_Data/**/*.json"), "Endfield_Data/c.json");
        Assert.DoesNotMatch(ManifestFilter.GlobToRegex("*.json"), "a/c.json");
        Assert.Matches(ManifestFilter.GlobToRegex("VFS/????????/*.blc"), "VFS/07A1BB91/07A1BB91.blc");
    }
}

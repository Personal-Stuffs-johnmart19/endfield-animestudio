#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Globalization;
using System.Text.Json;
using AnimeStudio.Packages;
using AnimeStudio.Packages.Api;
using AnimeStudio.Packages.Cache;
using AnimeStudio.Packages.Catalogue;
using AnimeStudio.Packages.Download;
using AnimeStudio.Packages.History;
using AnimeStudio.Packages.Http;
using AnimeStudio.Packages.Install;
using AnimeStudio.Packages.Manifests;

namespace AnimeStudio.CLI.Packages
{
    /// <summary>
    /// <c>AnimeStudio.CLI packages &lt;command&gt;</c>: list, browse, diff and download the public Endfield launcher
    /// packages, per-file manifests and resource CDN content (formerly the standalone efpkg tool).
    /// </summary>
    internal static class PackagesCli
    {
        internal const string Command = "packages";

        public static bool TryRun(string[] args, out int exitCode)
        {
            exitCode = 0;
            if (args.Length == 0 || !string.Equals(args[0], Command, StringComparison.OrdinalIgnoreCase))
                return false;
            var previous = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
            using var cts = new CancellationTokenSource();
            ConsoleCancelEventHandler onCancel = (_, e) => { e.Cancel = true; cts.Cancel(); };
            Console.CancelKeyPress += onCancel;
            try
            {
                var commandArgs = args[1..];
                if (commandArgs.Length is 1 or 2 && commandArgs[^1] == "-h")
                    commandArgs[^1] = "--help";
                var app = new App(new Args(commandArgs), cts.Token);
                exitCode = app.RunAsync().GetAwaiter().GetResult();
            }
            catch (UsageException ex)
            {
                Console.Error.WriteLine("error: " + ex.Message);
                Console.Error.WriteLine("Run 'AnimeStudio.CLI packages help' for usage.");
                exitCode = 2;
            }
            catch (OperationCanceledException)
            {
                Console.Error.WriteLine("cancelled");
                exitCode = 130;
            }
            catch (Exception ex) when (ex is LauncherApiException or InsufficientDiskSpaceException or ProtectedPathException or InvalidDataException or HttpRequestException or IOException or JsonException)
            {
                Console.Error.WriteLine("error: " + ex.Message);
                exitCode = 1;
            }
            finally
            {
                Console.CancelKeyPress -= onCancel;
                (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = previous;
            }
            return true;
        }
    }
    internal sealed class ConsoleLog : IDiscoveryLog
    {
        public void Info(string message) => Console.Error.WriteLine("  " + message);
    }

    internal sealed class App(Args a, CancellationToken ct)
    {
        private const string Usage = """
            AnimeStudio.CLI packages - list, browse, diff and download public Endfield launcher packages

            Commands
              channels                                   known channels and their public parameters
              latest    --channel K [--from V] [--raw]   live get_latest (patch offer when --from is an older version)
              versions  [--refresh] [--verify] [--concurrency N] [--sources archive,live,wayback] [--channel K] [--json]
                                                         full discovered history; --refresh queries sources, --verify HEAD-checks the CDN
              manifest  --channel K [--version V] [--tree] [--depth N] [filters] [--export F.json]
              diff      --channel K --from A --to B [filters] [--export F.json]
              patchinfo --channel K --from A [--to B] [--export F.json]   contents of a v2 patch (patch.json, verify_files)
              resources --channel K [--platform Windows|Android|iOS|PlayStation] [--bundle main|initial] [filters]
                        [--export F.json] [--saved-index F.json] [--as-vfs] [--download] [--dry-run]
              download  --channel K --version V (--full | --from A | --files | --animestudio) [filters] [--dry-run]

              install   [--game DIR] [--channel K] [--platform P] [--category voice-japanese,lipsync-japanese] [--game-files]
                        [--hash] [--export F.json] [--download] [--apply] [--no-index-update] [--dry-run]
                        compare a game folder with the server indexes by category (voice and lip-sync per
                        language, video, bundle, table ...); --download fetches gaps into the packages folder,
                        --apply verifies MD5, backs up overwritten files and installs gaps into --game

            Catalogue of everything public (sources: game-packages, game-files, resources, launcher, launcher-content, skport-map, news, archive-org)
              recheck   [--sources a,b] [--channel K] [--platforms Windows,Android] [--historical-resources]
                        [--historical-categories table,json-data,ifix-patch,lua,hotfix-audio|none]
                        [--no-archive] [--no-wayback] [--news-lang en-us,ja-jp] [--no-check] [--hash-local] [--restart] [--concurrency N]
                        re-crawl, check every item (HEAD), diff with the last crawl, compare with local files,
                        write catalogue/catalogue.json and catalogue/report.md; resumes an interrupted run
              catalogue [--source S] [filters] [--tree] [--depth N] [--state missing|partial|uptodate|corrupt]
                        [--unavailable] [--export F.json]          browse the last catalogue
              get       [--source S] [filters] [--state ...] [--dry-run]   download catalogue items to {root}/{source}/{path}

            Filters: --search TEXT  --ext .dll,.chk  --glob "Endfield_Data/**/*.json"  --prefix FOLDER
            Settings:  config [--root DIR] [--game DIR] [--protect DIR]   saved per user; nothing machine specific is built in
            Download options: --root DIR (default: config root, else %ENDFIELD_PACKAGES_ROOT%, else %LOCALAPPDATA%\EndfieldPackages)
                              --concurrency N (16)  --chunk-mb N (16)  --min-free-gb N (25)  --no-verify
            Run a command with --help to show its options.
            While downloading: p = pause/resume, c or Ctrl+C = cancel (partial data is kept and resumed next time).
            """;

        private static bool PrintCommandHelp(string command)
        {
            const string filter = "--search <TEXT>|--ext <EXTENSIONS>|--glob <PATTERNS>|--prefix <FOLDER>";
            const string download = "--concurrency <N>|--chunk-mb <N>|--min-free-gb <N>|--no-verify";
            const string select = "--source <SOURCE>|--state <STATE>|--unavailable";
            var options = command switch
            {
                "channels" => "",
                "latest" => "--channel <KEY>|--from <VERSION>|--raw",
                "versions" => "--channel <KEY>|--refresh|--verify|--concurrency <N>|--sources <SOURCES>|--json",
                "manifest" => $"--channel <KEY>|--version <VERSION>|--tree|--depth <N>|{filter}|--export <JSON>",
                "diff" => $"--channel <KEY>|--from <VERSION>|--to <VERSION>|{filter}|--export <JSON>",
                "patchinfo" => "--channel <KEY>|--from <VERSION>|--to <VERSION>|--export <JSON>",
                "resources" => $"--channel <KEY>|--platform <PLATFORM>|--bundle <BUNDLES>|{filter}|--export <JSON>|--saved-index <JSON>|--as-vfs|--download|--dry-run|{download}",
                "download" => $"--channel <KEY>|--version <VERSION>|--full|--from <VERSION>|--files|--animestudio|{filter}|--dry-run|{download}",
                "install" => $"--game <DIR>|--channel <KEY>|--platform <PLATFORM>|--category <CATEGORIES>|--game-files|--hash|--export <JSON>|--download|--apply|--no-index-update|--dry-run|{download}",
                "recheck" => "--sources <SOURCES>|--channel <KEY>|--platforms <PLATFORMS>|--historical-resources|--historical-categories <CATEGORIES>|--no-archive|--no-wayback|--news-lang <LANGUAGES>|--no-check|--hash-local|--restart|--concurrency <N>",
                "catalog" or "catalogue" => $"{select}|{filter}|--tree|--depth <N>|--export <JSON>",
                "get" => $"{select}|{filter}|--dry-run|{download}",
                "config" => "--game <DIR>|--protect <DIR>",
                _ => null,
            };
            if (options == null)
                return false;

            Console.WriteLine($"Usage: AnimeStudio.CLI.exe packages {command} [OPTIONS]\n\nOptions:");
            foreach (var option in options.Split('|', StringSplitOptions.RemoveEmptyEntries))
                Console.WriteLine("  " + option);
            Console.WriteLine("  --root <DIR>\n  --help");
            if (command == "download")
                Console.WriteLine("\nChoose exactly one of --full, --from, --files and --animestudio.");
            if (command == "resources")
                Console.WriteLine("\nUse main or initial for --bundle and Windows, Android, iOS or PlayStation for --platform.");
            Console.WriteLine("\nRun 'AnimeStudio.CLI packages help' for descriptions and defaults.");
            return true;
        }

        private readonly string? _rootOverride = a.Get("root");
        private string Root => _rootOverride ?? DownloadLayout.DefaultRoot;
        private string IndexPath => Path.Combine(Root, "version-index.json");

        public async Task<int> RunAsync()
        {
            if (a.Flag("help") && PrintCommandHelp(a.Command.ToLowerInvariant()))
                return 0;
            switch (a.Command.ToLowerInvariant())
            {
                case "help":
                case "--help":
                    Console.WriteLine(Usage);
                    return 0;
                case "channels": return Channels();
                case "latest": return await LatestAsync();
                case "versions": return await VersionsAsync();
                case "manifest": return await ManifestAsync();
                case "diff": return await DiffAsync();
                case "patchinfo": return await PatchInfoAsync();
                case "resources": return await ResourcesAsync();
                case "download": return await DownloadAsync();
                case "recheck": return await RecheckAsync();
                case "catalogue":
                case "catalog": return await CatalogueAsync();
                case "get": return await GetAsync();
                case "install": return await InstallAsync();
                case "config": return Config();
                default: throw new UsageException($"Unknown command '{a.Command}'.");
            }
        }

        private int Channels()
        {
            a.EnsureAllUsed();
            Console.WriteLine($"{"key",-12} {"api",-34} {"appcode",-18} {"launcher_appcode",-18} ch  sub  lsub  name");
            foreach (var c in KnownChannels.All)
                Console.WriteLine($"{c.Key,-12} {c.ApiBase,-34} {c.GameAppCode,-18} {c.LauncherAppCode,-18} {c.Channel,-3} {c.SubChannel,-4} {c.LauncherSubChannel,-5} {c.DisplayName}");
            return 0;
        }

        private ChannelProfile Channel() => KnownChannels.Get(a.Get("channel") ?? "global");

        private ManifestFilter Filter() => new()
        {
            Search = a.Get("search"),
            Extensions = a.List("ext"),
            Globs = a.List("glob"),
            Prefix = a.Get("prefix"),
        };

        private async Task<int> LatestAsync()
        {
            var ch = Channel();
            var from = a.Get("from");
            var raw = a.Flag("raw");
            a.EnsureAllUsed();
            using var api = new LauncherApiClient();
            if (raw)
            {
                Console.WriteLine(await api.GetLatestGameRawAsync(ch, from, ct));
                return 0;
            }
            var rsp = await api.GetLatestGameAsync(ch, from, ct);
            Console.WriteLine($"channel        {ch.Key} ({ch.DisplayName})");
            Console.WriteLine($"version        {rsp.Version}   request_version={rsp.RequestVersion}   action={rsp.Action}");
            if (rsp.Package is { } p)
            {
                Console.WriteLine($"full package   {p.Packs.Count} volumes, {Format.Bytes(p.DownloadSize)} download, {Format.Bytes(p.TotalSize)} installed, type {p.PackageType}");
                Console.WriteLine($"file tree      {UrlTools.WithoutQuery(p.FilePath)}");
                Console.WriteLine($"game_files     md5 {p.GameFilesMd5}");
            }
            if (rsp.Patch is { } patch)
            {
                Console.WriteLine($"patch          {rsp.RequestVersion} -> {rsp.Version}: {patch.Parts.Count} volumes, {Format.Bytes(patch.DownloadSize)} download");
                Console.WriteLine($"patch.json     {patch.PatchInfoUrl}");
            }
            else if (!string.IsNullOrEmpty(from)) Console.WriteLine($"patch          none offered from {from}");
            return 0;
        }

        private async Task<int> VersionsAsync()
        {
            var refresh = a.Flag("refresh");
            var verify = a.Flag("verify");
            var json = a.Flag("json");
            var sources = a.List("sources");
            var only = a.Get("channel");
            var concurrency = a.Int("concurrency", 16);
            a.EnsureAllUsed();
            if (sources.Count == 0) sources = ["archive", "live", "wayback"];
            var channels = only is null ? KnownChannels.All : [KnownChannels.Get(only)];

            var index = await VersionIndex.LoadAsync(IndexPath, ct);
            using var api = new LauncherApiClient(PoliteHttp.CreateClient(concurrency));
            if (refresh || index.Entries.Count == 0)
            {
                var discovery = new VersionDiscovery(api, new ConsoleLog());
                if (sources.Contains("archive", StringComparer.OrdinalIgnoreCase)) await discovery.AddCommunityArchiveAsync(index, channels, ct);
                if (sources.Contains("live", StringComparer.OrdinalIgnoreCase)) await discovery.AddLiveAsync(index, channels, ct);
                if (sources.Contains("wayback", StringComparer.OrdinalIgnoreCase)) await discovery.AddWaybackAsync(index, ct);
                await index.SaveAsync(IndexPath, ct);
            }
            var shown = index.Sorted().Where(e => only is null || e.Channel == only).ToList();
            if (verify)
            {
                var checker = new AvailabilityChecker(api, concurrency);
                var n = 0;
                await checker.CheckAllAsync(shown, new Progress<VersionIndexEntry>(e => Console.Error.Write($"\r  verified {++n}/{shown.Count} ")), ct);
                Console.Error.WriteLine();
                await index.SaveAsync(IndexPath, ct);
            }
            if (json)
            {
                Console.WriteLine(JsonSerializer.Serialize(shown, VersionIndex.JsonOptions));
                return 0;
            }
            Console.WriteLine($"index: {IndexPath}");
            Console.WriteLine($"{"channel",-12} {"kind",-8} {"version",-16} {"platform",-8} {"first seen",-10} {"last seen",-10} {"download",11} {"parts",5} {"avail",-5} sources / note");
            foreach (var e in shown)
            {
                var av = e.Availability is null ? "?" : e.Availability.Available ? "yes" : "no";
                var note = e.Availability is { Available: false, Note: { } nn } ? "  " + nn : "";
                Console.WriteLine($"{e.Channel,-12} {KindLabel(e),-8} {e.Label,-16} {e.Platform,-8} {Date(e.FirstSeen),-10} {Date(e.LastSeen),-10} {Format.Bytes(e.DownloadSize),11} {e.Parts.Count,5} {av,-5} {string.Join(',', e.Sources)}{note}");
            }
            var verified = shown.Count(e => e.Availability is not null);
            Console.WriteLine($"{shown.Count} entries, {shown.Select(e => e.Version).Distinct().Count()} versions; availability checked for {verified}, available {shown.Count(e => e.Availability?.Available == true)}.");
            return 0;
        }

        private static string KindLabel(VersionIndexEntry e) =>
            e.Kind switch
            {
                PackageKind.Full => "full",
                PackageKind.Predownload => "predl",
                _ => string.IsNullOrEmpty(e.PatchInfoUrl) ? "patch" : "patch-v2",
            };

        private static string Date(DateTimeOffset? d) => d is null || d == DateTimeOffset.MinValue ? "-" : d.Value.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private async Task<(FileManifest manifest, string platform)> LoadPackageManifestAsync(LauncherApiClient api, ChannelProfile ch, string? version)
        {
            using var cache = new CacheStore(CacheStore.DefaultPath(Root));
            var svc = new ManifestService(api, cache);
            if (version is not null)
            {
                var index = await VersionIndex.LoadAsync(IndexPath, ct);
                var entry = index.Find(ch.Key, version);
                if (entry?.FilePath is { Length: > 0 } fp)
                    return (await svc.LoadGameFilesAsync(entry.Version, fp, entry.GameFilesMd5, ct), entry.Platform);
            }
            var latest = await api.GetLatestGameAsync(ch, null, ct);
            if (version is not null && version != latest.Version)
                throw new UsageException($"Version {version} is not in the version index for {ch.Key}; run 'AnimeStudio.CLI packages versions --refresh' first.");
            return (await svc.LoadGameFilesAsync(latest, ct), UrlTools.PlatformOf(latest.Package?.FilePath ?? ""));
        }

        private async Task<int> ManifestAsync()
        {
            var ch = Channel();
            var version = a.Get("version");
            var tree = a.Flag("tree");
            var depth = a.Int("depth", 3);
            var export = a.Get("export");
            var filter = Filter();
            a.EnsureAllUsed();
            using var api = new LauncherApiClient();
            var (manifest, _) = await LoadPackageManifestAsync(api, ch, version);
            var files = filter.Apply(manifest.Files).ToList();
            if (export is not null)
            {
                await new FileManifest(manifest.Kind, manifest.Version, manifest.BaseUrl, files).ExportAsync(export, ct);
                Console.Error.WriteLine($"exported {files.Count} entries to {export}");
            }
            if (tree) PrintTree(ManifestTreeNode.Build(files), depth);
            else foreach (var f in files) Console.WriteLine($"{f.Md5}  {f.Size,13}  {f.Path}");
            Console.Error.WriteLine($"{manifest.Version}: {files.Count} of {manifest.Files.Count} files, {Format.Bytes(files.Sum(f => f.Size))}; base {manifest.BaseUrl}");
            return 0;
        }

        private static void PrintTree(ManifestTreeNode node, int depth, string indent = "")
        {
            foreach (var d in node.Folders)
            {
                Console.WriteLine($"{indent}{d.Name}/  ({d.FileCount} files, {Format.Bytes(d.TotalSize)})");
                if (depth > 1) PrintTree(d, depth - 1, indent + "  ");
            }
            foreach (var f in node.Files) Console.WriteLine($"{indent}{f.Name}  {Format.Bytes(f.Size)}");
        }

        private async Task<int> DiffAsync()
        {
            var ch = Channel();
            var from = a.Require("from");
            var to = a.Require("to");
            var export = a.Get("export");
            var filter = Filter();
            a.EnsureAllUsed();
            using var api = new LauncherApiClient();
            var (older, _) = await LoadPackageManifestAsync(api, ch, from);
            var (newer, _) = await LoadPackageManifestAsync(api, ch, to);
            var diff = ManifestDiff.Compare(filter.Apply(older.Files), filter.Apply(newer.Files));
            foreach (var c in diff.Changes)
            {
                var extra = c.Kind == ChangeKind.Moved ? "  <- " + c.Old!.Path : "";
                Console.WriteLine($"{c.Kind,-8} {c.SizeDelta,14:+#;-#;0}  {c.Path}{extra}");
            }
            Console.WriteLine($"{from} -> {to}: added {diff.Count(ChangeKind.Added)}, removed {diff.Count(ChangeKind.Removed)}, modified {diff.Count(ChangeKind.Modified)}, moved {diff.Count(ChangeKind.Moved)}, unchanged {diff.Unchanged}; loose files to fetch {Format.Bytes(diff.BytesToFetch)}");
            if (export is not null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(export))!);
                await File.WriteAllTextAsync(export, JsonSerializer.Serialize(new { channel = ch.Key, from, to, diff },
                    new JsonSerializerOptions { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } }), ct);
                Console.Error.WriteLine($"exported to {export}");
            }
            return 0;
        }

        private async Task<int> PatchInfoAsync()
        {
            var ch = Channel();
            var from = a.Require("from");
            var to = a.Get("to");
            var export = a.Get("export");
            a.EnsureAllUsed();
            using var api = new LauncherApiClient();
            PatchPackage patch;
            if (to is null)
            {
                var rsp = await api.GetLatestGameAsync(ch, from, ct);
                patch = rsp.Patch ?? throw new LauncherApiException($"The live API offers no patch from {from}.");
                to = rsp.Version;
            }
            else
            {
                var e = (await VersionIndex.LoadAsync(IndexPath, ct)).Find(ch.Key, to, from) ?? throw new UsageException($"No patch {from} -> {to} in the index.");
                patch = new PatchPackage { PatchInfoUrl = e.PatchInfoUrl, PatchInfoMd5 = e.PatchInfoMd5, VerifyFilesUrl = e.VerifyFilesUrl, VerifyFilesMd5 = e.VerifyFilesMd5 };
            }
            using var cache = new CacheStore(CacheStore.DefaultPath(Root));
            var svc = new ManifestService(api, cache);
            var info = await svc.LoadPatchInfoAsync(patch, ct);
            var groups = info.Files.GroupBy(f => f.Action).ToDictionary(g => g.Key, g => g.ToList());
            Console.WriteLine($"patch {from} -> {to}: {info.Files.Count} target files");
            foreach (var (k, list) in groups)
                Console.WriteLine($"  {k,-5} {list.Count,6} files, target {Format.Bytes(list.Sum(f => f.Size))}, diff data {Format.Bytes(list.Sum(f => f.Deltas?.Sum(d => d.PatchSize) ?? 0))}");
            if (!string.IsNullOrEmpty(patch.VerifyFilesUrl))
            {
                var verify = await svc.LoadVerifyFilesAsync(patch, ct);
                foreach (var (cat, list) in verify) Console.WriteLine($"  verify_files[{cat}]: {list.Count} files, {Format.Bytes(list.Sum(f => f.Size))}");
            }
            if (export is not null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(export))!);
                await File.WriteAllTextAsync(export, JsonSerializer.Serialize(info, ApiJson.Options), ct);
                Console.Error.WriteLine($"exported to {export}");
            }
            return 0;
        }

        private async Task<int> ResourcesAsync()
        {
            var ch = Channel();
            var platform = a.Get("platform") ?? "Windows";
            var bundles = a.List("bundle");
            var export = a.Get("export");
            var download = a.Flag("download");
            var dry = a.Flag("dry-run");
            var asVfs = a.Flag("as-vfs");
            var savedIndex = a.Get("saved-index");
            var filter = Filter();
            var options = DownloadOptionsFromArgs();
            a.EnsureAllUsed();
            if (asVfs && !options.VerifyMd5) throw new UsageException("--as-vfs requires checksum verification.");
            using var api = new LauncherApiClient();
            IReadOnlyList<ResourceBundle> sources;
            if (savedIndex is null)
            {
                var latest = await api.GetLatestGameAsync(ch, null, ct);
                var res = await api.GetLatestResourcesAsync(ch, platform, latest, ct);
                Console.WriteLine($"{ch.Key} {platform} res_version {res.ResVersion}");
                sources = res.Resources;
            }
            else
            {
                using var snapshot = JsonDocument.Parse(await File.ReadAllTextAsync(savedIndex, ct));
                var entry = snapshot.RootElement;
                string Read(string name) => entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(name, out var value) &&
                    value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
                var bundle = new ResourceBundle
                {
                    Name = Read("name"),
                    Version = Read("version"),
                    Path = Read("base_url"),
                };
                var pathParts = Uri.TryCreate(bundle.Path, UriKind.Absolute, out var source) ? source.AbsolutePath.Split('/') : [];
                var expectedHost = ch.Region == LauncherRegion.China ? "beyond.hycdn.cn" : "beyond.hg-cdn.com";
                if (bundle.Name is not ("main" or "initial") || string.IsNullOrWhiteSpace(bundle.Version) ||
                    source is null || source.Scheme != Uri.UriSchemeHttps || !source.Host.Equals(expectedHost, StringComparison.OrdinalIgnoreCase) ||
                    pathParts.Length < 6 || !pathParts[^5].Equals("resource", StringComparison.OrdinalIgnoreCase) ||
                    !pathParts[^4].Equals(platform, StringComparison.OrdinalIgnoreCase) || !pathParts[^3].Equals(bundle.Name, StringComparison.Ordinal) ||
                    !pathParts[^2].StartsWith(bundle.Version + "_", StringComparison.Ordinal) || pathParts[^1] != "files")
                    throw new UsageException("The saved index does not match the selected region, platform and resource version.");
                sources = [bundle];
            }
            using var cache = new CacheStore(CacheStore.DefaultPath(Root));
            var svc = new ManifestService(api, cache);
            var requests = new List<DownloadRequest>();
            foreach (var b in sources.Where(b => bundles.Count == 0 || bundles.Contains(b.Name, StringComparer.OrdinalIgnoreCase)))
            {
                var m = await svc.LoadResourceIndexAsync(b, ct);
                var files = filter.Apply(m.Files).ToList();
                Console.WriteLine($"  {b.Name,-8} {b.Version}  {files.Count}/{m.Files.Count} files  {Format.Bytes(files.Sum(f => f.Size))}  {b.Path}");
                if (export is not null)
                {
                    var path = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(export))!, Path.GetFileNameWithoutExtension(export) + "." + b.Name + ".json");
                    await new FileManifest(m.Kind, m.Version, m.BaseUrl, files) { Name = m.Name }.ExportAsync(path, ct);
                    Console.Error.WriteLine($"  exported {path}");
                }
                if (download && asVfs)
                {
                    requests.AddRange(AnimeStudioLayout.ForResourceView(Root, ch.Key, platform, m, files));
                    Console.WriteLine($"  AnimeStudio VFS input: {AnimeStudioLayout.ResourceFolder(Root, ch.Key, platform, m)}");
                }
                else if (download) requests.AddRange(DownloadLayout.ForFiles(Root, ch.Key, platform, m, files));
            }
            return download ? await RunDownloadsAsync(requests, options, dry) : 0;
        }

        private async Task<int> RecheckAsync()
        {
            var sources = a.List("sources");
            var only = a.Get("channel");
            var platforms = a.List("platforms");
            var crawl = new CrawlOptions
            {
                SnapshotDirectory = Root,
                VersionIndexPath = IndexPath,
                Sources = sources.Count > 0 ? sources : CatalogueSources.All,
                Channels = only is null ? KnownChannels.All : [KnownChannels.Get(only)],
                Platforms = platforms.Count > 0 ? platforms : ResourcePlatforms.All,
                HistoricalResourceFiles = a.Flag("historical-resources"),
                HistoricalCategories = a.Get("historical-categories") is { } hc ? hc.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(x => x != "none").ToList() : ["table", "json-data", "ifix-patch", "lua", "hotfix-audio"],
                UseCommunityArchive = !a.Flag("no-archive"),
                UseWayback = !a.Flag("no-wayback"),
                NewsLanguages = a.List("news-lang") is { Count: > 0 } nl ? nl : ["en-us"],
            };
            var options = new RecheckOptions
            {
                Root = Root, Crawl = crawl, Concurrency = a.Int("concurrency", 16), Resume = !a.Flag("restart"),
                HashLocal = a.Flag("hash-local"), SkipRemoteCheck = a.Flag("no-check"),
            };
            a.EnsureAllUsed();
            var progress = new Progress<RecheckProgress>(p => Console.Error.Write($"\r  {p.Stage}: {p.Done}/{p.Total}".PadRight(60)));
            var result = await new RecheckRunner(options, new ConsoleLog()).RunAsync(progress, ct);
            Console.Error.WriteLine();
            Console.WriteLine($"{"source",-18} {"items",8} {"listed",12} {"checked",8} {"available",9} {"avail size",12} {"local ok",8} {"missing",8} {"corrupt",8}");
            foreach (var s in result.Catalogue.Sources)
            {
                var items = result.Catalogue.Items.Where(i => i.Source == s.Source).ToList();
                Console.WriteLine($"{s.Source,-18} {s.Items,8} {Format.Bytes(s.Bytes),12} {s.Checked,8} {s.Available,9} {Format.Bytes(s.AvailableBytes),12} {items.Count(i => i.Local == LocalState.UpToDate),8} {items.Count(i => i.Local is LocalState.Missing or LocalState.Partial),8} {items.Count(i => i.Local == LocalState.Corrupt),8}");
            }
            Console.WriteLine($"changes since last crawl: added {result.Diff.Added.Count}, removed {result.Diff.Removed.Count}, changed {result.Diff.Changed.Count}, no longer available {result.Diff.NoLongerAvailable.Count}");
            Console.WriteLine($"catalogue {result.CataloguePath}");
            Console.WriteLine($"report    {result.ReportPath}");
            return 0;
        }

        private int Config()
        {
            var settings = ToolSettings.Load();
            var root = a.Get("root");
            var game = a.Get("game");
            var protect = a.List("protect");
            a.EnsureAllUsed();
            if (root is not null) settings.Root = Path.GetFullPath(root);
            if (game is not null)
            {
                if (!ToolSettings.LooksLikeGameFolder(game)) throw new UsageException($"{game} does not look like a game folder (no *_Data/StreamingAssets).");
                settings.GameFolder = Path.GetFullPath(game);
            }
            foreach (var p in protect) settings.ProtectedFolders.Add(Path.GetFullPath(p));
            if (root is not null || game is not null || protect.Count > 0) settings.Save();
            Console.WriteLine($"settings  {ToolSettings.FilePath}");
            Console.WriteLine($"root      {settings.EffectiveRoot}");
            Console.WriteLine($"game      {settings.GameFolder ?? "(not set)"}");
            Console.WriteLine($"protected {string.Join("; ", settings.EffectiveProtectedFolders)}");
            return 0;
        }

        private async Task<int> InstallAsync()
        {
            var game = a.Get("game") ?? ToolSettings.Load().GameFolder ?? throw new UsageException("--game is required (or set it once with 'AnimeStudio.CLI packages config --game DIR').");
            var ch = Channel();
            var platform = a.Get("platform") ?? "Windows";
            var hash = a.Flag("hash");
            var categories = a.List("category");
            var withGameFiles = a.Flag("game-files");
            var download = a.Flag("download");
            var apply = a.Flag("apply");
            var noIndexUpdate = a.Flag("no-index-update");
            var dry = a.Flag("dry-run");
            var export = a.Get("export");
            var options = DownloadOptionsFromArgs();
            a.EnsureAllUsed();
            if (!ToolSettings.LooksLikeGameFolder(game)) throw new UsageException($"{game} does not look like a game folder (no *_Data/StreamingAssets).");
            if (apply && !dry && InstallApplier.IsGameRunning())
                throw new UsageException("Endfield.exe is currently running; close the game before using --apply.");
            options = new DownloadOptions
            {
                MaxConcurrency = options.MaxConcurrency, ChunkSize = options.ChunkSize, MinFreeBytes = options.MinFreeBytes, VerifyMd5 = apply || options.VerifyMd5,
                ProtectedRoots = [.. options.ProtectedRoots, game],
            };

            using var api = new LauncherApiClient();
            var latest = await api.GetLatestGameAsync(ch, null, ct);
            var res = await api.GetLatestResourcesAsync(ch, platform, latest, ct);
            using var cache = new CacheStore(CacheStore.DefaultPath(Root));
            var svc = new ManifestService(api, cache);
            var requests = new List<DownloadRequest>();
            var applyItems = new List<InstallApplyItem>();
            var indexUpdates = new List<ResourceIndexUpdate>();
            var gaps = new List<object>();
            Console.WriteLine($"install {game} vs {ch.Key} {platform} {latest.Version}, res_version {res.ResVersion}{(hash ? ", hashing" : ", size check")}");
            Console.WriteLine($"{"category",-24} {"files",6} {"listed",11} {"present",7} {"missing",7} {"differ",6} {"to fetch",11}");
            foreach (var bundle in res.Resources)
            {
                var m = await svc.LoadResourceIndexAsync(bundle, ct);
                var report = await InstallScanner.CompareResourcesAsync(game, m.Files, hash, ct);
                foreach (var c in report.Categories)
                    Console.WriteLine($"{bundle.Name + "/" + c.Category,-24} {c.Files,6} {Format.Bytes(c.Bytes),11} {c.Present,7} {c.Missing,7} {c.Different,6} {Format.Bytes(c.MissingBytes),11}");
                var wanted = report.Gaps.Where(g => categories.Count == 0 || categories.Contains(g.Category, StringComparer.OrdinalIgnoreCase)).ToList();
                gaps.AddRange(wanted.Select(g => new { bundle = bundle.Name, category = g.Category, path = g.Entry.Path, size = g.Entry.Size, md5 = g.Entry.Md5, state = g.State.ToString(), url = m.UrlOf(g.Entry) }));
                var reqs = DownloadLayout.ForFiles(Root, ch.Key, platform, m, wanted.Select(g => g.Entry));
                requests.AddRange(reqs);
                if (wanted.Count > 0)
                {
                    applyItems.AddRange(wanted.Zip(reqs, (g, r) => InstallApplier.ForResourceGap(game, r, g.Entry)));
                    if (!noIndexUpdate && wanted.Count == report.Gaps.Count())
                        indexUpdates.Add(InstallApplier.ForResourceIndex(game, bundle));
                    else if (apply && !noIndexUpdate)
                        Console.Error.WriteLine($"{bundle.Name}: index update deferred because some bundle gaps are unselected.");
                }
            }
            if (withGameFiles)
            {
                var pkg = await svc.LoadGameFilesAsync(latest, ct);
                var report = await InstallScanner.CompareGameFilesAsync(game, pkg.Files, hash, ct);
                foreach (var c in report.Categories)
                    Console.WriteLine($"{c.Category,-24} {c.Files,6} {Format.Bytes(c.Bytes),11} {c.Present,7} {c.Missing,7} {c.Different,6} {Format.Bytes(c.MissingBytes),11}");
                var wanted = report.Gaps.Where(g => categories.Count == 0 || categories.Contains(g.Category, StringComparer.OrdinalIgnoreCase)).ToList();
                gaps.AddRange(wanted.Select(g => new { bundle = "game_files", category = g.Category, path = g.Entry.Path, size = g.Entry.Size, md5 = g.Entry.Md5, state = g.State.ToString(), url = pkg.UrlOf(g.Entry) }));
                var reqs = DownloadLayout.ForFiles(Root, ch.Key, platform, pkg, wanted.Select(g => g.Entry));
                requests.AddRange(reqs);
                applyItems.AddRange(wanted.Zip(reqs, (g, r) => InstallApplier.ForGameFileGap(game, r, g.Entry)));
            }
            Console.WriteLine($"selected gaps: {requests.Count} files, {Format.Bytes(requests.Sum(r => r.ExpectedSize ?? 0))}{(categories.Count > 0 ? " in " + string.Join(", ", categories) : "")}");
            if (export is not null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(export))!);
                await File.WriteAllTextAsync(export, JsonSerializer.Serialize(gaps, new JsonSerializerOptions { WriteIndented = true }), ct);
                Console.Error.WriteLine($"exported to {export}");
            }
            if ((download || apply) && requests.Count > 0)
            {
                var dlCode = await RunDownloadsAsync(requests, options, dry);
                if (dlCode != 0 || dry || !apply) return dlCode;
                var applyResult = await InstallApplier.ApplyAsync(game, Root, applyItems, indexUpdates, api, checkGameRunning: true,
                    new Progress<InstallApplyProgress>(p => Console.Error.Write($"\r  installing {p.Done}/{p.Total}: {p.CurrentFile}".PadRight(90))), ct);
                Console.Error.WriteLine();
                Console.WriteLine($"installed {applyResult.Applied} files, updated {applyResult.IndexesUpdated} index(es), backed up {applyResult.BackedUp} file(s)" +
                                  (applyResult.BackupDirectory is { } b ? $" to {b}" : ""));
            }
            return 0;
        }

        private async Task<List<CatalogueItem>> SelectCatalogueItemsAsync()
        {
            var source = a.Get("source");
            var state = a.Get("state");
            var unavailable = a.Flag("unavailable");
            var filter = Filter();
            var doc = await CatalogueDocument.LoadAsync(Path.Combine(Root, "catalogue", "catalogue.json"), ct)
                      ?? throw new UsageException("No catalogue yet; run 'AnimeStudio.CLI packages recheck' first.");
            LocalState? wanted = state?.ToLowerInvariant() switch
            {
                null => null,
                "missing" => LocalState.Missing,
                "partial" => LocalState.Partial,
                "uptodate" or "up-to-date" => LocalState.UpToDate,
                "corrupt" => LocalState.Corrupt,
                _ => throw new UsageException("--state expects missing, partial, uptodate or corrupt."),
            };
            return doc.Items.Where(i => (source is null || string.Equals(i.Source, source, StringComparison.OrdinalIgnoreCase))
                                        && (wanted is null || i.Local == wanted)
                                        && (!unavailable || i.Check is { Ok: false })
                                        && filter.Matches(i.ToEntry())).ToList();
        }

        private async Task<int> CatalogueAsync()
        {
            var tree = a.Flag("tree");
            var depth = a.Int("depth", 3);
            var export = a.Get("export");
            var items = await SelectCatalogueItemsAsync();
            a.EnsureAllUsed();
            if (export is not null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(export))!);
                await File.WriteAllTextAsync(export, JsonSerializer.Serialize(items, new JsonSerializerOptions(CatalogueDocument.JsonOptions) { WriteIndented = true }), ct);
                Console.Error.WriteLine($"exported {items.Count} items to {export}");
            }
            if (tree) PrintTree(ManifestTreeNode.Build(items.Select(i => i.ToEntry())), depth);
            else
            {
                foreach (var i in items)
                {
                    var av = i.Check is null ? "?" : i.Check.Ok ? "ok" : "NO";
                    Console.WriteLine($"{av,-3} {i.Local?.ToString() ?? "-",-9} {i.Kind,-12} {(i.Size is { } sz ? Format.Bytes(sz) : "-"),11}  {i.Source}/{i.Path}");
                }
            }
            Console.Error.WriteLine($"{items.Count} items, {Format.Bytes(items.Sum(i => i.Size ?? 0))}");
            return 0;
        }

        private async Task<int> GetAsync()
        {
            var dry = a.Flag("dry-run");
            var options = DownloadOptionsFromArgs();
            var items = await SelectCatalogueItemsAsync();
            a.EnsureAllUsed();
            var requests = CatalogueLocal.Requests(Root, items.Where(i => i.Check?.Ok != false));
            if (requests.Count == 0)
            {
                Console.WriteLine("nothing to download");
                return 0;
            }
            return await RunDownloadsAsync(requests, options, dry);
        }

        private DownloadOptions DownloadOptionsFromArgs() => new()
        {
            MaxConcurrency = a.Int("concurrency", 16),
            ChunkSize = (long)a.Int("chunk-mb", 16) << 20,
            MinFreeBytes = (long)a.Int("min-free-gb", 25) << 30,
            VerifyMd5 = !a.Flag("no-verify"),
            ProtectedRoots = DownloadLayout.DefaultProtectedRoots,
        };

        private async Task<int> DownloadAsync()
        {
            var ch = Channel();
            var version = a.Require("version");
            var from = a.Get("from");
            var full = a.Flag("full");
            var files = a.Flag("files");
            var animeStudio = a.Flag("animestudio");
            var dry = a.Flag("dry-run");
            var filter = Filter();
            var options = DownloadOptionsFromArgs();
            a.EnsureAllUsed();
            if ((full ? 1 : 0) + (files ? 1 : 0) + (animeStudio ? 1 : 0) + (from is null ? 0 : 1) != 1)
                throw new UsageException("Choose exactly one of --full, --from VERSION (patch), --files or --animestudio.");
            if (animeStudio && !options.VerifyMd5) throw new UsageException("--animestudio requires checksum verification.");
            using var api = new LauncherApiClient();
            List<DownloadRequest> requests;
            if (files || animeStudio)
            {
                var (manifest, platform) = await LoadPackageManifestAsync(api, ch, version);
                var chosen = filter.Apply(animeStudio ? AnimeStudioLayout.SelectWindowsFiles(manifest) : manifest.Files).ToList();
                if (animeStudio)
                    Console.WriteLine($"AnimeStudio input: {DownloadLayout.VersionFolder(Root, ch.Key, platform, manifest.Version)}");
                else if (filter.IsEmpty) Console.Error.WriteLine("no filter given: selecting every loose file of the package");
                requests = DownloadLayout.ForFiles(Root, ch.Key, platform, manifest, chosen);
            }
            else
            {
                var index = await VersionIndex.LoadAsync(IndexPath, ct);
                var entry = index.Find(ch.Key, version, from);
                // Signed (expiring) URLs and missing entries are refreshed from the live API when it still serves them.
                if (entry is null || entry.SignedUrls)
                {
                    var rsp = await api.GetLatestGameAsync(ch, from, ct);
                    var fresh = from is null ? VersionIndexEntry.FromFull(ch.Key, rsp, DateTimeOffset.UtcNow, VersionDiscovery.LiveSource)
                                             : VersionIndexEntry.FromPatch(ch.Key, rsp, DateTimeOffset.UtcNow, VersionDiscovery.LiveSource);
                    if (fresh is not null && fresh.Version == version)
                    {
                        index.Upsert(fresh);
                        await index.SaveAsync(IndexPath, ct);
                        entry = fresh;
                    }
                }
                if (entry is null) throw new UsageException($"No {(from is null ? "full package" : "patch from " + from)} for {version} in the index; run 'AnimeStudio.CLI packages versions --refresh'.");
                requests = DownloadLayout.ForEntry(Root, entry);
            }
            return await RunDownloadsAsync(requests, options, dry);
        }

        private async Task<int> RunDownloadsAsync(List<DownloadRequest> requests, DownloadOptions options, bool dry)
        {
            using var engine = new DownloadEngine(options);
            var need = engine.Preflight(requests);
            Console.WriteLine($"{requests.Count} files, {Format.Bytes(requests.Sum(r => r.ExpectedSize ?? 0))} total, still to fetch: {string.Join(", ", need.Select(kv => kv.Key + " " + Format.Bytes(kv.Value)))}");
            if (requests.Count == 0) return 0;
            Console.WriteLine($"target: {DownloadLayout.CommonFolder(requests.Select(r => r.DestinationPath))}");
            if (dry)
            {
                foreach (var r in requests.Take(50)) Console.WriteLine($"  {r.Name}  {r.ExpectedSize}  {r.ExpectedMd5}");
                if (requests.Count > 50) Console.WriteLine($"  ... {requests.Count - 50} more");
                return 0;
            }
            using var keys = new CancellationTokenSource();
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, keys.Token);
            var keyLoop = Console.IsInputRedirected ? Task.CompletedTask : Task.Run(async () =>
            {
                while (!linked.IsCancellationRequested)
                {
                    if (Console.KeyAvailable)
                    {
                        var k = Console.ReadKey(intercept: true).KeyChar;
                        if (k is 'p' or 'P') engine.Pause.Toggle();
                        else if (k is 'c' or 'C') await keys.CancelAsync();
                    }
                    await Task.Delay(100, CancellationToken.None);
                }
            }, CancellationToken.None);
            var progress = new Progress<DownloadProgress>(p =>
            {
                var pct = p.TotalBytes > 0 ? 100.0 * p.DoneBytes / p.TotalBytes : 0;
                var line = $"\r{pct,6:0.0}%  {Format.Bytes(p.DoneBytes)}/{Format.Bytes(p.TotalBytes)}  {Format.Bytes((long)p.BytesPerSecond)}/s  files {p.FilesDone}/{p.FilesTotal} failed {p.FilesFailed}{(p.Paused ? "  [paused]" : "")}";
                Console.Error.Write(line.PadRight(100));
            });
            var results = await engine.RunAsync(requests, progress, linked.Token);
            await keys.CancelAsync();
            await keyLoop;
            Console.Error.WriteLine();
            foreach (var r in results.Where(r => r.Outcome is DownloadOutcome.Failed)) Console.WriteLine($"FAILED {r.Request.Name}: {r.Error}");
            var receipt = Path.Combine(DownloadLayout.CommonFolder(requests.Select(r => r.DestinationPath)), "download-receipt.json");
            await File.WriteAllTextAsync(receipt, JsonSerializer.Serialize(results.Select(r => new
            {
                file = r.Request.Name, path = r.Request.DestinationPath, url = UrlTools.WithoutQuery(r.Request.Url),
                size = r.Request.ExpectedSize, expected_md5 = r.Request.ExpectedMd5, md5 = r.Md5, outcome = r.Outcome.ToString(), error = r.Error,
            }), new JsonSerializerOptions { WriteIndented = true }), CancellationToken.None);
            Console.WriteLine($"completed {results.Count(r => r.Outcome == DownloadOutcome.Completed)}, already present {results.Count(r => r.Outcome == DownloadOutcome.AlreadyPresent)}, failed {results.Count(r => r.Outcome == DownloadOutcome.Failed)}, cancelled {results.Count(r => r.Outcome == DownloadOutcome.Canceled)}; receipt {receipt}");
            return results.Any(r => r.Outcome is DownloadOutcome.Failed) ? 1 : results.Any(r => r.Outcome == DownloadOutcome.Canceled) ? 130 : 0;
        }

        // Referenced so the constant is visible to users of --help output in the source; also used for the UA print.
        public static string UserAgent => PoliteHttp.UserAgent;
    }
}

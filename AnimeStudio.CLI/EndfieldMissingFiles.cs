#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AnimeStudio.Endfield;
using AnimeStudio.Packages.Api;
using AnimeStudio.Packages.Cache;
using AnimeStudio.Packages.Download;
using AnimeStudio.Packages.Online;

namespace AnimeStudio.CLI
{
    /// <summary>
    /// The build being extracted (server, platform, game version) and what to do about chunks that the local block
    /// metadata lists but the install lacks. Shared by decompile-game, vfs-extract and missing-files.
    /// </summary>
    internal sealed class MissingFilesOptions
    {
        public string? Server { get; set; }
        public string? Platform { get; set; }
        public string? GameVersion { get; set; }
        public string? CacheRoot { get; set; }
        public bool Check { get; set; }
        public bool Download { get; set; }
        /// <summary>The option that downloads, named in hints (missing-files uses --download).</summary>
        public string DownloadFlag { get; init; } = "--download-missing";

        /// <summary>Whether the official CDN should be consulted.</summary>
        public bool Online => Check || Download || Server != null || Platform != null || GameVersion != null || CacheRoot != null;

        internal const string HelpLines = """
                  --server <global|cn>      Server of the build being extracted (default: global).
                  --platform <pc|android>   Platform of the build (default: pc).
                  --game-version <VERSION>  Game version (default: the version detected in the game folder).
                  --check-missing           Look up chunks missing locally on the official public CDN for that build.
                  --download-missing        Also download them (MD5 and size verified) into the missing-file cache.
                  --online-cache <DIR>      Missing-file cache root (default: <packages root>\missing-files). It is never
                                            inside the game folder; cached chunks are read after the local ones.
            """;

        /// <summary>Consumes one of the options at <paramref name="i"/>; false when the argument is not one of them.</summary>
        public bool TryParse(string[] args, ref int i)
        {
            string Next(ref int index)
            {
                if (index + 1 >= args.Length)
                    throw new ArgumentException($"{args[index]} requires a value.");
                return args[++index];
            }
            switch (args[i])
            {
                case "--server":
                    Server = Next(ref i);
                    return true;
                case "--platform":
                    Platform = Next(ref i);
                    return true;
                case "--game-version":
                    GameVersion = Next(ref i);
                    return true;
                case "--online-cache":
                    CacheRoot = Next(ref i);
                    return true;
                case "--check-missing":
                    Check = true;
                    return true;
                case "--download-missing":
                    Download = true;
                    return true;
                default:
                    return false;
            }
        }
    }

    /// <summary>
    /// Finds chunks missing from a local install, looks them up on the public, unauthenticated CDN of the exact build,
    /// and downloads the available ones (size and MD5 verified) into a cache folder outside the game folder. Extraction
    /// then reads them after the local folders.
    /// </summary>
    internal static class EndfieldMissingFiles
    {
        internal const string Command = "missing-files";

        internal const string Help = $"""
            Usage: AnimeStudio.CLI.exe missing-files <GAME_FOLDER> [OPTIONS]

            List the chunks that the local VFS metadata of an Endfield install lists but that are not on disk, and which of
            them the official public CDN serves for the selected build. Nothing is written into the game folder.

            Options:
                  --download                Download the available files into the missing-file cache (MD5 and size verified).
                  --json <FILE>             Also write the result as JSON.
                  --fallback-assets <DIR>   A base layer read under <GAME_FOLDER> (for example an APK's VFS under its
                                            hot-update folder), as the game reads them; give the update folder first.
            {MissingFilesOptions.HelpLines}
            """;

        internal static int Run(string[] args)
        {
            if (args.Length == 1 || args.Skip(1).Any(a => a is "-h" or "--help"))
            {
                Console.WriteLine(Help);
                return 0;
            }
            var options = new MissingFilesOptions { Check = true, DownloadFlag = "--download" };
            string? game = null, json = null, fallback = null;
            for (var i = 1; i < args.Length; i++)
            {
                if (options.TryParse(args, ref i))
                    continue;
                switch (args[i])
                {
                    case "--download":
                        options.Download = true;
                        break;
                    case "--fallback-assets":
                        fallback = i + 1 < args.Length ? args[++i] : throw new ArgumentException("--fallback-assets requires a folder.");
                        break;
                    case "--json":
                        json = i + 1 < args.Length ? args[++i] : throw new ArgumentException("--json requires a file.");
                        break;
                    default:
                        if (args[i].StartsWith('-') || game != null)
                            throw new ArgumentException($"Unexpected argument '{args[i]}'.");
                        game = args[i];
                        break;
                }
            }
            if (game == null || !Directory.Exists(game))
                throw new ArgumentException("Give the game folder (or a resource version folder containing VFS).");
            game = Path.GetFullPath(game);
            if (fallback != null && !Directory.Exists(Path.Combine(fallback, EndfieldVfsLoader.VfsDirectoryName)))
                throw new ArgumentException("--fallback-assets must be a folder that contains VFS.");
            var roots = fallback != null && Directory.Exists(Path.Combine(game, EndfieldVfsLoader.VfsDirectoryName))
                ? new EndfieldVfsInput(game, game, Path.GetFullPath(fallback))
                : EndfieldVfsInput.Find(game) ?? throw new FileNotFoundException($"No VFS folder in {game}.");
            if (fallback != null && roots.Fallback == null)
                throw new ArgumentException("--fallback-assets needs <GAME_FOLDER> to be the update folder that contains VFS.");
            var result = Resolve(game, roots, options, Console.Out);
            if (json != null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(json))!);
                File.WriteAllText(json, JsonSerializer.Serialize(new
                {
                    source = result.Source == null ? null : new { server = result.Source.Server, platform = result.Source.Platform, version = result.Source.Version },
                    cacheFolder = result.CacheFolder,
                    resourceVersion = result.Plan?.ResourceVersion,
                    missing = result.Missing.Count,
                    available = result.Plan?.Available.Select(f => new { path = f.Needed.Path, size = f.Entry.Size, md5 = f.Entry.Md5, origin = f.Origin }),
                    availableBytes = result.Plan?.AvailableBytes ?? 0,
                    unavailable = result.Plan?.Unavailable.Select(f => new { path = f.Needed.Path, reason = f.Reason }),
                    downloaded = result.Download?.Verified.Count ?? 0,
                    failed = result.Download?.Failed.Select(f => new { path = f.Needed.Path, reason = f.Reason }),
                    stillMissing = result.StillMissing,
                }, new JsonSerializerOptions { WriteIndented = true }));
            }
            return result.Download is { Complete: false } ? 1 : 0;
        }

        internal sealed record Result(GameSource? Source, string? CacheFolder, IReadOnlyList<EndfieldVfsMissingChunk> Missing,
            MissingFilesPlan? Plan, MissingFilesDownload? Download, EndfieldVfsInput Roots, int StillMissing);

        /// <summary>
        /// The build to look up: the given server, platform and version, defaulting to global, pc and the version
        /// detected in <paramref name="versionFolder"/>.
        /// </summary>
        internal static GameSource ResolveSource(string versionFolder, MissingFilesOptions options)
        {
            var version = options.GameVersion ?? EndfieldGameVersion.Detect(versionFolder)?.Version
                ?? throw new ArgumentException("The game version could not be detected locally; give it with --game-version.");
            return new GameSource(options.Server ?? "global", options.Platform ?? "pc", version);
        }

        /// <summary>
        /// For decompile-game and vfs-extract: reports chunks missing locally, looks them up online when asked, downloads
        /// them with --download-missing, and returns the input with the cache folder added as a read-only supplement.
        /// </summary>
        internal static EndfieldVfsInput Prepare(string versionFolder, EndfieldVfsInput roots, MissingFilesOptions options, TextWriter log)
        {
            if (!options.Online)
            {
                var missing = EndfieldVfsMissingChunks.Find(roots);
                if (missing.Count > 0)
                    log.WriteLine($"[missing] {missing.Count:N0} chunks ({Format.Bytes(missing.Sum(m => m.Length))}) listed by the local metadata are not on disk. " +
                        "Add --check-missing (or --server, --platform, --game-version) to look them up on the official CDN, and --download-missing to fetch them.");
                return roots;
            }
            return Resolve(versionFolder, roots, options, log).Roots;
        }

        internal static Result Resolve(string versionFolder, EndfieldVfsInput roots, MissingFilesOptions options, TextWriter log)
        {
            var source = ResolveSource(versionFolder, options);
            var cache = source.CacheFolder(options.CacheRoot);
            var protectedRoots = ProtectedRoots(versionFolder, roots);
            foreach (var root in protectedRoots)
                if (IsInside(cache, root))
                    throw new ArgumentException($"The missing-file cache {cache} is inside the game folder. Choose --online-cache outside the installation.");
            EndfieldVfsInput WithCache() => Directory.Exists(Path.Combine(cache, EndfieldVfsLoader.VfsDirectoryName)) ? roots with { Supplements = new[] { cache } } : roots;

            var current = WithCache();
            var missing = EndfieldVfsMissingChunks.Find(current);
            log.WriteLine($"[missing] build {source}; cache {cache}");
            if (missing.Count == 0)
            {
                log.WriteLine("[missing] No chunks are missing.");
                return new Result(source, cache, missing, null, null, current, 0);
            }
            log.WriteLine($"[missing] {missing.Count:N0} chunks ({Format.Bytes(missing.Sum(m => m.Length))}) listed by the local metadata are not on disk; checking the official CDN.");

            MissingFilesPlan plan;
            try
            {
                using var api = new LauncherApiClient();
                using var store = new CacheStore(CacheStore.DefaultPath(DownloadLayout.DefaultRoot));
                var resolver = MissingFilesResolver.CreateDefault(api, store);
                plan = resolver.ResolveAsync(source, layers => NeededFiles(roots, layers), cache,
                    localVersion: EndfieldGameVersion.Detect(versionFolder)?.Version).GetAwaiter().GetResult();
            }
            catch (Exception e) when (e is LauncherApiException or HttpRequestException or JsonException or IOException or InvalidDataException or UnauthorizedAccessException or TaskCanceledException)
            {
                log.WriteLine($"[missing] The official CDN could not be checked: {e.Message}");
                return new Result(source, cache, missing, null, null, current, missing.Count);
            }
            log.WriteLine($"[missing] {plan.Summary}" + (plan.ResourceVersion == null ? "" : $" (resources {plan.ResourceVersion})"));
            foreach (var note in plan.Notes)
                log.WriteLine("[missing] " + note);
            foreach (var file in plan.Unavailable.Take(20))
                log.WriteLine($"[missing]   not available: {file.Needed.Path}: {file.Reason}");
            if (plan.Unavailable.Count > 20)
                log.WriteLine($"[missing]   … {plan.Unavailable.Count - 20:N0} more not available");
            if (plan.Available.Count == 0)
                return new Result(source, cache, missing, plan, null, current, missing.Count);
            if (!options.Download)
            {
                log.WriteLine($"[missing] Run again with {options.DownloadFlag} to download them into {cache}.");
                return new Result(source, cache, missing, plan, null, current, missing.Count);
            }

            log.WriteLine($"[missing] Downloading {plan.Available.Count:N0} files ({Format.Bytes(plan.AvailableBytes)}) into {cache}");
            var lastReport = DateTime.MinValue;
            var progress = new SyncProgress(p =>
            {
                if ((DateTime.UtcNow - lastReport).TotalSeconds < 2 && p.DoneBytes < p.TotalBytes)
                    return;
                lastReport = DateTime.UtcNow;
                log.WriteLine($"[missing] {Format.Bytes(p.DoneBytes)} / {Format.Bytes(p.TotalBytes)}, files {p.FilesDone}/{p.FilesTotal}");
            });
            using var cancel = new CancellationTokenSource();
            ConsoleCancelEventHandler onCancel = (_, e) => { e.Cancel = true; cancel.Cancel(); };
            Console.CancelKeyPress += onCancel;
            MissingFilesDownload download;
            try
            {
                download = MissingFilesResolver.DownloadAsync(plan, protectedRoots, progress, cancel.Token).GetAwaiter().GetResult();
            }
            catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException or TaskCanceledException)
            {
                // Out of disk space, a protected cache folder or a lost connection: extraction goes on with what is on disk.
                log.WriteLine($"[missing] The download stopped: {e.Message}");
                current = WithCache();
                return new Result(source, cache, missing, plan, new MissingFilesDownload([], plan.Available.Select(f => new UnavailableFile(f.Needed, e.Message)).ToList(), false),
                    current, EndfieldVfsMissingChunks.Find(current).Count);
            }
            finally
            {
                Console.CancelKeyPress -= onCancel;
            }
            log.WriteLine($"[missing] Downloaded and verified {download.Verified.Count:N0} files (size and MD5 match the published values); {download.Failed.Count:N0} failed{(download.Canceled ? ", cancelled" : "")}.");
            foreach (var file in download.Failed.Take(20))
                log.WriteLine($"[missing]   failed: {file.Needed.Path}: {file.Reason}");
            current = WithCache();
            var still = EndfieldVfsMissingChunks.Find(current).Count;
            log.WriteLine($"[missing] {still:N0} chunks are still missing.");
            return new Result(source, cache, missing, plan, download, current, still);
        }

        /// <summary>The input folders, and the game folder when <paramref name="versionFolder"/> is one: nothing is written there.</summary>
        private static IReadOnlyList<string> ProtectedRoots(string versionFolder, EndfieldVfsInput roots) =>
            new[] { AnimeStudio.Packages.ToolSettings.LooksLikeGameFolder(versionFolder) ? versionFolder : null, roots.DataDirectory, roots.Primary, roots.Fallback }
                .OfType<string>().Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>Missing chunks of <paramref name="roots"/> read with the extra layers (cache, staged metadata) that exist.</summary>
        internal static IReadOnlyCollection<NeededFile> NeededFiles(EndfieldVfsInput roots, IReadOnlyList<string> layers) =>
            EndfieldVfsMissingChunks.Find(roots with { Supplements = layers.Where(l => Directory.Exists(Path.Combine(l, EndfieldVfsLoader.VfsDirectoryName))).ToArray() })
                .Select(m => new NeededFile(m.RelativePath, m.Length, m.Layer)).ToList();

        private static bool IsInside(string path, string root)
        {
            var relative = Path.GetRelativePath(root, Path.GetFullPath(path));
            return relative == "." || (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal));
        }

        /// <summary>Reports progress on the calling thread (console output stays ordered).</summary>
        private sealed class SyncProgress(Action<DownloadProgress> report) : IProgress<DownloadProgress>
        {
            private readonly object _gate = new();

            public void Report(DownloadProgress value)
            {
                lock (_gate)
                    report(value);
            }
        }
    }
}

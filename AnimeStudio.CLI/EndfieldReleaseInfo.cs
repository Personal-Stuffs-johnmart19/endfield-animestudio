#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using AnimeStudio.Endfield;
using AnimeStudio.Packages;
using AnimeStudio.Packages.Api;
using AnimeStudio.Packages.Crypto;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    /// <summary>
    /// The release identity of a game folder, for a local server's config and resource endpoints: the package (the
    /// launcher's encrypted config.ini: version, app code, region, channel), the native input hashes, the resource
    /// releases of the local indexes (index_/pref_ main and initial, Persistent over StreamingAssets) and the VFS block
    /// versions. With <c>--online</c> the public launcher API adds the CDN package and resource roots for that channel
    /// (the folder suffixes a server's resource paths need, which no local file holds) and whether they match.
    /// </summary>
    internal static class EndfieldReleaseInfo
    {
        internal const string Command = "release-info";
        internal const string Format = "animestudio-endfield-release-v1";
        internal const string OutputFolder = "release";
        internal const string OutputFile = "release.json";

        internal const string Help = """
            Usage: AnimeStudio.CLI.exe release-info <GAME_FOLDER> [-o <FILE>] [--online]

            Write the release identity of a local install as JSON (stdout without -o): package version, app code,
            region and channel from the launcher's config.ini; SHA-256 of GameAssembly.dll, global-metadata.dat,
            UnityPlayer.dll and the game executable; the resource release, file count and size of each local resource
            index (index_main/index_initial/pref_main/pref_initial in Persistent and StreamingAssets); the version of
            every VFS block. "server_release" has the fields of a server's release manifest (client and cdn).

              --online   Also ask the public launcher API (get_latest, get_latest_resources) for the channel the
                         config names: package file_path and game_files_md5, the resource roots (main, initial) with
                         their CDN folder suffixes, and whether the served release matches the local one. No account
                         or device data is sent.

            decompile-game runs the same as its "release" step (release/release.json); --release-online asks the API.
            """;

        // Keys of config.ini that identify the release; anything else (uninstall commands, paths) is not copied.
        private static readonly string[] ConfigKeys = { "version", "entry", "entry_md5", "appcode", "region", "channel", "sub_channel" };
        private static readonly string[] NativeFiles = { "GameAssembly.dll", "UnityPlayer.dll" };
        private static readonly string[] IndexNames = { "index_main.json", "index_initial.json", "pref_main.json", "pref_initial.json" };

        internal static int Run(string[] args)
        {
            string? game = null, output = null;
            var online = false;
            for (var i = 1; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "-o":
                    case "--output":
                        output = i + 1 < args.Length ? args[++i] : throw new ArgumentException("-o needs a file.");
                        break;
                    case "--online":
                        online = true;
                        break;
                    default:
                        if (args[i].StartsWith('-') || game != null)
                            throw new ArgumentException($"Unknown argument '{args[i]}'.");
                        game = args[i];
                        break;
                }
            }
            if (game == null)
                throw new ArgumentException("Pass the game folder.");
            var roots = EndfieldVfsInput.Find(game) ?? throw new FileNotFoundException($"No VFS folder in {game}.");
            var document = Build(Path.GetFullPath(game), roots, roots.CreateLoader().DiscoverCatalog(), online, Console.Error);
            if (output == null)
                Console.WriteLine(document.ToString(Formatting.Indented));
            else
                Write(document, output);
            return 0;
        }

        internal static void Write(JObject document, string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var temporary = path + ".tmp";
            File.WriteAllText(temporary, document.ToString(Formatting.Indented), new UTF8Encoding(false));
            File.Move(temporary, path, overwrite: true);
        }

        internal static JObject Build(string game, EndfieldVfsInput roots, IReadOnlyList<EndfieldVfsCatalogEntry> catalog, bool online, TextWriter log)
        {
            var config = ReadLauncherConfig(Path.Combine(game, "config.ini"));
            var detected = EndfieldGameVersion.Detect(game);
            var native = new JObject();
            var executable = (string?)config?["entry"];
            foreach (var name in NativeFiles.Concat(executable is { Length: > 0 } && executable.IndexOfAny(new[] { '/', '\\' }) < 0 ? new[] { executable } : Array.Empty<string>()))
                if (File.Exists(Path.Combine(game, name)))
                    native[name] = Sha256(Path.Combine(game, name));
            var metadata = Path.Combine(roots.DataDirectory, "il2cpp_data", "Metadata", "global-metadata.dat");
            if (File.Exists(metadata))
                native["global-metadata.dat"] = Sha256(metadata);

            var indexes = new JArray();
            foreach (var (layer, folder) in new[] { ("Persistent", Path.Combine(roots.DataDirectory, "Persistent")), ("StreamingAssets", Path.Combine(roots.DataDirectory, "StreamingAssets")) })
                foreach (var name in IndexNames)
                    if (ReadIndex(Path.Combine(folder, name)) is { } index)
                    {
                        index.AddFirst(new JProperty("file", name));
                        index.AddFirst(new JProperty("layer", layer));
                        indexes.Add(index);
                    }
            // The release in use: the first (Persistent before StreamingAssets) index that names one, per bundle.
            string? Release(string bundle) => indexes.OfType<JObject>()
                .Where(i => (string?)i["file"] == $"index_{bundle}.json" && i["version"]?.Type == JTokenType.String)
                .Select(i => (string?)i["version"]).FirstOrDefault();
            var resources = new JObject { ["main"] = Release("main"), ["initial"] = Release("initial") };

            var blocks = new JArray(catalog.Where(e => e.CanonicalInfo != null).OrderBy(e => e.HashDirectory, StringComparer.Ordinal).Select(e => new JObject
            {
                ["hash_directory"] = e.HashDirectory,
                ["block_type"] = e.CanonicalInfo!.BlockType.GetName(),
                ["vfs_version"] = e.CanonicalInfo.Version,
                ["layer"] = e.CanonicalIsPrimary ? "primary" : "fallback",
                ["chunks"] = e.CanonicalInfo.Chunks.Count,
                ["files"] = e.CanonicalInfo.Chunks.Sum(c => c.Files.Count),
            }));
            var vfsVersion = blocks.Count == 0 ? (int?)null : blocks.Max(b => (int)b["vfs_version"]!);

            var document = new JObject
            {
                ["format"] = Format,
                ["package"] = new JObject
                {
                    ["version"] = (string?)config?["version"] ?? detected?.Version,
                    ["player_version"] = detected?.Version,
                    ["launcher_config"] = config,
                },
                ["native"] = native,
                ["resources"] = new JObject { ["release"] = resources, ["indexes"] = indexes },
                ["vfs"] = new JObject { ["version"] = vfsVersion, ["blocks"] = blocks },
            };
            var server = new JObject
            {
                ["client"] = new JObject
                {
                    ["package_version"] = document["package"]!["version"],
                    ["vfs_version"] = vfsVersion,
                    ["logical_resource_release"] = resources["main"],
                    ["game_assembly_sha256"] = native["GameAssembly.dll"],
                    ["global_metadata_sha256"] = native["global-metadata.dat"],
                },
            };
            if (online)
            {
                var platform = File.Exists(Path.Combine(game, "GameAssembly.dll")) ? "Windows" : "Android";
                var cdn = QueryLauncher(config, platform, (string?)document["package"]!["version"], resources, log);
                document["online"] = cdn;
                if (cdn["error"] == null)
                    server["cdn"] = new JObject
                    {
                        ["domain"] = cdn["domain"],
                        ["resources"] = new JObject(((JArray)cdn["resources"]!).OfType<JObject>().Select(r => new JProperty((string)r["name"]!, r["path"]))),
                        ["package"] = new JObject { ["file_path"] = cdn["package"]!["file_path"], ["game_files_md5"] = cdn["package"]!["game_files_md5"], ["sub_channel"] = cdn["package"]!["sub_channel"] },
                    };
            }
            document["server_release"] = server;
            return document;
        }

        /// <summary>The release keys of the launcher's encrypted config.ini, or null when it is missing or not readable.</summary>
        internal static JObject? ReadLauncherConfig(string path)
        {
            if (!File.Exists(path))
                return null;
            string text;
            try
            {
                text = Encoding.UTF8.GetString(ManifestCodecs.DecryptLauncherManifest(File.ReadAllBytes(path)));
            }
            catch (Exception e) when (e is CryptographicException or InvalidDataException)
            {
                // A plain-text config (some installs) is read as is.
                text = File.ReadAllText(path);
            }
            var values = new JObject();
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                var equals = line.IndexOf('=');
                if (equals <= 0 || line.StartsWith('[') || line.StartsWith(';'))
                    continue;
                var key = line[..equals].Trim();
                if (ConfigKeys.Contains(key, StringComparer.Ordinal))
                    values[key] = line[(equals + 1)..].Trim();
            }
            return values.Count == 0 ? null : values;
        }

        /// <summary>Version, file count and size of one obfuscated resource index or prefer list, or null when absent.</summary>
        internal static JObject? ReadIndex(string path)
        {
            if (!File.Exists(path))
                return null;
            try
            {
                var index = JObject.Parse(Encoding.UTF8.GetString(ManifestCodecs.DecodeResourceIndex(File.ReadAllBytes(path))));
                var files = index["files"] as JArray ?? new JArray();
                return new JObject
                {
                    ["version"] = index["version"],
                    ["is_initial"] = index["isInitial"],
                    ["reboot_version"] = index["rebootVersion"],
                    ["files"] = files.Count,
                    ["bytes"] = files.OfType<JObject>().Sum(f => (long?)f["size"] ?? 0),
                    ["md5"] = Convert.ToHexString(MD5.HashData(File.ReadAllBytes(path))).ToLowerInvariant(),
                };
            }
            catch (Exception e) when (e is FormatException or JsonException or InvalidCastException)
            {
                return new JObject { ["error"] = e.Message };
            }
        }

        private static JObject QueryLauncher(JObject? config, string platform, string? localVersion, JObject localResources, TextWriter log)
        {
            var appcode = (string?)config?["appcode"];
            var channel = int.TryParse((string?)config?["channel"], out var c) ? c : (int?)null;
            var subChannel = int.TryParse((string?)config?["sub_channel"], out var s) ? s : (int?)null;
            var profile = KnownChannels.All.FirstOrDefault(p => p.GameAppCode == appcode && p.Channel == channel && p.SubChannel == subChannel);
            if (profile == null)
                return new JObject { ["error"] = $"No known launcher channel for app code {appcode ?? "(none)"}, channel {channel}, sub-channel {subChannel}." };
            try
            {
                using var client = new LauncherApiClient();
                var latest = client.GetLatestGameAsync(profile).GetAwaiter().GetResult();
                var served = client.GetLatestResourcesAsync(profile, platform, latest).GetAwaiter().GetResult();
                log.WriteLine($"[release] {profile.Key} {platform}: package {latest.Version}, resources {served.ResVersion}.");
                return new JObject
                {
                    ["channel"] = profile.Key,
                    ["platform"] = platform,
                    ["package"] = new JObject
                    {
                        ["version"] = latest.Version,
                        ["file_path"] = latest.Package?.FilePath,
                        ["game_files_md5"] = latest.Package?.GameFilesMd5,
                        ["sub_channel"] = latest.Package?.SubChannel,
                        ["total_size"] = latest.Package?.TotalSize,
                        ["matches_local"] = latest.Version == localVersion,
                    },
                    ["domain"] = served.Domain,
                    ["res_version"] = served.ResVersion,
                    ["patch_index_path"] = served.PatchIndexPath,
                    ["resources"] = new JArray(served.Resources.Select(r => new JObject
                    {
                        ["name"] = r.Name,
                        ["version"] = r.Version,
                        ["path"] = r.Path,
                        ["index_url"] = r.IndexUrl,
                        ["matches_local"] = r.Version == (string?)localResources[r.Name],
                    })),
                };
            }
            catch (Exception e) when (e is LauncherApiException or System.Net.Http.HttpRequestException or System.Threading.Tasks.TaskCanceledException or System.Text.Json.JsonException)
            {
                return new JObject { ["channel"] = profile.Key, ["error"] = e.Message };
            }
        }

        private static string Sha256(string path)
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        }
    }
}

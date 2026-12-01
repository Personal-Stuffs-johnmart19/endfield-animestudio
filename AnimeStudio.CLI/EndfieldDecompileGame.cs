#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using AnimeStudio.Endfield;
using AnimeStudio.Il2Cpp;
using Newtonsoft.Json;

namespace AnimeStudio.CLI
{
    /// <summary>
    /// decompile-game: the managed dump, the whole VFS (bundles excepted), MemoryPack JsonData and lip sync, and
    /// every bundle chunk exported as assets with CAB maps, in one resumable job with a coverage report and a
    /// failure manifest. Each step records completion in &lt;output&gt;/_decompile/state.json; vfs-extract and the
    /// bundle step also resume inside the step.
    /// </summary>
    internal static class EndfieldDecompileGame
    {
        internal const string Command = "decompile-game";
        internal static readonly string[] Steps = { "il2cpp", "vfs", "memorypack", "cabmaps", "assets", "report" };

        internal const string Help = """
            Usage: AnimeStudio.CLI.exe decompile-game <GAME_FOLDER> -o <OUTPUT> [OPTIONS]

            Decompile a whole Arknights: Endfield install in one resumable job:
              il2cpp      Cpp2IL dump (DummyDll, il2cpp-map.json, memorypack-schema.json)   -> il2cpp/
              vfs         vfs-extract of every block except Bundle and InitBundle           -> vfs/
              memorypack  JsonData and JsonLip* MemoryPack binaries to JSON                  -> json-decoded/
              cabmaps     CAB maps for Bundle, InitBundle and the Persistent overlay         -> cabmaps/
              assets      every bundle chunk exported (Convert) with the CAB maps            -> assets/<block>/<chunk>/
              report      decompile-report.json (per-type coverage) and failures.jsonl

            Run the same command again to resume; finished steps and chunks are skipped.

            Options:
              -o, --output <OUTPUT>    Output folder (required).
                  --steps <LIST>       Comma list of the steps above to run. [default: all]
                  --max-chunks <N>     Export at most N more bundle chunks in this run (for sampling).
                  --verify-md5         Verify chunk and file MD5s during vfs-extract.
            """;

        private sealed class State
        {
            public SortedDictionary<string, string> Done { get; set; } = new(StringComparer.Ordinal);
        }

        private sealed record Failure(string Step, string Item, string Error);

        public static int Run(string[] args)
        {
            string? game = null, output = null;
            var steps = new HashSet<string>(Steps, StringComparer.OrdinalIgnoreCase);
            int? maxChunks = null;
            var verify = false;
            for (var i = 1; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "-o":
                    case "--output":
                        output = Next(args, ref i);
                        break;
                    case "--steps":
                        steps = new HashSet<string>(Next(args, ref i).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);
                        if (steps.FirstOrDefault(s => !Steps.Contains(s, StringComparer.OrdinalIgnoreCase)) is { } unknown)
                            throw new ArgumentException($"Unknown step '{unknown}'; steps are {string.Join(", ", Steps)}.");
                        break;
                    case "--max-chunks":
                        maxChunks = int.Parse(Next(args, ref i), System.Globalization.CultureInfo.InvariantCulture);
                        break;
                    case "--verify-md5":
                        verify = true;
                        break;
                    default:
                        if (args[i].StartsWith('-') || game != null)
                            throw new ArgumentException($"Unexpected argument '{args[i]}'.");
                        game = args[i];
                        break;
                }
            }
            if (game == null || !Directory.Exists(game))
                throw new ArgumentException("Give the game folder: the one that contains Endfield_Data and GameAssembly.dll.");
            if (output == null)
                throw new ArgumentException("Give the output folder with -o.");

            var roots = FindVfsRoots(game) ?? throw new FileNotFoundException($"No Endfield_Data/Persistent/VFS or StreamingAssets/VFS under {game}.");
            Directory.CreateDirectory(output);
            var stateDir = Path.Combine(output, "_decompile");
            Directory.CreateDirectory(stateDir);
            var statePath = Path.Combine(stateDir, "state.json");
            var state = File.Exists(statePath) ? JsonConvert.DeserializeObject<State>(File.ReadAllText(statePath)) ?? new State() : new State();
            var failures = new List<Failure>();
            var failuresPath = Path.Combine(output, "failures.jsonl");

            void Mark(string step)
            {
                state.Done[step] = DateTime.UtcNow.ToString("o");
                File.WriteAllText(statePath, JsonConvert.SerializeObject(state, Formatting.Indented));
            }

            bool Should(string step)
            {
                if (!steps.Contains(step))
                    return false;
                if (state.Done.ContainsKey(step) && step != "assets" && step != "report")
                {
                    Console.WriteLine($"[{step}] already done; skipping.");
                    return false;
                }
                Console.WriteLine($"[{step}] starting");
                return true;
            }

            var il2cppDir = Path.Combine(output, "il2cpp");
            if (Should("il2cpp"))
            {
                ManagedDumper.Run(new ManagedDumpOptions(Il2CppInputs.Locate(game), il2cppDir), line => Console.WriteLine("[il2cpp] " + line));
                Mark("il2cpp");
            }

            var loader = new EndfieldVfsLoader(roots.Primary, roots.Fallback);
            var catalog = loader.DiscoverCatalog().Where(e => e.CanonicalInfo != null).ToList();
            var bundleBlocks = catalog.Where(e => e.CanonicalInfo!.BlockType is EndfieldVfsBlockType.Bundle or EndfieldVfsBlockType.InitialBundle).ToList();

            var vfsDir = Path.Combine(output, "vfs");
            if (Should("vfs"))
            {
                var options = new EndfieldVfsExtract.Options { Primary = roots.Primary, Fallback = roots.Fallback, Output = vfsDir, VerifyMd5 = verify };
                foreach (var entry in catalog.Except(bundleBlocks))
                    options.BlockHashes.Add(entry.HashDirectory);
                var coverage = EndfieldVfsExtract.Extract(options, Console.Out);
                foreach (var block in coverage.Where(b => b.Failed > 0))
                    failures.Add(new Failure("vfs", block.BlockType, $"{block.Failed} files failed; see vfs/_extract/failures.jsonl"));
                Mark("vfs");
            }

            var decodedDir = Path.Combine(output, "json-decoded");
            if (Should("memorypack"))
            {
                var schemaPath = Path.Combine(il2cppDir, "memorypack-schema.json");
                var poolDir = MemoryPackStringPool.FindDirectory(Path.Combine(vfsDir, "JsonData", "Data", "Json"));
                if (!File.Exists(schemaPath) || poolDir == null)
                    throw new FileNotFoundException("The memorypack step needs il2cpp/memorypack-schema.json and vfs/JsonData/Data/Json/StringPool; run the il2cpp and vfs steps first.");
                var decoder = new MemoryPackDataDecoder(new MemoryPackDecoder(MemoryPackSchema.Load(schemaPath), MemoryPackStringPool.Load(poolDir)));
                foreach (var block in Directory.EnumerateDirectories(vfsDir).Select(Path.GetFileName).Where(b => b == "JsonData" || b!.StartsWith("JsonLip", StringComparison.Ordinal)))
                {
                    var json = Path.Combine(vfsDir, block!, "Data", "Json");
                    if (!Directory.Exists(json))
                        continue;
                    var summary = decoder.DecodeTree(json, Path.Combine(decodedDir, block!), line => Console.WriteLine($"[memorypack] {block}/{line}"));
                    if (summary.Failed > 0)
                        failures.Add(new Failure("memorypack", block!, $"{summary.Failed} files did not decode exactly; see json-decoded/{block}/decode-results.jsonl"));
                }
                Mark("memorypack");
            }

            var mapsDir = Path.Combine(output, "cabmaps");
            var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot locate the CLI executable for child exports.");
            if (Should("cabmaps"))
            {
                Directory.CreateDirectory(mapsDir);
                foreach (var (name, dir) in CabMapRoots(roots, bundleBlocks))
                {
                    var exit = RunChild(exe, new[] { dir, Path.Combine(stateDir, "cabmap-scratch"), "--game", "ArknightsEndfield", "--map_op", "CABMap", "--map_name", name, "--cab_map_dir", mapsDir, "--silent" }, $"[cabmaps] {name}");
                    if (exit != 0)
                        failures.Add(new Failure("cabmaps", name, $"exit code {exit}"));
                }
                Mark("cabmaps");
            }

            var assetsDir = Path.Combine(output, "assets");
            if (Should("assets"))
            {
                var maps = Directory.Exists(mapsDir) ? Directory.EnumerateFiles(mapsDir, "*.bin").OrderBy(p => p, StringComparer.Ordinal).ToList() : new List<string>();
                var mainMap = maps.FirstOrDefault(m => Path.GetFileNameWithoutExtension(m) == "endfield-bundle");
                var chunks = bundleBlocks.SelectMany(e => e.CanonicalInfo!.Chunks.Select(c => (Entry: e, Chunk: c))).ToList();
                var exported = 0;
                var done = 0;
                foreach (var (entry, chunk) in chunks)
                {
                    var target = Path.Combine(assetsDir, entry.CanonicalInfo!.BlockType.ToString(), Path.GetFileNameWithoutExtension(chunk.FileName));
                    var marker = Path.Combine(target, ".done");
                    if (File.Exists(marker))
                    {
                        done++;
                        continue;
                    }
                    if (maxChunks != null && exported >= maxChunks)
                        break;
                    var chunkPath = loader.ResolveChunkPath(entry, chunk);
                    var childArgs = new List<string> { chunkPath, target, "--game", "ArknightsEndfield", "--export_type", "Convert", "--silent" };
                    if (mainMap != null)
                    {
                        childArgs.AddRange(new[] { "--map_op", "CABMap,Load", "--map_name", "endfield-bundle", "--cab_map_dir", mapsDir });
                        var fallbacks = maps.Where(m => m != mainMap).ToList();
                        if (fallbacks.Count > 0)
                        {
                            childArgs.Add("--fallback_cab_map");
                            childArgs.AddRange(fallbacks);
                        }
                    }
                    var exit = RunChild(exe, childArgs, $"[assets] {entry.CanonicalInfo.BlockType} {chunk.FileName} ({done + exported + 1}/{chunks.Count})");
                    exported++;
                    if (exit == 0)
                        File.WriteAllText(marker, DateTime.UtcNow.ToString("o"));
                    else
                        failures.Add(new Failure("assets", chunk.FileName, $"exit code {exit}"));
                }
                if (done + exported >= chunks.Count && failures.All(f => f.Step != "assets"))
                    Mark("assets");
                Console.WriteLine($"[assets] {done + exported} of {chunks.Count} chunks exported so far.");
            }

            if (failures.Count > 0)
                File.AppendAllLines(failuresPath, failures.Select(f => JsonConvert.SerializeObject(f)));

            if (Should("report"))
            {
                var report = BuildReport(output, catalog, state);
                File.WriteAllText(Path.Combine(output, "decompile-report.json"), JsonConvert.SerializeObject(report, Formatting.Indented));
                Console.WriteLine($"[report] decompile-report.json written; {CountLines(failuresPath)} failures recorded in failures.jsonl.");
                Mark("report");
            }
            return failures.Count > 0 ? 2 : 0;
        }

        private static (string Primary, string? Fallback)? FindVfsRoots(string folder)
        {
            var data = Directory.Exists(Path.Combine(folder, "Endfield_Data")) ? Path.Combine(folder, "Endfield_Data") : folder;
            var persistent = Path.Combine(data, "Persistent");
            var streaming = Path.Combine(data, "StreamingAssets");
            var hasPersistent = Directory.Exists(Path.Combine(persistent, "VFS"));
            var hasStreaming = Directory.Exists(Path.Combine(streaming, "VFS"));
            if (hasPersistent)
                return (persistent, hasStreaming ? streaming : null);
            return hasStreaming ? (streaming, null) : null;
        }

        /// <summary>The three roots docs/ENDFIELD.md names: StreamingAssets Bundle (main), InitBundle and the Persistent Bundle overlay.</summary>
        private static IEnumerable<(string Name, string Dir)> CabMapRoots((string Primary, string? Fallback) roots, List<EndfieldVfsCatalogEntry> bundleBlocks)
        {
            var streaming = roots.Fallback ?? roots.Primary;
            foreach (var entry in bundleBlocks)
            {
                var name = entry.CanonicalInfo!.BlockType == EndfieldVfsBlockType.Bundle ? "endfield-bundle" : "endfield-init";
                var dir = Path.Combine(streaming, "VFS", entry.HashDirectory);
                if (Directory.Exists(dir))
                    yield return (name, dir);
                var overlay = Path.Combine(roots.Primary, "VFS", entry.HashDirectory);
                if (roots.Fallback != null && entry.CanonicalInfo.BlockType == EndfieldVfsBlockType.Bundle && Directory.Exists(overlay) && Directory.EnumerateFiles(overlay, "*.chk").Any())
                    yield return ("endfield-persistent", overlay);
            }
        }

        private static int RunChild(string exe, IEnumerable<string> args, string label)
        {
            Console.WriteLine(label);
            var info = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in args)
                info.ArgumentList.Add(a);
            using var process = Process.Start(info) ?? throw new InvalidOperationException($"Could not start {exe}.");
            process.OutputDataReceived += (_, e) => { if (e.Data != null && (e.Data.Contains("[Error]") || e.Data.Contains("Finished exporting"))) Console.WriteLine("    " + e.Data); };
            process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) Console.WriteLine("    " + e.Data); };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            process.WaitForExit();
            return process.ExitCode;
        }

        private static int CountLines(string path) => File.Exists(path) ? File.ReadLines(path).Count() : 0;

        /// <summary>Per block and per asset type: how many files exist, were decoded, kept raw or failed.</summary>
        internal static object BuildReport(string output, IReadOnlyList<EndfieldVfsCatalogEntry> catalog, object state)
        {
            var blocks = catalog.Select(e => new
            {
                block = e.CanonicalInfo!.BlockType.ToString(),
                hashDirectory = e.HashDirectory,
                files = e.CanonicalInfo.Chunks.Sum(c => c.Files.Count),
                chunks = e.CanonicalInfo.Chunks.Count,
            }).ToList();

            object? vfs = null;
            var vfsSummary = Path.Combine(output, "vfs", "_extract", "summary.json");
            if (File.Exists(vfsSummary))
                vfs = JsonConvert.DeserializeObject(File.ReadAllText(vfsSummary));

            var memoryPack = new SortedDictionary<string, object?>(StringComparer.Ordinal);
            var decoded = Path.Combine(output, "json-decoded");
            if (Directory.Exists(decoded))
                foreach (var dir in Directory.EnumerateDirectories(decoded))
                {
                    var summary = Path.Combine(dir, "decode-summary.json");
                    if (File.Exists(summary))
                    {
                        var s = JsonConvert.DeserializeObject<MemoryPackTreeSummary>(File.ReadAllText(summary));
                        memoryPack[Path.GetFileName(dir)] = new { s?.Decoded, s?.Failed, s?.TextJson };
                    }
                }

            var assetTypes = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var assets = Path.Combine(output, "assets");
            var chunksDone = 0;
            if (Directory.Exists(assets))
            {
                foreach (var chunkDir in Directory.EnumerateDirectories(assets).SelectMany(Directory.EnumerateDirectories))
                {
                    if (File.Exists(Path.Combine(chunkDir, ".done")))
                        chunksDone++;
                    foreach (var typeDir in Directory.EnumerateDirectories(chunkDir))
                    {
                        var name = Path.GetFileName(typeDir);
                        assetTypes[name] = assetTypes.GetValueOrDefault(name) + Directory.EnumerateFiles(typeDir, "*", SearchOption.AllDirectories).Count();
                    }
                }
            }

            object? il2cpp = null;
            var manifest = Path.Combine(output, "il2cpp", "dump-manifest.json");
            if (File.Exists(manifest))
                il2cpp = JsonConvert.DeserializeObject(File.ReadAllText(manifest));

            return new
            {
                generatedUtc = DateTime.UtcNow.ToString("o"),
                state,
                il2cpp,
                blocks,
                vfs,
                memoryPack,
                assets = new { chunksExported = chunksDone, chunksTotal = catalog.Where(e => e.CanonicalInfo!.BlockType is EndfieldVfsBlockType.Bundle or EndfieldVfsBlockType.InitialBundle).Sum(e => e.CanonicalInfo!.Chunks.Count), filesByType = assetTypes },
            };
        }

        private static string Next(string[] args, ref int i)
        {
            if (i + 1 >= args.Length)
                throw new ArgumentException($"{args[i]} needs a value.");
            return args[++i];
        }
    }
}

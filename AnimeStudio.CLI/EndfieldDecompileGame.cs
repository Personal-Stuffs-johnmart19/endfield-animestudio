#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AnimeStudio.Endfield;
using AnimeStudio.Il2Cpp;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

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
        internal static readonly string[] Steps = { "il2cpp", "vfs", "index", "release", "memorypack", "flatbuffers", "placements", "terrain", "iv", "ifix", "story", "server-configs", "tables", "features", "protocol", "cabmaps", "assets", "loose", "unity", "report", "resources" };
        internal const string UnityProjectFolder = "unity-project";

        /// <summary>VFS blocks whose files are FlatBuffers (plain or LZ4Inv-compressed).</summary>
        internal static readonly string[] FlatBufferBlocks = { "DynamicStreaming", "Streaming" };
        private static readonly string[] DefaultSteps = Steps.Where(step => step is not ("loose" or "unity" or "resources" or "server-configs")).ToArray();

        /// <summary>
        /// Named step sets (--profile). server: what the local server and its research tools read (managed dump with the
        /// protocol and constants, decoded tables, InjectFix patches, dialogue graphs), without the bundle asset export.
        /// research: the default decoding set. full: every step (resources still needs --resources-repo).
        /// </summary>
        internal static readonly IReadOnlyDictionary<string, string[]> Profiles = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["server"] = new[] { "il2cpp", "vfs", "index", "release", "memorypack", "placements", "ifix", "story", "server-configs", "tables", "features", "protocol" },
            ["research"] = DefaultSteps,
            ["full"] = Steps.Where(step => step != "resources").ToArray(),
        };

        /// <summary>The VFS blocks a profile's vfs step writes (absent: every non-bundle block).</summary>
        internal static readonly IReadOnlyDictionary<string, string[]> ProfileVfsBlocks = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["server"] = EndfieldDecompileTask.ServerVfsBlocks.ToArray(),
        };

        internal const string Help = $"""
            Usage: AnimeStudio.CLI.exe decompile-game <GAME_FOLDER> -o <OUTPUT> [OPTIONS]
                   AnimeStudio.CLI.exe decompile-game --resume <OUTPUT>

            Decompile a whole Arknights: Endfield install in one resumable job:
              il2cpp      Cpp2IL dump (DummyDll, il2cpp-map.json, memorypack-schema.json,
              protocol/ schema, packet ids and message id registry, constants.jsonl
              with every const and enum value)                                  -> il2cpp/
              vfs         vfs-extract of every block except Bundle and InitBundle           -> vfs/
              index       VFS index of every logical file in every block (JSONL)            -> index/vfs-index.jsonl
              release     release identity: package (launcher config), native hashes, resource
                          releases of the local indexes, VFS block versions (release-info)  -> release/release.json
              memorypack  JsonData and JsonLip* MemoryPack binaries to JSON                  -> json-decoded/
              flatbuffers DynamicStreaming and Streaming FlatBuffers to JSON (schemas from the
                          managed dump; native-schema buffers decoded structurally)          -> flatbuffers/
              placements  DynamicStreaming main chunks: tree placements and typed interactive state bindings
                          -> placements/trees.jsonl, placements/interactive-state.jsonl, placements/mission-control.jsonl and coverage summary
              terrain     Terrain block tiles (TRET height, control and albedo maps) to PNG   -> terrain/
              iv          Irradiance volumes: index JSON, inflated bricks, region cells   -> iv/
              ifix        InjectFix hot patches (IFixPatchOut): VM methods, patched methods
                          matched to managed and native code, per-method listings  -> ifix/
              story       dialogue graphs (TextAssets declaring Beyond.Gameplay.DialogTree), GBK JSON
                          TextAssets, InitBundle boot configs and the named network mask     -> story/
              server-configs  named Unity configurations used by the offline server, read from their exact bundle slots
                                                                                          -> server-configs/
              tables      declared schema of every config table (SparkBuffer type definitions:
                          root, beans, fields, enums)        -> tables/table-schemas.sqlite, tables/schemas/
              features    the client's feature catalogue: every UnlockSystemType system with its id,
                          English name and description, icon, UI jumps and panels, and the
                          table rows that name it (from vfs/ and tables/)  -> features/features.sqlite, .json
              protocol    protocol database: messages, fields, enums, request/reply pairs (by name
                          and network mask), Lua references, send sites, handlers, client field
                          use (from il2cpp/, vfs/Lua, story/)                     -> protocol/protocol.sqlite
              cabmaps     CAB maps for Bundle, InitBundle and the Persistent overlay         -> cabmaps/
              assets      every bundle chunk exported (Convert) with the CAB maps           -> assets/<block>/<block-hash>/<chunk>/
              loose       byte-exact standalone Unity data and resources                    -> loose/
              unity       Unity project for the game's Unity release, per bundle chunk     -> unity-project/
              report      decompile-report.json (per-type coverage) and failures.jsonl
              resources   text and data repository tree (export-resources)                  -> --resources-repo/<platform>/

            Resume a saved task or run the same command again. Finished stages and chunks are reused, also after an AnimeStudio
            update; the steps a different build finished are listed so they can be rebuilt with --redo.

            Options:
              -o, --output <OUTPUT>    Output folder (required).
                  --resume <OUTPUT>    Resume a saved task using the options from its output folder.
                  --steps <LIST>       Comma list of steps. Defaults to decoding; loose copies and the Unity project are opt-in.
                  --profile <NAME>     A named step set instead of --steps (the last of the two wins): server (il2cpp, vfs, index, release, memorypack,
                                       placements, ifix, story, server-configs, tables, features, protocol: what the local server reads, no bundle asset export), research (the
                                       default) or full (every step, also loose copies and the Unity project). server also limits
                                   the vfs step to the blocks its steps read (see --vfs-blocks).
              --vfs-blocks <LIST>  Comma list of VFS block types the vfs step writes (Table, JsonData, Lua, IFixPatch, ...), or
                                   all (the default). The server profile writes Table, JsonData, JsonLip*, Lua, IFixPatch,
                                   BundleManifest and the extend data: no audio, video or world streaming blocks.
                  --il2cpp-outputs <LIST>  Add C# and/or ISIL to the managed dump (cs,isil or all).
                  --metadata <FILE>    Metadata from the same game build, if supplied separately.
                  --max-chunks <N>     Export at most N more bundle chunks in this run (for sampling).
                  --jobs <N>           Converters run at the same time (default: from this machine's hardware threads
                                       and free memory; each converter is capped to its share of memory).
                  --verify-assets      Convert every bundle object as the assets step does, but keep only each
                                       chunk's export manifest (per-asset results); the converted files are deleted.
                  --keep-raw           Also write the intermediate files the decode steps read in memory: the raw
                                       JsonLip*, Streaming, DynamicStreaming, Terrain and IV blocks under vfs/
                                       (about 216k files, 8.4 GB on PC 1.7.2) and the story step's JSON TextAssets
                                       under story/raw/.
                  --flatbuffers-structure  Also write an inferred structure (.structure.json) for every native-schema
                                       FlatBuffer (63k files, 6 GB on PC 1.7.2); without it they are written as .fb only.
                  --release-online     In the release step, also ask the public launcher API for this channel's CDN
                                       package and resource roots. This choice is kept when resuming.
                  --verify-md5         Explicitly request the default MD5 verification.
                  --require-fully-decoded  Return exit code 2 unless the default workflow completed with no undecoded VFS entries.
                  --redo <LIST>        Rebuild these finished steps (for example after an AnimeStudio update fixed them).
                  --adopt-existing     Continue an output written by an older AnimeStudio resume format, reusing its finished steps.
                  --resources-repo <DIR>       Also export the text and data repository tree (adds the resources step).
                  --resources-platform <NAME>  Platform folder in that repository (default: pc).
                  --resources-label <TEXT>     Version label for the repository, for example 1.7.2.
                  --fallback-assets <DIR>      A base layer (VFS directly inside) under <GAME_FOLDER>, read like StreamingAssets
                                               under Persistent; for example an Android payload's APK VFS under its device files.
                  --apk <FILE>                 Android: the APK whose player built-in resources (unity default resources,
                                               unity_builtin_extra) the bundle export reads.

            Chunks missing locally (the build being extracted, looked up on the official public CDN):
            {MissingFilesOptions.HelpLines}
            """;

        private sealed class State
        {
            public string InputIdentity { get; set; } = "";
            public List<Failure> Failures { get; set; } = new();
            public SortedDictionary<string, string> Done { get; set; } = new(StringComparer.Ordinal);
            /// <summary>The AnimeStudio build that completed each step (absent in outputs written before it was recorded).</summary>
            public SortedDictionary<string, string> StepTools { get; set; } = new(StringComparer.Ordinal);
            /// <summary>
            /// A fingerprint of the input files each finished step consumed (block chunk names, which are content MD5s, and
            /// lengths; the managed binaries; the player files). A step whose fingerprint changed, for example after a game
            /// hotfix, is rebuilt; the others are kept.
            /// </summary>
            public SortedDictionary<string, string> StepInputs { get; set; } = new(StringComparer.Ordinal);
        }

        /// <summary>The VFS block types each step reads (null: every block the vfs step extracts).</summary>
        private static readonly Dictionary<string, string[]?> StepBlocks = new(StringComparer.Ordinal)
        {
            ["vfs"] = null,
            ["index"] = null,
            ["memorypack"] = new[] { "JsonData", "JsonLipChinese", "JsonLipEnglish", "JsonLipJapanese", "JsonLipKorean" },
            ["flatbuffers"] = new[] { "Streaming", "DynamicStreaming" },
            ["placements"] = new[] { "DynamicStreaming" },
            ["terrain"] = new[] { "Terrain" },
            ["iv"] = new[] { "IV" },
            ["ifix"] = new[] { "IFixPatchOut" },
            ["cabmaps"] = new[] { "Bundle", "InitBundle" },
            ["story"] = new[] { "Bundle", "InitBundle" },
            ["server-configs"] = new[] { "BundleManifest", "Bundle", "InitBundle" },
            ["tables"] = new[] { "Table" },
        };

        /// <summary>
        /// Blocks that are only the input of a decode step: without --keep-raw the vfs step does not write them and the step
        /// reads them from the VFS chunks in memory. JsonData stays on disk (its text JSON and StringPool are outputs too).
        /// </summary>
        internal static readonly IReadOnlyDictionary<string, string[]> InMemoryBlocks = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["memorypack"] = new[] { "JsonLipChinese", "JsonLipEnglish", "JsonLipJapanese", "JsonLipKorean" },
            ["flatbuffers"] = new[] { "Streaming", "DynamicStreaming" },
            ["placements"] = new[] { "DynamicStreaming" },
            ["terrain"] = new[] { "Terrain" },
            ["iv"] = new[] { "IV" },
        };

        /// <summary>Steps that also read the managed dump, so a new game binary rebuilds them.</summary>
        private static readonly HashSet<string> ManagedConsumers = new(StringComparer.Ordinal) { "il2cpp", "memorypack", "flatbuffers", "ifix" };

        private sealed record Failure(string Step, string Item, string Error);

        public static int Run(string[] args)
        {
            if (args.Length >= 3 && args[1] == "--resume")
                return Run(EndfieldDecompileTask.Load(args[2]).Arguments(args[2]).Concat(args.Skip(3)).ToArray());

            string? game = null, output = null, resourcesRepo = null, resourcesLabel = null, fallbackAssets = null, apk = null;
            string? metadataOverride = null;
            var resourcesPlatform = "pc";
            var steps = new HashSet<string>(DefaultSteps, StringComparer.OrdinalIgnoreCase);
            var explicitSteps = false;
            var requireFullyDecoded = false;
            var redo = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var adoptExisting = false;
            var managedOutputs = ManagedDumpOutputs.Default;
            int? maxChunks = null;
            var verify = true;
            var verifyAssets = false;
            var keepRaw = false;
            var releaseOnline = false;
            var flatBufferStructure = false;
            string[]? vfsBlocks = null;
            int? jobsOption = null;
            var online = new MissingFilesOptions();
            for (var i = 1; i < args.Length; i++)
            {
                if (online.TryParse(args, ref i))
                    continue;
                switch (args[i])
                {
                    case "-o":
                    case "--output":
                        output = Next(args, ref i);
                        break;
                    case "--profile":
                        var profile = Next(args, ref i);
                        // The last --steps or --profile wins (a resumed task passes its saved steps first).
                        if (!Profiles.TryGetValue(profile, out var profileSteps))
                            throw new ArgumentException($"Unknown profile '{profile}'; profiles are {string.Join(", ", Profiles.Keys)}.");
                        explicitSteps = true;
                        steps = new HashSet<string>(profileSteps, StringComparer.OrdinalIgnoreCase);
                        vfsBlocks = ProfileVfsBlocks.GetValueOrDefault(profile);
                        break;
                    case "--vfs-blocks":
                        var blockList = Next(args, ref i);
                        vfsBlocks = blockList.Equals("all", StringComparison.OrdinalIgnoreCase) ? null
                            : blockList.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                        if (vfsBlocks?.FirstOrDefault(b => !Enum.TryParse<EndfieldVfsBlockType>(b, ignoreCase: false, out _) || int.TryParse(b, out _)) is { } unknownBlock)
                            throw new ArgumentException($"Unknown VFS block type '{unknownBlock}'; use names such as Table, JsonData, Lua, or all.");
                        if (vfsBlocks is { Length: 0 })
                            throw new ArgumentException("--vfs-blocks names no block; use all for every block.");
                        break;
                    case "--steps":
                        explicitSteps = true;
                        steps = new HashSet<string>(Next(args, ref i).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);
                        if (steps.Count == 0)
                            throw new ArgumentException("Select at least one extraction step.");
                        if (steps.FirstOrDefault(s => !Steps.Contains(s, StringComparer.OrdinalIgnoreCase)) is { } unknown)
                            throw new ArgumentException($"Unknown step '{unknown}'; steps are {string.Join(", ", Steps)}.");
                        break;
                    case "--max-chunks":
                        if (!int.TryParse(Next(args, ref i), System.Globalization.NumberStyles.None,
                            System.Globalization.CultureInfo.InvariantCulture, out var limit) || limit <= 0)
                            throw new ArgumentException("--max-chunks must be a positive integer.");
                        maxChunks = limit;
                        break;
                    case "--il2cpp-outputs":
                        managedOutputs |= Il2CppCli.ParseOutputs(Next(args, ref i));
                        break;
                    case "--metadata":
                        metadataOverride = Next(args, ref i);
                        break;
                    case "--resources-repo":
                        resourcesRepo = Next(args, ref i);
                        break;
                    case "--resources-platform":
                        resourcesPlatform = Next(args, ref i);
                        break;
                    case "--apk":
                        apk = Path.GetFullPath(Next(args, ref i));
                        break;
                    case "--fallback-assets":
                        fallbackAssets = Path.GetFullPath(Next(args, ref i));
                        break;
                    case "--resources-label":
                        resourcesLabel = Next(args, ref i);
                        break;
                    case "--jobs":
                        if (!int.TryParse(Next(args, ref i), out var parsedJobs) || parsedJobs < 1)
                            throw new ArgumentException("--jobs must be a positive integer.");
                        jobsOption = parsedJobs;
                        break;
                    case "--verify-assets":
                        verifyAssets = true;
                        break;
                    case "--verify-md5":
                        verify = true;
                        break;
                    case "--keep-raw":
                        keepRaw = true;
                        break;
                    case "--release-online":
                        releaseOnline = true;
                        break;
                    case "--flatbuffers-structure":
                        flatBufferStructure = true;
                        break;
                    case "--require-fully-decoded":
                        requireFullyDecoded = true;
                        break;
                    case "--redo":
                        foreach (var step in Next(args, ref i).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        {
                            if (!Steps.Contains(step, StringComparer.OrdinalIgnoreCase))
                                throw new ArgumentException($"Unknown step '{step}' for --redo; steps are {string.Join(", ", Steps)}.");
                            redo.Add(step.ToLowerInvariant());
                        }
                        break;
                    case "--adopt-existing":
                        adoptExisting = true;
                        break;
                    default:
                        if (args[i].StartsWith('-') || game != null)
                            throw new ArgumentException($"Unexpected argument '{args[i]}'.");
                        game = args[i];
                        break;
                }
            }
            if (game == null || !Directory.Exists(game))
                throw new ArgumentException("Give an extracted game package or a resource folder containing VFS.");
            if (output == null)
                throw new ArgumentException("Give the output folder with -o.");
            if (metadataOverride != null && !File.Exists(metadataOverride))
                throw new FileNotFoundException("The supplied IL2CPP metadata file does not exist.", metadataOverride);
            if (managedOutputs != ManagedDumpOutputs.Default && !steps.Contains("il2cpp"))
                throw new ArgumentException("--il2cpp-outputs requires the il2cpp step.");
            steps.Add("report");
            if (resourcesRepo != null)
                steps.UnionWith(new[] { "vfs", "index", "resources" });
            else if (steps.Contains("resources"))
                throw new ArgumentException("The resources step needs --resources-repo <DIR>.");

            game = Path.GetFullPath(game);
            output = Path.GetFullPath(output);
            var outputFromGame = Path.GetRelativePath(game, output);
            if (outputFromGame != ".." && !outputFromGame.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) && !Path.IsPathRooted(outputFromGame))
                throw new ArgumentException("Choose an output folder outside the game installation.");
            // A hot-update folder (VFS directly inside) over a separate base layer, for example an Android payload's
            // device files over the APK's VFS, is read like Persistent over StreamingAssets.
            if (fallbackAssets != null && (!Directory.Exists(Path.Combine(fallbackAssets, EndfieldVfsLoader.VfsDirectoryName)) ||
                    !Directory.Exists(Path.Combine(game, EndfieldVfsLoader.VfsDirectoryName))))
                throw new ArgumentException("--fallback-assets needs <GAME_FOLDER> and the fallback folder to contain VFS directly.");
            var roots = fallbackAssets != null ? new EndfieldVfsInput(game, game, fallbackAssets)
                : EndfieldVfsInput.Find(game) ?? throw new FileNotFoundException($"No VFS folder in {game}. Open one extracted package or prepared resource version.");
            roots = EndfieldMissingFiles.Prepare(game, roots, online, Console.Out);
            var gameData = roots.DataDirectory;
            var looseFiles = FindLooseFiles(gameData).ToList();
            var loader = roots.CreateLoader();
            var catalog = loader.DiscoverCatalog();
            var bundleBlocks = catalog.Where(IsBundle).ToList();
            Il2CppInputs? inputs = null;
            var metadata = metadataOverride ?? Path.Combine(gameData, "il2cpp_data", "Metadata", "global-metadata.dat");
            if (File.Exists(Path.Combine(game, "GameAssembly.dll")) && File.Exists(metadata))
                inputs = Il2CppInputs.Locate(game, metadata);
            if (inputs == null && metadataOverride == null && EndfieldMissingFiles.PreparePackage(game, roots, online, Console.Out) is { } package)
                inputs = Il2CppInputs.Locate(package);
            if (inputs == null && !explicitSteps && metadataOverride == null && managedOutputs == ManagedDumpOutputs.Default)
            {
                steps.Remove("il2cpp");
                steps.Remove("memorypack");
                steps.Remove("flatbuffers");
                Console.WriteLine("Resource-only input. The managed dump and binary JSON decoding require the matching game package.");
            }
            // Bundle chunks convert in single-threaded processes: as many as this machine's threads and free memory allow, each
            // capped to its share of memory (see PlanConverters).
            var (jobs, converterCap) = PlanConverters(AvailablePhysicalMemory(), TotalPhysicalMemory(), Environment.ProcessorCount, jobsOption);
            var identity = InputIdentity(game, roots, catalog, inputs, looseFiles, verify);
            Directory.CreateDirectory(output);
            var stateDir = Path.Combine(output, "_decompile");
            Directory.CreateDirectory(stateDir);
            using var runLock = new FileStream(Path.Combine(stateDir, "run.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
            var statePath = Path.Combine(stateDir, "state.json");
            var state = ReadState(statePath, output, identity, adoptExisting, out var inputsChanged);
            string? StepFingerprint(string step)
            {
                if (!StepBlocks.TryGetValue(step, out var blockTypes) && !ManagedConsumers.Contains(step) && step != "loose")
                    return null;
                var rows = new List<string>();
                if (StepBlocks.ContainsKey(step))
                    foreach (var entry in catalog.Where(e => e.CanonicalInfo != null && (blockTypes == null || blockTypes.Contains(e.CanonicalInfo.BlockType.ToString())))
                        .OrderBy(e => e.HashDirectory, StringComparer.Ordinal))
                    {
                        rows.Add(entry.HashDirectory);
                        rows.AddRange(entry.CanonicalInfo!.Chunks.Select(c => c.FileName + ":" + c.Length));
                    }
                if (ManagedConsumers.Contains(step) && inputs != null)
                    foreach (var file in new[] { inputs.BinaryPath, inputs.MetadataPath }.Where(File.Exists))
                        rows.Add(file + ":" + new FileInfo(file).Length + ":" + File.GetLastWriteTimeUtc(file).Ticks);
                if (step == "loose")
                    rows.AddRange(looseFiles.Where(File.Exists).Select(f => f + ":" + new FileInfo(f).Length + ":" + File.GetLastWriteTimeUtc(f).Ticks));
                return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", rows))));
            }
            if (inputsChanged)
                Console.WriteLine("[resume] The game files changed since the last run (for example a hotfix); steps whose input files changed are rebuilt, the others are kept.");
            var toolBuild = ToolBuild();
            foreach (var step in redo)
            {
                state.Done.Remove(step);
                state.StepTools.Remove(step);
                state.Failures.RemoveAll(f => f.Step == step);
                // Chunked steps keep a marker per finished chunk; removing them makes the step write every chunk again.
                if (step == "assets" && Directory.Exists(Path.Combine(output, "assets")))
                    foreach (var marker in Directory.EnumerateFiles(Path.Combine(output, "assets"), ".done", SearchOption.AllDirectories))
                        File.Delete(marker);
                if (step == "story" && Directory.Exists(Path.Combine(output, "story", EndfieldStoryGraphs.RangesFolder)))
                    Directory.Delete(Path.Combine(output, "story", EndfieldStoryGraphs.RangesFolder), recursive: true);
                if (step == "unity" && Directory.Exists(Path.Combine(stateDir, "unity-chunks")))
                    Directory.Delete(Path.Combine(stateDir, "unity-chunks"), recursive: true);
                Console.WriteLine($"[{step}] will be rebuilt (--redo).");
            }
            foreach (var (step, _) in state.Done)
                if (!state.StepTools.TryGetValue(step, out var builtBy) || builtBy != toolBuild)
                    Console.WriteLine($"[{step}] was completed by {(builtBy == null ? "an earlier AnimeStudio build" : "AnimeStudio " + builtBy)}; reusing it. Add --redo {step} to rebuild it with {toolBuild}.");
            var failuresPath = Path.Combine(output, "failures.jsonl");
            var code = new List<string>();
            if (managedOutputs.HasFlag(ManagedDumpOutputs.DiffableCs))
                code.Add("cs");
            if (managedOutputs.HasFlag(ManagedDumpOutputs.Isil))
                code.Add("isil");
            new EndfieldDecompileTask
            {
                GameFolder = game,
                Steps = Steps.Where(steps.Contains).ToArray(),
                Metadata = metadataOverride == null ? null : Path.GetFullPath(metadataOverride),
                ManagedOutputs = code.Count == 0 ? null : string.Join(",", code),
                MaxChunks = maxChunks,
                RequireFullyDecoded = requireFullyDecoded,
                VerifyAssets = verifyAssets,
                KeepRaw = keepRaw,
                FlatBuffersStructure = flatBufferStructure,
                ReleaseOnline = releaseOnline,
                VfsBlocks = vfsBlocks == null ? null : string.Join(",", vfsBlocks),
                Jobs = jobsOption,
                ResourcesRepository = resourcesRepo == null ? null : Path.GetFullPath(resourcesRepo),
                ResourcesPlatform = resourcesRepo == null ? null : resourcesPlatform,
                ResourcesLabel = resourcesLabel,
                FallbackAssets = fallbackAssets,
                Apk = apk,
                Server = online.Server,
                Platform = online.Platform,
                GameVersion = online.GameVersion,
                OnlineCache = online.CacheRoot == null ? null : Path.GetFullPath(online.CacheRoot),
                DownloadMissing = online.Download,
                Tool = typeof(EndfieldDecompileGame).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
            }.Save(output);

            void Save()
            {
                EndfieldDecompileTask.WriteAtomic(statePath, JsonConvert.SerializeObject(state, Formatting.Indented));
                WriteAtomic(failuresPath, string.Join(Environment.NewLine, state.Failures.Select(f => JsonConvert.SerializeObject(f))) +
                    (state.Failures.Count == 0 ? "" : Environment.NewLine));
            }

            bool Should(string step, bool outputExists = true)
            {
                if (!steps.Contains(step))
                    return false;
                if (state.Done.ContainsKey(step) && outputExists && step != "assets" && step != "report" && step != "release" && step != "protocol" && step != "features")
                {
                    var fingerprint = StepFingerprint(step);
                    var recorded = state.StepInputs.TryGetValue(step, out var saved);
                    // A state written before fingerprints existed keeps its steps unless the inputs changed.
                    if (fingerprint == null || (recorded ? saved == fingerprint : !inputsChanged))
                    {
                        if (fingerprint != null && !recorded)
                            state.StepInputs[step] = fingerprint;
                        Console.WriteLine($"[{step}] already done; skipping.");
                        return false;
                    }
                    Console.WriteLine($"[{step}] its input files changed since it finished; rebuilding.");
                }
                state.Done.Remove(step);
                if (step != "assets")
                    state.Failures.RemoveAll(f => f.Step == step);
                Console.WriteLine($"[{step}] starting");
                return true;
            }

            void Complete(string step)
            {
                if (!state.Failures.Any(f => f.Step == step))
                {
                    state.Done[step] = DateTime.UtcNow.ToString("o");
                    state.StepTools[step] = toolBuild;
                    if (StepFingerprint(step) is { } fingerprint)
                        state.StepInputs[step] = fingerprint;
                }
                Save();
            }

            void Fail(string step, string item, string error)
            {
                state.Failures.RemoveAll(f => f.Step == step && f.Item == item);
                state.Failures.Add(new Failure(step, item, error));
                Console.Error.WriteLine($"[{step}] {item}: {error}");
            }

            // The player's built-in meshes: Resources in the player data, or (Android) inside the APK.
            var apkBuiltins = apk == null ? Array.Empty<string>() : EndfieldApkPlayerData.Extract(apk, Path.Combine(stateDir, "apk-player-data"), Console.Out);
            string[] BuiltinResources() => new[] { "unity default resources", "unity_builtin_extra" }
                .Select(name => Path.Combine(gameData, "Resources", name)).Where(File.Exists).Concat(apkBuiltins).ToArray();

            // Persist the binding before writing outputs so an interrupted first step can resume.
            Save();
            var il2cppDir = Path.Combine(output, "il2cpp");
            var schemaPath = Path.Combine(il2cppDir, "memorypack-schema.json");
            if (Should("il2cpp", ManagedOutputsPresent(il2cppDir, managedOutputs)))
                RunStep("il2cpp", () =>
                {
                    if (inputs == null)
                        throw new FileNotFoundException("The managed stage needs GameAssembly.dll and matching IL2CPP metadata. Use --metadata if you have the metadata separately.");
                    ManagedDumper.Run(new ManagedDumpOptions(inputs, il2cppDir) { Outputs = managedOutputs },
                        line => Console.WriteLine("[il2cpp] " + line));
                });

            var vfsDir = Path.Combine(output, "vfs");
            // Blocks that are only an input of a selected decode step are not written by the vfs step: the decode step reads
            // them from the chunks in memory. --keep-raw writes them as before (and the decode steps then read the copies), and
            // so does the resources step, which publishes files from the vfs ledger.
            var deferredBlocks = keepRaw || steps.Contains("resources") ? new HashSet<string>(StringComparer.Ordinal) : InMemoryBlocks
                .Where(pair => steps.Contains(pair.Key)).SelectMany(pair => pair.Value).ToHashSet(StringComparer.Ordinal);
            EndfieldFileTree BlockInput(string step, string blockType, string? folder = null)
            {
                // A block the vfs step did not write (a profile's --vfs-blocks leaves it out) is read from its chunks too.
                if (!deferredBlocks.Contains(blockType) && Directory.Exists(Path.Combine(vfsDir, folder ?? blockType)))
                    return EndfieldFileTree.FromDirectory(Path.Combine(vfsDir, folder ?? blockType));
                var entries = catalog.Where(e => e.CanonicalInfo is { } info && info.Chunks.Count > 0 && info.BlockType.ToString() == blockType).ToList();
                if (entries.Count != 1)
                    throw new InvalidDataException($"Expected one {blockType} block, found {entries.Count}.");
                Console.WriteLine($"[{step}] reading {blockType} from its VFS chunks in memory (no raw copy; --keep-raw writes one).");
                return EndfieldFileTree.FromVfsBlock(loader, entries[0], verify);
            }
            // The extraction ledger verifies individual output paths on rerun.
            if (Should("vfs", outputExists: false))
                RunStep("vfs", () =>
                {
                    if (catalog.Count == 0)
                    {
                        Fail("vfs", "catalog", "No VFS blocks found.");
                        return;
                    }
                    var options = new EndfieldVfsExtract.Options { Primary = roots.Primary, Fallback = roots.Fallback, Supplements = roots.Supplements, Output = vfsDir, VerifyMd5 = verify, AdoptExisting = adoptExisting || inputsChanged };
                    options.DeferredBlockTypes.UnionWith(deferredBlocks);
                    var selected = vfsBlocks?.ToHashSet(StringComparer.Ordinal);
                    foreach (var entry in catalog.Where(e => !IsBundle(e)))
                        if (selected == null || entry.CanonicalInfo is { } info && selected.Contains(info.BlockType.ToString()))
                            options.BlockHashes.Add(entry.HashDirectory);
                    if (selected != null)
                        Console.WriteLine($"[vfs] writing {options.BlockHashes.Count} of {catalog.Count(e => !IsBundle(e))} blocks (--vfs-blocks {string.Join(",", vfsBlocks!)}).");
                    if (options.BlockHashes.Count == 0)
                        return;
                    foreach (var block in EndfieldVfsExtract.Extract(options, Console.Out, (done, total) => Progress("vfs", done, total)))
                    {
                        if (block.BlockError != null)
                            Fail("vfs", block.HashDirectory, block.BlockError);
                        else if (block.Failed + block.Missing + block.DecodeFailures > 0)
                            Fail("vfs", block.HashDirectory, $"{block.Failed} failed, {block.Missing} missing, {block.DecodeFailures} kept raw after a decoder failure; see vfs/_extract.");
                    }
                });

            var indexPath = Path.Combine(output, "index", "vfs-index.jsonl");
            var cachedIndex = state.Done.ContainsKey("index") ? ReadIndexSummary(indexPath) : null;
            var indexComplete = (int?)cachedIndex?["fileCount"] is int indexedFiles &&
                (int?)cachedIndex?["verifiedFileCount"] == indexedFiles && (int?)cachedIndex?["missingChunkCount"] == 0;
            if (Should("index", indexComplete))
                RunStep("index", () =>
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(indexPath)!);
                    var total = catalog.Sum(entry => entry.CanonicalInfo?.Chunks.Count ?? 0);
                    Progress("index", 0, total);
                    EndfieldVfsCli.WriteIndexJsonLines(roots.Primary, roots.Fallback, roots.Supplements, indexPath, verify, done =>
                    {
                        if (done % 8 == 0 || done == total)
                            Progress("index", done, total);
                    });
                });
            // Release identity: cheap (a few hashes and indexes), so it is rewritten on every run.
            if (Should("release"))
                RunStep("release", () =>
                {
                    var release = EndfieldReleaseInfo.Build(game, roots, catalog, releaseOnline, Console.Out);
                    EndfieldReleaseInfo.Write(release, Path.Combine(output, EndfieldReleaseInfo.OutputFolder, EndfieldReleaseInfo.OutputFile));
                    Console.WriteLine($"[release] package {release["package"]!["version"]}, resources {release["resources"]!["release"]!["main"]}, VFS {release["vfs"]!["version"]}.");
                });
            var decodedDir = Path.Combine(output, "json-decoded");
            var binaryBlocks = catalog.Where(e => e.CanonicalInfo is { } info && info.Chunks.Count > 0 &&
                    (info.BlockType == EndfieldVfsBlockType.JsonData || info.BlockType.ToString().StartsWith("JsonLip", StringComparison.Ordinal)))
                .Select(e => e.CanonicalInfo!.BlockType.ToString()).Distinct(StringComparer.Ordinal).ToArray();
            if (Should("memorypack", !state.Failures.Any(f => f.Step is "il2cpp" or "vfs") &&
                binaryBlocks.All(b => MemoryPackComplete(Path.Combine(decodedDir, b)))))
                RunStep("memorypack", () =>
                {
                    if (state.Failures.Any(f => f.Step is "il2cpp" or "vfs"))
                    {
                        Fail("memorypack", "prerequisites", "Resolve the failed managed dump or VFS extraction first.");
                        return;
                    }
                    if (binaryBlocks.Length == 0)
                        return;
                    var poolDir = MemoryPackStringPool.FindDirectory(Path.Combine(vfsDir, "JsonData", "Data", "Json"));
                    if (!File.Exists(schemaPath) || poolDir == null)
                    {
                        Fail("memorypack", "prerequisites", "Run the il2cpp and vfs steps to produce the schema and StringPool first.");
                        return;
                    }
                    var decoder = new MemoryPackDataDecoder(new MemoryPackDecoder(MemoryPackSchema.Load(schemaPath), MemoryPackStringPool.Load(poolDir)));
                    var processed = 0;
                    foreach (var block in binaryBlocks)
                    {
                        Progress("memorypack", processed++, binaryBlocks.Length);
                        var json = BlockInput("memorypack", block).Under("Data/Json");
                        if (json.Files.Count == 0)
                        {
                            Fail("memorypack", block, $"No Data/Json files in {json.Description}.");
                            continue;
                        }
                        var summary = decoder.DecodeTree(json.Files, json.Read, Path.Combine(decodedDir, block), line => Console.WriteLine($"[memorypack] {block}/{line}"));
                        if (summary.Failed > 0)
                            Fail("memorypack", block, $"{summary.Failed} files did not decode exactly; see json-decoded/{block}/decode-results.jsonl");
                    }
                    Progress("memorypack", processed, binaryBlocks.Length);
                });

            var flatBuffersDir = Path.Combine(output, "flatbuffers");
            var flatBufferBlocks = catalog.Where(e => e.CanonicalInfo is { } info && info.Chunks.Count > 0 && FlatBufferBlocks.Contains(info.BlockType.ToString()))
                .Select(e => e.CanonicalInfo!.BlockType.ToString()).Distinct(StringComparer.Ordinal).ToArray();
            if (Should("flatbuffers", !state.Failures.Any(f => f.Step is "il2cpp" or "vfs") &&
                flatBufferBlocks.All(b => File.Exists(Path.Combine(flatBuffersDir, b, "decode-summary.json")))))
                RunStep("flatbuffers", () =>
                {
                    if (state.Failures.Any(f => f.Step is "il2cpp" or "vfs"))
                    {
                        Fail("flatbuffers", "prerequisites", "Resolve the failed managed dump or VFS extraction first.");
                        return;
                    }
                    if (flatBufferBlocks.Length == 0)
                        return;
                    var map = Path.Combine(il2cppDir, "il2cpp-map.json");
                    if (!File.Exists(map))
                    {
                        Fail("flatbuffers", "prerequisites", "Run the il2cpp step to produce il2cpp-map.json first.");
                        return;
                    }
                    var schema = EndfieldFlatBufferSchema.FromIl2CppMap(map);
                    Directory.CreateDirectory(flatBuffersDir);
                    schema.Save(Path.Combine(flatBuffersDir, "flatbuffers-schema.json"));
                    var decoder = new EndfieldFlatBufferDecoder(schema);
                    var processed = 0;
                    foreach (var block in flatBufferBlocks)
                    {
                        var input = BlockInput("flatbuffers", block);
                        if (input.Files.Count == 0)
                        {
                            Fail("flatbuffers", block, $"No files in {input.Description}.");
                            continue;
                        }
                        var before = processed;
                        // Buffers read by native code are written decompressed (.fb); --flatbuffers-structure also writes an
                        // inferred structure for each (tables, vectors, scalars, strings; no names; 6 GB on PC 1.7.2).
                        var summary = decoder.DecodeTree(input, Path.Combine(flatBuffersDir, block), (done, total) =>
                        {
                            if (done % 1024 == 0 || done == total)
                                Progress("flatbuffers", done, total);
                        }, inferStructure: flatBufferStructure);
                        processed++;
                        Console.WriteLine($"[flatbuffers] {block}: {summary.Decoded} decoded, {summary.NativeSchema} native-schema buffers decoded structurally (no field names), {summary.Undecoded} not FlatBuffers");
                        if (summary.Undecoded > 0)
                            Fail("flatbuffers", block, $"{summary.Undecoded} files are not FlatBuffers; see flatbuffers/{block}/decode-results.jsonl");
                    }
                });

            // Placements and scene controls share the DynamicStreaming main chunks.
            var placementsDir = Path.Combine(output, "placements");
            var hasDynamicStreaming = catalog.Any(e => e.CanonicalInfo is { } info && info.Chunks.Count > 0 && info.BlockType.ToString() == "DynamicStreaming");
            if (Should("placements", !state.Failures.Any(f => f.Step == "vfs") &&
                (!hasDynamicStreaming || EndfieldDynamicSceneTrees.HasCompleteOutput(placementsDir))))
                RunStep("placements", () =>
                {
                    if (!hasDynamicStreaming)
                        return;
                    var input = BlockInput("placements", "DynamicStreaming");
                    if (input.Files.Count == 0)
                    {
                        Fail("placements", "prerequisites", "No files in the DynamicStreaming block.");
                        return;
                    }
                    var summary = EndfieldDynamicSceneTrees.DecodeTree(input, placementsDir, (done, total) => Progress("placements", done, total));
                    Console.WriteLine($"[placements] {summary.Trees} tree roots, {summary.InteractiveStates} interactive states and {summary.MissionControls} mission controls in {summary.Chunks} chunks of {summary.Maps} maps");
                    foreach (var (map, error) in summary.Failures)
                        Fail("placements", map, error);
                });

            var terrainDir = Path.Combine(output, "terrain");
            var hasTerrain = catalog.Any(e => e.CanonicalInfo is { } info && info.Chunks.Count > 0 && info.BlockType.ToString() == "Terrain");
            if (Should("terrain", !state.Failures.Any(f => f.Step == "vfs") && (!hasTerrain || File.Exists(Path.Combine(terrainDir, "decode-summary.json")))))
                RunStep("terrain", () =>
                {
                    if (!hasTerrain)
                        return;
                    var input = BlockInput("terrain", "Terrain");
                    if (state.Failures.Any(f => f.Step == "vfs") || input.Files.Count == 0)
                    {
                        Fail("terrain", "prerequisites", "Run the vfs step for the Terrain block first.");
                        return;
                    }
                    var summary = EndfieldTerrainTexture.DecodeTree(input, terrainDir, (done, total) =>
                    {
                        if (done % 1024 == 0 || done == total)
                            Progress("terrain", done, total);
                    });
                    Console.WriteLine($"[terrain] {summary.Decoded} tiles to PNG, {summary.Undecoded} not decoded");
                    if (summary.Undecoded > 0)
                        Fail("terrain", "Terrain", $"{summary.Undecoded} files did not decode; see terrain/decode-results.jsonl");
                });

            var ivDir = Path.Combine(output, "iv");
            var hasIv = catalog.Any(e => e.CanonicalInfo is { } info && info.Chunks.Count > 0 && info.BlockType.ToString() == "IV");
            if (Should("iv", !state.Failures.Any(f => f.Step == "vfs") && (!hasIv || File.Exists(Path.Combine(ivDir, "decode-summary.json")))))
                RunStep("iv", () =>
                {
                    if (!hasIv)
                        return;
                    var input = BlockInput("iv", "IV");
                    if (state.Failures.Any(f => f.Step == "vfs") || input.Files.Count == 0)
                    {
                        Fail("iv", "prerequisites", "Run the vfs step for the IV block first.");
                        return;
                    }
                    var summary = EndfieldIrradianceVolume.DecodeTree(input, ivDir, (done, total) => Progress("iv", done, total));
                    Console.WriteLine($"[iv] {summary.Indexes} indexes, {summary.Volumes} volume files ({summary.Bricks} bricks), {summary.Regions} region files, {summary.Unreferenced} volume files no index names; {summary.Undecoded} not decoded");
                    if (summary.Undecoded > 0)
                        Fail("iv", "IV", $"{summary.Undecoded} files did not decode; see iv/decode-results.jsonl");
                });

            // InjectFix hot patches replace managed gameplay methods at run time; decode them against the same build.
            var ifixDir = Path.Combine(output, "ifix");
            var ifixInput = Path.Combine(vfsDir, "IFixPatchOut");
            if (Should("ifix", !state.Failures.Any(f => f.Step == "vfs") && File.Exists(Path.Combine(ifixDir, "target-manifest.json"))))
                RunStep("ifix", () =>
                {
                    var patches = IFixCli.FindPatches(new[] { ifixInput });
                    if (patches.Count == 0)
                        return;
                    if (inputs == null)
                    {
                        Fail("ifix", "prerequisites", "Decoding iFix patches needs GameAssembly.dll and matching IL2CPP metadata.");
                        return;
                    }
                    foreach (var result in IFixCli.Decode(inputs, patches, ifixDir, line => Console.WriteLine("[ifix] " + line)).Where(r => !r.Complete))
                        Fail("ifix", result.File, $"not decoded at offset {result.ErrorOffset}: {result.Error}");
                });

            // Story: only the TextAssets of every bundle chunk, each chunk split into byte ranges of its bundles that load
            // independently (no CAB maps needed); the raw TextAssets are decoded in memory and deleted.
            var storyDir = Path.Combine(output, "story");
            if (Should("story", File.Exists(Path.Combine(storyDir, EndfieldStoryGraphs.SummaryFile))))
                RunStep("story", () =>
                {
                    var rangesDir = Path.Combine(storyDir, EndfieldStoryGraphs.RangesFolder);
                    // Ranges decoded from other input files (a hotfix) are not reused.
                    var inputsFile = Path.Combine(rangesDir, ".inputs");
                    // "init-assets" marks ranges that keep the InitBundle's other JSON; older ranges are redone.
                    var fingerprint = (StepFingerprint("story") ?? "") + (keepRaw ? " keep-raw" : "") + " init-assets";
                    if (Directory.Exists(storyDir) && (!File.Exists(inputsFile) || File.ReadAllText(inputsFile) != fingerprint))
                        foreach (var stale in new[] { rangesDir, Path.Combine(storyDir, EndfieldStoryGraphs.DialogueFolder), Path.Combine(storyDir, EndfieldStoryGraphs.TextFolder), Path.Combine(storyDir, EndfieldStoryGraphs.InitAssetsFolder), Path.Combine(storyDir, "raw") })
                            if (Directory.Exists(stale))
                                Directory.Delete(stale, recursive: true);
                    Directory.CreateDirectory(rangesDir);
                    File.WriteAllText(inputsFile, fingerprint);
                    var chunks = bundleBlocks.SelectMany(e => e.CanonicalInfo!.Chunks.Select(c => (Entry: e, Chunk: c))).ToList();
                    var work = new List<(string Key, string Layer, string ChunkPath, EndfieldVfsChunkInfo Chunk, int Slice, int Slices)>();
                    var missingRanges = new List<string>();
                    foreach (var (entry, chunk, chunkPath, missing) in ResolveBundleChunks(loader, chunks))
                    {
                        var key = entry.HashDirectory + "/" + Path.GetFileNameWithoutExtension(chunk.FileName);
                        if (chunkPath == null)
                        {
                            Fail("story", key, missing!);
                            missingRanges.Add(key);
                            continue;
                        }
                        var slices = SlicesFor(chunk.Length, jobs);
                        var chunkRanges = Path.Combine(rangesDir, entry.HashDirectory, Path.GetFileNameWithoutExtension(chunk.FileName));
                        // Ranges of an earlier split (another machine or --jobs) are replaced.
                        if (Directory.Exists(chunkRanges))
                            foreach (var other in Directory.EnumerateFiles(chunkRanges).Where(f => !f.EndsWith($"-of-{slices:D3}.json", StringComparison.Ordinal)).ToList())
                                File.Delete(other);
                        for (var s = 0; s < slices; s++)
                            if (!File.Exists(Path.Combine(chunkRanges, $"{s:D3}-of-{slices:D3}.json")))
                                work.Add((key, entry.CanonicalInfo!.BlockType.ToString(), chunkPath, chunk, s, slices));
                    }
                    var sync = new object();
                    var done = 0;
                    Console.WriteLine($"[story] {work.Count} chunk ranges to read.");
                    Progress("story", 0, work.Count);
                    // TextAssets are small: a range converter holds little more than its bundles.
                    RunInParallel(work, 2 * GiB, unit =>
                    {
                        var range = $"{unit.Slice:D3}-of-{unit.Slices:D3}";
                        var label = unit.Key + "/" + range;
                        var scratch = Path.Combine(stateDir, "story-scratch", unit.Key.Replace('/', '-') + "-" + range);
                        try
                        {
                            if (Directory.Exists(scratch))
                                Directory.Delete(scratch, recursive: true);
                            Directory.CreateDirectory(scratch);
                            var offsets = Path.Combine(scratch, ".bundle-offsets.txt");
                            File.WriteAllLines(offsets, unit.Chunk.Files.Select(f => f.Offset).Distinct().OrderBy(o => o).Select(o => o.ToString(CultureInfo.InvariantCulture)));
                            var exportDir = Path.Combine(scratch, "export");
                            var manifest = Path.Combine(scratch, "_export-manifest.jsonl");
                            var child = RunChild(new[] { unit.ChunkPath, exportDir, "--game", "ArknightsEndfield", "--types", "TextAsset", "--export_type", "Convert", "--strict_export", "--silent",
                                "--export_manifest_jsonl", manifest, "--export_slice", $"{unit.Slice}/{unit.Slices}", "--block_offsets", offsets }, $"[story] {label}");
                            var issue = child.Complete ? ReadBundleExportIssue(manifest) : child.Diagnostic;
                            if (issue != null)
                                throw new InvalidDataException($"TextAsset export did not complete. {issue}");
                            EndfieldStoryGraphs.DecodeRange(exportDir, manifest, storyDir, unit.Layer, unit.Key, range, keepRaw ? Path.Combine(storyDir, "raw") : null, sync);
                        }
                        catch (Exception e) when (IsStepFailure(e))
                        {
                            lock (sync)
                            {
                                Fail("story", label, e.Message);
                                missingRanges.Add(label);
                            }
                        }
                        finally
                        {
                            if (Directory.Exists(scratch))
                                Directory.Delete(scratch, recursive: true);
                            lock (sync)
                                Progress("story", ++done, work.Count);
                        }
                    });
                    var counts = EndfieldStoryGraphs.WriteIndex(storyDir, "bundles", missingRanges);
                    // A JSON-like TextAsset that does not parse is malformed in the game itself (1.7.2 ships one, a prefab
                    // table, not a graph); it is listed in the summary rather than failing the step.
                    Console.WriteLine($"[story] {counts.DialogueGraphs} dialogue graphs, {counts.GbkPayloads} GBK JSON payloads, {counts.OtherJson} other JSON and {counts.NotJson} non-JSON TextAssets; " +
                        $"{counts.Unresolved} malformed JSON-like TextAssets (see story/{EndfieldStoryGraphs.SummaryFile}).");
                    WriteNetworkMask(storyDir, Path.Combine(il2cppDir, "protocol", "schema.json"));
                });

            var serverConfigsPath = Path.Combine(output, EndfieldCommonSkillConfig.Folder, EndfieldCommonSkillConfig.FileName);
            if (Should("server-configs", File.Exists(serverConfigsPath)))
                RunStep("server-configs", () =>
                {
                    File.Delete(serverConfigsPath);
                    var scratch = Path.Combine(stateDir, "server-configs-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(scratch);
                    try
                    {
                        EndfieldCommonSkillConfig.Extract(loader, catalog, bundleBlocks, scratch, serverConfigsPath, verify,
                            args =>
                            {
                                var child = RunChild(args, "[server-configs] CommonSkillConfig");
                                if (!child.Complete)
                                    throw new InvalidDataException(child.Diagnostic);
                            });
                    }
                    finally
                    {
                        DeleteChunkStaging(stateDir, scratch);
                    }
                });

            // Table schemas: the Table block's SparkBuffer files declare their types; read in memory from the VFS.
            var tablesDir = Path.Combine(output, EndfieldTableSchemas.OutputFolder);
            if (Should("tables", File.Exists(Path.Combine(tablesDir, EndfieldTableSchemas.DatabaseFile))))
                RunStep("tables", () =>
                {
                    var entries = catalog.Where(e => e.CanonicalInfo is { } info && info.Chunks.Count > 0 && info.BlockType == EndfieldVfsBlockType.Table).ToList();
                    if (entries.Count != 1)
                        throw new InvalidDataException($"Expected one Table block, found {entries.Count}.");
                    var input = EndfieldFileTree.FromVfsBlock(loader, entries[0], verify);
                    Directory.CreateDirectory(tablesDir);
                    var counts = EndfieldTableSchemas.Write(input, tablesDir, (done, total) => Progress("tables", done, total), default);
                    foreach (var (name, error) in counts.Failures)
                        Fail("tables", name, error);
                    Console.WriteLine($"[tables] {counts.Tables} tables ({counts.Failures.Count} unreadable), {counts.Beans} bean definitions, {counts.Fields} field paths.");
                });

            // Feature catalogue: seconds, from the decoded tables, their schemas and the Lua panels; rewritten on every run.
            if (Should("features"))
                RunStep("features", () =>
                {
                    var schemas = Path.Combine(tablesDir, EndfieldTableSchemas.DatabaseFile);
                    var systemConfig = Directory.Exists(Path.Combine(vfsDir, "Table"))
                        ? Directory.EnumerateFiles(Path.Combine(vfsDir, "Table"), "GameSystemConfigTable.json", SearchOption.AllDirectories).FirstOrDefault() : null;
                    if (!File.Exists(schemas) || systemConfig == null)
                        throw new InvalidDataException("The features step needs the tables step's table-schemas.sqlite and the vfs step's decoded Table block.");
                    var luaRoot = Path.Combine(vfsDir, "Lua");
                    var panels = Directory.Exists(luaRoot)
                        ? Directory.EnumerateDirectories(luaRoot, "Panels", SearchOption.AllDirectories).FirstOrDefault(d => Path.GetFileName(Path.GetDirectoryName(d)) == "UI") : null;
                    var counts = EndfieldFeatureCatalogue.Write(Path.GetDirectoryName(systemConfig)!, schemas, panels, Path.Combine(output, EndfieldFeatureCatalogue.OutputFolder));
                    Console.WriteLine($"[features] {counts.Systems} systems, {counts.Configs} system configs, {counts.Jumps} UI jumps, {counts.References} table references, " +
                        $"{counts.Panels} UI panels" + (counts.Language == null ? " (no I18nTextTable_EN: names not resolved)." : $", text in {counts.Language}.") +
                        (panels == null ? " No vfs/Lua UI/Panels: no panel list." : ""));
                });

            // Protocol database: seconds, from the il2cpp, vfs (Lua) and story outputs, so rewritten on every run.
            var protocolSchema = Path.Combine(il2cppDir, "protocol", "schema.json");
            if (Should("protocol"))
                RunStep("protocol", () =>
                {
                    if (!File.Exists(protocolSchema))
                        throw new InvalidDataException("The protocol step needs the il2cpp step's protocol/schema.json.");
                    var codeIndex = Path.Combine(il2cppDir, "code-index.sqlite");
                    var lua = Path.Combine(vfsDir, "Lua");
                    var mask = Path.Combine(storyDir, EndfieldNetworkMask.OutputFile);
                    var counts = EndfieldProtocolDatabase.Write(protocolSchema, File.Exists(codeIndex) ? codeIndex : null, Directory.Exists(lua) ? lua : null, output,
                        File.Exists(mask) ? mask : null, Path.Combine(output, EndfieldProtocolDatabase.OutputFolder, EndfieldProtocolDatabase.OutputFile));
                    Console.WriteLine($"[protocol] {counts.Messages} messages, {counts.Pairs} pairs, {counts.LuaRefs} Lua references, {counts.SendSites} send sites, " +
                        $"{counts.Handlers} handlers, {counts.FieldUses} field uses, {counts.LuaSends} Lua send rows, {counts.FieldReads} field reads" +
                        (File.Exists(codeIndex) ? "" : " (no code-index.sqlite: no send sites, handlers or field use)") +
                        (Directory.Exists(lua) ? "" : " (no vfs/Lua: no Lua references)") + (File.Exists(mask) ? "." : " (no network mask)."));
                });

            var mapsDir = Path.Combine(output, "cabmaps");
            var mapSources =CabMapRoots(loader, roots, bundleBlocks).OrderBy(m => m.Name, StringComparer.Ordinal).ToList();
            var mapPaths = mapSources.Select(m => Path.Combine(mapsDir, m.Name + ".bin")).ToList();
            if (Should("cabmaps", mapPaths.All(File.Exists)))
                RunStep("cabmaps", () =>
                {
                    Directory.CreateDirectory(mapsDir);
                    var processed = 0;
                    var mapSync = new object();
                    Progress("cabmaps", 0, mapSources.Count);
                    // The maps are independent; build them side by side.
                    RunInParallel(mapSources, 4 * GiB, source =>
                    {
                        var (name, dir, bundleSlots) = source;
                        var target = Path.Combine(mapsDir, name + ".bin");
                        File.Delete(target);
                        // Only the bundles the current block metadata lists. Chunks keep replaced bundles at unlisted offsets,
                        // and a folder can hold staged chunks; either would map stale copies of live CAB names.
                        var filterData = Path.Combine(stateDir, name + ".bundles.json");
                        WriteAtomic(filterData, JsonConvert.SerializeObject(bundleSlots));
                        var child = RunChild(new[] { dir, Path.Combine(stateDir, "cabmap-scratch-" + name), "--game", "ArknightsEndfield", "--map_op", "CABMap", "--map_name", name, "--cab_map_dir", mapsDir,
                            "--filter_data", filterData, "--strict_export", "--silent" }, $"[cabmaps] {name}");
                        lock (mapSync)
                        {
                            if (!child.Complete || !File.Exists(target))
                                Fail("cabmaps", name, $"No complete CAB map was produced. {child.Diagnostic}");
                            Progress("cabmaps", ++processed, mapSources.Count);
                        }
                    });
                });

            var assetsDir = Path.Combine(output, "assets");
            if (Should("assets"))
                RunStep("assets", () =>
                {
                    if (mapPaths.Count > 0 && (!state.Done.ContainsKey("cabmaps") ||
                        mapPaths.Any(path => !File.Exists(path) || new FileInfo(path).Length == 0)))
                    {
                        Fail("assets", "prerequisites", "Build the CAB maps successfully before exporting bundles.");
                        return;
                    }
                    state.Failures.RemoveAll(f => f.Step == "assets" && f.Item is "step" or "prerequisites");
                    var maps = mapPaths.Where(File.Exists).ToList();
                    var builtinResources = BuiltinResources();
                    var chunks = bundleBlocks.SelectMany(e => e.CanonicalInfo!.Chunks.Select(c => (Entry: e, Chunk: c))).ToList();
                    var reused = 0;
                    var done = 0;
                    var sync = new object();
                    // Pre-pass: reuse finished chunks, report missing ones and pick the chunks this run converts.
                    var work = new List<(EndfieldVfsCatalogEntry Entry, EndfieldVfsChunkInfo Chunk, string Path)>();
                    foreach (var (entry, chunk, chunkPath, missing) in ResolveBundleChunks(loader, chunks))
                    {
                        var key = entry.HashDirectory + "/" + chunk.FileName;
                        var finished = ChunkTarget(assetsDir, entry, chunk);
                        // A chunk checked with --verify-assets kept only its manifest; a full export converts it again.
                        if (ChunkComplete(finished) && (verifyAssets || !File.Exists(Path.Combine(finished, VerifyOnlyMarker))))
                        {
                            state.Failures.RemoveAll(f => f.Step == "assets" && f.Item == key);
                            done++;
                            reused++;
                            continue;
                        }
                        // A chunk absent from a partial input is reported but does not use up the --max-chunks sample.
                        if (chunkPath == null)
                        {
                            Fail("assets", key, missing!);
                            continue;
                        }
                        if (maxChunks.HasValue && work.Count >= maxChunks.Value)
                            continue;
                        work.Add((entry, chunk, chunkPath));
                    }
                    // A chunk is converted by several processes, each exporting one contiguous range of its assets
                    // (--export_slice). A process that reaches its memory cap stops after the current asset and the rest of its
                    // range is queued again for a fresh process (--export_from), so no converter grows past its share of memory.
                    var queue = new LinkedList<(int Chunk, int Slice, int Slices, int From)>();
                    var outstanding = new int[work.Count];
                    foreach (var w in Enumerable.Range(0, work.Count).OrderByDescending(w => work[w].Chunk.Length).ThenBy(w => w))
                    {
                        var slices = SlicesFor(work[w].Chunk.Length, jobs, (jobs + work.Count - 1) / work.Count);
                        outstanding[w] = slices;
                        for (var s = 0; s < slices; s++)
                            queue.AddLast((w, s, slices, 0));
                    }
                    var chunkFailed = new bool[work.Count];
                    var parallel = Math.Max(1, Math.Min(jobs, queue.Count));
                    var capMb = (int)(converterCap / (1024 * 1024));
                    Console.WriteLine($"[assets] {reused} chunks reused, {work.Count} to convert as {queue.Count} ranges with {parallel} parallel converters of up to {converterCap / (double)GiB:F1} GB each.");
                    var attempts = 0;
                    var running = 0;
                    var restarts = 0;
                    Progress("assets", reused, chunks.Count);
                    foreach (var (entry, chunk, _) in work)
                    {
                        var stem = Path.GetFileNameWithoutExtension(chunk.FileName);
                        DeleteChunkStaging(stateDir, Path.Combine(stateDir, "chunk-staging-" + stem));
                    }

                    void Convert((int Chunk, int Slice, int Slices, int From) unit)
                    {
                        var (entry, chunk, chunkPath) = work[unit.Chunk];
                        var key = entry.HashDirectory + "/" + chunk.FileName;
                        var target = ChunkTarget(assetsDir, entry, chunk);
                        var stem = Path.GetFileNameWithoutExtension(chunk.FileName);
                        var staging = Path.Combine(stateDir, "chunk-staging-" + stem);
                        var retired = Path.Combine(stateDir, "chunk-retired-" + stem);
                        var rangeDir = Path.Combine(staging, ".slices", $"{unit.Slice:D3}-{unit.From:D7}");
                        int number;
                        lock (sync)
                            number = ++attempts;
                        var finished = false;
                        int? resumeAt = null;
                        try
                        {
                            lock (sync)
                                if (chunkFailed[unit.Chunk])
                                    return;
                            if (unit.Slice == 0 && unit.From == 0 && new FileInfo(chunkPath).Length != chunk.Length)
                                throw new InvalidDataException($"Chunk length differs from metadata: {chunkPath}");
                            if (unit.Slice == 0 && unit.From == 0 && verify)
                                loader.VerifyChunkContentMd5AtPath(chunkPath, chunk);
                            Directory.CreateDirectory(rangeDir);
                            var manifest = Path.Combine(rangeDir, "_export-manifest.jsonl");
                            // Every bundle offset of the chunk (from its VFS metadata), so each converter loads only its range.
                            var offsetsFile = Path.Combine(staging, ".bundle-offsets.txt");
                            lock (sync)
                                if (!File.Exists(offsetsFile))
                                    File.WriteAllLines(offsetsFile, chunk.Files.Select(f => f.Offset).Distinct().OrderBy(o => o).Select(o => o.ToString(CultureInfo.InvariantCulture)));
                            var childArgs = new List<string> { chunkPath, rangeDir, "--game", "ArknightsEndfield", "--export_type", "Convert", "--strict_export", "--silent", "--export_manifest_jsonl", manifest, "--load_dependencies_on_demand",
                                "--export_slice", $"{unit.Slice}/{unit.Slices}", "--export_from", unit.From.ToString(CultureInfo.InvariantCulture), "--memory_cap_mb", capMb.ToString(CultureInfo.InvariantCulture), "--block_offsets", offsetsFile };
                            // --verify-assets keeps only the manifests: convert everything but write nothing.
                            if (verifyAssets)
                                childArgs.Add("--discard_outputs");
                            var dummyDlls = Path.Combine(il2cppDir, "DummyDll");
                            if (state.Done.ContainsKey("il2cpp") && Directory.Exists(dummyDlls))
                                childArgs.AddRange(new[] { "--dummy_dlls", dummyDlls });
                            // Renderers can point at the player's built-in meshes ("unity default resources").
                            if (builtinResources.Length > 0)
                            {
                                childArgs.Add("--dependency_files");
                                childArgs.AddRange(builtinResources);
                            }
                            if (maps.Count > 0)
                            {
                                childArgs.AddRange(new[] { "--map_op", "CABMap,Load", "--map_name", Path.GetFileNameWithoutExtension(maps[0]), "--cab_map_dir", mapsDir });
                                if (maps.Count > 1)
                                {
                                    childArgs.Add("--fallback_cab_map");
                                    childArgs.AddRange(maps.Skip(1));
                                }
                            }
                            var rangeLabel = unit.Slices > 1 || unit.From > 0 ? $" range {unit.Slice + 1}/{unit.Slices}{(unit.From > 0 ? $" from {unit.From}" : "")}" : "";
                            var child = RunChild(childArgs, $"[assets] {entry.CanonicalInfo!.BlockType} {chunk.FileName}{rangeLabel} (#{number})");
                            var exportIssue = child.Complete ? ReadBundleExportIssue(manifest) : child.Diagnostic;
                            if (exportIssue != null)
                                throw new InvalidDataException($"Bundle export did not complete. {exportIssue}");
                            resumeAt = ReadResumeAt(manifest);
                            if (verifyAssets)
                                DeleteExceptManifest(rangeDir, manifest);
                            lock (sync)
                            {
                                if (resumeAt is { } next)
                                {
                                    // The rest of this range goes first, so chunks in progress finish before new ones start.
                                    outstanding[unit.Chunk]++;
                                    restarts++;
                                    queue.AddFirst((unit.Chunk, unit.Slice, unit.Slices, next));
                                    Monitor.PulseAll(sync);
                                }
                                finished = --outstanding[unit.Chunk] == 0 && !chunkFailed[unit.Chunk];
                            }
                            if (!finished)
                                return;
                            // The last range of the chunk to finish merges the ranges into one chunk output.
                            File.Delete(Path.Combine(staging, ".bundle-offsets.txt"));
                            MergeSlices(staging);
                            if (verifyAssets)
                                File.WriteAllText(Path.Combine(staging, VerifyOnlyMarker), "Every object was converted; only the export manifest is kept.");
                            var files = Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories)
                                .Select(f => new ChunkOutput(Path.GetRelativePath(staging, f), new FileInfo(f).Length)).ToArray();
                            File.WriteAllText(Path.Combine(staging, ".done"), JsonConvert.SerializeObject(files));
                            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                            if (Directory.Exists(target))
                            {
                                // Keep the previous, incomplete afterimage until the clean replacement is ready.
                                DeleteChunkStaging(stateDir, retired);
                                Directory.Move(target, retired);
                            }
                            Directory.Move(staging, target);
                            DeleteChunkStaging(stateDir, retired);
                            lock (sync)
                            {
                                state.Failures.RemoveAll(f => f.Step == "assets" && f.Item == key);
                                Save();
                                done++;
                            }
                        }
                        catch (Exception e) when (IsStepFailure(e))
                        {
                            lock (sync)
                            {
                                // One failed range fails the chunk; its queued ranges are skipped and the chunk is converted again on resume.
                                if (!chunkFailed[unit.Chunk])
                                {
                                    chunkFailed[unit.Chunk] = true;
                                    Fail("assets", key, e.Message);
                                    Save();
                                }
                            }
                        }
                        finally
                        {
                            bool cleanUp;
                            lock (sync)
                            {
                                cleanUp = chunkFailed[unit.Chunk] && queue.All(q => q.Chunk != unit.Chunk) && RunningFor(unit.Chunk) == 1;
                                Progress("assets", done, chunks.Count);
                            }
                            if (cleanUp)
                                DeleteChunkStaging(stateDir, staging);
                        }
                    }

                    // Which chunk each worker is converting, so a failed chunk's staging is removed by the last worker on it.
                    var current = new int[parallel];
                    Array.Fill(current, -1);
                    int RunningFor(int chunk) => current.Count(c => c == chunk);

                    var workers = Enumerable.Range(0, parallel).Select(worker => new Thread(() =>
                    {
                        while (true)
                        {
                            (int Chunk, int Slice, int Slices, int From) unit;
                            lock (sync)
                            {
                                while (true)
                                {
                                    // Start another converter only while some memory is really free (or none is running).
                                    if (queue.Count > 0 && (running == 0 || AvailablePhysicalMemory() >= ConverterMemoryFloor))
                                        break;
                                    if (queue.Count == 0 && running == 0)
                                        return;
                                    Monitor.Wait(sync, 1000);
                                }
                                unit = queue.First!.Value;
                                queue.RemoveFirst();
                                running++;
                                current[worker] = unit.Chunk;
                            }
                            try
                            {
                                Convert(unit);
                            }
                            finally
                            {
                                lock (sync)
                                {
                                    running--;
                                    current[worker] = -1;
                                    Monitor.PulseAll(sync);
                                }
                            }
                        }
                    }) { IsBackground = true, Name = $"assets converter {worker}" }).ToList();
                    workers.ForEach(t => t.Start());
                    workers.ForEach(t => t.Join());
                    if (restarts > 0)
                        Console.WriteLine($"[assets] {restarts} ranges continued in a fresh process after reaching the memory cap.");
                    if (done < chunks.Count)
                    {
                        Console.WriteLine($"[assets] {done} of {chunks.Count} chunks exported; re-run to resume.");
                        Save();
                    }
                    else
                        Complete("assets");
                }, mark: false);

            var looseDir = Path.Combine(output, "loose");
            var looseCopies = looseFiles.Select(source => (Source: source, Relative: Path.GetRelativePath(gameData, source))).ToList();
            if (Should("loose", outputExists: false))
                RunStep("loose", () =>
                {
                    var processed = 0;
                    foreach (var file in looseCopies)
                    {
                        Progress("loose", processed++, looseCopies.Count);
                        var target = EndfieldDumpProcessors.ResolveContainedPath(looseDir, file.Relative, rejectReparsePoints: true);
                        if (SameFileBytes(file.Source, target))
                            continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        var temporary = EndfieldDumpProcessors.ResolveContainedPath(looseDir, file.Relative + ".partial", rejectReparsePoints: true);
                        File.Copy(file.Source, temporary, overwrite: true);
                        if (!SameFileBytes(file.Source, temporary))
                        {
                            Fail("loose", file.Relative, "The copied Unity file does not match its source.");
                            continue;
                        }
                        File.Move(temporary, target, overwrite: true);
                    }
                    Progress("loose", processed, looseCopies.Count);
                });

            // The Unity project is written chunk by chunk into one folder; GUIDs derive from CAB names and path IDs, so
            // chunks reference each other's assets without a second pass. A marker per chunk makes the step resumable.
            var unityDir = Path.Combine(output, UnityProjectFolder);
            if (Should("unity"))
                RunStep("unity", () =>
                {
                    if (mapPaths.Count > 0 && (!state.Done.ContainsKey("cabmaps") || mapPaths.Any(path => !File.Exists(path))))
                    {
                        Fail("unity", "prerequisites", "Build the CAB maps successfully before writing the Unity project.");
                        return;
                    }
                    state.Failures.RemoveAll(f => f.Step == "unity" && f.Item is "step" or "prerequisites");
                    var maps = mapPaths.Where(File.Exists).ToList();
                    var dependencies = BuiltinResources();
                    var dummyDlls = Path.Combine(il2cppDir, "DummyDll");
                    var markers = Path.Combine(stateDir, "unity-chunks");
                    Directory.CreateDirectory(markers);
                    var chunks = bundleBlocks.SelectMany(e => e.CanonicalInfo!.Chunks.Select(c => (Entry: e, Chunk: c))).ToList();
                    var done = 0;
                    var attempts = 0;
                    Progress("unity", 0, chunks.Count);
                    foreach (var (entry, chunk, chunkPath, missing) in ResolveBundleChunks(loader, chunks))
                    {
                        var key = entry.HashDirectory + "/" + chunk.FileName;
                        var marker = Path.Combine(markers, entry.HashDirectory + "_" + chunk.FileName + ".done");
                        if (File.Exists(marker))
                        {
                            done++;
                            Progress("unity", done, chunks.Count);
                            continue;
                        }
                        if (chunkPath == null)
                        {
                            Fail("unity", key, missing!);
                            continue;
                        }
                        if (maxChunks.HasValue && attempts >= maxChunks.Value)
                            continue;
                        attempts++;
                        var childArgs = new List<string> { chunkPath, unityDir, "--game", "ArknightsEndfield", "--unity_project", "--silent" };
                        if (Directory.Exists(dummyDlls))
                            childArgs.AddRange(new[] { "--dummy_dlls", dummyDlls });
                        if (dependencies.Length > 0)
                        {
                            childArgs.Add("--dependency_files");
                            childArgs.AddRange(dependencies);
                        }
                        if (maps.Count > 0)
                        {
                            childArgs.AddRange(new[] { "--map_op", "CABMap,Load", "--map_name", Path.GetFileNameWithoutExtension(maps[0]), "--cab_map_dir", mapsDir });
                            if (maps.Count > 1)
                            {
                                childArgs.Add("--fallback_cab_map");
                                childArgs.AddRange(maps.Skip(1));
                            }
                        }
                        var child = RunChild(childArgs, $"[unity] {entry.CanonicalInfo!.BlockType} {chunk.FileName} ({done + 1}/{chunks.Count})");
                        if (child.Complete)
                        {
                            File.WriteAllText(marker, DateTime.UtcNow.ToString("o"));
                            state.Failures.RemoveAll(f => f.Step == "unity" && f.Item == key);
                            done++;
                        }
                        else
                            Fail("unity", key, $"The Unity project write did not complete. {child.Diagnostic}");
                        Save();
                        Progress("unity", done, chunks.Count);
                    }
                    if (done < chunks.Count)
                    {
                        Console.WriteLine($"[unity] {done} of {chunks.Count} chunks written; re-run to resume.");
                        Save();
                    }
                    else
                        Complete("unity");
                }, mark: false);

            var fullyDecoded = false;
            if (Should("report"))
                RunStep("report", () =>
                {
                    Complete("report");
                    var report = BuildReport(output, catalog, state, steps, looseCopies.Select(file => file.Relative).ToArray(), EndfieldGameVersion.Detect(game), out fullyDecoded);
                    WriteAtomic(Path.Combine(output, "decompile-report.json"), JsonConvert.SerializeObject(report, Formatting.Indented));
                    Console.WriteLine($"[report] decompile-report.json written; {state.Failures.Count} current failures in failures.jsonl.");
                }, mark: false);
            // Runs after the report so the tree carries it; rebuilt on every run so it always matches the output.
            if (steps.Contains("resources"))
            {
                Console.WriteLine("[resources] starting");
                try
                {
                    var exported = EndfieldResourceExport.Export(output, resourcesRepo!, resourcesPlatform, resourcesLabel ?? EndfieldGameVersion.Detect(game)?.Version, Console.Out);
                    if (exported.Failed > 0)
                        Console.Error.WriteLine($"[resources] {exported.Failed:N0} files have the failed status; see coverage/files in the repository.");
                }
                catch (Exception e) when (IsStepFailure(e) || e is ArgumentException)
                {
                    Console.Error.WriteLine($"[resources] {e.Message}");
                    return 2;
                }
            }
            if (requireFullyDecoded && !fullyDecoded)
            {
                Console.Error.WriteLine("[report] Full decoding was required. See decompile-report.json for the outstanding coverage.");
                return 2;
            }
            return state.Failures.Count > 0 ? 2 : 0;

            void RunStep(string step, Action run, bool mark = true)
            {
                try
                {
                    run();
                    if (mark)
                        Complete(step);
                }
                catch (Exception e) when (IsStepFailure(e))
                {
                    state.Done.Remove(step);
                    Fail(step, "step", e.Message);
                    Save();
                }
            }
        }

        private static bool IsStepFailure(Exception e) => e is IOException or UnauthorizedAccessException or JsonException or FormatException or
            InvalidDataException or InvalidOperationException or EndfieldVfsException or
            Cpp2IL.Core.Exceptions.LibCpp2ILInitializationException or System.ComponentModel.Win32Exception;

        private static bool ManagedOutputsPresent(string directory, ManagedDumpOutputs outputs)
        {
            if (!File.Exists(Path.Combine(directory, "dump-manifest.json")) ||
                !File.Exists(Path.Combine(directory, "il2cpp-map.json")) ||
                !File.Exists(Path.Combine(directory, "memorypack-schema.json")) ||
                !File.Exists(Path.Combine(directory, "protocol", "registry.json")) ||
                (outputs.HasFlag(ManagedDumpOutputs.Constants) && !File.Exists(Path.Combine(directory, "constants.jsonl"))) ||
                (outputs.HasFlag(ManagedDumpOutputs.CodeIndex) && !File.Exists(Path.Combine(directory, "code-index.sqlite"))) ||
                !Directory.Exists(Path.Combine(directory, "DummyDll")))
                return false;
            if (outputs.HasFlag(ManagedDumpOutputs.DiffableCs) && !Directory.Exists(Path.Combine(directory, "cs")))
                return false;
            return !outputs.HasFlag(ManagedDumpOutputs.Isil) || Directory.Exists(Path.Combine(directory, "isil"));
        }

        private static void Progress(string step, int done, int total) => Console.WriteLine($"[progress] {step} {done} {total}");

        private static bool IsBundle(EndfieldVfsCatalogEntry entry) =>
            entry.CanonicalInfo?.BlockType is EndfieldVfsBlockType.Bundle or EndfieldVfsBlockType.InitialBundle;

        private static State ReadState(string path, string output, string identity, bool adoptExisting, out bool inputsChanged)
        {
            inputsChanged = false;
            if (File.Exists(path))
            {
                var state = JsonConvert.DeserializeObject<State>(File.ReadAllText(path));
                if (state != null && string.Equals(state.InputIdentity, identity, StringComparison.Ordinal))
                    return state;
                inputsChanged = state != null;
                // A state with input fingerprints knows what each step read: changed game files (an update or hotfix)
                // only rebuild the steps whose inputs changed, without --adopt-existing.
                if (state != null && state.StepInputs.Count > 0)
                {
                    state.InputIdentity = identity;
                    return state;
                }
                if (state != null && adoptExisting)
                {
                    Console.WriteLine("[resume] Continuing an output whose saved inputs differ from this run (an older AnimeStudio state format, or changed game files or options). " +
                        "Finished steps are reused; use --redo <steps> for any that must be rebuilt.");
                    state.InputIdentity = identity;
                    return state;
                }
            }
            else if (!new[] { "il2cpp", "vfs", "index", "json-decoded", "flatbuffers", "placements", "terrain", "iv", "ifix", "story", "tables", "features", "release", "protocol", "cabmaps", "assets", "loose", UnityProjectFolder, "decompile-report.json", "failures.jsonl" }
                .Any(name => File.Exists(Path.Combine(output, name)) || Directory.Exists(Path.Combine(output, name))))
                return new State { InputIdentity = identity };

            throw new InvalidDataException("This output was made from different inputs (game files, VFS metadata or MD5 policy) or by an AnimeStudio build older than this resume format. " +
                "Choose a fresh output folder, or add --adopt-existing to continue it (finished steps are reused).");
        }

        /// <summary>The AnimeStudio build (version and source commit) recorded for each finished step.</summary>
        internal static string ToolBuild() =>
            typeof(EndfieldDecompileGame).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

        private static string InputIdentity(string game, EndfieldVfsInput roots, IReadOnlyList<EndfieldVfsCatalogEntry> catalog, Il2CppInputs? inputs, IReadOnlyList<string> looseFiles, bool verify)
        {
            // The inputs only: the AnimeStudio build is recorded per step (StepTools), so an update keeps finished work.
            var rows = new List<string?> { "endfield-decompile-v4", game, roots.Primary, roots.Fallback, verify.ToString() };
            void AddFile(string? path)
            {
                rows.Add(path);
                if (path == null || !File.Exists(path))
                {
                    rows.Add(null);
                    return;
                }
                using var file = File.OpenRead(path);
                rows.Add(Convert.ToHexString(SHA256.HashData(file)));
            }
            AddFile(inputs?.BinaryPath);
            AddFile(inputs?.MetadataPath);
            AddFile(inputs?.GameDataPath is { } data ? Path.Combine(data, "globalgamemanagers") : null);
            AddFile(inputs?.UnityPlayerPath);
            AddFile(EndfieldUsmConverter.ResolveFfmpeg());
            foreach (var path in looseFiles)
                AddFile(path);
            foreach (var entry in catalog.OrderBy(e => e.HashDirectory, StringComparer.OrdinalIgnoreCase))
            {
                rows.Add(entry.HashDirectory);
                AddFile(entry.PrimaryMetadataPath);
                AddFile(entry.FallbackMetadataPath);
                if (entry.UpdateMetadataPath != null)
                    AddFile(entry.UpdateMetadataPath);
            }
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(rows))));
        }

        private static string ChunkTarget(string assets, EndfieldVfsCatalogEntry entry, EndfieldVfsChunkInfo chunk) =>
            Path.Combine(assets, entry.CanonicalInfo!.BlockType.ToString(), entry.HashDirectory, Path.GetFileNameWithoutExtension(chunk.FileName));

        private sealed record ChunkOutput(string Path, long Length);

        /// <summary>
        /// Writes story/network-mask.json from the InitBundle's NetworkMaskConfig TextAsset (the newest layer's copy when
        /// both Persistent and StreamingAssets carry one), named from the il2cpp protocol schema when it is present.
        /// </summary>
        private static void WriteNetworkMask(string storyDir, string protocolSchema)
        {
            var summary = JObject.Parse(File.ReadAllText(Path.Combine(storyDir, EndfieldStoryGraphs.SummaryFile)));
            var masks = (summary["init_assets"] as JArray ?? new JArray()).OfType<JObject>()
                .Where(a => (string?)a["asset_name"] == EndfieldNetworkMask.AssetName).ToList();
            var target = Path.Combine(storyDir, EndfieldNetworkMask.OutputFile);
            if (masks.Count == 0)
            {
                if (File.Exists(target))
                    File.Delete(target);
                Console.WriteLine($"[story] No {EndfieldNetworkMask.AssetName} TextAsset in the InitBundle layer; network-mask.json is not written.");
                return;
            }
            if (masks.Select(m => (string?)m["script_sha256"]).Distinct().Count() > 1)
                throw new InvalidDataException($"The InitBundle layer has {masks.Count} different {EndfieldNetworkMask.AssetName} TextAssets: "
                    + string.Join(", ", masks.Select(m => (string?)m["output"])));
            var mask = masks[0];
            var pairs = EndfieldNetworkMask.Write(File.ReadAllBytes(Path.Combine(storyDir, (string)mask["output"]!)), mask,
                File.Exists(protocolSchema) ? protocolSchema : null, target);
            Console.WriteLine($"[story] Network mask: {pairs} request/reply pairs" + (File.Exists(protocolSchema) ? "." : " (ids only: no il2cpp protocol schema)."));
        }

        internal static string? ReadBundleExportIssue(string manifest)
        {
            var line = File.Exists(manifest) ? File.ReadLines(manifest).LastOrDefault() : null;
            if (line == null)
                return "The export manifest is missing or empty.";
            var summary = JObject.Parse(line);
            if ((string?)summary["kind"] != "summary" || (bool?)summary["complete"] != true || summary["excludedCount"] == null)
                return "The export manifest does not have a completion summary.";
            var excluded = (long)summary["excludedCount"]!;
            return excluded == 0 ? null : $"The exporter excluded {excluded} asset(s) that could not be decoded exactly.";
        }

        private const ulong GiB = 1024UL * 1024 * 1024;

        /// <summary>Physical memory that must be free before another converter starts.</summary>
        private const ulong ConverterMemoryFloor = 2 * GiB;

        /// <summary>
        /// How many converters run at once and how much memory each may hold, from this machine: the system keeps an eighth of
        /// RAM (at least 2 GB), each converter gets 3-8 GB of the rest, and there is at most one per hardware thread. A 16 GB PC
        /// runs 2 converters of about 3.5 GB; a 128 GB, 16-thread PC runs 16 of about 5 GB.
        /// </summary>
        internal static (int Jobs, ulong Cap) PlanConverters(ulong available, ulong total, int threads, int? jobsOption)
        {
            var reserve = Math.Max(2 * GiB, total / 8);
            var usable = available > reserve + 3 * GiB ? available - reserve : 3 * GiB;
            var jobs = jobsOption ?? (int)Math.Clamp((long)(usable / (3 * GiB)), 1, Math.Max(1, threads));
            var cap = Math.Clamp(usable / (ulong)Math.Max(1, jobs), 3 * GiB, 8 * GiB);
            return (jobs, cap);
        }

        /// <summary>About this much compressed chunk per converter range: a 1 GB chunk is split 8 ways.</summary>
        private const long SliceTargetBytes = 128L * 1024 * 1024;

        /// <summary>
        /// How many ranges one chunk is split into: one per ~128 MB, and at least <paramref name="minimum"/> (so a few chunks
        /// still keep every converter busy), at most the job count (16 at most).
        /// </summary>
        internal static int SlicesFor(long chunkLength, int jobs, int minimum = 1)
        {
            var wanted = (int)Math.Min(int.MaxValue, (Math.Max(0, chunkLength) + SliceTargetBytes - 1) / SliceTargetBytes);
            return Math.Clamp(Math.Max(wanted, minimum), 1, Math.Max(1, Math.Min(16, jobs)));
        }

        /// <summary>
        /// Runs independent child exports side by side: at most one per hardware thread and as many as the free memory holds
        /// at about <paramref name="perChild"/> each (the system keeps an eighth of RAM). Each starts only while that much is
        /// still free, or when none is running.
        /// </summary>
        private static void RunInParallel<T>(IEnumerable<T> items, ulong perChild, Action<T> run)
        {
            var list = items.ToList();
            if (list.Count == 0)
                return;
            var total = TotalPhysicalMemory();
            var reserve = Math.Max(2 * GiB, total / 8);
            var available = AvailablePhysicalMemory();
            var byMemory = available > reserve ? (int)Math.Min(int.MaxValue, (available - reserve) / perChild) : 1;
            var degree = Math.Clamp(Math.Min(byMemory, list.Count), 1, Math.Max(1, Environment.ProcessorCount));
            var sync = new object();
            var running = 0;
            Parallel.ForEach(Partitioner.Create(list, EnumerablePartitionerOptions.NoBuffering), new ParallelOptions { MaxDegreeOfParallelism = degree }, item =>
            {
                while (true)
                {
                    lock (sync)
                    {
                        if (running == 0 || AvailablePhysicalMemory() >= reserve / 2 + perChild)
                        {
                            running++;
                            break;
                        }
                    }
                    Thread.Sleep(500);
                }
                try
                {
                    run(item);
                }
                finally
                {
                    lock (sync)
                        running--;
                }
            });
        }

        /// <summary>The asset index a capped converter left for the next process, from its manifest summary.</summary>
        internal static int? ReadResumeAt(string manifest)
        {
            var summary = JObject.Parse(File.ReadLines(manifest).Last());
            return summary["resumeAt"] is { Type: JTokenType.Integer } next ? (int)next : null;
        }

        private static void DeleteExceptManifest(string directory, string manifest)
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Where(f => !string.Equals(f, manifest, StringComparison.OrdinalIgnoreCase)).ToList())
                File.Delete(file);
            foreach (var sub in Directory.EnumerateDirectories(directory).ToList())
                Directory.Delete(sub, recursive: true);
        }

        /// <summary>
        /// Moves the outputs of each converted range (staging/.slices/*) into the chunk staging folder and joins their manifests
        /// into one with a combined summary. A file two ranges both wrote (a texture shared by two models) is kept once.
        /// </summary>
        internal static void MergeSlices(string staging)
        {
            var root = Path.Combine(staging, ".slices");
            var rows = new List<string>();
            long outputs = 0, excluded = 0;
            JObject? first = null;
            var ranges = Directory.GetDirectories(root).OrderBy(d => Path.GetFileName(d), StringComparer.Ordinal).ToList();
            foreach (var rangeDir in ranges)
            {
                var manifest = Path.Combine(rangeDir, "_export-manifest.jsonl");
                var lines = File.ReadAllLines(manifest);
                var summary = JObject.Parse(lines[^1]);
                if ((string?)summary["kind"] != "summary" || (bool?)summary["complete"] != true)
                    throw new InvalidDataException($"Range {Path.GetFileName(rangeDir)} of {staging} has no completion summary.");
                first ??= summary;
                outputs += (long?)summary["outputCount"] ?? 0;
                excluded += (long?)summary["excludedCount"] ?? 0;
                rows.AddRange(lines.Take(lines.Length - 1));
                File.Delete(manifest);
                foreach (var file in Directory.EnumerateFiles(rangeDir, "*", SearchOption.AllDirectories).ToList())
                {
                    var destination = Path.Combine(staging, Path.GetRelativePath(rangeDir, file));
                    if (File.Exists(destination))
                    {
                        File.Delete(file);
                        continue;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Move(file, destination);
                }
            }
            if (first == null)
                throw new InvalidDataException($"No converted ranges in {staging}.");
            first["outputRoot"] = Path.GetFullPath(staging);
            first["outputCount"] = outputs;
            first["excludedCount"] = excluded;
            first["ranges"] = ranges.Count;
            first.Remove("resumeAt");
            rows.Add(first.ToString(Formatting.None));
            File.WriteAllLines(Path.Combine(staging, "_export-manifest.jsonl"), rows, new UTF8Encoding(false));
            Directory.Delete(root, recursive: true);
        }

        private static ulong TotalPhysicalMemory()
        {
            if (OperatingSystem.IsWindows())
            {
                var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
                if (GlobalMemoryStatusEx(ref status))
                    return status.TotalPhys;
            }
            return (ulong)Math.Max(0, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatusEx
        {
            public uint Length, MemoryLoad;
            public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

        /// <summary>Physical memory available to new processes (Windows), or this process' view of available memory elsewhere.</summary>
        private static ulong AvailablePhysicalMemory()
        {
            if (OperatingSystem.IsWindows())
            {
                var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
                if (GlobalMemoryStatusEx(ref status))
                    return status.AvailPhys;
            }
            var info = GC.GetGCMemoryInfo();
            return (ulong)Math.Max(0, info.TotalAvailableMemoryBytes - info.MemoryLoadBytes);
        }

        /// <summary>Marks a chunk exported with --verify-assets: only its export manifest was kept.</summary>
        private const string VerifyOnlyMarker = ".verify-only";

        private static bool ChunkComplete(string path)
        {
            var marker = Path.Combine(path, ".done");
            if (!File.Exists(marker))
                return false;
            try
            {
                var files = JsonConvert.DeserializeObject<ChunkOutput[]>(File.ReadAllText(marker));
                return files != null && files.All(f =>
                {
                    var file = new FileInfo(EndfieldDumpProcessors.ResolveContainedPath(path, f.Path, rejectReparsePoints: true));
                    return file.Exists && file.Length == f.Length;
                });
            }
            catch (Exception e) when (IsStepFailure(e) || e is ArgumentException)
            {
                return false;
            }
        }

        private static bool MemoryPackComplete(string path)
        {
            var summary = Path.Combine(path, "decode-summary.json");
            var results = Path.Combine(path, "decode-results.jsonl");
            if (!File.Exists(summary) || !File.Exists(results))
                return false;
            try
            {
                var counts = JsonConvert.DeserializeObject<MemoryPackTreeSummary>(File.ReadAllText(summary));
                if (counts == null || counts.Failed > 0)
                    return false;
                var seen = 0;
                foreach (var line in File.ReadLines(results))
                {
                    var file = JsonConvert.DeserializeObject<MemoryPackFileResult>(line);
                    if (file == null || !file.Exact || file.OutputLength is not > 0)
                        return false;
                    var relative = file.Path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? file.Path : file.Path + ".json";
                    var output = new FileInfo(EndfieldDumpProcessors.ResolveContainedPath(path, relative, rejectReparsePoints: true));
                    if (!output.Exists || output.Length != file.OutputLength)
                        return false;
                    seen++;
                }
                return seen == counts.Decoded;
            }
            catch (Exception e) when (IsStepFailure(e) || e is ArgumentException)
            {
                return false;
            }
        }

        private static void DeleteChunkStaging(string stateDir, string path)
        {
            var safe = EndfieldDumpProcessors.ResolveContainedPath(stateDir, Path.GetFileName(path), rejectReparsePoints: true);
            if (Directory.Exists(safe))
                Directory.Delete(safe, recursive: true);
        }

        private static void WriteAtomic(string path, string contents)
        {
            var temp = path + ".tmp";
            File.WriteAllText(temp, contents);
            File.Move(temp, path, overwrite: true);
        }

        /// <summary>
        /// The roots docs/ENDFIELD.md names: StreamingAssets Bundle (main), InitBundle and their Persistent overlays,
        /// each with the bundle slots (chunk path and offset) the current block metadata lists there. Chunks that are not on
        /// disk are left to the assets step, which reports them.
        /// </summary>
        internal static IEnumerable<(string Name, string Dir, IReadOnlyList<BundleSlot> Bundles)> CabMapRoots(
            EndfieldVfsLoader loader, EndfieldVfsInput roots, List<EndfieldVfsCatalogEntry> bundleBlocks)
        {
            var streaming = roots.Fallback ?? roots.Primary;
            foreach (var entry in bundleBlocks)
            {
                var name = entry.CanonicalInfo!.BlockType == EndfieldVfsBlockType.Bundle ? "endfield-bundle" : "endfield-init";
                var dir = Path.GetFullPath(Path.Combine(streaming, "VFS", entry.HashDirectory));
                var overlay = roots.Fallback == null ? null : Path.GetFullPath(Path.Combine(roots.Primary, "VFS", entry.HashDirectory));
                var inStreaming = new List<BundleSlot>();
                var inOverlay = new List<BundleSlot>();
                var inSupplement = new Dictionary<string, List<BundleSlot>>(StringComparer.OrdinalIgnoreCase);
                foreach (var chunk in entry.CanonicalInfo.Chunks)
                {
                    string path;
                    try { path = Path.GetFullPath(loader.ResolveChunkPath(entry, chunk)); }
                    catch (EndfieldVfsChunkNotFoundException) { continue; }
                    var folder = Path.GetDirectoryName(path)!;
                    var target = string.Equals(folder, dir, StringComparison.OrdinalIgnoreCase) ? inStreaming
                        : overlay != null && string.Equals(folder, overlay, StringComparison.OrdinalIgnoreCase) ? inOverlay
                        : roots.Supplements.Any(s => string.Equals(folder, Path.GetFullPath(Path.Combine(s, "VFS", entry.HashDirectory)), StringComparison.OrdinalIgnoreCase))
                            ? (inSupplement.TryGetValue(folder, out var list) ? list : inSupplement[folder] = new List<BundleSlot>()) : null;
                    target?.AddRange(chunk.Files.Select(file => new BundleSlot(path, file.Offset)));
                }
                if (inStreaming.Count > 0)
                    yield return (name, dir, inStreaming);
                if (inOverlay.Count > 0)
                    yield return (entry.CanonicalInfo.BlockType == EndfieldVfsBlockType.Bundle ? "endfield-persistent" : "endfield-init-persistent", overlay!, inOverlay);
                // Chunks downloaded for the missing-file cache map under their own names, after the local maps.
                var supplementIndex = 0;
                foreach (var (folder, slots) in inSupplement.OrderBy(s => s.Key, StringComparer.OrdinalIgnoreCase))
                    yield return ((entry.CanonicalInfo.BlockType == EndfieldVfsBlockType.Bundle ? "endfield-online" : "endfield-init-online") +
                        (supplementIndex++ == 0 ? "" : "-" + supplementIndex), folder, slots);
            }
        }

        internal const string FmvTimelinesFolder = "fmv-timelines";
        internal const string FmvDialogFolder = "fmv-dialog";
        internal const string FmvPlayablesFolder = "fmv-playables";
        internal const string FmvCutsceneFolder = "fmv-cutscene";

        /// <summary>The dialog Timeline objects a dialog video's soundtrack needs: the video clip, audio and dialog tracks, sounds and voiced lines.</summary>
        internal const string DialogTimelineNames = "^(BeyondFMVPlayableAsset|Beyond FMV Track|Audio Track|AudioDlgEventPlayable|AudioMusicPlayable|AudioEventPlayable|Dialog Trunk Track|DialogLipSyncPlayableAsset)";

        /// <summary>
        /// Collects the cutscene subtitle and soundtrack Timelines (MonoBehaviours under /gamedata/subtitle/) from every
        /// bundle chunk of the game a decompile output was made from, into &lt;output&gt;/_decompile/fmv-timelines/. Chunks
        /// already done are skipped; one without Timelines takes seconds, so this does not need the full asset export.
        /// Returns false when the game folder, CAB maps or bundle blocks are not available.
        /// </summary>
        internal static bool PrepareFmvTimelines(string output, TextWriter log)
        {
            // The game folder of the saved task, or for older outputs the folder of the dumped GameAssembly.dll.
            var game = File.Exists(EndfieldDecompileTask.ReceiptPath(output)) ? EndfieldDecompileTask.Load(output).GameFolder : "";
            var dumpManifest = Path.Combine(output, "il2cpp", "dump-manifest.json");
            if (game.Length == 0 && File.Exists(dumpManifest) &&
                (string?)Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(dumpManifest))["BinaryPath"] is { Length: > 0 } binary)
                game = Path.GetDirectoryName(binary) ?? "";
            var maps = Directory.Exists(Path.Combine(output, "cabmaps"))
                ? Directory.EnumerateFiles(Path.Combine(output, "cabmaps"), "*.bin").Order(StringComparer.Ordinal).ToList() : new List<string>();
            if (game.Length == 0 || !Directory.Exists(game) || maps.Count == 0 || EndfieldVfsInput.Find(game) is not { } roots)
                return false;
            var loader = new EndfieldVfsLoader(roots.Primary, roots.Fallback);
            var chunks = loader.DiscoverCatalog().Where(IsBundle).SelectMany(e => e.CanonicalInfo!.Chunks.Select(c => (Entry: e, Chunk: c))).ToList();
            if (chunks.Count == 0)
                return false;
            var dummyDlls = Path.Combine(output, "il2cpp", "DummyDll");
            // Filtered passes per chunk: the cutscene subtitle configs and their soundtrack Timelines; the parts of the dialog
            // Timelines that play a video or a sound (dialog videos have no subtitle config); and every video playable, to find
            // the cutscene bundles outside the dialog folders that play one.
            var passes = new[]
            {
                (Folder: Path.Combine(output, "_decompile", FmvTimelinesFolder), Label: "cutscene Timelines",
                    Filter: new[] { "--containers", "/gamedata/subtitle/" }),
                (Folder: Path.Combine(output, "_decompile", FmvDialogFolder), Label: "dialog Timelines",
                    Filter: new[] { "--containers", "/gameplay/dialog/timeline/", "--names", DialogTimelineNames }),
                (Folder: Path.Combine(output, "_decompile", FmvPlayablesFolder), Label: "video playables",
                    Filter: new[] { "--names", "^BeyondFMVPlayableAsset" }),
            };
            var pending = chunks.Sum(c => passes.Count(pass => !File.Exists(Path.Combine(pass.Folder, c.Entry.HashDirectory, c.Chunk.FileName, ".done"))));
            if (pending > 0)
                log.WriteLine($"[videos] reading cutscene and dialog Timelines: {pending} of {chunks.Count * passes.Length} chunk passes left (once per output)");
            var done = chunks.Count * passes.Length - pending;
            var logSync = new object();
            var work = new List<(EndfieldVfsCatalogEntry Entry, EndfieldVfsChunkInfo Chunk, string ChunkPath, (string Folder, string Label, string[] Filter) Pass)>();
            foreach (var (entry, chunk, chunkPath, missing) in ResolveBundleChunks(loader, chunks))
            {
                foreach (var pass in passes)
                {
                    if (File.Exists(Path.Combine(pass.Folder, entry.HashDirectory, chunk.FileName, ".done")))
                        continue;
                    if (chunkPath == null)
                        log.WriteLine($"[videos] {entry.HashDirectory}/{chunk.FileName}: {missing}");
                    else
                        work.Add((entry, chunk, chunkPath, pass));
                }
            }
            // Each pass of each chunk writes its own folder, so they run side by side; each loads its whole chunk.
            RunInParallel(work, 12 * GiB, item =>
            {
                var (entry, chunk, chunkPath, pass) = item;
                {
                    var target = Path.Combine(pass.Folder, entry.HashDirectory, chunk.FileName);
                    if (Directory.Exists(target))
                        Directory.Delete(target, recursive: true);
                    var args = new List<string> { chunkPath, target, "--game", "ArknightsEndfield", "--silent", "--types", "MonoBehaviour", "--export_type", "JSON",
                        "--map_op", "CABMap,Load", "--map_name", Path.GetFileNameWithoutExtension(maps[0]), "--cab_map_dir", Path.GetDirectoryName(maps[0])! };
                    args.AddRange(pass.Filter);
                    if (maps.Count > 1)
                    {
                        args.Add("--fallback_cab_map");
                        args.AddRange(maps.Skip(1));
                    }
                    if (Directory.Exists(dummyDlls))
                        args.AddRange(new[] { "--dummy_dlls", dummyDlls });
                    var child = RunChild(args, $"[videos] {pass.Label} in {entry.CanonicalInfo!.BlockType} {chunk.FileName} ({Interlocked.Increment(ref done)}/{chunks.Count * passes.Length})");
                    if (child.Complete)
                    {
                        Directory.CreateDirectory(target);
                        File.WriteAllText(Path.Combine(target, ".done"), DateTime.UtcNow.ToString("o"));
                    }
                    else
                        lock (logSync)
                            log.WriteLine($"[videos] {entry.HashDirectory}/{chunk.FileName}: {child.Diagnostic}");
                }
            });
            // Bundles outside the dialog folders that play a video (cutscene prefabs without a container path): read only
            // those bundles for their audio and dialog tracks.
            var cutsceneBundles = Directory.Exists(passes[2].Folder)
                ? Directory.EnumerateFiles(passes[2].Folder, "*.json", SearchOption.AllDirectories)
                    .Select(file => Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(file)))
                    .Where(doc => (string?)doc["fmvId"] is { Length: > 0 } &&
                        !((string?)doc["$animestudio"]?["container"] ?? "").Contains("/dialog/timeline/", StringComparison.OrdinalIgnoreCase))
                    .Select(doc => (Source: (string?)doc["$animestudio"]?["sourceOriginalPath"] ?? "", Offset: (long?)doc["$animestudio"]?["sourceOffset"] ?? -1))
                    .Where(b => b.Source.Length > 0 && File.Exists(b.Source)).Distinct().GroupBy(b => b.Source, StringComparer.OrdinalIgnoreCase).ToList()
                : new List<IGrouping<string, (string Source, long Offset)>>();
            // Each reads only the listed bundles of one chunk.
            RunInParallel(cutsceneBundles, 4 * GiB, bundles =>
            {
                var target = Path.Combine(output, "_decompile", FmvCutsceneFolder, Path.GetFileName(Path.GetDirectoryName(bundles.Key)!), Path.GetFileName(bundles.Key));
                if (File.Exists(Path.Combine(target, ".done")))
                    return;
                if (Directory.Exists(target))
                    Directory.Delete(target, recursive: true);
                Directory.CreateDirectory(target);
                var filter = Path.Combine(output, "_decompile", FmvCutsceneFolder + "-filters", Path.GetFileName(bundles.Key) + ".bundles.json");
                Directory.CreateDirectory(Path.GetDirectoryName(filter)!);
                File.WriteAllText(filter, JsonConvert.SerializeObject(bundles.Select(b => new { b.Source, b.Offset })));
                var args = new List<string> { bundles.Key, target, "--game", "ArknightsEndfield", "--silent", "--types", "MonoBehaviour", "--export_type", "JSON",
                    "--names", DialogTimelineNames, "--filter_data", filter,
                    "--map_op", "CABMap,Load", "--map_name", Path.GetFileNameWithoutExtension(maps[0]), "--cab_map_dir", Path.GetDirectoryName(maps[0])! };
                if (maps.Count > 1)
                {
                    args.Add("--fallback_cab_map");
                    args.AddRange(maps.Skip(1));
                }
                if (Directory.Exists(dummyDlls))
                    args.AddRange(new[] { "--dummy_dlls", dummyDlls });
                var child = RunChild(args, $"[videos] cutscene Timelines in {bundles.Count()} bundles of {Path.GetFileName(bundles.Key)}");
                if (child.Complete)
                    File.WriteAllText(Path.Combine(target, ".done"), DateTime.UtcNow.ToString("o"));
                else
                    lock (logSync)
                        log.WriteLine($"[videos] {bundles.Key}: {child.Diagnostic}");
            });
            return true;
        }

        /// <summary>Each bundle chunk with its resolved path, or the reason it is not on disk.</summary>
        internal static IEnumerable<(EndfieldVfsCatalogEntry Entry, EndfieldVfsChunkInfo Chunk, string? Path, string? Missing)> ResolveBundleChunks(
            EndfieldVfsLoader loader, IEnumerable<(EndfieldVfsCatalogEntry Entry, EndfieldVfsChunkInfo Chunk)> chunks)
        {
            foreach (var (entry, chunk) in chunks)
            {
                string? path = null, missing = null;
                try { path = loader.ResolveChunkPath(entry, chunk); }
                catch (EndfieldVfsChunkNotFoundException e) { missing = e.Message; }
                yield return (entry, chunk, path, missing);
            }
        }

        /// <summary>One --filter_data item: a bundle at <see cref="Offset"/> inside the chunk at <see cref="Source"/>.</summary>
        internal sealed record BundleSlot(string Source, long Offset);

        private sealed record ChildResult(int ExitCode, string? Issue)
        {
            public bool Complete => ExitCode == 0 && Issue == null;
            public string Diagnostic => Issue ?? $"Child process exited with code {ExitCode}.";
        }

        private static ChildResult RunChild(IEnumerable<string> args, string label)
        {
            Console.WriteLine(label);
            var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot locate the CLI executable for child exports.");
            var info = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            if (string.Equals(Path.GetFileNameWithoutExtension(exe), "dotnet", StringComparison.OrdinalIgnoreCase))
                info.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
            foreach (var a in args)
                info.ArgumentList.Add(a);
            using var process = Process.Start(info) ?? throw new InvalidOperationException($"Could not start {exe}.");
            try
            {
                // Converters use every core; below-normal priority keeps the desktop responsive meanwhile.
                process.PriorityClass = ProcessPriorityClass.BelowNormal;
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // The child already exited; its result is read below.
            }
            string? issue = null;
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data == null)
                    return;
                var line = e.Data.TrimStart();
                if (line.StartsWith("[Error]", StringComparison.Ordinal) || line.StartsWith("[Warning] Model part omitted:", StringComparison.Ordinal))
                {
                    issue ??= line;
                    Console.WriteLine("    " + line);
                }
                else if (line.Contains("Finished exporting", StringComparison.Ordinal) || line.StartsWith("[Info] [UnityProject]", StringComparison.Ordinal))
                    Console.WriteLine("    " + line);
            };
            process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) Console.WriteLine("    " + e.Data); };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            process.WaitForExit();
            return new ChildResult(process.ExitCode, issue);
        }

        /// <summary>Per block and per asset type: how many files exist, were decoded, kept raw or failed.</summary>
        private static object BuildReport(string output, IReadOnlyList<EndfieldVfsCatalogEntry> catalog, State state,
            HashSet<string> selected, string[] looseFiles, EndfieldGameVersion.Detected? gameVersion, out bool fullyDecoded)
        {
            var blocks = catalog.Select(e => new
            {
                block = e.CanonicalInfo?.BlockType.ToString() ?? "Unreadable",
                hashDirectory = e.HashDirectory,
                files = e.CanonicalInfo?.Chunks.Sum(c => c.Files.Count),
                chunks = e.CanonicalInfo?.Chunks.Count,
                vfsVersion = e.CanonicalInfo?.Version,
                primaryError = e.PrimaryError,
                fallbackError = e.FallbackError,
            }).ToList();

            JObject? vfs = null;
            var vfsSummary = Path.Combine(output, "vfs", "_extract", "summary.json");
            if (File.Exists(vfsSummary))
                vfs = JObject.Parse(File.ReadAllText(vfsSummary));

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

            var flatBuffers = new SortedDictionary<string, EndfieldFlatBufferDecoder.TreeSummary>(StringComparer.Ordinal);
            foreach (var block in FlatBufferBlocks)
            {
                var summary = Path.Combine(output, "flatbuffers", block, "decode-summary.json");
                if (state.Done.ContainsKey("flatbuffers") && File.Exists(summary) &&
                    JsonConvert.DeserializeObject<EndfieldFlatBufferDecoder.TreeSummary>(File.ReadAllText(summary)) is { } counts)
                    flatBuffers[block] = counts;
            }

            EndfieldTerrainTexture.TreeSummary? terrain = null;
            var terrainSummary = Path.Combine(output, "terrain", "decode-summary.json");
            if (state.Done.ContainsKey("terrain") && File.Exists(terrainSummary))
                terrain = JsonConvert.DeserializeObject<EndfieldTerrainTexture.TreeSummary>(File.ReadAllText(terrainSummary));

            EndfieldIrradianceVolume.TreeSummary? iv = null;
            var ivSummary = Path.Combine(output, "iv", "decode-summary.json");
            if (state.Done.ContainsKey("iv") && File.Exists(ivSummary))
                iv = JsonConvert.DeserializeObject<EndfieldIrradianceVolume.TreeSummary>(File.ReadAllText(ivSummary));

            // iFix patches count as undecoded only when their payload did not decode.
            int? ifixUndecoded = null;
            var ifixManifest = Path.Combine(output, "ifix", "target-manifest.json");
            if (state.Done.ContainsKey("ifix") && File.Exists(ifixManifest))
                ifixUndecoded = (JObject.Parse(File.ReadAllText(ifixManifest))["payloads"] as JArray)?.Count(p => (bool?)p["complete"] != true) ?? 0;

            var assetTypes = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var assets = Path.Combine(output, "assets");
            var chunksDone = 0;
            var chunksVerifiedOnly = 0;
            if (Directory.Exists(assets))
            {
                foreach (var (entry, chunk) in catalog.Where(IsBundle).SelectMany(e => e.CanonicalInfo!.Chunks.Select(c => (e, c))))
                {
                    var chunkDir = ChunkTarget(assets, entry, chunk);
                    if (!ChunkComplete(chunkDir))
                        continue;
                    chunksDone++;
                    if (File.Exists(Path.Combine(chunkDir, VerifyOnlyMarker)))
                    {
                        chunksVerifiedOnly++;
                        // Verified without keeping the files: count the converted assets from the manifest.
                        foreach (var line in File.ReadLines(Path.Combine(chunkDir, "_export-manifest.jsonl")))
                            if (JObject.Parse(line) is { } row && (string?)row["kind"] == "output" && (string?)row["type"] is { } type)
                                assetTypes[type] = assetTypes.GetValueOrDefault(type) + 1;
                        continue;
                    }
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

            // FlatBuffers blocks count only files that are not FlatBuffers; buffers read by native code are decoded structurally
            // (no field names) and listed under structureOnlyFlatBuffers.
            var undecoded = (vfs?["blocks"] as JArray)?.OfType<JObject>().Where(block =>
                (int?)block["raw"] > 0 &&
                (!memoryPack.ContainsKey((string?)block["blockType"] ?? "") || !state.Done.ContainsKey("memorypack")))
                .Select(block => (block: (string?)block["blockType"], files: (int?)block["raw"],
                    flat: flatBuffers.GetValueOrDefault((string?)block["blockType"] ?? "")))
                .Select(b => b.flat != null
                    ? new { block = (string?)b.block, files = (int?)b.flat.Undecoded, nativeSchemaFlatBuffers = (int?)b.flat.NativeSchema }
                    : b.block == "Terrain" && terrain != null
                    ? new { block = (string?)b.block, files = (int?)terrain.Undecoded, nativeSchemaFlatBuffers = (int?)null }
                    : b.block == "IV" && iv != null
                    ? new { block = (string?)b.block, files = (int?)iv.Undecoded, nativeSchemaFlatBuffers = (int?)null }
                    : b.block == "IFixPatchOut" && ifixUndecoded != null
                    ? new { block = (string?)b.block, files = ifixUndecoded, nativeSchemaFlatBuffers = (int?)null }
                    : new { block = (string?)b.block, b.files, nativeSchemaFlatBuffers = (int?)null })
                .Where(b => b.files > 0).ToArray();
            var fullRunComplete = DefaultSteps.All(state.Done.ContainsKey) && state.Failures.Count == 0;
            var expectedFiles = blocks.Sum(block => block.files ?? 0);
            var index = state.Done.ContainsKey("index")
                ? ReadIndexSummary(Path.Combine(output, "index", "vfs-index.jsonl"))
                : null;
            var verifiedFiles = (int?)index?["verifiedFileCount"] ?? 0;
            var allVfsChecksumsVerified = expectedFiles > 0 && verifiedFiles == expectedFiles &&
                (int?)index?["fileCount"] == expectedFiles && (int?)index?["missingChunkCount"] == 0;
            fullyDecoded = fullRunComplete && undecoded?.Length == 0 && allVfsChecksumsVerified;

            return new
            {
                generatedUtc = DateTime.UtcNow.ToString("o"),
                gameVersion = gameVersion?.Version,
                gameVersionSource = gameVersion?.Source,
                selectedSteps = Steps.Where(selected.Contains),
                // The resources export runs after the report and is rebuilt every time, so it has no saved state.
                selectionComplete = Steps.Where(step => step != "resources" && selected.Contains(step)).All(state.Done.ContainsKey) && !state.Failures.Any(f => selected.Contains(f.Step)),
                fullRunComplete,
                fullyDecoded,
                allVfsChecksumsVerified,
                undecodedVfsBlocks = undecoded,
                structureOnlyFlatBuffers = flatBuffers.Where(f => f.Value.NativeSchema > 0).ToDictionary(f => f.Key, f => f.Value.NativeSchema),
                state,
                il2cpp,
                blocks,
                vfs,
                index,
                memoryPack,
                flatBuffers,
                terrain,
                assets = new
                {
                    chunksExported = chunksDone,
                    chunksVerifiedOnly,
                    chunksTotal = catalog.Where(IsBundle).Sum(e => e.CanonicalInfo!.Chunks.Count),
                    filesByType = assetTypes,
                },
                loose = new { total = looseFiles.Length, raw = state.Done.ContainsKey("loose") ? looseFiles.Length : 0, files = looseFiles },
            };
        }

        private static JObject? ReadIndexSummary(string path)
        {
            if (!File.Exists(path))
                return null;
            using var stream = File.OpenRead(path);
            var start = Math.Max(0, stream.Length - 4096);
            stream.Position = start;
            using var reader = new StreamReader(stream, Encoding.UTF8);
            if (start != 0)
                reader.ReadLine();
            string? summary = null;
            while (reader.ReadLine() is { } line)
                if (line.Length > 0)
                    summary = line;
            if (summary == null)
                return null;
            try
            {
                var row = JObject.Parse(summary);
                return (string?)row["recordType"] == "summary" ? row : null;
            }
            catch (JsonException)
            {
                // A checkpoint may survive a power loss even when the index footer does not.
                return null;
            }
        }

        private static IEnumerable<string> FindLooseFiles(string gameData)
        {
            return Directory.EnumerateFiles(gameData).Where(path =>
            {
                var name = Path.GetFileName(path);
                return Path.GetExtension(name).ToLowerInvariant() is ".assets" or ".ress" or ".resource" ||
                    name is "globalgamemanagers" or "boot.config" or "app.info" ||
                    (name.StartsWith("level", StringComparison.Ordinal) && name.Length > 5 && name[5..].All(char.IsAsciiDigit));
            }).OrderBy(path => path, StringComparer.Ordinal);
        }

        private static bool SameFileBytes(string source, string target)
        {
            var output = new FileInfo(target);
            if (!output.Exists || output.Length != new FileInfo(source).Length)
                return false;
            using var original = File.OpenRead(source);
            using var copy = File.OpenRead(target);
            return SHA256.HashData(original).AsSpan().SequenceEqual(SHA256.HashData(copy));
        }

        private static string Next(string[] args, ref int i)
        {
            if (i + 1 >= args.Length)
                throw new ArgumentException($"{args[i]} needs a value.");
            return args[++i];
        }
    }
}

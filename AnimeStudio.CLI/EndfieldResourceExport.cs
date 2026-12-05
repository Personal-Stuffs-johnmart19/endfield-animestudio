#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using AnimeStudio.Endfield;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    /// <summary>
    /// <c>export-resources</c>: turns a <c>decompile-game</c> output into a text and data repository tree. Every logical
    /// VFS file gets one status row (decoded, raw, undecoded or failed) and every output says where it lives: in the
    /// tree, or local only with the reason (media, binary content, too large). Nothing is skipped silently, and the
    /// same inputs and tool build always produce the same bytes.
    /// </summary>
    internal static class EndfieldResourceExport
    {
        internal const string Command = "export-resources";
        internal const string ManifestName = "export-manifest.json";
        private const long MaxCommitBytes = 45L * 1024 * 1024;
        private const long SplitBytes = 40L * 1024 * 1024;

        private static readonly HashSet<string> MediaExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".wem", ".bnk", ".plug", ".pck", ".mp4", ".ivf", ".m2v", ".h264", ".hca", ".adx", ".usm",
            ".png", ".jpg", ".jpeg", ".tga", ".dds", ".ktx", ".astc", ".webp", ".bmp", ".exr", ".hdr",
            ".fbx", ".obj", ".mesh", ".wav", ".ogg", ".mp3", ".flac", ".chk", ".dll", ".so", ".exe", ".gz", ".zip", ".7z",
        };
        /// <summary>
        /// Step outputs the local server reads, published under &lt;platform&gt;/&lt;step&gt;/ as written: the protocol
        /// database, table schemas, feature catalogue, release identity, InjectFix patches, story (dialogue graphs,
        /// boot configs, network mask) and DynamicStreaming tree placements. SQLite databases are committed like text when under the size limit.
        /// </summary>
        internal static readonly string[] StepFolders = { "protocol", "tables", "features", "release", "ifix", "story", "server-configs", "placements" };
        private static readonly string[] BinaryJsonBlocks = { "JsonData", "JsonLipChinese", "JsonLipEnglish", "JsonLipJapanese", "JsonLipKorean" };
        private static readonly Dictionary<string, string> BundleBlocks = new(StringComparer.Ordinal)
        {
            ["Bundle"] = "Bundle", ["InitBundle"] = "InitialBundle", ["InitialBundle"] = "InitialBundle",
        };

        internal const string Help = """
            Usage: AnimeStudio.CLI.exe export-resources <DECOMPILE_OUTPUT> -o <REPOSITORY> [OPTIONS]

            Build the text and data tree of a resources repository from a decompile-game output (steps vfs, index and,
            for decoded JSON, il2cpp and memorypack). The tree is rebuilt from scratch on every run:
              <platform>/files/       committed text outputs (Lua, tables, decoded MemoryPack JSON, ...)
              <platform>/manifest/    the VFS index of every logical file, split per block
              <platform>/coverage/    one status row per file, block totals, local-only outputs, run reports
              <platform>/il2cpp/      type map (per assembly), MemoryPack schema and dump manifest
              <platform>/assets/      exported bundle chunks and their asset counts
              <platform>/protocol/, tables/, features/, release/, ifix/, story/, placements/
                                      the step outputs the local server reads (databases under 45 MiB included)
              <platform>/export-manifest.json, README.md and .gitattributes at the repository root
            Media, binary and oversized outputs stay in the decompile output and are listed in coverage/local-only.

            Options:
              -o, --output <REPOSITORY>   Repository folder (required). Only the platform folder and the root README
                                          and .gitattributes are written; other files are left alone.
                  --platform <NAME>       Platform folder name (default: pc).
                  --label <TEXT>          Version label recorded in the manifest and README, for example 1.7.2.
                              Default: the game version detected from the output's game folder.
            """;

        public static int Run(string[] args)
        {
            string? source = null, repository = null, label = null;
            var platform = "pc";
            for (var i = 1; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "-o":
                    case "--output":
                        repository = Next(args, ref i);
                        break;
                    case "--platform":
                        platform = Next(args, ref i);
                        break;
                    case "--label":
                        label = Next(args, ref i);
                        break;
                    default:
                        if (args[i].StartsWith('-') || source != null)
                            throw new ArgumentException($"Unexpected argument '{args[i]}'.");
                        source = args[i];
                        break;
                }
            }
            if (source == null || repository == null)
                throw new ArgumentException("Give the decompile-game output folder and the repository folder with -o.");
            if (label == null && EndfieldGameVersion.Detect(source) is { } detected)
            {
                label = detected.Version;
                Console.WriteLine($"[resources] version label {label} ({detected.Source})");
            }
            var summary = Export(source, repository, platform, label, Console.Out);
            return summary.Failed > 0 ? 2 : 0;
        }

        private static string Next(string[] args, ref int i) =>
            ++i < args.Length ? args[i] : throw new ArgumentException($"{args[i - 1]} needs a value.");

        internal sealed record Summary(long Files, long Decoded, long Raw, long Undecoded, long Failed, long CommittedOutputs, long LocalOutputs);

        public static Summary Export(string source, string repository, string platform, string? label, TextWriter log)
        {
            source = Path.GetFullPath(source);
            repository = Path.GetFullPath(repository);
            if (platform.Length == 0 || platform.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || platform is "." or "..")
                throw new ArgumentException($"'{platform}' is not a valid platform folder name.");
            var index = Path.Combine(source, "index", "vfs-index.jsonl");
            var ledger = Path.Combine(source, "vfs", "_extract", "ledger.jsonl");
            if (!File.Exists(index))
                throw new FileNotFoundException($"Missing {index}. Run decompile-game with the index step first.");
            if (!File.Exists(ledger))
                throw new FileNotFoundException($"Missing {ledger}. Run decompile-game with the vfs step first.");
            var relativeToSource = Path.GetRelativePath(source, repository);
            if (relativeToSource == "." || (!relativeToSource.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relativeToSource)))
                throw new ArgumentException("Choose a repository folder outside the decompile output.");

            Directory.CreateDirectory(repository);
            var target = Path.Combine(repository, platform);
            if (Directory.Exists(target) && !File.Exists(Path.Combine(target, ManifestName)) && Directory.EnumerateFileSystemEntries(target).Any())
                throw new IOException($"{target} exists and was not written by export-resources. Choose another platform name or repository.");

            var staging = Path.Combine(repository, $".export-{platform}-{Guid.NewGuid():N}");
            try
            {
                var summary = new PlatformExport(source, staging, platform, label, log).Write();
                ReplaceContents(target, staging, Path.Combine(repository, $".retired-{platform}-{Guid.NewGuid():N}"));
                WriteRootFiles(repository);
                log.WriteLine($"[resources] {platform}: {summary.Files:N0} files: decoded {summary.Decoded:N0}, raw {summary.Raw:N0}, undecoded {summary.Undecoded:N0}, failed {summary.Failed:N0}; " +
                              $"{summary.CommittedOutputs:N0} outputs in the tree, {summary.LocalOutputs:N0} local only -> {target}");
                return summary;
            }
            finally
            {
                if (Directory.Exists(staging))
                    Directory.Delete(staging, recursive: true);
            }
        }

        /// <summary>
        /// Replaces the platform folder's top-level entries with the staged ones. The folder itself stays in place, so a
        /// handle on it (a file watcher, an open shell) does not block the export, and a failure moves the old entries back.
        /// </summary>
        private static void ReplaceContents(string target, string staging, string retired)
        {
            Directory.CreateDirectory(target);
            Directory.CreateDirectory(retired);
            var moved = new List<string>();
            try
            {
                foreach (var entry in Directory.EnumerateFileSystemEntries(target).ToList())
                {
                    var name = Path.GetFileName(entry);
                    if (Directory.Exists(entry))
                        Directory.Move(entry, Path.Combine(retired, name));
                    else
                        File.Move(entry, Path.Combine(retired, name));
                    moved.Add(name);
                }
                foreach (var entry in Directory.EnumerateFileSystemEntries(staging).ToList())
                {
                    var destination = Path.Combine(target, Path.GetFileName(entry));
                    if (Directory.Exists(entry))
                        Directory.Move(entry, destination);
                    else
                        File.Move(entry, destination);
                }
            }
            catch
            {
                foreach (var entry in Directory.EnumerateFileSystemEntries(target).Where(e => !moved.Contains(Path.GetFileName(e))).ToList())
                {
                    if (Directory.Exists(entry))
                        Directory.Delete(entry, recursive: true);
                    else
                        File.Delete(entry);
                }
                foreach (var name in moved)
                {
                    var entry = Path.Combine(retired, name);
                    if (Directory.Exists(entry))
                        Directory.Move(entry, Path.Combine(target, name));
                    else
                        File.Move(entry, Path.Combine(target, name));
                }
                throw;
            }
            finally
            {
                TryDelete(retired);
            }
        }

        private static void TryDelete(string directory)
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
                // Left for the next run; the name starts with a dot and is outside every platform folder.
            }
        }

        /// <summary>The tool build that wrote a tree: assembly version plus source revision when the build recorded one.</summary>
        internal static string ToolVersion() =>
            typeof(EndfieldResourceExport).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? typeof(EndfieldResourceExport).Assembly.GetName().Version?.ToString() ?? "unknown";

        private sealed class PlatformExport
        {
            private readonly string _source;
            private readonly string _destination;
            private readonly string _platform;
            private readonly string? _label;
            private readonly TextWriter _log;
            private readonly string _vfs;
            private readonly SortedDictionary<string, SortedDictionary<string, long>> _blocks = new(StringComparer.Ordinal);
            private readonly SortedDictionary<string, SortedDictionary<string, long>> _steps = new(StringComparer.Ordinal);
            private readonly SortedDictionary<string, List<JObject>> _status = new(StringComparer.Ordinal);
            private readonly List<JObject> _localRows = new();

            public PlatformExport(string source, string destination, string platform, string? label, TextWriter log)
            {
                _source = source;
                _destination = destination;
                _platform = platform;
                _label = label;
                _log = log;
                _vfs = Path.Combine(source, "vfs");
            }

            private SortedDictionary<string, long> Counter(string block)
            {
                if (!_blocks.TryGetValue(block, out var counter))
                    _blocks[block] = counter = new SortedDictionary<string, long>(StringComparer.Ordinal);
                return counter;
            }

            private static void Add(SortedDictionary<string, long> counter, string name, long value = 1) =>
                counter[name] = counter.TryGetValue(name, out var current) ? current + value : value;

            private string SourceRelative(string path) => Path.GetRelativePath(_source, path).Replace('\\', '/');

            public Summary Write()
            {
                Directory.CreateDirectory(_destination);
                var decoded = LoadMemoryPack();
                var bundleChunks = LoadBundleChunks();
                var extracted = WriteLedgerRows(decoded);
                WriteIndexRows(extracted, bundleChunks);

                var coverage = Path.Combine(_destination, "coverage");
                foreach (var (block, rows) in _status)
                    WriteSplitJsonLines(rows, Path.Combine(coverage, "files"), "status-" + block);
                foreach (var (from, to) in new[]
                         {
                             ("vfs/_extract/summary.json", "vfs-extract-summary.json"), ("vfs/_extract/failures.jsonl", "vfs-extract-failures.jsonl"),
                             ("decompile-report.json", "decompile-report.json"), ("failures.jsonl", "failures.jsonl"),
                         })
                {
                    var path = Path.Combine(_source, from);
                    if (File.Exists(path))
                        CopyNormalized(path, Path.Combine(coverage, to));
                }
                WriteIl2Cpp();
                foreach (var step in StepFolders)
                    WriteStepFolder(step);
                WriteSplitJsonLines(_localRows, Path.Combine(coverage, "local-only"), "local-only-outputs");
                WriteAssets(bundleChunks);
                WriteJson(Path.Combine(coverage, "blocks.json"), JObject.FromObject(_blocks));
                WriteJson(Path.Combine(coverage, "steps.json"), JObject.FromObject(_steps));

                long Total(string name) => _blocks.Values.Sum(c => c.TryGetValue(name, out var v) ? v : 0);
                var summary = new Summary(Total("files"), Total("decoded"), Total("raw"), Total("undecoded"), Total("failed"), Total("committedOutputs"), Total("localOutputs"));
                WriteJson(Path.Combine(_destination, ManifestName), new JObject
                {
                    ["format"] = 1,
                    ["platform"] = _platform,
                    ["label"] = _label,
                    ["tool"] = "AnimeStudio " + ToolVersion(),
                    ["decompileInput"] = ReadDecompileIdentity(),
                    ["files"] = summary.Files,
                    ["decoded"] = summary.Decoded,
                    ["raw"] = summary.Raw,
                    ["undecoded"] = summary.Undecoded,
                    ["failed"] = summary.Failed,
                    ["committedOutputs"] = summary.CommittedOutputs,
                    ["localOutputs"] = summary.LocalOutputs,
                    ["committedBytes"] = Total("committedBytes"),
                    ["localBytes"] = Total("localBytes"),
                    ["steps"] = JObject.FromObject(_steps.ToDictionary(s => s.Key, s => new { files = s.Value.GetValueOrDefault("files"), committed = s.Value.GetValueOrDefault("committedOutputs") })),
                });
                return summary;
            }

            private string? ReadDecompileIdentity()
            {
                var state = Path.Combine(_source, "_decompile", "state.json");
                return File.Exists(state) ? (string?)JObject.Parse(File.ReadAllText(state))["InputIdentity"] : null;
            }

            /// <summary>(block, "Data/Json/&lt;path&gt;") to the exact decoded JSON, or null when the decode is not exact.</summary>
            private Dictionary<(string Block, string Path), (string File, string Output)?> LoadMemoryPack()
            {
                var decoded = new Dictionary<(string, string), (string, string)?>();
                foreach (var block in BinaryJsonBlocks)
                {
                    var blockDir = Path.Combine(_source, "json-decoded", block);
                    var results = Path.Combine(blockDir, "decode-results.jsonl");
                    if (!File.Exists(results))
                        continue;
                    foreach (var row in ReadJsonLines(results, allowTornRows: false))
                    {
                        var relative = ((string)row["Path"]!).Replace('\\', '/');
                        var output = relative.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? relative : relative + ".json";
                        var path = EndfieldDumpProcessors.ResolveContainedPath(blockDir, output, rejectReparsePoints: true);
                        var size = File.Exists(path) ? new FileInfo(path).Length : 0;
                        var expected = (long?)row["OutputLength"];
                        var valid = (bool?)row["Exact"] == true && (long?)row["Consumed"] == (long?)row["Size"] && size > 0 &&
                                    (expected.HasValue ? expected.Value == size : IsJsonFile(path));
                        decoded[(block, "Data/Json/" + relative)] = valid ? (path, output) : null;
                    }
                }
                return decoded;
            }

            private sealed record BundleChunk(string Block, string HashDirectory, string Chunk, string SourcePath, bool Complete, int AssetFileCount, SortedDictionary<string, int> FilesByType);

            private Dictionary<(string Hash, string Chunk), BundleChunk> LoadBundleChunks()
            {
                var chunks = new Dictionary<(string, string), BundleChunk>();
                var assets = Path.Combine(_source, "assets");
                foreach (var stageType in BundleBlocks.Values.Distinct().Order(StringComparer.Ordinal))
                {
                    var typeDir = Path.Combine(assets, stageType);
                    if (!Directory.Exists(typeDir))
                        continue;
                    foreach (var marker in Directory.EnumerateFiles(typeDir, ".done", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                    {
                        var directory = Path.GetDirectoryName(marker)!;
                        if (Path.GetRelativePath(typeDir, directory).Count(c => c == Path.DirectorySeparatorChar) != 1)
                            continue;
                        var hash = Path.GetFileName(Path.GetDirectoryName(directory)!);
                        var complete = true;
                        var types = new SortedDictionary<string, int>(StringComparer.Ordinal);
                        foreach (var item in JArray.Parse(File.ReadAllText(marker)))
                        {
                            var relative = item.Type == JTokenType.String ? (string)item! : (string)item["Path"]!;
                            var output = EndfieldDumpProcessors.ResolveContainedPath(directory, relative, rejectReparsePoints: true);
                            if (!File.Exists(output) || (item.Type == JTokenType.Object && new FileInfo(output).Length != (long)item["Length"]!))
                                complete = false;
                            if (relative != "_export-manifest.jsonl")
                            {
                                var type = relative.Replace('\\', '/').Split('/', 2)[0];
                                types[type] = types.TryGetValue(type, out var n) ? n + 1 : 1;
                            }
                        }
                        var chunk = Path.GetFileName(directory) + ".chk";
                        chunks[(hash, chunk)] = new BundleChunk(stageType, hash, chunk, SourceRelative(directory), complete, types.Values.Sum(), types);
                    }
                }
                return chunks;
            }

            private static string FileStatus(string block, JObject row)
            {
                var status = (string?)row["status"];
                if (status is "failed" or "missing" || !string.IsNullOrEmpty((string?)row["error"]))
                    return "failed";
                if (BinaryJsonBlocks.Contains(block))
                    return "undecoded";
                return status == "decoded" ? "decoded" : "raw";
            }

            private HashSet<string> WriteLedgerRows(Dictionary<(string, string), (string File, string Output)?> decoded)
            {
                // The last ledger line for a key wins (resumed runs append).
                var latest = new SortedDictionary<string, JObject>(StringComparer.Ordinal);
                foreach (var row in ReadJsonLines(Path.Combine(_vfs, "_extract", "ledger.jsonl"), allowTornRows: true))
                    latest[(string)row["key"]!] = row;

                var files = Path.Combine(_destination, "files");
                foreach (var (key, row) in latest)
                {
                    var block = (string)row["blockType"]!;
                    var status = FileStatus(block, row);
                    var counter = Counter(block);
                    Add(counter, "files");
                    Add(counter, "bytes", (long?)row["length"] ?? 0);
                    var outputs = (row["outputs"] as JArray ?? new JArray()).Select(o => (string)o!)
                        .Select(o => (File: EndfieldDumpProcessors.ResolveContainedPath(_vfs, o, rejectReparsePoints: true), Output: o)).ToList();
                    var lengths = row["outputLengths"] as JArray;
                    if ((lengths != null && lengths.Count != outputs.Count) ||
                        outputs.Select((o, i) => !File.Exists(o.File) || (lengths != null && new FileInfo(o.File).Length != (long)lengths[i])).Any(bad => bad))
                        status = "failed";

                    var logical = key.Split('/', 2) is { Length: 2 } parts ? parts[1] : key;
                    var known = decoded.TryGetValue((block, logical), out var exact);
                    string? decodedFile = null;
                    if (status == "undecoded")
                    {
                        if (known && exact is { } hit)
                        {
                            outputs.Add((hit.File, $"{block}/Data/Json/{hit.Output}"));
                            decodedFile = hit.File;
                            status = "decoded";
                        }
                        else if (known)
                            status = "failed";
                        else if (outputs.Any(o => IsJsonFile(o.File)) || logical.StartsWith("Data/Json/StringPool/", StringComparison.Ordinal))
                            status = "raw";
                    }
                    Add(counter, status);

                    var outputRows = new JArray();
                    foreach (var (file, output) in outputs.ToList())
                    {
                        var (commit, reason) = Classify(file);
                        if (decodedFile != null && !string.Equals(file, decodedFile, StringComparison.OrdinalIgnoreCase))
                            (commit, reason) = (false, "original-memorypack");
                        var size = File.Exists(file) ? new FileInfo(file).Length : 0;
                        var sourcePath = SourceRelative(file);
                        if (commit)
                        {
                            var destination = EndfieldDumpProcessors.ResolveContainedPath(files, output, rejectReparsePoints: true);
                            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                            File.Copy(file, destination, overwrite: true);
                            Add(counter, "committedOutputs");
                            Add(counter, "committedBytes", size);
                            outputRows.Add(new JObject { ["path"] = output, ["where"] = "repo", ["sourcePath"] = sourcePath, ["bytes"] = size });
                        }
                        else
                        {
                            Add(counter, "localOutputs");
                            Add(counter, "localBytes", size);
                            Add(counter, "local:" + reason);
                            outputRows.Add(new JObject { ["path"] = sourcePath, ["where"] = "local", ["reason"] = reason, ["bytes"] = size });
                            _localRows.Add(new JObject { ["platform"] = _platform, ["block"] = block, ["path"] = sourcePath, ["reason"] = reason, ["bytes"] = size });
                        }
                    }
                    StatusRows(block).Add(new JObject
                    {
                        ["key"] = key, ["block"] = block, ["chunk"] = row["chunk"], ["length"] = row["length"], ["status"] = status,
                        ["extractStatus"] = row["status"], ["format"] = row["format"], ["outputs"] = outputRows,
                    });
                }
                return new HashSet<string>(latest.Keys, StringComparer.Ordinal);
            }

            private List<JObject> StatusRows(string block)
            {
                if (!_status.TryGetValue(block, out var rows))
                    _status[block] = rows = new List<JObject>();
                return rows;
            }

            /// <summary>Logical files that vfs-extract did not copy (Bundle and InitBundle are read in place by the assets step).</summary>
            private void WriteIndexRows(HashSet<string> extracted, Dictionary<(string Hash, string Chunk), BundleChunk> bundleChunks)
            {
                var manifest = Path.Combine(_destination, "manifest");
                var indexRows = new SortedDictionary<string, List<JObject>>(StringComparer.Ordinal);
                var blockRows = new JArray();
                var chunks = new Dictionary<string, JObject>(StringComparer.Ordinal);
                var blockDirs = new Dictionary<string, string>(StringComparer.Ordinal);
                List<JObject> Rows(string name)
                {
                    if (!indexRows.TryGetValue(name, out var rows))
                        indexRows[name] = rows = new List<JObject>();
                    return rows;
                }

                foreach (var row in ReadJsonLines(Path.Combine(_source, "index", "vfs-index.jsonl"), allowTornRows: false))
                {
                    switch ((string?)row["recordType"])
                    {
                        case "block":
                            blockRows.Add(row);
                            blockDirs[(string)row["blockType"]!] = (string)row["hashDirectory"]!;
                            break;
                        case "header":
                        case "summary":
                            blockRows.Add(row);
                            break;
                        case "chunk":
                            chunks[(string)row["chunkId"]!] = row;
                            Rows("chunks").Add(row);
                            break;
                        case "file":
                        {
                            var block = (string)row["blockName"]!;
                            Rows(block).Add(row);
                            var chunk = (string?)row["chunkId"] is { } id && chunks.TryGetValue(id, out var c) ? c : null;
                            var hash = (string?)chunk?["hashDirectory"] ?? (blockDirs.TryGetValue(block, out var dir) ? dir : "?");
                            var key = hash + "/" + (string)row["fileName"]!;
                            if (extracted.Contains(key))
                                break;
                            var counter = Counter(block);
                            Add(counter, "files");
                            Add(counter, "bytes", (long?)row["length"] ?? 0);
                            string status, extractStatus, note;
                            if ((bool?)chunk?["exists"] != true)
                                (status, extractStatus, note) = ("failed", "missing-chunk", "chunk absent from this input");
                            else if (BundleBlocks.ContainsKey(block))
                            {
                                bundleChunks.TryGetValue(((string?)chunk!["hashDirectory"] ?? "", (string?)chunk["fileName"] ?? ""), out var exported);
                                (status, extractStatus, note) = exported == null ? ("undecoded", "bundle-indexed", "Unity bundle, indexed by source chunk")
                                    : exported.Complete ? ("undecoded", "bundle-converted", exported.SourcePath)
                                    : ("failed", "bundle-incomplete", exported.SourcePath);
                            }
                            else
                                (status, extractStatus, note) = ("undecoded", "not-extracted", "not in this extraction run");
                            Add(counter, status);
                            Add(counter, "indexOnly");
                            StatusRows(block).Add(new JObject
                            {
                                ["key"] = key, ["block"] = block, ["chunk"] = row["chunkId"], ["length"] = row["length"],
                                ["status"] = status, ["extractStatus"] = extractStatus, ["note"] = note,
                            });
                            break;
                        }
                    }
                }
                foreach (var (name, rows) in indexRows)
                    WriteSplitJsonLines(rows, manifest, "vfs-index-" + name);
                WriteJson(Path.Combine(manifest, "blocks.json"), blockRows);
            }

            private void WriteIl2Cpp()
            {
                var il2cpp = Path.Combine(_source, "il2cpp");
                if (!Directory.Exists(il2cpp))
                    return;
                var destination = Path.Combine(_destination, "il2cpp");
                foreach (var file in Directory.EnumerateFiles(il2cpp, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                {
                    var relative = Path.GetRelativePath(il2cpp, file).Replace('\\', '/');
                    if (relative == "il2cpp-map.json")
                    {
                        WriteTypeMap(file, destination);
                        continue;
                    }
                    var (commit, reason) = Classify(file);
                    if (commit)
                        CopyNormalized(file, EndfieldDumpProcessors.ResolveContainedPath(destination, relative, rejectReparsePoints: true));
                    else
                        _localRows.Add(new JObject { ["platform"] = _platform, ["block"] = "il2cpp", ["path"] = "il2cpp/" + relative, ["reason"] = reason, ["bytes"] = new FileInfo(file).Length });
                }
            }

            private void WriteStepFolder(string step)
            {
                var source = Path.Combine(_source, step);
                if (!Directory.Exists(source))
                    return;
                var destination = Path.Combine(_destination, step);
                if (!_steps.TryGetValue(step, out var counter))
                    _steps[step] = counter = new SortedDictionary<string, long>(StringComparer.Ordinal);
                foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                {
                    var relative = Path.GetRelativePath(source, file).Replace('\\', '/');
                    var size = new FileInfo(file).Length;
                    var (commit, reason) = Path.GetExtension(file).Equals(".sqlite", StringComparison.OrdinalIgnoreCase) && size <= MaxCommitBytes
                        ? (true, "database") : Classify(file);
                    Add(counter, "files");
                    Add(counter, "bytes", size);
                    if (commit)
                    {
                        var target = EndfieldDumpProcessors.ResolveContainedPath(destination, relative, rejectReparsePoints: true);
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        // Story outputs are the game's TextAssets (dialogue graphs, boot configs) whose hashes the story
                        // manifests record, so they are copied byte for byte like databases.
                        if (reason == "database" || step == "story")
                            File.Copy(file, target, overwrite: true);
                        else
                            CopyNormalized(file, target);
                        Add(counter, "committedOutputs");
                        Add(counter, "committedBytes", size);
                    }
                    else
                    {
                        Add(counter, "localOutputs");
                        Add(counter, "localBytes", size);
                        _localRows.Add(new JObject { ["platform"] = _platform, ["block"] = step, ["path"] = step + "/" + relative, ["reason"] = reason, ["bytes"] = size });
                    }
                }
            }

            /// <summary>il2cpp-map.json is one large object; the tree keeps its header and the types as JSONL per assembly.</summary>
            private static void WriteTypeMap(string path, string destination)
            {
                JObject map;
                using (var reader = new JsonTextReader(File.OpenText(path)) { DateParseHandling = DateParseHandling.None })
                    map = JObject.Load(reader);
                var types = (JArray)map["types"]!;
                map.Remove("types");
                var byAssembly = new SortedDictionary<string, List<JObject>>(StringComparer.Ordinal);
                foreach (var type in types.Cast<JObject>())
                {
                    var assembly = (string?)type["assembly"] ?? "_unknown";
                    if (!byAssembly.TryGetValue(assembly, out var list))
                        byAssembly[assembly] = list = new List<JObject>();
                    list.Add(type);
                }
                var assemblies = new JObject();
                foreach (var (assembly, list) in byAssembly)
                {
                    var stem = assembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? assembly[..^4] : assembly;
                    var parts = WriteSplitJsonLines(list, Path.Combine(destination, "types"), stem);
                    assemblies[assembly] = new JObject { ["types"] = list.Count, ["parts"] = new JArray(parts) };
                }
                map["typeCount"] = types.Count;
                map["assemblies"] = assemblies;
                WriteJson(Path.Combine(destination, "il2cpp-map.header.json"), map);
            }

            private void WriteAssets(Dictionary<(string Hash, string Chunk), BundleChunk> bundleChunks)
            {
                var assets = Path.Combine(_destination, "assets");
                var ordered = bundleChunks.Values.OrderBy(c => c.Block, StringComparer.Ordinal).ThenBy(c => c.HashDirectory, StringComparer.Ordinal)
                    .ThenBy(c => c.Chunk, StringComparer.Ordinal).ToList();
                WriteSplitJsonLines(ordered.Select(c => new JObject
                {
                    ["block"] = c.Block, ["hashDirectory"] = c.HashDirectory, ["chunk"] = c.Chunk, ["sourcePath"] = c.SourcePath,
                    ["complete"] = c.Complete, ["assetFileCount"] = c.AssetFileCount, ["filesByType"] = JObject.FromObject(c.FilesByType),
                }).ToList(), assets, "bundle-chunks");
                var totals = new SortedDictionary<string, SortedDictionary<string, long>>(StringComparer.Ordinal);
                foreach (var chunk in ordered)
                {
                    if (!totals.TryGetValue(chunk.Block, out var byType))
                        totals[chunk.Block] = byType = new SortedDictionary<string, long>(StringComparer.Ordinal);
                    foreach (var (type, count) in chunk.FilesByType)
                        byType[type] = (byType.TryGetValue(type, out var n) ? n : 0) + count;
                }
                WriteJson(Path.Combine(assets, "summary.json"), new JObject
                {
                    ["chunksExported"] = ordered.Count(c => c.Complete),
                    ["chunksIncomplete"] = ordered.Count(c => !c.Complete),
                    ["filesByBlockAndType"] = JObject.FromObject(totals),
                });
            }
        }

        // ---------------- helpers ----------------

        private static (bool Commit, string Reason) Classify(string path)
        {
            if (!File.Exists(path))
                return (false, "missing-output");
            var size = new FileInfo(path).Length;
            if (MediaExtensions.Contains(Path.GetExtension(path)))
                return (false, "media-or-binary-ext");
            if (size > MaxCommitBytes)
                return (false, "too-large");
            return IsText(path, size) ? (true, "text") : (false, "binary-content");
        }

        /// <summary>UTF-8 without NUL bytes in the first MiB; a character cut at that boundary still counts as text.</summary>
        internal static bool IsText(string path, long size)
        {
            if (size == 0)
                return true;
            var head = new byte[(int)Math.Min(size, 1 << 20)];
            using (var stream = File.OpenRead(path))
                stream.ReadExactly(head);
            if (Array.IndexOf(head, (byte)0) >= 0)
                return false;
            var decoder = new UTF8Encoding(false, throwOnInvalidBytes: true);
            try
            {
                decoder.GetCharCount(head);
                return true;
            }
            catch (DecoderFallbackException e)
            {
                return size > head.Length && e.Index >= head.Length - 4;
            }
        }

        private static bool IsJsonFile(string path)
        {
            try
            {
                using var reader = new JsonTextReader(File.OpenText(path));
                var token = JToken.ReadFrom(reader);
                return token.Type is JTokenType.Object or JTokenType.Array;
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static IEnumerable<JObject> ReadJsonLines(string path, bool allowTornRows)
        {
            var number = 0;
            foreach (var line in File.ReadLines(path, Encoding.UTF8))
            {
                number++;
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                JObject row;
                try
                {
                    using var reader = new JsonTextReader(new StringReader(line)) { DateParseHandling = DateParseHandling.None };
                    row = JObject.Load(reader);
                }
                catch (JsonException) when (allowTornRows)
                {
                    Console.Error.WriteLine($"[resources] ignoring an incomplete journal line {path}:{number}");
                    continue;
                }
                yield return row;
            }
        }

        /// <summary>Writes rows as JSONL, starting a new part before 40 MiB. Returns the part file names.</summary>
        private static List<string> WriteSplitJsonLines(IReadOnlyCollection<JToken> rows, string directory, string stem)
        {
            Directory.CreateDirectory(directory);
            var parts = new List<string>();
            StreamWriter? writer = null;
            long size = 0;
            try
            {
                foreach (var row in rows)
                {
                    var line = row.ToString(Formatting.None) + "\n";
                    var bytes = Encoding.UTF8.GetByteCount(line);
                    if (writer == null || (size > 0 && size + bytes > SplitBytes))
                    {
                        writer?.Dispose();
                        var name = $"{stem}.part{parts.Count:D3}.jsonl";
                        parts.Add(name);
                        writer = new StreamWriter(Path.Combine(directory, name), false, new UTF8Encoding(false));
                        size = 0;
                    }
                    writer.Write(line);
                    size += bytes;
                }
            }
            finally
            {
                writer?.Dispose();
            }
            return parts;
        }

        private static List<string> WriteSplitJsonLines(IReadOnlyCollection<JObject> rows, string directory, string stem) =>
            WriteSplitJsonLines(rows.Cast<JToken>().ToList(), directory, stem);

        private static void WriteJson(string path, JToken value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, value.ToString(Formatting.Indented).ReplaceLineEndings("\n") + "\n", new UTF8Encoding(false));
        }

        /// <summary>Copies a report the tool wrote, with LF line endings so the tree is the same on every machine.</summary>
        private static void CopyNormalized(string source, string destination)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.WriteAllText(destination, File.ReadAllText(source, Encoding.UTF8).ReplaceLineEndings("\n"), new UTF8Encoding(false));
        }

        /// <summary>The repository README and .gitattributes, regenerated from every platform's export manifest.</summary>
        private static void WriteRootFiles(string repository)
        {
            File.WriteAllText(Path.Combine(repository, ".gitignore"),
                "# Generated by AnimeStudio export-resources: staging and retired trees of an interrupted export.\n.export-*/\n.retired-*/\n", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(repository, ".gitattributes"),
                "# Generated by AnimeStudio export-resources. Game files are stored byte for byte.\n* -text\n", new UTF8Encoding(false));
            var platforms = Directory.EnumerateDirectories(repository)
                .Where(d => File.Exists(Path.Combine(d, ManifestName)))
                .Select(d => (Name: Path.GetFileName(d), Manifest: JObject.Parse(File.ReadAllText(Path.Combine(d, ManifestName)))))
                .OrderBy(p => p.Name, StringComparer.Ordinal).ToList();
            var text = new StringBuilder();
            text.Append("# Endfield resources\n\n");
            text.Append("Text and data extracted from Arknights: Endfield by AnimeStudio. Generated by `AnimeStudio.CLI export-resources`; do not edit by hand.\n\n");
            text.Append("| Platform | Version | Files | Decoded | Raw | Undecoded | Failed | Outputs in tree | Local only | Tool |\n");
            text.Append("| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |\n");
            foreach (var (name, manifest) in platforms)
                text.Append(System.Globalization.CultureInfo.InvariantCulture,
                    $"| {name} | {(string?)manifest["label"] ?? "-"} | {(long?)manifest["files"]:N0} | {(long?)manifest["decoded"]:N0} | {(long?)manifest["raw"]:N0} | {(long?)manifest["undecoded"]:N0} | {(long?)manifest["failed"]:N0} | {(long?)manifest["committedOutputs"]:N0} | {(long?)manifest["localOutputs"]:N0} | {(string?)manifest["tool"]} |\n");
            text.Append("""

                ## Reproduce

                With the AnimeStudio build named in the table and the matching game installation:

                ```
                AnimeStudio.CLI decompile-game <GAME_FOLDER> -o <DECOMPILE_OUTPUT> --resources-repo <THIS_REPOSITORY> --resources-platform <PLATFORM> --resources-label <VERSION>
                ```

                or, from an existing decompile output, `AnimeStudio.CLI export-resources <DECOMPILE_OUTPUT> -o <THIS_REPOSITORY> --platform <PLATFORM> --label <VERSION>`.
                The GUI runs the same job from Endfield > Decompile game.

                ## Layout

                - `<platform>/files/`: committed text outputs of the VFS extraction (Lua, tables, configs) and exactly decoded MemoryPack JSON
                - `<platform>/manifest/`: the VFS index of every logical file, split per block (`vfs-index-<block>.partNNN.jsonl`)
                - `<platform>/coverage/files/`: one status row per logical file: `decoded`, `raw`, `undecoded` or `failed`, and where each output lives
                - `<platform>/coverage/local-only/`: outputs kept out of the tree (media, binary content, files over 45 MiB) with the reason
                - `<platform>/coverage/blocks.json`: totals per block; `decompile-report.json` and `failures.jsonl` from the run
                - `<platform>/il2cpp/`: the IL2CPP type map (header plus types per assembly), the MemoryPack schema and the dump manifest
                - `<platform>/assets/`: exported bundle chunks with asset counts per type
                - `<platform>/export-manifest.json`: tool build, decompile input identity and totals

                """.ReplaceLineEndings("\n"));
            File.WriteAllText(Path.Combine(repository, "README.md"), text.ToString(), new UTF8Encoding(false));
        }
    }
}

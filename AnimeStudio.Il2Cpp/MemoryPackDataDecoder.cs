using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.Il2Cpp
{
    /// <summary>Result of decoding one JsonData file.</summary>
    public sealed class MemoryPackFileResult
    {
        public string Path { get; set; } = "";
        public string? Root { get; set; }
        public bool Exact { get; set; }
        public int Consumed { get; set; }
        public int Size { get; set; }
        public long? OutputLength { get; set; }
        public string? Error { get; set; }

        /// <summary>The decoded value; set only when <see cref="Exact"/>.</summary>
        [JsonIgnore]
        public JToken? Value { get; set; }
    }

    public sealed class MemoryPackTreeSummary
    {
        public int Decoded { get; set; }
        public int Failed { get; set; }
        public int TextJson { get; set; }
        public SortedDictionary<string, int[]> Directories { get; set; } = new(StringComparer.Ordinal);
    }

    /// <summary>
    /// Decodes Endfield's Data/Json tree. Each top-level directory holds one root type, found by trial decoding a
    /// sample (Decompiled/scripts/find-memorypack-roots.py) or pinned below; files that do not decode exactly as
    /// the directory's root are retried against every mirror with the same header (member count).
    /// </summary>
    public sealed class MemoryPackDataDecoder
    {
        /// <summary>Directories whose sample is ambiguous; pinned by the corpus (decode-memorypack-data.py).</summary>
        public static readonly IReadOnlyDictionary<string, string> RootOverrides = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["BuffData"] = "Beyond.MemoryPack.Beyond_Gameplay_Core_BuffDataForMemoryPack",
            ["LevelScriptData"] = "Beyond.MemoryPack.Beyond_Gameplay_LevelScriptDataForMemoryPack",
            ["LevelData"] = "Beyond.MemoryPack.Beyond_Gameplay_LevelDataForMemoryPack",
            ["SkillData"] = "Beyond.MemoryPack.Beyond_Gameplay_Core_SkillDataForMemoryPack",
            ["LevelConfig"] = "Beyond.MemoryPack.Beyond_Gameplay_LevelConfigForMemoryPack",
            ["SpawnerConfig"] = "Beyond.MemoryPack.Beyond_Gameplay_SpawnerConfigDataForMemoryPack",
            ["LevelScriptTemplateData"] = "Beyond.MemoryPack.Beyond_Gameplay_LevelScriptTemplateDataForMemoryPack",
            ["NPC"] = "Beyond.MemoryPack.Beyond_Montage_NPCMontageJsonForMemoryPack",
        };

        private const int RootSampleSize = 12;

        private readonly MemoryPackDecoder _decoder;
        private readonly Dictionary<string, string?> _roots = new(StringComparer.OrdinalIgnoreCase);

        public MemoryPackDataDecoder(MemoryPackDecoder decoder) => _decoder = decoder;

        public MemoryPackDecoder Decoder => _decoder;

        public static bool IsTextJson(ReadOnlySpan<byte> head)
            => head.Length > 0 && (head[0] == (byte)'{' || head[0] == (byte)'[' || (head.Length > 1 && head[0] == 0xFF && head[1] == 0xFE));

        /// <summary>Learns a directory's root type from a sample of its binary files.</summary>
        public string? LearnRoot(string directoryName, IReadOnlyList<Func<byte[]>> files)
        {
            if (_roots.TryGetValue(directoryName, out var known))
                return known;
            if (RootOverrides.TryGetValue(directoryName, out var pinned))
                return _roots[directoryName] = pinned;

            var step = Math.Max(1, files.Count / RootSampleSize);
            var sample = new List<byte[]>();
            for (var i = 0; i < files.Count && sample.Count < RootSampleSize; i += step)
                sample.Add(files[i]());
            sample.RemoveAll(b => b.Length == 0 || IsTextJson(b));

            var best = (Exact: 0, Mirror: (string?)null);
            foreach (var header in sample.GroupBy(b => b[0]).OrderByDescending(g => g.Count()).Take(2).Select(g => g.Key))
            {
                foreach (var mirror in _decoder.MirrorsWithMemberCount(header))
                {
                    var exact = sample.Count(b => b[0] == header && TryDecode(b, mirror, out _, out _).Exact);
                    if (exact > best.Exact)
                        best = (exact, mirror);
                }
            }
            return _roots[directoryName] = best.Mirror;
        }

        /// <summary>Decodes one file of <paramref name="directoryName"/>; the root must have been learned or pinned.</summary>
        public MemoryPackFileResult DecodeFile(string relativePath, string directoryName, byte[] data)
        {
            var result = new MemoryPackFileResult { Path = relativePath, Size = data.Length };
            _roots.TryGetValue(directoryName, out var root);
            root ??= RootOverrides.TryGetValue(directoryName, out var pinned) ? pinned : null;
            root ??= data.Length > 0 ? _decoder.MirrorsWithMemberCount(data[0]).FirstOrDefault() : null;
            if (root == null)
            {
                result.Error = "no root type";
                return result;
            }

            var attempt = TryDecode(data, root, out var value, out var error);
            result.Root = root;
            if (!attempt.Exact && data.Length > 0)
            {
                // Mixed directories: try the other mirrors with the same header (member count).
                foreach (var alternative in _decoder.MirrorsWithMemberCount(data[0]))
                {
                    if (alternative == root)
                        continue;
                    var other = TryDecode(data, alternative, out var otherValue, out _);
                    if (other.Exact)
                    {
                        attempt = other;
                        value = otherValue;
                        error = null;
                        result.Root = alternative;
                        break;
                    }
                }
            }

            result.Exact = attempt.Exact;
            result.Consumed = attempt.Consumed;
            result.Error = attempt.Exact ? null : error;
            result.Value = attempt.Exact ? value : null;
            return result;
        }

        private (bool Exact, int Consumed) TryDecode(byte[] data, string mirror, out JToken? value, out string? error)
        {
            try
            {
                value = _decoder.DecodeMirror(data, mirror, out var consumed);
                error = consumed == data.Length ? null : $"leftover {data.Length - consumed} bytes";
                return (consumed == data.Length, consumed);
            }
            catch (MemoryPackDecodeException e)
            {
                value = null;
                error = e.Message;
                return (false, 0);
            }
        }

        /// <summary>The JSON document written for a decoded file: {"$root": short mirror name, "data": value}.</summary>
        public static JObject Document(MemoryPackFileResult result)
            => new() { ["$root"] = MemoryPackDecoder.ShortName(result.Root!), ["data"] = result.Value };

        /// <summary>
        /// Decodes every binary file under <paramref name="jsonRoot"/> (the Data/Json folder) into
        /// <paramref name="outputRoot"/>/&lt;path&gt;.json and writes decode-results.jsonl next to them.
        /// </summary>
        public MemoryPackTreeSummary DecodeTree(string jsonRoot, string outputRoot, Action<string>? log = null, CancellationToken cancellationToken = default)
        {
            var outputFromInput = Path.GetRelativePath(jsonRoot, outputRoot);
            if (outputFromInput != ".." && !outputFromInput.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) && !Path.IsPathRooted(outputFromInput))
                throw new ArgumentException("Choose a MemoryPack output folder outside the input tree.");
            var files = Directory.EnumerateFiles(jsonRoot, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(jsonRoot, f).Replace('\\', '/')).ToList();
            return DecodeTree(files, relative => File.ReadAllBytes(Path.Combine(jsonRoot, relative)), outputRoot, log, cancellationToken,
                relative => ReadHead(Path.Combine(jsonRoot, relative)));
        }

        /// <summary>
        /// Decodes the binary files among <paramref name="files"/> (paths relative to the Data/Json folder, '/' separated)
        /// read through <paramref name="read"/>: an extracted folder or a VFS block read in memory. Files are taken one
        /// top-level entry (folder or file) at a time, as the folder overload does.
        /// </summary>
        public MemoryPackTreeSummary DecodeTree(IReadOnlyCollection<string> files, Func<string, byte[]> read, string outputRoot, Action<string>? log = null,
            CancellationToken cancellationToken = default, Func<string, byte[]>? head = null)
        {
            var summary = new MemoryPackTreeSummary();
            Directory.CreateDirectory(outputRoot);
            using var results = new StreamWriter(Path.Combine(outputRoot, "decode-results.jsonl"), false, new UTF8Encoding(false));
            var groups = files.GroupBy(f => f.Split('/')[0], StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal);
            foreach (var group in groups)
            {
                var name = group.Key;
                if (name == "StringPool")
                    continue;
                // The order of a recursive folder listing sorted by full Windows path.
                var members = group.OrderBy(f => f.Replace('/', '\\'), StringComparer.Ordinal).ToList();
                // A group read in memory is read once and kept until its files are decoded.
                var cache = head == null ? new Dictionary<string, byte[]>(StringComparer.Ordinal) : null;
                byte[] Load(string relative)
                {
                    if (cache == null)
                        return read(relative);
                    if (!cache.TryGetValue(relative, out var data))
                        cache[relative] = data = read(relative);
                    return data;
                }
                var binaries = members.Where(f => !IsTextJson(head != null ? head(f) : Load(f))).ToList();
                var counts = new int[3];
                counts[2] = members.Count - binaries.Count;
                if (binaries.Count > 0)
                    LearnRoot(name, binaries.Select(f => (Func<byte[]>)(() => Load(f))).ToList());

                foreach (var relative in binaries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var result = DecodeFile(relative, name, Load(relative));
                    cache?.Remove(relative);
                    if (!result.Exact)
                    {
                        results.WriteLine(JsonConvert.SerializeObject(result));
                        counts[1]++;
                        continue;
                    }
                    counts[0]++;
                    var target = Path.Combine(outputRoot, relative.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? relative : relative + ".json");
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    var temporary = target + ".partial";
                    // Non-finite floats are written as the bare NaN/Infinity tokens, as the corpus decoder (Python json) does.
                    using (var writer = new StreamWriter(temporary, false, new UTF8Encoding(false)))
                    using (var json = new JsonTextWriter(writer) { Formatting = Formatting.Indented, Indentation = 1, FloatFormatHandling = FloatFormatHandling.Symbol })
                        Document(result).WriteTo(json);
                    File.Move(temporary, target, overwrite: true);
                    result.OutputLength = new FileInfo(target).Length;
                    results.WriteLine(JsonConvert.SerializeObject(result));
                }

                summary.Decoded += counts[0];
                summary.Failed += counts[1];
                summary.TextJson += counts[2];
                summary.Directories[name] = counts;
                log?.Invoke($"{name}: decoded {counts[0]}, failed {counts[1]}, text {counts[2]}");
            }
            File.WriteAllText(Path.Combine(outputRoot, "decode-summary.json"), JsonConvert.SerializeObject(summary, Formatting.Indented));
            return summary;
        }

        private static byte[] ReadHead(string path)
        {
            using var stream = File.OpenRead(path);
            var head = new byte[2];
            var read = stream.Read(head, 0, 2);
            return read == 2 ? head : head.AsSpan(0, read).ToArray();
        }
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    /// <summary>
    /// The story step's decoder: typed dialogue graphs (TextAssets whose JSON declares <c>Beyond.Gameplay.DialogTree</c>)
    /// and the GBK-encoded JSON TextAssets, decoded from the raw TextAsset bytes a filtered export wrote. Only the exact
    /// declared type counts as a dialogue graph; ownership is never inferred from names.
    /// </summary>
    internal static class EndfieldStoryGraphs
    {
        internal const string DialogTreeType = "Beyond.Gameplay.DialogTree";
        internal const string DialogueFolder = "decoded-dialogue";
        internal const string TextFolder = "decoded-text";
        internal const string IndexFile = "dialogue-graphs.jsonl";
        internal const string SummaryFile = "dialogue-summary.json";
        internal const string RangesFolder = "ranges";
        /// <summary>The non-graph JSON TextAssets of the InitBundle layer (boot configs such as NetworkMaskConfig).</summary>
        internal const string InitAssetsFolder = "init-assets";
        /// <summary>The InitBundle layer as the story step names it (the block type enum name).</summary>
        internal const string InitBundleLayer = nameof(AnimeStudio.Endfield.EndfieldVfsBlockType.InitialBundle);

        private static readonly UTF8Encoding StrictUtf8 = new(false, true);

        internal enum Kind { NotJson, DialogTree, OtherJson, Unresolved }

        /// <summary>One classified TextAsset payload: its JSON as UTF-8 (GBK payloads re-encoded) and the graph counts.</summary>
        internal sealed record Payload(Kind Kind, byte[]? Json, string? Encoding, int Nodes, int Connections, string? Error);

        /// <summary>Classifies a TextAsset's bytes. A payload that starts with '{' but neither parses as UTF-8 nor round-trips as GBK is unresolved.</summary>
        internal static Payload Classify(byte[] script)
        {
            var start = 0;
            while (start < script.Length && script[start] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
                start++;
            if (start == script.Length || script[start] != (byte)'{')
                return new Payload(Kind.NotJson, null, null, 0, 0, null);
            byte[] json;
            string? encoding = null;
            try
            {
                StrictUtf8.GetCharCount(script);
                json = script;
            }
            catch (DecoderFallbackException)
            {
                if (!EndfieldTextAssetJson.TryDecodeFactoryData(script, out var text))
                    return new Payload(Kind.Unresolved, null, null, 0, 0, "Neither UTF-8 nor GBK JSON that round-trips to the original bytes.");
                json = Encoding.UTF8.GetBytes(text);
                encoding = "gbk";
            }
            try
            {
                JsonDocument document;
                try
                {
                    document = JsonDocument.Parse(json);
                }
                catch (System.Text.Json.JsonException)
                {
                    // The game's serializer writes NaN and ±Infinity floats as bare literals, which Python's json (the
                    // corpus consumers) accepts; parse with them read as 0. The decoded bytes stay the original ones.
                    document = JsonDocument.Parse(WithoutNonFiniteLiterals(json));
                }
                using var parsed = document;
                var root = parsed.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    return new Payload(Kind.OtherJson, json, encoding, 0, 0, null);
                if (!root.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String || type.GetString() != DialogTreeType)
                    return new Payload(Kind.OtherJson, json, encoding, 0, 0, null);
                return new Payload(Kind.DialogTree, json, encoding, Count(root, "nodes"), Count(root, "connections"), null);
            }
            catch (System.Text.Json.JsonException e)
            {
                return new Payload(Kind.Unresolved, null, encoding, 0, 0, e.Message);
            }

            static int Count(JsonElement root, string name) => !root.TryGetProperty(name, out var value) ? 0 : value.ValueKind switch
            {
                JsonValueKind.Array => value.GetArrayLength(),
                JsonValueKind.Object => value.EnumerateObject().Count(),
                _ => 0,
            };
        }

        /// <summary>
        /// A copy of <paramref name="json"/> in which the bare NaN, Infinity and -Infinity literals outside strings are
        /// replaced by a 0 padded with spaces (the same length, so error positions still match).
        /// </summary>
        internal static byte[] WithoutNonFiniteLiterals(byte[] json)
        {
            var copy = (byte[])json.Clone();
            var inString = false;
            for (var i = 0; i < copy.Length; i++)
            {
                var c = copy[i];
                if (inString)
                {
                    if (c == (byte)'\\')
                        i++;
                    else if (c == (byte)'"')
                        inString = false;
                    continue;
                }
                if (c == (byte)'"')
                {
                    inString = true;
                    continue;
                }
                var start = i;
                var at = c == (byte)'-' ? i + 1 : i;
                var length = Matches(copy, at, "Infinity"u8) ? 8 : Matches(copy, at, "NaN"u8) ? 3 : 0;
                if (length == 0)
                    continue;
                var end = at + length;
                copy[start] = (byte)'0';
                for (var j = start + 1; j < end; j++)
                    copy[j] = (byte)' ';
                i = end - 1;
            }
            return copy;

            static bool Matches(byte[] data, int at, ReadOnlySpan<byte> literal) =>
                at + literal.Length <= data.Length && data.AsSpan(at, literal.Length).SequenceEqual(literal);
        }

        /// <summary>Counts of one export range, merged into the step summary.</summary>
        internal sealed class Counts
        {
            public int TextAssets { get; set; }
            public int DialogueGraphs { get; set; }
            public int GbkPayloads { get; set; }
            public int OtherJson { get; set; }
            public int NotJson { get; set; }
            public int Unresolved { get; set; }
            public int InitAssets { get; set; }
            public int MissingOutputs { get; set; }

            public void Add(Counts other)
            {
                TextAssets += other.TextAssets;
                DialogueGraphs += other.DialogueGraphs;
                GbkPayloads += other.GbkPayloads;
                OtherJson += other.OtherJson;
                NotJson += other.NotJson;
                Unresolved += other.Unresolved;
                InitAssets += other.InitAssets;
                MissingOutputs += other.MissingOutputs;
            }
        }

        /// <summary>
        /// Decodes the TextAssets one filtered export range wrote (listed by its export manifest) into
        /// <paramref name="storyDir"/>: graphs to decoded-dialogue/&lt;chunk&gt;/, GBK JSON to decoded-text/&lt;chunk&gt;/, and
        /// the range's index rows and counts to ranges/&lt;chunk&gt;/&lt;range&gt;.json (written last; its presence marks the
        /// range done). With <paramref name="rawDir"/> the TextAsset bytes are kept there and named in the rows. Other JSON
        /// of the InitBundle layer is written to init-assets/&lt;name&gt;.json and listed as the range's init assets.
        /// </summary>
        internal static Counts DecodeRange(string exportDir, string manifest, string storyDir, string sourceLayer, string chunkKey, string rangeName, string? rawDir, object sync)
        {
            var counts = new Counts();
            var rows = new List<JObject>();
            var unresolved = new List<JObject>();
            var initAssets = new List<JObject>();
            var keepOtherJson = sourceLayer == InitBundleLayer;
            var chunkFolder = chunkKey.Replace('\\', '/');
            foreach (var line in File.ReadLines(manifest))
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                var row = JObject.Parse(line);
                if ((string?)row["kind"] != "output" || (string?)row["type"] != "TextAsset" || (string?)row["output"] is not { Length: > 0 } relative)
                    continue;
                var source = Path.Combine(exportDir, relative);
                if (!File.Exists(source))
                {
                    counts.MissingOutputs++;
                    continue;
                }
                counts.TextAssets++;
                var script = File.ReadAllBytes(source);
                var payload = Classify(script);
                var name = (string?)row["name"] ?? Path.GetFileNameWithoutExtension(relative);
                var identity = new JObject
                {
                    ["serialized_file"] = row["serializedFile"],
                    ["path_id"] = row["pathId"],
                    ["source_offset"] = row["sourceOffset"],
                };
                string? rawPath = null;
                if (rawDir != null && payload.Kind != Kind.NotJson)
                {
                    rawPath = Path.Combine(rawDir, chunkFolder, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(rawPath)!);
                    File.Copy(source, rawPath, overwrite: true);
                }
                switch (payload.Kind)
                {
                    case Kind.NotJson:
                        counts.NotJson++;
                        continue;
                    case Kind.Unresolved:
                        counts.Unresolved++;
                        unresolved.Add(new JObject(identity) { ["chunk"] = chunkFolder, ["raw"] = rawPath == null ? null : Path.GetRelativePath(storyDir, rawPath).Replace('\\', '/'),["asset_name"] = name, ["script_sha256"] = Sha256(script), ["error"] = payload.Error });
                        continue;
                }
                if (payload.Encoding == "gbk")
                {
                    counts.GbkPayloads++;
                    WriteUnique(storyDir, TextFolder, chunkFolder, name, row, payload.Json!, sync);
                }
                if (payload.Kind == Kind.OtherJson)
                {
                    counts.OtherJson++;
                    if (keepOtherJson)
                    {
                        counts.InitAssets++;
                        var written = WriteUnique(storyDir, InitAssetsFolder, "", name, row, payload.Json!, sync);
                        initAssets.Add(new JObject(identity) { ["chunk"] = chunkFolder, ["asset_name"] = name, ["output"] = written,
                            ["script_sha256"] = Sha256(script), ["script_encoding"] = payload.Encoding ?? "utf-8" });
                    }
                    continue;
                }
                counts.DialogueGraphs++;
                var graph = WriteUnique(storyDir, DialogueFolder, chunkFolder, name, row, payload.Json!, sync);
                var record = new JObject
                {
                    ["source_layer"] = sourceLayer,
                    ["chunk"] = chunkFolder,
                    ["asset_name"] = name,
                    ["graph"] = graph,
                    ["graph_sha256"] = Sha256(payload.Json!),
                    ["graph_bytes"] = payload.Json!.Length,
                    ["declared_type"] = DialogTreeType,
                    ["node_count"] = payload.Nodes,
                    ["connection_count"] = payload.Connections,
                    ["script_sha256"] = Sha256(script),
                    ["script_encoding"] = payload.Encoding ?? "utf-8",
                };
                record.Merge(identity);
                if (rawPath != null)
                    record["raw"] = Path.GetRelativePath(storyDir, rawPath).Replace('\\', '/');
                rows.Add(record);
            }
            var rangeFile = Path.Combine(storyDir, RangesFolder, chunkFolder, rangeName + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(rangeFile)!);
            var temporary = rangeFile + ".tmp";
            File.WriteAllText(temporary, JsonConvert.SerializeObject(new { counts, rows, unresolved, initAssets }, Formatting.None));
            File.Move(temporary, rangeFile, overwrite: true);
            return counts;
        }

        /// <summary>
        /// Writes a decoded payload as &lt;folder&gt;/&lt;chunk&gt;/&lt;name&gt;.json. Another asset with the same name and different
        /// bytes gets the path id appended, so no output overwrites another. Returns the path relative to the story folder.
        /// </summary>
        private static string WriteUnique(string storyDir, string folder, string chunkFolder, string name, JObject row, byte[] json, object sync)
        {
            var safe = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            if (safe.Length == 0)
                safe = "_";
            var directory = Path.Combine(storyDir, folder, chunkFolder);
            lock (sync)
            {
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, safe + ".json");
                if (File.Exists(path) && !File.ReadAllBytes(path).AsSpan().SequenceEqual(json))
                    path = Path.Combine(directory, $"{safe}_{(long?)row["pathId"] ?? 0}.json");
                File.WriteAllBytes(path, json);
                return Path.GetRelativePath(storyDir, path).Replace('\\', '/');
            }
        }

        /// <summary>Merges every finished range into dialogue-graphs.jsonl (ordered by graph path) and dialogue-summary.json.</summary>
        internal static Counts WriteIndex(string storyDir, string sourceLayer, IReadOnlyCollection<string> missingRanges)
        {
            var total = new Counts();
            var rows = new List<JObject>();
            var unresolved = new List<JToken>();
            var initAssets = new List<JToken>();
            var rangesDir = Path.Combine(storyDir, RangesFolder);
            if (Directory.Exists(rangesDir))
                foreach (var file in Directory.EnumerateFiles(rangesDir, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                {
                    var range = JObject.Parse(File.ReadAllText(file));
                    total.Add(range["counts"]!.ToObject<Counts>()!);
                    rows.AddRange(range["rows"]!.Children<JObject>());
                    unresolved.AddRange(range["unresolved"]!.Children());
                    if (range["initAssets"] is JArray init)
                        initAssets.AddRange(init.Children());
                }
            using (var writer = new StreamWriter(Path.Combine(storyDir, IndexFile), false, new UTF8Encoding(false)))
                foreach (var row in rows.OrderBy(r => (string?)r["graph"], StringComparer.Ordinal))
                    writer.Write(row.ToString(Formatting.None) + "\n");
            var summary = new JObject
            {
                ["schema_version"] = 1,
                ["source_layer"] = sourceLayer,
                ["complete"] = missingRanges.Count == 0,
                ["counts"] = JObject.FromObject(total),
                ["unresolved_payloads"] = new JArray(unresolved),
                ["init_assets"] = new JArray(initAssets.OrderBy(a => (string?)a["output"], StringComparer.Ordinal)),
                ["missing_ranges"] = new JArray(missingRanges.Order(StringComparer.Ordinal)),
                ["limits"] = new JArray(
                    "Dialogue output requires the exact declared Beyond.Gameplay.DialogTree type.",
                    "Registry identity, node ownership, reachability and trigger availability remain separate proof obligations.",
                    "An incomplete summary (missing ranges) is provisional."),
            };
            File.WriteAllText(Path.Combine(storyDir, SummaryFile), summary.ToString(Formatting.Indented));
            return total;
        }

        private static string Sha256(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    }
}

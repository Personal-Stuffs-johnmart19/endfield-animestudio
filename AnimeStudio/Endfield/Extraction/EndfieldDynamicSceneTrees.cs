#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.Endfield
{
    /// <summary>
    /// Tree placements of the DynamicStreaming scene chunks (VFS block DynamicStreaming, <c>Scene/&lt;map&gt;/fb_main_*.bytes</c>
    /// and <c>FBStreamArea.bytes</c>). These FlatBuffers have a schema compiled into the native engine, so no names come
    /// with them; the layout below follows the native readers (DynamicSceneFbDataLoader, FBDynamicSceneChunkData,
    /// TreeRootComp, ResourceGroupWithStateDesc, Model.Trans, GameSceneAreaDealer._BuildMapping) and is checked on every
    /// buffer:
    /// <list type="bullet">
    /// <item>A main chunk's root table has its format version in slot 0 (100), its grids in slot 3 (tables) and its tree
    /// type strings in slot 4. A grid's slot 0 is its unique id; slot 48 (inline remaps) must be empty.</item>
    /// <item>Grid slot 33 holds 84-byte root records (21 ints): kind (19 = tree root), state, ..., component grid, first
    /// component and component count, then two 6-int area groups.</item>
    /// <item>Grid slot 5 holds 16-byte component joins (invalid, kind, grid, ordinal): kind 19 is the hit component (slot 21,
    /// its hit type), 32 the tree (slot 34, 16 bytes, its type index into the chunk's strings) and 30 the resource group
    /// (slot 32, 132 bytes: invalid, kind 10, description grid, first and count).</item>
    /// <item>Grid slot 12 holds 88-byte resource descriptions (22 ints): invalid, kind (5 = Unity model), model grid, model
    /// ordinal, model count, ..., two state words, level number, dimension word, two 6-int area groups. Grid slot 7 holds
    /// 104-byte models whose position is three binary32 values at offset 16.</item>
    /// <item>An area group is (invalid, kind 49, grid, start, count, total) over the int vector in grid slot 3.</item>
    /// <item><c>FBStreamArea.bytes</c> slot 1 lists the root-visible areas.</item>
    /// </list>
    /// Every tree root is written with its raw values; which ones a server treats as default-visible or placed in an
    /// original scene is the reader's decision.
    /// </summary>
    public static partial class EndfieldDynamicSceneTrees
    {
        public const string OutputFile = "trees.jsonl";
        public const string SummaryFile = "summary.json";
        public const int ChunkVersion = 100;
        private const string InteractiveStateFormat = "animestudio-endfield-dynamic-interactive-states-v1";
        private const string MissionControlFormat = "animestudio-endfield-dynamic-mission-control-v1";

        private static readonly Regex Source = new(@"(?:^|/)Scene/(?<map>[^/]+)/(?<name>fb_main_[0-9]+_[0-9]+_[0-9]+|FBStreamArea)\.bytes$",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        public sealed class Summary
        {
            public int Maps { get; set; }
            public int Chunks { get; set; }
            public int Trees { get; set; }
            public int InteractiveStates { get; set; }
            public int MissionControls { get; set; }
            public List<(string Map, string Error)> Failures { get; } = new();
        }

        public sealed record AreaGroups(int[] First, int[] Second);

        public sealed record ModelDescription(int Invalid, int ModelCount, int[] State, int LevelNum, int Dimension, AreaGroups Areas,
            uint[]? PositionBits);

        public sealed record TreeRoot(string Map, string Chunk, uint Grid, int Ordinal, int State, AreaGroups Areas, int? HitType,
            uint? TreeGrid, int? TreeOrdinal, string? TypeId, int? ResourceKind, IReadOnlyList<ModelDescription> Models);

        public static bool HasCompleteOutput(string outputRoot)
        {
            if (!File.Exists(Path.Combine(outputRoot, OutputFile)) || !File.Exists(Path.Combine(outputRoot, InteractiveStateFile)) ||
                !File.Exists(Path.Combine(outputRoot, MissionControlFile)))
                return false;
            try
            {
                var summary = JObject.Parse(File.ReadAllText(Path.Combine(outputRoot, SummaryFile)));
                return summary["interactive_state_format"] is JValue { Value: string format } && format == InteractiveStateFormat &&
                    summary["mission_control_format"] is JValue { Value: string missionFormat } && missionFormat == MissionControlFormat &&
                    summary["chunk_version"] is JValue { Value: long version } && version == ChunkVersion &&
                    summary["failures"] is JValue { Value: long failures } && failures == 0;
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>Writes tree placements, scene controls and coverage under <paramref name="outputRoot"/>.</summary>
        public static Summary DecodeTree(EndfieldFileTree input, string outputRoot, Action<int, int>? progress = null)
        {
            var maps = new SortedDictionary<string, SortedDictionary<string, string>>(StringComparer.Ordinal);
            foreach (var relative in input.Files)
            {
                var match = Source.Match(relative.Replace('\\', '/'));
                if (!match.Success)
                    continue;
                var files = maps.TryGetValue(match.Groups["map"].Value, out var found) ? found
                    : maps[match.Groups["map"].Value] = new SortedDictionary<string, string>(StringComparer.Ordinal);
                files[match.Groups["name"].Value] = relative;
            }
            Directory.CreateDirectory(outputRoot);
            var summary = new Summary();
            var areas = new SortedDictionary<string, object>(StringComparer.Ordinal);
            var temp = Path.Combine(outputRoot, OutputFile + ".tmp");
            var interactiveTemp = Path.Combine(outputRoot, InteractiveStateFile + ".tmp");
            var missionTemp = Path.Combine(outputRoot, MissionControlFile + ".tmp");
            using (var writer = new StreamWriter(temp, false, new UTF8Encoding(false)) { NewLine = "\n" })
            using (var interactiveWriter = new StreamWriter(interactiveTemp, false, new UTF8Encoding(false)) { NewLine = "\n" })
            using (var missionWriter = new StreamWriter(missionTemp, false, new UTF8Encoding(false)) { NewLine = "\n" })
            {
                var done = 0;
                foreach (var (map, files) in maps)
                {
                    progress?.Invoke(done++, maps.Count);
                    try
                    {
                        // A map may have no main chunks (nothing dynamic) or no stream area file (no area visibility).
                        var areaPath = files.GetValueOrDefault("FBStreamArea");
                        var chunks = files.Where(pair => pair.Key != "FBStreamArea").ToDictionary(pair => pair.Value, pair => input.Read(pair.Value), StringComparer.Ordinal);
                        var rootVisible = areaPath == null ? null : RootVisible(input.Read(areaPath));
                        var grids = ReadGrids(chunks);
                        var trees = DecodeTrees(map, grids);
                        foreach (var tree in trees)
                            writer.WriteLine(JsonConvert.SerializeObject(Row(tree)));
                        summary.Maps++;
                        summary.Chunks += chunks.Count;
                        summary.Trees += trees.Count;
                        var hashes = HashChunks(chunks);
                        var mapCoverage = new JObject
                        {
                            ["area"] = areaPath,
                            ["chunks"] = chunks.Count,
                            ["trees"] = trees.Count,
                            ["root_visible"] = rootVisible == null ? JValue.CreateNull() : JArray.FromObject(rootVisible),
                        };
                        areas[map] = mapCoverage;
                        try
                        {
                            var states = DecodeInteractiveStates(map, grids, hashes);
                            foreach (var state in states)
                                interactiveWriter.WriteLine(JsonConvert.SerializeObject(InteractiveRow(state)));
                            summary.InteractiveStates += states.Count;
                            mapCoverage.Add("interactive_states", states.Count);
                            mapCoverage.Add("interactive_state_chunks", ChunkCoverage(chunks, hashes, states.Select(state => state.Chunk)));
                        }
                        catch (Exception e) when (e is InvalidDataException or ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException)
                        {
                            summary.Failures.Add((map, $"Interactive states: {e.Message}"));
                            mapCoverage.Add("interactive_state_error", e.Message);
                        }
                        try
                        {
                            var controls = DecodeMissionControls(map, grids, hashes);
                            foreach (var control in controls)
                                missionWriter.WriteLine(JsonConvert.SerializeObject(MissionControlRow(control)));
                            summary.MissionControls += controls.Count;
                            mapCoverage.Add("mission_controls", controls.Count);
                            mapCoverage.Add("mission_control_chunks", ChunkCoverage(chunks, hashes, controls.Select(control => control.Chunk)));
                        }
                        catch (Exception e) when (e is InvalidDataException or ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException)
                        {
                            summary.Failures.Add((map, $"Mission control: {e.Message}"));
                            mapCoverage.Add("mission_control_error", e.Message);
                        }
                    }
                    catch (Exception e) when (e is InvalidDataException or ArgumentOutOfRangeException or IndexOutOfRangeException)
                    {
                        summary.Failures.Add((map, e.Message));
                        areas[map] = new { error = e.Message };
                    }
                }
                progress?.Invoke(maps.Count, maps.Count);
            }
            var summaryPath = Path.Combine(outputRoot, SummaryFile);
            // Invalidate the previous receipt before replacing any of its files.
            File.Delete(summaryPath);
            File.Move(temp, Path.Combine(outputRoot, OutputFile), true);
            File.Move(interactiveTemp, Path.Combine(outputRoot, InteractiveStateFile), true);
            File.Move(missionTemp, Path.Combine(outputRoot, MissionControlFile), true);
            EndfieldDecompileTask.WriteAtomic(summaryPath, JsonConvert.SerializeObject(new
            {
                format = "animestudio-endfield-dynamic-trees-v1",
                interactive_state_format = InteractiveStateFormat,
                mission_control_format = MissionControlFormat,
                chunk_version = ChunkVersion,
                maps = summary.Maps,
                chunks = summary.Chunks,
                trees = summary.Trees,
                interactive_states = summary.InteractiveStates,
                mission_controls = summary.MissionControls,
                failures = summary.Failures.Count,
                per_map = areas,
            }, Formatting.Indented).ReplaceLineEndings("\n") + "\n");
            return summary;
        }

        private static JArray ChunkCoverage(IReadOnlyDictionary<string, byte[]> chunks, IReadOnlyDictionary<string, string> hashes,
            IEnumerable<string> records)
        {
            var counts = records.GroupBy(chunk => chunk, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
            return JArray.FromObject(chunks.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => new
            {
                chunk = pair.Key,
                source_sha256 = hashes[pair.Key],
                bytes = pair.Value.Length,
                records = counts.GetValueOrDefault(pair.Key),
            }));
        }

        private static object Row(TreeRoot tree) => new
        {
            map = tree.Map,
            chunk = tree.Chunk,
            grid = tree.Grid,
            ordinal = tree.Ordinal,
            state = tree.State,
            areas = new[] { tree.Areas.First, tree.Areas.Second },
            hit_type = tree.HitType,
            tree_grid = tree.TreeGrid,
            tree_ordinal = tree.TreeOrdinal,
            type_id = tree.TypeId,
            resource_kind = tree.ResourceKind,
            models = tree.Models.Select(model => new
            {
                invalid = model.Invalid,
                model_count = model.ModelCount,
                state = model.State,
                level_num = model.LevelNum,
                dimension = model.Dimension,
                areas = new[] { model.Areas.First, model.Areas.Second },
                position_bits = model.PositionBits,
                position = model.PositionBits?.Select(BitConverter.UInt32BitsToSingle).ToArray(),
            }),
        };

        /// <summary>The root-visible areas of an FBStreamArea buffer (slot 1, an int vector).</summary>
        public static int[] RootVisible(byte[] data)
        {
            var (count, start) = Vector(data, UInt(data, 0), 1);
            return Enumerable.Range(0, count).Select(i => Int(data, start + 4 * i)).ToArray();
        }

        /// <summary>The tree roots of one map, from its main chunks (path to bytes), ordered by grid and ordinal.</summary>
        public static List<TreeRoot> Decode(string map, IReadOnlyDictionary<string, byte[]> chunks) =>
            DecodeTrees(map, ReadGrids(chunks));

        private sealed record SceneGrid(string Path, byte[] Data, int Chunk, int Table);

        private static SortedDictionary<uint, SceneGrid> ReadGrids(IReadOnlyDictionary<string, byte[]> chunks)
        {
            var grids = new SortedDictionary<uint, SceneGrid>();
            foreach (var (path, data) in chunks.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                var root = UInt(data, 0);
                var version = Scalar(data, root, 0);
                if (version != ChunkVersion)
                    throw new InvalidDataException($"{path}: chunk version {version?.ToString() ?? "absent"}, expected {ChunkVersion}.");
                var (count, start) = FixedVector(data, root, 3, 4);
                for (var item = start; item < start + 4 * count; item += 4)
                {
                    var grid = item + UInt(data, item);
                    var id = (uint)(Scalar(data, grid, 0) ?? 0);
                    if (grids.ContainsKey(id))
                        throw new InvalidDataException($"{path}: grid {id} is in more than one chunk.");
                    if (Vector(data, grid, 48).Count != 0)
                        throw new InvalidDataException($"{path}: grid {id} has an inline remap.");
                    grids[id] = new SceneGrid(path, data, root, grid);
                }
            }
            return grids;
        }

        private static List<TreeRoot> DecodeTrees(string map, SortedDictionary<uint, SceneGrid> grids)
        {
            int[] Record(uint gridId, int slot, int stride, int index, int words)
            {
                if (!grids.TryGetValue(gridId, out var grid))
                    throw new InvalidDataException($"Grid {gridId} is not in the map.");
                var (count, start) = Vector(grid.Data, grid.Table, slot);
                if (index < 0 || index >= count)
                    throw new InvalidDataException($"Index {index} outside grid {gridId} slot {slot} ({count} records).");
                var at = start + index * stride;
                return Enumerable.Range(0, words).Select(i => Int(grid.Data, at + 4 * i)).ToArray();
            }

            int[] Area(int[] group)
            {
                var (invalid, kind, gridId, start, count, total) = (group[0], group[1], group[2], group[3], group[4], group[5]);
                if (count == 0)
                    return Array.Empty<int>();
                if (invalid != 0 || kind != 49 || start < 0 || start + count > total)
                    throw new InvalidDataException($"Unrecognized area group ({string.Join(", ", group)}).");
                return Enumerable.Range(start, count).Select(i => Record((uint)gridId, 3, 4, i, 1)[0]).ToArray();
            }

            AreaGroups Areas(int[] words, int offset) => new(Area(words[offset..(offset + 6)]), Area(words[(offset + 6)..(offset + 12)]));

            var trees = new List<TreeRoot>();
            foreach (var (gridId, grid) in grids)
            {
                var (roots, _) = Vector(grid.Data, grid.Table, 33);
                for (var ordinal = 0; ordinal < roots; ordinal++)
                {
                    var root = Record(gridId, 33, 84, ordinal, 21);
                    if (root[0] != 19)
                        continue;
                    var parts = new Dictionary<int, (uint Grid, int Ordinal)>();
                    for (var i = root[5]; i < root[5] + root[6]; i++)
                    {
                        var join = Record((uint)root[4], 5, 16, i, 4);
                        if (join[0] != 0 || !parts.TryAdd(join[1], ((uint)join[2], join[3])))
                            throw new InvalidDataException($"Invalid component join for tree root {gridId}/{ordinal}.");
                    }
                    int? hitType = parts.TryGetValue(19, out var hit) ? Record(hit.Grid, 21, 4, hit.Ordinal, 1)[0] : null;
                    uint? treeGrid = null;
                    int? treeOrdinal = null;
                    string? typeId = null;
                    if (parts.TryGetValue(32, out var tree))
                    {
                        (treeGrid, treeOrdinal) = (tree.Grid, tree.Ordinal);
                        var tid = Record(tree.Grid, 34, 16, tree.Ordinal, 1)[0];
                        var owner = grids[tree.Grid];
                        var (strings, start) = Vector(owner.Data, owner.Chunk, 4);
                        if (tid < 0 || tid >= strings)
                            throw new InvalidDataException($"Tree type index {tid} outside {strings} strings for tree root {gridId}/{ordinal}.");
                        var item = start + 4 * tid;
                        var text = item + UInt(owner.Data, item);
                        typeId = Encoding.UTF8.GetString(owner.Data, text + 4, UInt(owner.Data, text));
                    }
                    int? resourceKind = null;
                    var models = new List<ModelDescription>();
                    if (parts.TryGetValue(30, out var resource))
                    {
                        var group = Record(resource.Grid, 32, 132, resource.Ordinal, 6);
                        if (group[0] != 0)
                            throw new InvalidDataException($"Invalid resource group for tree root {gridId}/{ordinal}.");
                        resourceKind = group[1];
                        for (var i = group[3]; i < group[3] + group[4]; i++)
                        {
                            var desc = Record((uint)group[2], 12, 88, i, 22);
                            if (desc[1] != 5)
                                continue;
                            uint[]? position = null;
                            if (desc[0] == 0)
                            {
                                var model = Record((uint)desc[2], 7, 104, desc[3], 7);
                                position = new[] { (uint)model[4], (uint)model[5], (uint)model[6] };
                            }
                            models.Add(new ModelDescription(desc[0], desc[4], new[] { desc[6], desc[7] }, desc[8], desc[9], Areas(desc, 10), position));
                        }
                    }
                    trees.Add(new TreeRoot(map, grid.Path, gridId, ordinal, root[1], Areas(root, 9), hitType, treeGrid, treeOrdinal, typeId,
                        resourceKind, models));
                }
            }
            return trees;
        }

        private static int Int(byte[] data, int offset) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset, 4));

        private static int UInt(byte[] data, int offset)
        {
            var value = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset, 4));
            if (value > int.MaxValue)
                throw new InvalidDataException($"Offset {value} at {offset} is out of range.");
            return (int)value;
        }

        /// <summary>The absolute position of a table field (0 when absent).</summary>
        private static int Field(byte[] data, int table, int slot)
        {
            var vtable = table - Int(data, table);
            var length = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(vtable, 2));
            var entry = 4 + 2 * slot;
            if (entry >= length)
                return 0;
            var relative = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(vtable + entry, 2));
            return relative == 0 ? 0 : table + relative;
        }

        private static int? Scalar(byte[] data, int table, int slot)
        {
            var field = Field(data, table, slot);
            return field == 0 ? null : Int(data, field);
        }

        /// <summary>A vector field: its length and the position of its first element ((0, 0) when absent).</summary>
        private static (int Count, int Start) Vector(byte[] data, int table, int slot)
        {
            var field = Field(data, table, slot);
            if (field == 0)
                return (0, 0);
            var start = field + UInt(data, field);
            return (UInt(data, start), start + 4);
        }
    }
}

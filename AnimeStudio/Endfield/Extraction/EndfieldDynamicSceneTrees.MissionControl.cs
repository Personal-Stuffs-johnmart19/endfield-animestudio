#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AnimeStudio.Endfield
{
    public static partial class EndfieldDynamicSceneTrees
    {
        public const string MissionControlFile = "mission-control.jsonl";

        private const int MissionControlSlot = 27;
        private const int MissionControlSize = 32;
        private const int MissionControlKind = 25;
        private const int MissionConditionSlot = 16;
        private const int MissionConditionSize = 16;
        private const int MissionConditionKind = 14;

        public sealed record MissionControlCondition(string Chunk, string SourceSha256, uint Grid, int Ordinal, int IdIndex,
            string Id, int IsQuest, int State, int IsSame);

        public sealed record MissionControl(string Map, string Chunk, string SourceSha256, uint Grid, int Ordinal,
            int CompareType, int ToBeTrue, IReadOnlyList<MissionControlCondition> Conditions, IReadOnlyList<InteractiveStateReference> References);

        /// <summary>The version 100 mission control components and their authored scene-root references.</summary>
        public static List<MissionControl> DecodeMissionControls(string map, IReadOnlyDictionary<string, byte[]> chunks) =>
            DecodeMissionControls(map, ReadGrids(chunks), HashChunks(chunks));

        private static List<MissionControl> DecodeMissionControls(string map, SortedDictionary<uint, SceneGrid> grids,
            IReadOnlyDictionary<string, string> hashes)
        {
            var references = new Dictionary<(uint Grid, int Ordinal), List<InteractiveStateReference>>();
            var controls = new List<MissionControl>();
            foreach (var (gridId, grid) in grids)
            {
                var vector = FixedVector(grid.Data, grid.Table, MissionControlSlot, MissionControlSize);
                for (var ordinal = 0; ordinal < vector.Count; ordinal++)
                {
                    // FBDynamicSceneMissionControlComp starts with an inline FBDynamicSceneDataGroup (PC 1.7.2).
                    var at = vector.Start + ordinal * MissionControlSize;
                    var conditions = ReadMissionConditions(grid, at, grids, hashes);
                    var rootReferences = new List<InteractiveStateReference>();
                    references.Add((gridId, ordinal), rootReferences);
                    controls.Add(new MissionControl(map, grid.Path, hashes[grid.Path], gridId, ordinal,
                        Int(grid.Data, at + 24), Int(grid.Data, at + 28), conditions, rootReferences));
                }
            }

            AttachControlRoots(grids, hashes, MissionControlKind, "mission control", references);
            return controls;
        }

        private static MissionControlCondition[] ReadMissionConditions(SceneGrid grid, int at,
            SortedDictionary<uint, SceneGrid> grids, IReadOnlyDictionary<string, string> hashes)
        {
            var first = Int(grid.Data, at + 12);
            var count = Int(grid.Data, at + 16);
            var total = Int(grid.Data, at + 20);
            if (count == 0)
                return Array.Empty<MissionControlCondition>();
            if (Int(grid.Data, at) != 0 || Int(grid.Data, at + 4) != MissionConditionKind || first < 0 || count < 0 ||
                first > total || count > total - first)
                throw new InvalidDataException($"{grid.Path}: invalid mission condition group at {at}.");

            var conditionGridId = (uint)Int(grid.Data, at + 8);
            if (!grids.TryGetValue(conditionGridId, out var conditionGrid))
                throw new InvalidDataException($"{grid.Path}: mission condition group references missing grid {conditionGridId}.");
            var vector = FixedVector(conditionGrid.Data, conditionGrid.Table, MissionConditionSlot, MissionConditionSize);
            if (first > vector.Count || count > vector.Count - first)
                throw new InvalidDataException($"{grid.Path}: invalid mission condition range {conditionGridId}/{first}+{count}.");

            var conditions = new MissionControlCondition[count];
            var source = conditionGrid.Path;
            var sourceHash = hashes[source];
            for (var offset = 0; offset < count; offset++)
            {
                var ordinal = first + offset;
                var condition = vector.Start + ordinal * MissionConditionSize;
                var data = conditionGrid.Data;
                var idIndex = Int(data, condition);
                // DynamicSceneMissionControlSystem resolves this ID against the condition's own chunk.
                var id = ChunkString(conditionGrid, idIndex);
                if (string.IsNullOrEmpty(id))
                    throw new InvalidDataException($"{source}: mission condition {conditionGridId}/{ordinal} has invalid ID index {idIndex}.");
                conditions[offset] = new MissionControlCondition(source, sourceHash, conditionGridId, ordinal, idIndex, id,
                    Int(data, condition + 4), Int(data, condition + 8), Int(data, condition + 12));
            }
            return conditions;
        }

        private static object MissionControlRow(MissionControl control) => new
        {
            map = control.Map,
            chunk = control.Chunk,
            source_sha256 = control.SourceSha256,
            grid = control.Grid,
            ordinal = control.Ordinal,
            compare_type = control.CompareType,
            to_be_true = control.ToBeTrue,
            conditions = control.Conditions.Select(condition => new
            {
                chunk = condition.Chunk,
                source_sha256 = condition.SourceSha256,
                grid = condition.Grid,
                ordinal = condition.Ordinal,
                id_index = condition.IdIndex,
                id = condition.Id,
                is_quest = condition.IsQuest,
                state = condition.State,
                is_same = condition.IsSame,
            }),
            references = control.References.Select(ControlRootRow),
        };
    }
}

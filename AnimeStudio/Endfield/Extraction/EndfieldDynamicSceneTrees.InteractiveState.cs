#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace AnimeStudio.Endfield
{
    public static partial class EndfieldDynamicSceneTrees
    {
        public const string InteractiveStateFile = "interactive-state.jsonl";

        private const int InteractiveStateSlot = 25;
        private const int InteractiveStateSize = 32;
        private const int InteractiveStateKind = 23;
        private const int IdentityKind = 15;

        public sealed record InteractiveStateReference(string Chunk, uint Grid, int Ordinal, int Kind)
        {
            public string SourceSha256 { get; init; } = "";
            public ulong? UniqueId { get; init; }
            public ulong? OverrideId { get; init; }
        }

        public sealed record InteractiveState(string Map, string Chunk, uint Grid, int Ordinal, ulong WatchedId, bool ControlLoad,
            int StateGetter, int CompareOperator, int CompareTarget, int PropertyKeyIndex, string? PropertyKey,
            IReadOnlyList<InteractiveStateReference> References)
        {
            public string SourceSha256 { get; init; } = "";
        }

        /// <summary>The native version 100 interactive state components in one map's main chunks, ordered by grid and ordinal.</summary>
        public static List<InteractiveState> DecodeInteractiveStates(string map, IReadOnlyDictionary<string, byte[]> chunks) =>
            DecodeInteractiveStates(map, ReadGrids(chunks), HashChunks(chunks));

        private static Dictionary<string, string> HashChunks(IReadOnlyDictionary<string, byte[]> chunks) =>
            chunks.ToDictionary(pair => pair.Key, pair => Convert.ToHexString(SHA256.HashData(pair.Value)), StringComparer.Ordinal);

        private static List<InteractiveState> DecodeInteractiveStates(string map, SortedDictionary<uint, SceneGrid> grids,
            IReadOnlyDictionary<string, string> hashes)
        {
            var references = new Dictionary<(uint Grid, int Ordinal), List<InteractiveStateReference>>();
            var states = new List<InteractiveState>();
            foreach (var (gridId, grid) in grids)
            {
                var stateVector = FixedVector(grid.Data, grid.Table, InteractiveStateSlot, InteractiveStateSize);
                for (var ordinal = 0; ordinal < stateVector.Count; ordinal++)
                {
                    // FBDynamicSceneInteractiveStateComp getters and struct builder (PC 1.7.2, methods 99128–99134).
                    var record = grid.Data.AsSpan(stateVector.Start + ordinal * InteractiveStateSize, InteractiveStateSize);
                    if (record[8] > 1)
                        throw new InvalidDataException($"{grid.Path}: invalid ControlLoad at grid {gridId}/{ordinal}.");
                    var keyIndex = BinaryPrimitives.ReadInt32LittleEndian(record[24..]);
                    var rootReferences = new List<InteractiveStateReference>();
                    references.Add((gridId, ordinal), rootReferences);
                    states.Add(new InteractiveState(map, grid.Path, gridId, ordinal, BinaryPrimitives.ReadUInt64LittleEndian(record),
                        record[8] != 0, BinaryPrimitives.ReadInt32LittleEndian(record[12..]), BinaryPrimitives.ReadInt32LittleEndian(record[16..]),
                        BinaryPrimitives.ReadInt32LittleEndian(record[20..]), keyIndex, ChunkString(grid, keyIndex), rootReferences)
                    {
                        SourceSha256 = hashes[grid.Path],
                    });
                }
            }

            AttachControlRoots(grids, hashes, InteractiveStateKind, "interactive state", references);
            return states;
        }

        // FBDynamicSceneRootComp.Comps refers to DataIndex records, which may designate another grid.
        private static void AttachControlRoots(SortedDictionary<uint, SceneGrid> grids, IReadOnlyDictionary<string, string> hashes,
            int componentKind, string componentName, Dictionary<(uint Grid, int Ordinal), List<InteractiveStateReference>> references)
        {
            foreach (var (gridId, grid) in grids)
            {
                var roots = FixedVector(grid.Data, grid.Table, 33, 84);
                for (var ordinal = 0; ordinal < roots.Count; ordinal++)
                {
                    var root = roots.Start + ordinal * 84;
                    var first = Int(grid.Data, root + 20);
                    var count = Int(grid.Data, root + 24);
                    if (count == 0)
                        continue;
                    var joinGridId = (uint)Int(grid.Data, root + 16);
                    if (!grids.TryGetValue(joinGridId, out var joinGrid))
                        throw new InvalidDataException($"{grid.Path}: root {gridId}/{ordinal} references missing grid {joinGridId}.");
                    var joins = FixedVector(joinGrid.Data, joinGrid.Table, 5, 16);
                    if (first < 0 || count < 0 || first > joins.Count || count > joins.Count - first)
                        throw new InvalidDataException($"{grid.Path}: root {gridId}/{ordinal} has invalid component bounds.");

                    List<List<InteractiveStateReference>>? watched = null;
                    (uint Grid, int Ordinal)? identity = null;
                    for (var index = first; index < first + count; index++)
                    {
                        var at = joins.Start + index * 16;
                        if (Int(joinGrid.Data, at) != 0)
                            continue;
                        var kind = Int(joinGrid.Data, at + 4);
                        var address = ((uint)Int(joinGrid.Data, at + 8), Int(joinGrid.Data, at + 12));
                        if (kind == IdentityKind)
                            identity = address;
                        if (kind != componentKind)
                            continue;
                        if (!references.TryGetValue(address, out var recordReferences))
                            throw new InvalidDataException($"{grid.Path}: root {gridId}/{ordinal} references missing {componentName} {address}.");
                        (watched ??= new List<List<InteractiveStateReference>>()).Add(recordReferences);
                    }
                    if (watched == null)
                        continue;

                    var reference = new InteractiveStateReference(grid.Path, gridId, ordinal, Int(grid.Data, root))
                    {
                        SourceSha256 = hashes[grid.Path],
                    };
                    if (identity is { } id)
                    {
                        if (!grids.TryGetValue(id.Grid, out var idGrid))
                            throw new InvalidDataException($"{grid.Path}: root {gridId}/{ordinal} references missing identity grid {id.Grid}.");
                        var identities = FixedVector(idGrid.Data, idGrid.Table, 17, 16);
                        if (id.Ordinal < 0 || id.Ordinal >= identities.Count)
                            throw new InvalidDataException($"{grid.Path}: root {gridId}/{ordinal} references missing identity {id}.");
                        var idRecord = idGrid.Data.AsSpan(identities.Start + id.Ordinal * 16, 16);
                        reference = reference with
                        {
                            UniqueId = BinaryPrimitives.ReadUInt64LittleEndian(idRecord),
                            OverrideId = BinaryPrimitives.ReadUInt64LittleEndian(idRecord[8..]),
                        };
                    }
                    foreach (var recordReferences in watched)
                        recordReferences.Add(reference);
                }
            }
        }

        // DynamicSceneChunkStrExt.GetStrSpan (96391) resolves indices through the owning chunk's string vector.
        private static string? ChunkString(SceneGrid grid, int index)
        {
            var strings = FixedVector(grid.Data, grid.Chunk, 4, 4);
            if (index < 0 || index >= strings.Count)
                return null;
            var item = strings.Start + index * 4;
            var text = checked(item + UInt(grid.Data, item));
            return Encoding.UTF8.GetString(grid.Data.AsSpan(checked(text + 4), UInt(grid.Data, text)));
        }

        private static (int Count, int Start) FixedVector(byte[] data, int table, int slot, int stride)
        {
            var vector = Vector(data, table, slot);
            if (vector.Start < 0 || vector.Start > data.Length || vector.Count > (data.Length - vector.Start) / stride)
                throw new InvalidDataException($"Slot {slot} contains an out-of-range vector of {stride}-byte elements.");
            return vector;
        }

        // These identifiers are decimal strings so an exact u64 survives arbitrary JSON readers.
        private static object InteractiveRow(InteractiveState state) => new
        {
            map = state.Map,
            chunk = state.Chunk,
            source_sha256 = state.SourceSha256,
            grid = state.Grid,
            ordinal = state.Ordinal,
            watched_id = state.WatchedId.ToString(CultureInfo.InvariantCulture),
            control_load = state.ControlLoad,
            state_getter = state.StateGetter,
            compare_operator = state.CompareOperator,
            compare_target = state.CompareTarget,
            property_key_index = state.PropertyKeyIndex,
            property_key = state.PropertyKey,
            references = state.References.Select(ControlRootRow),
        };

        private static object ControlRootRow(InteractiveStateReference reference) => new
        {
            chunk = reference.Chunk,
            source_sha256 = reference.SourceSha256,
            grid = reference.Grid,
            ordinal = reference.Ordinal,
            kind = reference.Kind,
            unique_id = reference.UniqueId?.ToString(CultureInfo.InvariantCulture),
            override_id = reference.OverrideId?.ToString(CultureInfo.InvariantCulture),
        };
    }
}

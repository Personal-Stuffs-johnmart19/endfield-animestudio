using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AnimeStudio.CLI;
using AnimeStudio.Endfield;

/// <summary>Synthetic DynamicStreaming chunks built by a minimal FlatBuffers writer.</summary>
internal static class EndfieldDynamicSceneTreeTests
{
    public static void Run(Action<string, string, byte[]> writeVfsBlock)
    {
        var position = new[] { 1.5f, -2f, 300.25f };
        var chunk = Chunk(EndfieldDynamicSceneTrees.ChunkVersion, position);
        var trees = EndfieldDynamicSceneTrees.Decode("map01", new Dictionary<string, byte[]> { ["Scene/map01/fb_main_0_0_0.bytes"] = chunk });
        var tree = trees.Single();
        Expect(tree.Grid == 7 && tree.Ordinal == 0 && tree.TypeId == "tree_a" && tree.HitType == 2 && tree.ResourceKind == 10, "the tree root joins its components");
        Expect(tree.Areas.First.Length == 0 && tree.Areas.Second.SequenceEqual(new[] { 0 }), "root area groups resolve to area ids");
        var model = tree.Models.Single();
        Expect(model.LevelNum == 3 && model.ModelCount == 1 && model.Dimension == -1 && model.State.SequenceEqual(new[] { 0, 1 }), "the model description is read");
        Expect(model.PositionBits!.Select(BitConverter.UInt32BitsToSingle).SequenceEqual(position), "the model position is exact binary32");
        Expect(EndfieldDynamicSceneTrees.RootVisible(Write(new Table { [1] = new IntVector(0, 4) })).SequenceEqual(new[] { 0, 4 }), "root-visible areas are read");
        Expect(Throws(() => EndfieldDynamicSceneTrees.Decode("map01", new Dictionary<string, byte[]> { ["a"] = Chunk(99, position) })), "another chunk version is rejected");
        Expect(Throws(() => EndfieldDynamicSceneTrees.Decode("map01", new Dictionary<string, byte[]> { ["a"] = chunk, ["b"] = chunk })), "a grid in two chunks is rejected");
        TestInteractiveStates();
        TestMissionControls();
        TestPlacementResume(writeVfsBlock);
    }

    private const ulong WatchedId = 0xFEDCBA9876543210;
    private const ulong OwnerId = 0xEABC000012345678;
    private const ulong OverrideId = 0xDCBA000012345678;

    private static void TestInteractiveStates()
    {
        const string source = "Scene/map01/fb_main_1_0_0.bytes";
        const string reference = "Scene/map01/fb_main_2_0_0.bytes";
        var chunks = new Dictionary<string, byte[]>
        {
            [source] = Write(new Table { [0] = 100, [3] = new Tables(InteractiveGrid()), [4] = new Strings("isOnline") }),
            [reference] = Write(new Table { [0] = 100, [3] = new Tables(ReferenceGrid()) }),
        };
        var state = EndfieldDynamicSceneTrees.DecodeInteractiveStates("map01", chunks).Single();
        Expect(state.Chunk == source && state.WatchedId == WatchedId && state.Grid == 42 && state.Ordinal == 0,
            "the watched logic ID stays a full unsigned integer");
        Expect(state.ControlLoad && state.StateGetter == 2 && state.CompareOperator == 3 && state.CompareTarget == 17 &&
            state.PropertyKeyIndex == 0 && state.PropertyKey == "isOnline", "the authored fields and owning chunk string are read");
        var owner = state.References.Single();
        Expect(owner.Chunk == reference && owner.Grid == 9 && owner.Ordinal == 0 && owner.Kind == 1 &&
            owner.UniqueId == OwnerId && owner.OverrideId == OverrideId, "cross-chunk references preserve the separate root identities");
        Expect(state.SourceSha256 == Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(chunks[source])) &&
            owner.SourceSha256 == Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(chunks[reference])),
            "both records identify the exact input bytes");

        chunks[reference] = Write(new Table { [0] = 100, [3] = new Tables(ReferenceGrid(interactiveOrdinal: 1)) });
        Expect(Throws(() => EndfieldDynamicSceneTrees.DecodeInteractiveStates("map01", chunks)), "a missing component is rejected");
        chunks[reference] = Write(new Table { [0] = 100, [3] = new Tables(ReferenceGrid()) });
        chunks[source] = Write(new Table { [0] = 100, [3] = new Tables(InteractiveGrid(controlLoad: 2)) });
        Expect(Throws(() => EndfieldDynamicSceneTrees.DecodeInteractiveStates("map01", chunks)), "a malformed native boolean is rejected");
        chunks[source] = Write(new Table { [0] = 99, [3] = new Tables(InteractiveGrid()) });
        Expect(Throws(() => EndfieldDynamicSceneTrees.DecodeInteractiveStates("map01", chunks)), "the interactive decoder rejects unsupported chunk versions");
    }

    private static Table InteractiveGrid(byte controlLoad = 1)
    {
        var state = Words(32, 0, 0, controlLoad, 2, 3, 17, 0);
        BinaryPrimitives.WriteUInt64LittleEndian(state, WatchedId);
        var identity = new byte[16];
        BinaryPrimitives.WriteUInt64LittleEndian(identity, OwnerId);
        BinaryPrimitives.WriteUInt64LittleEndian(identity.AsSpan(8), OverrideId);
        return new Table { [0] = 42, [17] = new Structs(identity), [25] = new Structs(state) };
    }

    private static Table ReferenceGrid(int interactiveOrdinal = 0) => new()
    {
        [0] = 9,
        [5] = new Structs(Words(16, 0, 23, 42, interactiveOrdinal), Words(16, 0, 15, 42, 0)),
        [33] = new Structs(Words(84, 1, 0, 0, 0, 9, 0, 2)),
    };

    private static void TestMissionControls()
    {
        const string componentPath = "Scene/map01/fb_main_1_0_0.bytes";
        const string conditionPath = "Scene/map01/fb_main_2_0_0.bytes";
        const string ownerPath = "Scene/map01/fb_main_3_0_0.bytes";

        byte[] Component(int kind = 14, int conditionGrid = 8, int count = 2) => Write(new Table
        {
            [0] = 100,
            [3] = new Tables(new Table { [0] = 42, [27] = new Structs(Words(32, 0, kind, conditionGrid, 1, count, 4, 1, 2)) }),
            [4] = new Strings("not-the-condition-owner"),
        });
        byte[] Conditions(int idIndex = 1) => Write(new Table
        {
            [0] = 100,
            [3] = new Tables(new Table { [0] = 8, [16] = new Structs(Words(16, 2, 0, 0, 0), Words(16, 0, 1, 3, 1), Words(16, idIndex, 0, 2, 0)) }),
            [4] = new Strings("e1m4_q#16", "e1m4", "skipped"),
        });
        byte[] Owner(int ordinal = 0)
        {
            var identity = new byte[16];
            BinaryPrimitives.WriteUInt64LittleEndian(identity, OwnerId);
            BinaryPrimitives.WriteUInt64LittleEndian(identity.AsSpan(8), OverrideId);
            return Write(new Table
            {
                [0] = 100,
                [3] = new Tables(new Table
                {
                    [0] = 9,
                    [5] = new Structs(Words(16, 0, 25, 42, ordinal), Words(16, 0, 15, 9, 0)),
                    [17] = new Structs(identity),
                    [33] = new Structs(Words(84, 1, 0, 0, 0, 9, 0, 2)),
                }),
            });
        }

        var chunks = new Dictionary<string, byte[]> { [componentPath] = Component(), [conditionPath] = Conditions(), [ownerPath] = Owner() };
        var control = EndfieldDynamicSceneTrees.DecodeMissionControls("map01", chunks).Single();
        Expect(control.Chunk == componentPath && control.Grid == 42 && control.Ordinal == 0 &&
            control.CompareType == 1 && control.ToBeTrue == 2, "the mission control's authored numeric fields are retained");
        var quest = control.Conditions[0];
        var mission = control.Conditions[1];
        Expect(quest.Chunk == conditionPath && quest.Grid == 8 && quest.Ordinal == 1 && quest.IdIndex == 0 &&
            quest.Id == "e1m4_q#16" && quest.IsQuest == 1 && quest.State == 3 && quest.IsSame == 1 &&
            mission.Ordinal == 2 && mission.Id == "e1m4" && mission.IsQuest == 0 && mission.State == 2 && mission.IsSame == 0,
            "condition slices and string tables follow the condition-owning grid and chunk");
        var root = control.References.Single();
        Expect(root.Chunk == ownerPath && root.Grid == 9 && root.Kind == 1 && root.UniqueId == OwnerId && root.OverrideId == OverrideId,
            "mission controls resolve root references and full identity values in a third chunk");
        Expect(control.SourceSha256 == Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(chunks[componentPath])) &&
            quest.SourceSha256 == Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(chunks[conditionPath])) &&
            root.SourceSha256 == Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(chunks[ownerPath])),
            "mission control, condition and root identify their own source bytes");

        bool Fault() => Throws(() => EndfieldDynamicSceneTrees.DecodeMissionControls("map01", chunks));
        chunks[componentPath] = Component(kind: 23);
        Expect(Fault(), "incorrect mission condition group kind is rejected");
        chunks[componentPath] = Component(conditionGrid: 99);
        Expect(Fault(), "missing mission condition grid is rejected");
        chunks[componentPath] = Component(count: 3);
        Expect(Fault(), "condition slice outside the target vector is rejected");
        chunks[componentPath] = Component();
        chunks[conditionPath] = Conditions(idIndex: 3);
        Expect(Fault(), "an unresolved mission ID is rejected");
        chunks[conditionPath] = Conditions();
        chunks[ownerPath] = Owner(ordinal: 1);
        Expect(Fault(), "missing mission control referenced by a scene root is rejected");
    }

    private static void TestPlacementResume(Action<string, string, byte[]> writeVfsBlock)
    {
        var root = Path.Combine(Path.GetTempPath(), $"animestudio-interactive-resume-{Guid.NewGuid():N}");
        var game = Path.Combine(root, "game");
        var output = Path.Combine(root, "out");
        var placements = Path.Combine(output, "placements");
        var summary = Path.Combine(placements, EndfieldDynamicSceneTrees.SummaryFile);
        var states = Path.Combine(placements, EndfieldDynamicSceneTrees.InteractiveStateFile);
        var missionControls = Path.Combine(placements, EndfieldDynamicSceneTrees.MissionControlFile);
        var resume = new[] { "decompile-game", "--resume", output };
        try
        {
            var chunk = Write(new Table
            {
                [0] = 100,
                [3] = new Tables(InteractiveGrid(), ReferenceGrid()),
                [4] = new Strings("isOnline"),
            });
            writeVfsBlock(Path.Combine(game, "Endfield_Data", "StreamingAssets"), "Data/DynamicStreaming/PC/Scene/map01/fb_main_1_0_0.bytes", chunk);
            Expect(EndfieldDecompileGame.Run(["decompile-game", game, "-o", output, "--steps", "placements"]) == 0 &&
                EndfieldDynamicSceneTrees.HasCompleteOutput(placements), "the CLI publishes all placement outputs");
            var expected = File.ReadAllText(states);
            using (var row = System.Text.Json.JsonDocument.Parse(expected))
            {
                Expect(row.RootElement.GetProperty("watched_id").GetString() == WatchedId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "the JSONL stores unsigned IDs as exact decimal strings");
            }

            File.WriteAllText(summary, """{"format":"animestudio-endfield-dynamic-trees-v1","interactive_state_format":"animestudio-endfield-dynamic-interactive-states-v1","chunk_version":100,"failures":0}""");
            File.WriteAllText(states, "interrupted");
            Expect(!EndfieldDynamicSceneTrees.HasCompleteOutput(placements) && EndfieldDecompileGame.Run(resume) == 0 &&
                File.ReadAllText(states) == expected && File.Exists(missionControls) && EndfieldDynamicSceneTrees.HasCompleteOutput(placements),
                "resume replaces the legacy marker even when all current output paths exist");
            File.Delete(missionControls);
            Expect(!EndfieldDynamicSceneTrees.HasCompleteOutput(placements) && EndfieldDecompileGame.Run(resume) == 0 && File.Exists(missionControls),
                "resume rebuilds after a mission control artifact is missing");
            var stamp = new DateTime(2022, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(states, stamp);
            Expect(EndfieldDecompileGame.Run(resume) == 0 && File.GetLastWriteTimeUtc(states) == stamp,
                "resume keeps a complete placement export");
        }
        finally
        {
            var temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
            var target = Path.GetFullPath(root);
            if (!string.Equals(Path.GetDirectoryName(target), temp, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Unsafe interactive resume fixture cleanup target.");
            if (Directory.Exists(target))
                Directory.Delete(target, recursive: true);
        }
    }

    private static byte[] Chunk(int version, float[] position)
    {
        var area = new[] { 0, 49, 7, 0, 1, 1 };
        var root = Words(84, new[] { 19, 0, 0, 0, 7, 0, 3, 0, 0 }.Concat(new int[6]).Concat(area).ToArray());
        var desc = Words(88, new[] { 0, 5, 7, 0, 1, 0, 0, 1, 3, -1 }.Concat(new int[6]).Concat(area).ToArray());
        var model = new byte[104];
        for (var i = 0; i < 3; i++)
            BitConverter.GetBytes(position[i]).CopyTo(model, 16 + 4 * i);
        var grid = new Table
        {
            [0] = 7,
            [3] = new IntVector(0),
            [5] = new Structs(Words(16, 0, 19, 7, 0), Words(16, 0, 32, 7, 0), Words(16, 0, 30, 7, 0)),
            [7] = new Structs(model),
            [12] = new Structs(desc),
            [21] = new IntVector(2),
            [32] = new Structs(Words(132, 0, 10, 7, 0, 1)),
            [33] = new Structs(root),
            [34] = new Structs(Words(16, 0)),
        };
        return Write(new Table { [0] = version, [3] = new Tables(grid), [4] = new Strings("tree_a") });
    }

    private static byte[] Words(int size, params int[] words)
    {
        var data = new byte[size];
        for (var i = 0; i < words.Length; i++)
            BitConverter.GetBytes(words[i]).CopyTo(data, 4 * i);
        return data;
    }

    private sealed class Table : SortedDictionary<int, object> { }
    private sealed record IntVector(params int[] Values);
    private sealed record Structs(params byte[][] Items);
    private sealed record Tables(params Table[] Items);
    private sealed record Strings(params string[] Items);

    /// <summary>Writes a buffer front to back: a table's vtable precedes it and every referenced object follows it.</summary>
    private static byte[] Write(Table root)
    {
        var buffer = new List<byte>(new byte[4]);
        Patch(buffer, 0, WriteTable(buffer, root));
        return buffer.ToArray();
    }

    private static void Patch(List<byte> buffer, int at, int target)
    {
        var bytes = BitConverter.GetBytes(target - at);
        for (var i = 0; i < 4; i++)
            buffer[at + i] = bytes[i];
    }

    private static int WriteTable(List<byte> buffer, Table table)
    {
        var slots = table.Keys.Max() + 1;
        var vtable = buffer.Count;
        var start = vtable + 4 + 2 * slots;
        buffer.AddRange(BitConverter.GetBytes((ushort)(4 + 2 * slots)));
        buffer.AddRange(BitConverter.GetBytes((ushort)(4 + 4 * table.Count)));
        var offsets = new Dictionary<int, int>();
        var next = 4;
        for (var slot = 0; slot < slots; slot++)
        {
            buffer.AddRange(BitConverter.GetBytes((ushort)(table.ContainsKey(slot) ? next : 0)));
            if (table.ContainsKey(slot))
            {
                offsets[slot] = start + next;
                next += 4;
            }
        }
        buffer.AddRange(BitConverter.GetBytes(start - vtable));
        foreach (var (_, value) in table)
            buffer.AddRange(BitConverter.GetBytes(value is int scalar ? scalar : 0));
        foreach (var (slot, value) in table)
        {
            if (value is int)
                continue;
            Patch(buffer, offsets[slot], buffer.Count);
            switch (value)
            {
                case IntVector ints:
                    buffer.AddRange(BitConverter.GetBytes(ints.Values.Length));
                    foreach (var item in ints.Values)
                        buffer.AddRange(BitConverter.GetBytes(item));
                    break;
                case Structs structs:
                    buffer.AddRange(BitConverter.GetBytes(structs.Items.Length));
                    foreach (var item in structs.Items)
                        buffer.AddRange(item);
                    break;
                case Tables tables:
                    WriteReferences(buffer, tables.Items.Length, i => WriteTable(buffer, tables.Items[i]));
                    break;
                case Strings strings:
                    WriteReferences(buffer, strings.Items.Length, i =>
                    {
                        var at = buffer.Count;
                        var text = Encoding.UTF8.GetBytes(strings.Items[i]);
                        buffer.AddRange(BitConverter.GetBytes(text.Length));
                        buffer.AddRange(text);
                        buffer.Add(0);
                        return at;
                    });
                    break;
            }
        }
        return start;
    }

    private static void WriteReferences(List<byte> buffer, int count, Func<int, int> write)
    {
        buffer.AddRange(BitConverter.GetBytes(count));
        var first = buffer.Count;
        buffer.AddRange(new byte[4 * count]);
        for (var i = 0; i < count; i++)
            Patch(buffer, first + 4 * i, write(i));
    }

    private static bool Throws(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (InvalidDataException)
        {
            return true;
        }
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition)
            throw new InvalidDataException("Dynamic scene trees: " + message);
    }
}

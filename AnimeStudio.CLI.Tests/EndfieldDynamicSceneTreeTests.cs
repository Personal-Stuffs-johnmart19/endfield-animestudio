using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AnimeStudio.Endfield;

/// <summary>A synthetic DynamicStreaming map: one main chunk with one tree root, built by a minimal FlatBuffers writer.</summary>
internal static class EndfieldDynamicSceneTreeTests
{
    public static void Run()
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

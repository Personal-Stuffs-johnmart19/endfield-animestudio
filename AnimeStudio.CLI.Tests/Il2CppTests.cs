using System.Buffers.Binary;
using System.Text;
using AnimeStudio.CLI;
using AnimeStudio.Il2Cpp;
using Newtonsoft.Json.Linq;

/// <summary>Cpp2IL integration: metadata unwrapping, MemoryPack schema naming, string pools and the decoder.</summary>
internal static class Il2CppTests
{
    public static void Run()
    {
        TestPlainMetadataIsReturnedUnchanged();
        TestEndfieldAndroidMetadataUnwraps();
        TestUnknownMetadataIsRejected();
        try
        {
            Il2CppMetadataFile.Detect("T_T  T_T"u8);
            throw new InvalidOperationException("historical metadata placeholder accepted");
        }
        catch (FormatException ex) { Assert(ex.Message.Contains("placeholder"), "historical metadata placeholder explained"); }
        TestMirrorKeys();
        TestLz4BlockAndStringPool();
        TestDecoderObjectsCollectionsEnumsAndUnions();
        TestDecoderRejectsTruncatedData();
        TestDataDecoderLearnsRootAndRetriesSameHeader();
        TestDumpOutputParsing();
        TestAddressMapSearchAndDeclaration();
        TestRealGameWhenConfigured();
    }

    private static byte[] PlainMetadata(int length)
    {
        var data = new byte[length];
        BinaryPrimitives.WriteUInt32LittleEndian(data, Il2CppMetadataFile.Magic);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), 29);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8), 272);
        for (var i = 12; i < length; i++)
            data[i] = (byte)(i * 7);
        return data;
    }

    private static void TestPlainMetadataIsReturnedUnchanged()
    {
        var plain = PlainMetadata(4096);
        var result = Il2CppMetadataFile.Unwrap(plain, out var wrapping);
        Assert(wrapping == Il2CppMetadataWrapping.None && ReferenceEquals(result, plain), "plain metadata is not copied or changed");
    }

    private static void TestEndfieldAndroidMetadataUnwraps()
    {
        // Two 64 KiB blocks plus a tail, so the per-block XOR window is exercised at both block starts.
        var plain = PlainMetadata(2 * 65536 + 9000);
        var wrapped = (byte[])plain.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(wrapped, 0x12724394);
        BinaryPrimitives.WriteUInt32LittleEndian(wrapped.AsSpan(4), 0xEC9E4B18);
        for (var word = 2; word < 68; word++)
        {
            var slot = wrapped.AsSpan(word * 4, 4);
            BinaryPrimitives.WriteUInt32LittleEndian(slot, BinaryPrimitives.ReadUInt32LittleEndian(slot) ^ 0x66666666);
        }
        for (var block = 0; block < wrapped.Length; block += 65536)
            for (var i = block + 4096; i < Math.Min(block + 20480, wrapped.Length); i++)
                wrapped[i] ^= 0x66;

        var result = Il2CppMetadataFile.Unwrap(wrapped, out var wrapping);
        Assert(wrapping == Il2CppMetadataWrapping.EndfieldAndroid, "Endfield Android wrapping detected");
        Assert(result.AsSpan().SequenceEqual(plain), "Endfield Android metadata unwraps to the plain bytes");
        Assert(wrapped[0] == 0x94, "the input buffer is left unchanged");
    }

    private static void TestUnknownMetadataIsRejected()
    {
        var data = new byte[1024];
        data[0] = 1;
        try
        {
            Il2CppMetadataFile.Detect(data);
            throw new InvalidOperationException("unknown metadata was accepted");
        }
        catch (FormatException e)
        {
            Assert(e.Message.Contains("matches no known wrapping"), "unknown metadata error names the problem");
        }
    }

    private static void TestMirrorKeys()
    {
        Assert(MemoryPackSchema.MirrorKey("Beyond.Optional`1<string[]>") == "Beyond_Optional_string__", "array suffix becomes one underscore");
        Assert(MemoryPackSchema.MirrorKey("Beyond.Gameplay.Actions.PureGetter`1<int>") == "Beyond_Gameplay_Actions_PureGetter_int_", "generic arity dropped");
        Assert(MemoryPackSchema.MirrorName("Beyond.Blackboard+DataPair") == "Beyond.MemoryPack.Beyond_Blackboard_DataPairForMemoryPack", "nested type separator");
    }

    private static byte[] Lz4Literals(byte[] payload)
    {
        // One literal-only sequence: token 0xF0, then the literal length extension bytes.
        var block = new List<byte> { 0xF0 };
        var rest = payload.Length - 15;
        while (rest >= 255)
        {
            block.Add(255);
            rest -= 255;
        }
        block.Add((byte)rest);
        block.AddRange(payload);
        return block.ToArray();
    }

    private static byte[] StringPoolBlock(params string[] strings)
    {
        var body = new List<byte>();
        var offsets = new List<int>();
        foreach (var s in strings)
        {
            offsets.Add(body.Count);
            var utf8 = Encoding.UTF8.GetBytes(s);
            body.AddRange(BitConverter.GetBytes(utf8.Length));
            body.AddRange(utf8);
        }
        var raw = new List<byte>(BitConverter.GetBytes(strings.Length));
        foreach (var o in offsets)
            raw.AddRange(BitConverter.GetBytes(o));
        raw.AddRange(body);
        while (raw.Count < 15)
            raw.Add(0);
        var compressed = Lz4Literals(raw.ToArray());
        var file = new List<byte>(Encoding.ASCII.GetBytes("USPC"));
        foreach (var v in new[] { 1, 0, strings.Length, raw.Count, compressed.Length })
            file.AddRange(BitConverter.GetBytes(v));
        file.AddRange(compressed);
        return file.ToArray();
    }

    private static void TestLz4BlockAndStringPool()
    {
        // Literal "ab" then a 6-byte match at offset 2: "abababab".
        var decoded = Lz4Block.Decode(new byte[] { 0x22, (byte)'a', (byte)'b', 2, 0 }, 8);
        Assert(Encoding.ASCII.GetString(decoded) == "abababab", "LZ4 overlapping match");

        var strings = new List<string>();
        MemoryPackStringPool.Append(StringPoolBlock("alpha", "βeta", ""), strings, "fixture");
        Assert(strings.SequenceEqual(new[] { "alpha", "βeta", "" }), "string pool entries");
    }

    private static MemoryPackSchema FixtureSchema()
    {
        var schema = new MemoryPackSchema();
        schema.Mirrors["Beyond.MemoryPack.Beyond_ItemForMemoryPack"] = new MemoryPackMirror
        {
            Original = "Beyond.Item",
            Members =
            {
                new MemoryPackMember { Name = "id", Type = "int" },
                new MemoryPackMember { Name = "name", Type = "string" },
                new MemoryPackMember { Name = "kind", Type = "Beyond.Kind" },
                new MemoryPackMember { Name = "values", Type = "System.Collections.Generic.List`1<float>" },
                new MemoryPackMember { Name = "effect", Type = "Beyond.Effect" },
            },
        };
        schema.Mirrors["Beyond.MemoryPack.Beyond_EffectForMemoryPack"] = new MemoryPackMirror { Original = "Beyond.Effect", Members = { new MemoryPackMember { Name = "power", Type = "int" } } };
        schema.Mirrors["Beyond.MemoryPack.Beyond_HealForMemoryPack"] = new MemoryPackMirror
        {
            Original = "Beyond.Heal",
            Parent = "Beyond.MemoryPack.Beyond_EffectForMemoryPack",
            Members = { new MemoryPackMember { Name = "amount", Type = "short" } },
        };
        schema.Unions["Beyond.MemoryPack.Beyond_EffectForMemoryPack"] = new SortedDictionary<int, string> { [3] = "Beyond.MemoryPack.Beyond_HealForMemoryPack" };
        schema.Enums["Beyond.Kind"] = "byte";
        return schema;
    }

    private static byte[] ItemBytes(bool truncated = false)
    {
        var b = new List<byte> { 5 };                         // member count
        b.AddRange(BitConverter.GetBytes(42));                // id
        b.AddRange(BitConverter.GetBytes(1));                 // name = pool[1]
        b.Add(2);                                             // kind (byte enum)
        b.AddRange(BitConverter.GetBytes(2));                 // List<float> count
        b.AddRange(BitConverter.GetBytes(0.5f));
        b.AddRange(BitConverter.GetBytes(-1f));
        b.Add(3);                                             // union tag 3 = Heal
        b.Add(2);                                             // Heal: power (inherited) + amount
        b.AddRange(BitConverter.GetBytes(7));
        b.AddRange(BitConverter.GetBytes((short)-9));
        return truncated ? b.Take(b.Count - 1).ToArray() : b.ToArray();
    }

    private static void TestDecoderObjectsCollectionsEnumsAndUnions()
    {
        var decoder = new MemoryPackDecoder(FixtureSchema(), new[] { "zero", "sword" });
        var value = decoder.DecodeMirror(ItemBytes(), "Beyond.MemoryPack.Beyond_ItemForMemoryPack", out var consumed);
        Assert(consumed == ItemBytes().Length, "whole item consumed");
        var expected = JToken.Parse("""{"id":42,"name":"sword","kind":2,"values":[0.5,-1.0],"effect":{"$type":"Beyond_Heal","power":7,"amount":-9}}""");
        Assert(JToken.DeepEquals(value, expected), $"decoded item {value.ToString(Newtonsoft.Json.Formatting.None)}");
        Assert(decoder.MirrorsWithMemberCount(5).Single() == "Beyond.MemoryPack.Beyond_ItemForMemoryPack", "member-count index");
        Assert(decoder.MirrorsWithMemberCount(2).Contains("Beyond.MemoryPack.Beyond_HealForMemoryPack"), "inherited members count");
    }

    private static void TestDecoderRejectsTruncatedData()
    {
        var decoder = new MemoryPackDecoder(FixtureSchema(), new[] { "zero", "sword" });
        try
        {
            decoder.DecodeMirror(ItemBytes(truncated: true), "Beyond.MemoryPack.Beyond_ItemForMemoryPack", out _);
            throw new InvalidOperationException("truncated item decoded");
        }
        catch (MemoryPackDecodeException e)
        {
            Assert(e.Message.Contains("read past end"), "truncation reported with position");
        }
    }

    private static void TestDataDecoderLearnsRootAndRetriesSameHeader()
    {
        var decoder = new MemoryPackDataDecoder(new MemoryPackDecoder(FixtureSchema(), new[] { "zero", "sword" }));
        var item = ItemBytes();
        var root = decoder.LearnRoot("Items", new List<Func<byte[]>> { () => item, () => item });
        Assert(root == "Beyond.MemoryPack.Beyond_ItemForMemoryPack", "root learned from the sample");
        var result = decoder.DecodeFile("Items/a.json", "Items", item);
        Assert(result.Exact && result.Value != null, "file decodes exactly");
        Assert(MemoryPackDataDecoder.Document(result)["$root"]!.ToString() == "Beyond_Item", "document root name");
        Assert(MemoryPackDataDecoder.IsTextJson("{\"a\":1}"u8) && !MemoryPackDataDecoder.IsTextJson(item), "text JSON detection");

        var failed = decoder.DecodeFile("Items/b.json", "Items", ItemBytes(truncated: true));
        Assert(!failed.Exact && failed.Error != null && failed.Value == null, "a truncated file is reported, not written");

        var directory = Directory.CreateTempSubdirectory("animestudio-memorypack-tree-");
        try
        {
            var input = Directory.CreateDirectory(Path.Combine(directory.FullName, "input", "Items"));
            File.WriteAllBytes(Path.Combine(input.FullName, "a.json"), item);
            var output = Path.Combine(directory.FullName, "output");
            var summary = decoder.DecodeTree(input.Parent!.FullName, output);
            Assert(summary.Decoded == 1 && summary.Failed == 0, "tree decoding succeeded");
            using var row = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "decode-results.jsonl")));
            Assert(row.RootElement.GetProperty("OutputLength").GetInt64() == new FileInfo(Path.Combine(output, "Items", "a.json")).Length,
                "successful decode records the published output size");
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static void TestDumpOutputParsing()
    {
        Assert(Il2CppCli.ParseOutputs("dummydll, map") == (ManagedDumpOutputs.DummyDll | ManagedDumpOutputs.AddressMap), "output list");
        Assert(Il2CppCli.ParseOutputs("all") == ManagedDumpOutputs.All, "all outputs");
        try
        {
            Il2CppCli.ParseOutputs("pdb");
            throw new InvalidOperationException("unknown output accepted");
        }
        catch (ArgumentException e)
        {
            Assert(e.Message.Contains("pdb"), "unknown output named");
        }
    }

    private static void TestAddressMapSearchAndDeclaration()
    {
        var path = Path.Combine(Path.GetTempPath(), $"animestudio-map-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """
            {"format":1,"codeRegistration":"0x10","metadataRegistration":"0x20","types":[
              {"index":0,"assembly":"Game.dll","fullName":"Beyond.Buff","namespace":"Beyond","name":"Buff","token":"0x02000002","kind":"class","baseType":"System.Object","instanceSize":24,
               "fields":[{"name":"id","type":"System.String","offset":16}],
               "methods":[{"name":"Apply","signature":"System.Void Beyond.Buff::Apply()","token":"0x06000001","va":"0x180001000","rva":"0x1000"}]},
              {"index":1,"assembly":"Game.dll","fullName":"Beyond.Other","namespace":"Beyond","name":"Other","token":"0x02000003","kind":"struct","fields":[],"methods":[]}]}
            """);
        try
        {
            var map = AddressMap.Load(path);
            Assert(map.Search("buff").Single().Name == "Buff", "search by type name");
            Assert(map.Search("0x1000").Single().Name == "Buff", "search by RVA");
            Assert(map.Search("Apply").Single().Name == "Buff", "search by member name");
            Assert(map.Search("").Count() == 2, "empty search lists every type");
            var text = map.Types[0].Describe();
            Assert(text.Contains("System.String id; // 0x10") && text.Contains("RVA 0x1000  VA 0x180001000"), "declaration shows offsets and addresses");
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// With ENDFIELD_GAME_DIR set to a read-only Endfield 1.7.2 install, loads it through Cpp2IL and checks
    /// the corpus counts and registration addresses. Takes about a minute and 3 GB of memory.
    /// </summary>
    private static void TestRealGameWhenConfigured()
    {
        var game = Environment.GetEnvironmentVariable("ENDFIELD_GAME_DIR");
        if (string.IsNullOrEmpty(game))
        {
            Console.WriteLine("Il2Cpp real-game check skipped (ENDFIELD_GAME_DIR is unset; point it at an Endfield 1.7.2 install).");
            return;
        }

        var inputs = Il2CppInputs.Locate(game);
        var result = ManagedDumper.WithModel(inputs, null, _ => { }, (context, info) => ManagedDumper.Describe(context, info));
        Assert(result.TypeDefinitionLayout == "EndfieldV29", "Endfield type definition layout detected");
        Assert(result.TypeDefinitions == 62019 && result.MethodDefinitions == 482012 && result.FieldDefinitions == 333657, $"corpus counts, got {result.TypeDefinitions}/{result.MethodDefinitions}/{result.FieldDefinitions}");
        Assert(result.CodeRegistration == "0x18c6a0b90" && result.MetadataRegistration == "0x18c6a0f20", "registration addresses");
        Console.WriteLine($"Real game: {result.TypeDefinitions} types, {result.MethodDefinitions} methods, {result.FieldDefinitions} fields");
    }

    private static void Assert(bool condition, string what)
    {
        if (!condition)
            throw new InvalidOperationException("Il2Cpp test failed: " + what);
    }
}

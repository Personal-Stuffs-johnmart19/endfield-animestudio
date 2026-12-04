using System.Collections.Specialized;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
using System.Text;
using AnimeStudio;
using AnimeStudio.CLI;
using AnimeStudio.Endfield;
using SevenZip;

static class Program
{
    private static void TestEndfieldAudioLanguageSelection()
    {
        var selected = EndfieldAudioCli.ParseLanguages("en, Japanese, EN");
        if (!selected.SequenceEqual(new[] { EndfieldAudioLanguage.English, EndfieldAudioLanguage.Japanese }))
            throw new InvalidDataException("Expected language aliases to resolve once in selection order.");

        AssertEqual(4, EndfieldAudioCli.ParseLanguages("all").Count, "all voice languages");
        AssertThrowsWithMessage<ArgumentException>(() => EndfieldAudioCli.ParseLanguages("english,not-a-language"),
            "not-a-language", "invalid audio language in selection");
    }

    private static void TestEndfieldFactoryDataTextDecoding()
    {
        byte[] gbkJson = [.. "{\"name\":\""u8, 0xb2, 0xc9, .. "\"}"u8];
        if (!EndfieldTextAssetJson.TryDecodeFactoryData(gbkJson, out var json) || json != "{\"name\":\"采\"}")
            throw new InvalidDataException("Expected lossless GBK JSON decoding");

        if (EndfieldTextAssetJson.TryDecodeFactoryData("{\"name\":\"采\"}"u8.ToArray(), out _)
            || EndfieldTextAssetJson.TryDecodeFactoryData(gbkJson[..^1], out _)
            || EndfieldTextAssetJson.TryDecodeFactoryData([0xc3], out _))
            throw new InvalidDataException("Expected UTF-8 and malformed GBK payloads to retain the raw export");
    }

    /// <summary>
    /// A decode step's input lists files in the order of a recursive Windows folder listing sorted by full path (so the
    /// in-memory VFS source and an extracted folder give the same output order), and Under() re-roots it.
    /// </summary>
    private static void TestEndfieldFileTree()
    {
        var root = Path.Combine(Path.GetTempPath(), "animestudio-tree-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var name in new[] { "a/b.bytes", "a.x", "a_b", "A0", "Data/Json/x/1", "Data/Json/StringPool/p", "Data/Json/y" })
            {
                var path = Path.Combine(root, name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, name);
            }
            var tree = EndfieldFileTree.FromDirectory(root);
            var expected = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal)
                .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/')).ToArray();
            if (!tree.Files.SequenceEqual(expected))
                throw new InvalidDataException("Tree order differs from the folder listing: " + string.Join(", ", tree.Files));
            AssertEqual("a/b.bytes", Encoding.UTF8.GetString(tree.Read("a\\b.bytes")), "read with either separator");
            AssertEqual(9L, tree.Length("a/b.bytes"), "length");
            var json = tree.Under("Data/Json");
            if (!json.Files.SequenceEqual(new[] { "StringPool/p", "x/1", "y" }) || !json.Contains("x/1") || json.Contains("a.x"))
                throw new InvalidDataException("Under() lists: " + string.Join(", ", json.Files));
            AssertEqual("Data/Json/y", Encoding.UTF8.GetString(json.Read("y")), "read under a prefix");
            if (EndfieldFileTree.FromDirectory(Path.Combine(root, "absent")).Files.Count != 0)
                throw new InvalidDataException("A missing folder is an empty tree.");
            // The deferred blocks are only those of the decode steps; JsonData stays on disk.
            if (EndfieldDecompileGame.InMemoryBlocks.Values.SelectMany(b => b).Contains("JsonData")
                || !EndfieldDecompileGame.InMemoryBlocks.Keys.All(EndfieldDecompileGame.Steps.Contains))
                throw new InvalidDataException("Unexpected in-memory block table.");
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// The story step keeps only the exact DialogTree type as a graph, accepts the NaN/Infinity literals the game writes
    /// (keeping the original bytes), re-encodes GBK payloads, and indexes each range's rows once.
    /// </summary>
    private static void TestProtocolDatabase()
    {
        var root = Path.Combine(Path.GetTempPath(), "animestudio-protocol-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "vfs", "Lua", "UI"));
            var schema = Path.Combine(root, "schema.json");
            File.WriteAllText(schema, """
                {"messages": {"CS_FACTORY_OP": {"fields": [{"name": "Op", "number": 1, "cs_type": "int", "type": "int32", "repeated": false, "wire_name": "op", "packed": false, "data_format": 0}]},
                  "SC_FACTORY_OP_RET": {"fields": []}, "CS_PING_REQ": {"fields": []}, "SC_PING_RSP": {"fields": []}, "ITEM": {"fields": []}},
                 "enums": {"CSMessageID": [{"name": "CsFactoryOp", "value": 7}]},
                 "packet_ids": {"CS_FACTORY_OP": 7, "SC_FACTORY_OP_RET": 8}}
                """);
            File.WriteAllLines(Path.Combine(root, "vfs", "Lua", "UI", "Ctrl.lua"), new[]
            {
                "local x = 1",
                "Ctrl.OnRet = HL.Method(CS.Proto.CS_FACTORY_OP, CS.Proto.SC_FACTORY_OP_RET) -- CS_UNKNOWN_THING",
                "GameInstance.player.factorySystem:SendFactoryOp(1); GameInstance.player.factorySystem:SendFactoryOp(2)",
                "GameInstance.player.mail:SendNothing()",
            });
            var mask = Path.Combine(root, "network-mask.json");
            File.WriteAllText(mask, """{"configs": [{"key": "v1d0", "messages": [{"cs_id": 7, "sc_id": 8, "cs": "CS_FACTORY_OP", "sc": "SC_FACTORY_OP_RET"}, {"cs_id": 9, "sc_id": 99, "cs": null, "sc": null}]}]}""");
            var output = Path.Combine(root, "protocol", "protocol.sqlite");
            var counts = EndfieldProtocolDatabase.Write(schema, null, Path.Combine(root, "vfs", "Lua"), root, mask, output);
            AssertEqual(5, counts.Messages, "protocol messages");
            AssertEqual(2, counts.LuaRefs, "Lua lines naming known messages");
            AssertEqual(4, counts.Pairs, "name and mask pairs");
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + output + ";Pooling=False");
            connection.Open();
            string Query(string sql)
            {
                using var command = connection.CreateCommand();
                command.CommandText = sql;
                using var reader = command.ExecuteReader();
                var rows = new List<string>();
                while (reader.Read())
                    rows.Add(string.Join("|", Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? "" : Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture))));
                return string.Join(";", rows);
            }
            AssertEqual("CS_FACTORY_OP|SC_FACTORY_OP_RET|name|;CS_PING_REQ|SC_PING_RSP|name|;CS_FACTORY_OP|SC_FACTORY_OP_RET|network_mask|v1d0;#9|#99|network_mask|v1d0",
                Query("SELECT request, response, rule, config FROM pairs ORDER BY rule, rowid"), "pairs");
            AssertEqual("CS_FACTORY_OP|vfs/Lua/UI/Ctrl.lua|2;SC_FACTORY_OP_RET|vfs/Lua/UI/Ctrl.lua|2", Query("SELECT message, file, line FROM lua_refs ORDER BY message"), "lua_refs");
            AssertEqual("CS_FACTORY_OP|request|FACTORY|7|1;ITEM|data|||0", Query("SELECT name, direction, system, packet_id, field_count FROM messages WHERE name IN ('CS_FACTORY_OP', 'ITEM') ORDER BY name"), "messages");
            AssertEqual("", Query("SELECT * FROM send_sites"), "no code index, no send sites");
            AssertEqual("op|0|0", Query("SELECT wire_name, packed, data_format FROM fields WHERE message = 'CS_FACTORY_OP'"), "ProtoMember wire columns");
            AssertEqual("", Query("SELECT * FROM lua_sends"), "no code index, no Lua send resolution");

            // With a code index: a Lua send resolved through one call hop, the send-like calls of a send site, and a
            // handler's field reads with their null-check state.
            var code = Path.Combine(root, "code-index.sqlite");
            using (var index = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + code + ";Pooling=False"))
            {
                index.Open();
                using var create = index.CreateCommand();
                create.CommandText = """
                    CREATE TABLE methods(id INTEGER, type_name TEXT, name TEXT, parameters TEXT, va TEXT, image TEXT, address INT);
                    INSERT INTO methods VALUES (1, 'Beyond.Gameplay.FactorySystem', 'SendFactoryOp', '[]', '0x10', 'G.dll', 16),
                        (2, 'Beyond.Gameplay.FactorySystem', '_SendOp', '[]', '0x20', 'G.dll', 32),
                        (3, 'Beyond.Gameplay.Other', 'SendFactoryOp', '[]', '0x30', 'G.dll', 48),
                        (4, 'Beyond.Gameplay.UIBusSender', 'Send', '[]', '0x40', 'G.dll', 64),
                        (5, 'Beyond.Gameplay.FactorySystem', '_OnRet', '[{"name":"m","type":"Proto.SC_FACTORY_OP_RET"}]', '0x50', 'G.dll', 80);
                    CREATE TABLE send_sites(message TEXT, method_id INTEGER, type_name TEXT, method TEXT, image TEXT, va TEXT, via TEXT);
                    INSERT INTO send_sites VALUES ('CS_FACTORY_OP', 2, 'Beyond.Gameplay.FactorySystem', '_SendOp', 'G.dll', '0x20', NULL);
                    CREATE TABLE code_calls(address INT, instruction INT, target INT, kind TEXT);
                    INSERT INTO code_calls VALUES (16, 5, 32, 'call'), (32, 9, 64, 'call');
                    CREATE TABLE field_accesses(address INT, instruction INT, message TEXT, field TEXT, access TEXT, null_check TEXT);
                    INSERT INTO field_accesses VALUES (80, 4, 'SC_FACTORY_OP_RET', 'Value', 'read', 'throws'), (80, 9, 'SC_FACTORY_OP_RET', 'Value', 'read', 'throws');
                    """;
                create.ExecuteNonQuery();
            }
            var withCode = Path.Combine(root, "protocol", "with-code.sqlite");
            counts = EndfieldProtocolDatabase.Write(schema, code, Path.Combine(root, "vfs", "Lua"), root, mask, withCode);
            AssertEqual(2, counts.LuaSends, "Lua send rows");
            AssertEqual(1, counts.FieldReads, "field read rows");
            connection.Close();
            using var second = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + withCode + ";Pooling=False");
            second.Open();
            string QueryCode(string sql)
            {
                using var command = second.CreateCommand();
                command.CommandText = sql;
                using var reader = command.ExecuteReader();
                var rows = new List<string>();
                while (reader.Read())
                    rows.Add(string.Join("|", Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? "" : Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture))));
                return string.Join(";", rows);
            }
            AssertEqual("factorySystem.SendFactoryOp|2|vfs/Lua/UI/Ctrl.lua|3|Beyond.Gameplay.FactorySystem.SendFactoryOp|CS_FACTORY_OP|call Beyond.Gameplay.FactorySystem._SendOp;"
                + "mail.SendNothing|1|vfs/Lua/UI/Ctrl.lua|4|||", QueryCode("SELECT * FROM lua_sends ORDER BY call"), "lua_sends");
            AssertEqual("Beyond.Gameplay.FactorySystem._SendOp|Beyond.Gameplay.UIBusSender.Send", QueryCode("SELECT * FROM sender_calls"), "sender_calls");
            AssertEqual("SC_FACTORY_OP_RET|Value|Beyond.Gameplay.FactorySystem._OnRet|0x50|throws|2", QueryCode("SELECT * FROM field_reads"), "field_reads");
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private static void TestProtocolWireAttributes()
    {
        // The client's ProtoMember IsPacked is what it writes: proto3's default packing is overridden both ways.
        var schema = new AnimeStudio.Il2Cpp.ProtocolSchema();
        AnimeStudio.Il2Cpp.ProtocolWire Wire(string owner, string property, int number, bool packed) =>
            new(owner, property, 0x17000001, "Proto.RepeatedField`1<int>", number, property.ToLowerInvariant(), packed, 0,
                new object?[] { number }, new Dictionary<string, object?> { ["Name"] = property.ToLowerInvariant() }, "01");
        var sent = Wire("CS_FINISH_DIALOG", "OptionIds", 2, packed: false);
        var received = Wire("SC_FINISH_DIALOG", "OptionIds", 2, packed: true);
        schema.Messages["CS_FINISH_DIALOG"] = new() { new("OptionIds", 2, "RepeatedField<int>", "int32", true, sent), new("Text", 3, "string", "string", false) };
        schema.Messages["SC_FINISH_DIALOG"] = new() { new("OptionIds", 2, "RepeatedField<int>", "int32", true, received) };
        schema.WireAttributes.Add(sent);
        schema.WireAttributes.Add(received);
        var proto = schema.ToProto();
        if (!proto.Contains("repeated int32 OptionIds = 2 [packed = false];") || !proto.Contains("repeated int32 OptionIds = 2 [packed = true];") || !proto.Contains("string Text = 3;"))
            throw new InvalidDataException("endfield.proto packing options: " + proto);
        var root = Path.Combine(Path.GetTempPath(), "animestudio-wire-" + Guid.NewGuid().ToString("N"));
        try
        {
            schema.Save(root);
            var records = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(Path.Combine(root, "wire-attributes.json")))["records"]!;
            AssertEqual("Proto.CS_FINISH_DIALOG|OptionIds|2|False;Proto.SC_FINISH_DIALOG|OptionIds|2|True",
                string.Join(";", records.Select(r => $"{r["owner"]}|{r["property"]!["name"]}|{r["field_number"]}|{r["is_packed"]}")), "wire-attributes.json records");
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private static void TestReleaseInfo()
    {
        var root = Path.Combine(Path.GetTempPath(), "animestudio-release-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            // Only the release keys of config.ini are kept (a plain-text config is read as is).
            var config = Path.Combine(root, "config.ini");
            File.WriteAllText(config, "[Game]\nversion=1.7.2\nappcode=APP\nchannel=6\nsub_channel=6\nuninstall_params=\"x\"\n");
            var values = EndfieldReleaseInfo.ReadLauncherConfig(config)!;
            AssertEqual("1.7.2|APP|6", $"{values["version"]}|{values["appcode"]}|{values["sub_channel"]}", "launcher config");
            AssertEqual(null, values["uninstall_params"], "config keys outside the release are dropped");
            // A resource index: Base64 of the JSON with each byte offset by the repeating key.
            var key = Encoding.ASCII.GetBytes("Assets/Beyond/DynamicAssets/Gameplay/UI/Fonts/");
            var plain = Encoding.UTF8.GetBytes("{\"isInitial\":false,\"version\":\"12286495-6\",\"rebootVersion\":\"\",\"files\":[{\"size\":5},{\"size\":7}]}");
            var index = Path.Combine(root, "index_main.json");
            File.WriteAllText(index, Convert.ToBase64String(plain.Select((v, i) => unchecked((byte)(v + key[i % key.Length]))).ToArray()));
            var read = EndfieldReleaseInfo.ReadIndex(index)!;
            AssertEqual("12286495-6|2|12", $"{read["version"]}|{read["files"]}|{read["bytes"]}", "resource index");
            AssertEqual(null, EndfieldReleaseInfo.ReadIndex(Path.Combine(root, "missing.json")), "absent index");
            if (!EndfieldDecompileGame.Profiles["server"].Contains("release"))
                throw new InvalidDataException("The server profile writes the release identity.");
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private static void TestCodeIndexViews()
    {
        // send_sites: top-level Proto types and ProtoBufFactory.Allocate<T> arguments, outside Proto's own methods.
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        connection.Open();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = AnimeStudio.Il2Cpp.CodeIndexWriter.Schema + AnimeStudio.Il2Cpp.CodeIndexWriter.Indexes + """
                INSERT INTO methods(id, image, type_name, name, address, parameters) VALUES
                    (1, 'Assembly-CSharp.dll', 'Beyond.Gameplay.MissionSystem', 'AcceptMission', 100, ''),
                    (2, 'Assembly-CSharp.dll', 'Beyond.Network.NetBus', 'OnSync', 200, 'Proto.SC_SYNC msg'),
                    (3, 'Proto.dll', 'Proto.CS_LOGIN', 'MergeFrom', 300, ''),
                    (4, 'Assembly-CSharp.dll', 'Beyond.Gameplay.MapManager', 'SetFilter', 400, ''),
                    (5, 'Assembly-CSharp.dll', 'Beyond.Gameplay.MapManager', 'Toggle', 500, '');
                INSERT INTO generic_bodies VALUES (900, 'T Proto.ProtoBufFactory.Allocate<Proto.CS_BITSET_ADD>', 'Proto.ProtoBufFactory', 'Allocate');
                INSERT INTO code_calls VALUES (400, 12, 100, 'jump'), (500, 3, 900, 'call');
                INSERT INTO targets VALUES (0, 'MethodRef', 'T Proto.ProtoBufFactory.Allocate<Proto.CS_ACCEPT_MISSION>', NULL, NULL),
                    (1, 'TypeInfo', 'Proto.ProtoBufFactory', NULL, NULL), (2, 'TypeInfo', 'Proto.SC_SYNC', NULL, NULL),
                    (3, 'TypeInfo', 'Proto.CS_LOGIN', NULL, NULL), (4, 'TypeInfo', 'Proto.SC_SYNC.Types.Item', NULL, NULL),
                    (5, 'StringLiteral', 'hello', NULL, NULL);
                INSERT INTO code_ref_rows VALUES (100, 4, 0), (100, 9, 1), (200, 2, 2), (200, 6, 4), (200, 8, 5), (300, 1, 3);
                """;
            command.ExecuteNonQuery();
        }
        List<string> Rows(string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            using var reader = command.ExecuteReader();
            var rows = new List<string>();
            while (reader.Read())
                rows.Add(string.Join("|", Enumerable.Range(0, reader.FieldCount).Select(reader.GetValue)));
            return rows;
        }
        // A tail jump to a sender sends too; a call to a generic Allocate<T> instance names its message.
        AssertEqual("CS_ACCEPT_MISSION|AcceptMission|;CS_ACCEPT_MISSION|SetFilter|tail_jump;CS_BITSET_ADD|Toggle|;SC_SYNC|OnSync|",
            string.Join(";", Rows("SELECT message, method, via FROM send_sites ORDER BY message, method")), "send_sites");
        AssertEqual("Toggle|Allocate", string.Join(";", Rows("SELECT caller, callee_name FROM generic_calls")), "generic_calls");
        AssertEqual("OnSync", string.Join(";", Rows("SELECT method FROM handlers")), "handlers");
        AssertEqual("5|hello", string.Join(";", Rows("SELECT id, value FROM strings")), "strings view");
        AssertEqual(6, Rows("SELECT * FROM method_refs").Count, "method_refs");
    }

    private static void TestEndfieldStoryGraphs()
    {
        var graph = "{\"type\":\"Beyond.Gameplay.DialogTree\",\"nodes\":[{\"a\":\"NaN Infinity\"},{\"t\":-Infinity}],\"connections\":[{\"x\":NaN}]}"u8.ToArray();
        var decoded = EndfieldStoryGraphs.Classify(graph);
        AssertEqual(EndfieldStoryGraphs.Kind.DialogTree, decoded.Kind, "DialogTree with non-finite literals");
        AssertEqual(2, decoded.Nodes, "graph node count");
        AssertEqual(1, decoded.Connections, "graph connection count");
        if (!decoded.Json!.AsSpan().SequenceEqual(graph))
            throw new InvalidDataException("A UTF-8 graph must keep its original bytes.");
        var cleaned = Encoding.ASCII.GetString(EndfieldStoryGraphs.WithoutNonFiniteLiterals(graph));
        if (!cleaned.Contains("\"NaN Infinity\"") || cleaned.Contains("-Infinity") || cleaned.Length != graph.Length)
            throw new InvalidDataException($"Non-finite literals are replaced outside strings only: {cleaned}");
        AssertEqual(EndfieldStoryGraphs.Kind.OtherJson, EndfieldStoryGraphs.Classify("{\"type\":\"Beyond.Gameplay.DialogTreeX\"}"u8.ToArray()).Kind, "near-miss type is not a graph");
        AssertEqual(EndfieldStoryGraphs.Kind.NotJson, EndfieldStoryGraphs.Classify("[1]"u8.ToArray()).Kind, "array payload");
        AssertEqual(EndfieldStoryGraphs.Kind.Unresolved, EndfieldStoryGraphs.Classify("{\"a\",}"u8.ToArray()).Kind, "malformed JSON");
        byte[] gbk = [.. "{\"type\":\"Beyond.Gameplay.DialogTree\",\"nodes\":[\""u8, 0xb2, 0xc9, .. "\"]}"u8];
        var legacy = EndfieldStoryGraphs.Classify(gbk);
        AssertEqual(EndfieldStoryGraphs.Kind.DialogTree, legacy.Kind, "GBK graph");
        AssertEqual("gbk", legacy.Encoding, "GBK graph encoding");
        if (!Encoding.UTF8.GetString(legacy.Json!).Contains('采'))
            throw new InvalidDataException("A GBK graph is written as UTF-8.");

        // Step profiles: the server set has the managed dump and dialogue graphs, never the bundle asset export.
        var server = EndfieldDecompileGame.Profiles["server"];
        if (!server.Contains("il2cpp") || !server.Contains("story") || !server.Contains("placements") || server.Contains("assets") || !server.All(EndfieldDecompileGame.Steps.Contains)
            || EndfieldDecompileGame.Profiles["full"].Length != EndfieldDecompileGame.Steps.Length - 1)
            throw new InvalidDataException("Unexpected decompile-game profiles.");
        // The server profile's vfs step writes the blocks its steps read, never media or world streaming.
        var serverBlocks = EndfieldDecompileGame.ProfileVfsBlocks["server"];
        if (!serverBlocks.Contains("Table") || !serverBlocks.Contains("Lua") || !serverBlocks.Contains("JsonData") || !serverBlocks.Contains("IFixPatch")
            || serverBlocks.Any(b => b.Contains("Audio") || b.Contains("Video") || b.Contains("Streaming") || b is "Terrain" or "IV")
            || EndfieldDecompileGame.ProfileVfsBlocks.ContainsKey("research"))
            throw new InvalidDataException("Unexpected server vfs blocks: " + string.Join(",", serverBlocks));
        // Constant values stay exact in JSON: singles widened, non-finite and > long.MaxValue values as strings.
        AssertEqual<object?>((double)float.Epsilon, AnimeStudio.Il2Cpp.ConstantsWriter.Portable(float.Epsilon), "float constant widened");
        AssertEqual<object?>("NaN", AnimeStudio.Il2Cpp.ConstantsWriter.Portable(double.NaN), "NaN constant");
        AssertEqual<object?>("18446744073709551615", AnimeStudio.Il2Cpp.ConstantsWriter.Portable(ulong.MaxValue), "ulong constant");
        AssertEqual<object?>(5UL, AnimeStudio.Il2Cpp.ConstantsWriter.Portable(5UL), "small ulong constant");

        var root = Path.Combine(Path.GetTempPath(), "animestudio-story-" + Guid.NewGuid().ToString("N"));
        try
        {
            var export = Path.Combine(root, "export");
            Directory.CreateDirectory(Path.Combine(export, "TextAsset"));
            File.WriteAllBytes(Path.Combine(export, "TextAsset", "dlg_a.txt"), graph);
            File.WriteAllBytes(Path.Combine(export, "TextAsset", "dlg_b.txt"), gbk);
            File.WriteAllBytes(Path.Combine(export, "TextAsset", "blob.txt"), [1, 2, 3]);
            var manifest = Path.Combine(root, "m.jsonl");
            File.WriteAllLines(manifest, new[]
            {
                "{\"kind\":\"output\",\"output\":\"TextAsset/dlg_a.txt\",\"type\":\"TextAsset\",\"name\":\"dlg\",\"pathId\":1,\"serializedFile\":\"CAB-a\",\"sourceOffset\":10}",
                "{\"kind\":\"output\",\"output\":\"TextAsset/dlg_b.txt\",\"type\":\"TextAsset\",\"name\":\"dlg\",\"pathId\":2,\"serializedFile\":\"CAB-b\",\"sourceOffset\":20}",
                "{\"kind\":\"output\",\"output\":\"TextAsset/blob.txt\",\"type\":\"TextAsset\",\"name\":\"blob\",\"pathId\":3,\"serializedFile\":\"CAB-a\",\"sourceOffset\":10}",
                "{\"kind\":\"summary\",\"complete\":true,\"excludedCount\":0}",
            });
            var story = Path.Combine(root, "story");
            var counts = EndfieldStoryGraphs.DecodeRange(export, manifest, story, "Bundle", "BLOCK/CHUNK", "000-of-001", Path.Combine(story, "raw"), new object());
            AssertEqual(2, counts.DialogueGraphs, "graphs in the range");
            AssertEqual(1, counts.NotJson, "binary TextAssets in the range");
            AssertEqual(1, counts.GbkPayloads, "GBK payloads in the range");
            var total = EndfieldStoryGraphs.WriteIndex(story, "bundles", Array.Empty<string>());
            AssertEqual(2, total.DialogueGraphs, "graphs in the index");
            var rows = File.ReadAllLines(Path.Combine(story, EndfieldStoryGraphs.IndexFile)).Select(l => JsonDocument.Parse(l).RootElement).ToList();
            AssertEqual(2, rows.Count, "index rows");
            // Same name, different bytes: the second graph gets its path id rather than overwriting the first.
            var graphs = rows.Select(r => r.GetProperty("graph").GetString()!).Order(StringComparer.Ordinal).ToArray();
            if (!graphs.SequenceEqual(new[] { "decoded-dialogue/BLOCK/CHUNK/dlg.json", "decoded-dialogue/BLOCK/CHUNK/dlg_2.json" }))
                throw new InvalidDataException("Unexpected graph paths: " + string.Join(", ", graphs));
            foreach (var row in rows)
            {
                var bytes = File.ReadAllBytes(Path.Combine(story, row.GetProperty("graph").GetString()!));
                AssertEqual(row.GetProperty("graph_bytes").GetInt32(), bytes.Length, "graph_bytes");
                AssertEqual(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant(), row.GetProperty("graph_sha256").GetString(), "graph_sha256");
                if (!File.Exists(Path.Combine(story, row.GetProperty("raw").GetString()!)))
                    throw new InvalidDataException("--keep-raw keeps the TextAsset bytes named in the row.");
            }
            if (!File.Exists(Path.Combine(story, EndfieldStoryGraphs.TextFolder, "BLOCK", "CHUNK", "dlg.json")))
                throw new InvalidDataException("GBK payloads are also written to decoded-text.");

            // InitBundle: other JSON (the network mask) is kept under init-assets and listed in the summary.
            var initExport = Path.Combine(root, "init-export");
            Directory.CreateDirectory(Path.Combine(initExport, "TextAsset"));
            File.WriteAllText(Path.Combine(initExport, "TextAsset", "mask.txt"), "{\"configs\":{\"v1d0\":{\"messages\":{\"4\":4,\"9\":12}},\"v1d1\":{\"messages\":{\"7\":99}}}}");
            var initManifest = Path.Combine(root, "init.jsonl");
            File.WriteAllLines(initManifest, new[]
            {
                "{\"kind\":\"output\",\"output\":\"TextAsset/mask.txt\",\"type\":\"TextAsset\",\"name\":\"NetworkMaskConfig\",\"pathId\":7,\"serializedFile\":\"CAB-i\",\"sourceOffset\":5}",
            });
            var initCounts = EndfieldStoryGraphs.DecodeRange(initExport, initManifest, story, EndfieldStoryGraphs.InitBundleLayer, "INIT/CHUNK", "000-of-001", null, new object());
            AssertEqual(1, initCounts.InitAssets, "InitBundle other JSON kept");
            AssertEqual(1, EndfieldStoryGraphs.WriteIndex(story, "bundles", Array.Empty<string>()).InitAssets, "init assets in the index");
            var initRow = (Newtonsoft.Json.Linq.JObject)Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(Path.Combine(story, EndfieldStoryGraphs.SummaryFile)))["init_assets"]![0]!;
            AssertEqual("init-assets/NetworkMaskConfig.json", (string?)initRow["output"], "init asset path");
            var protocol = Path.Combine(root, "schema.json");
            File.WriteAllText(protocol, "{\"packet_ids\":{\"CS_GM_COMMAND\":4,\"SC_GM_COMMAND\":4,\"CS_CHECK_NAME\":9,\"SC_CHECK_NAME\":12,\"CS_SET_NAME\":7}}");
            var maskFile = Path.Combine(story, EndfieldNetworkMask.OutputFile);
            AssertEqual(3, EndfieldNetworkMask.Write(File.ReadAllBytes(Path.Combine(story, (string)initRow["output"]!)), initRow, protocol, maskFile), "mask pairs");
            var mask = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(maskFile));
            AssertEqual("CS_CHECK_NAME>SC_CHECK_NAME", $"{mask["configs"]![0]!["messages"]![1]!["cs"]}>{mask["configs"]![0]!["messages"]![1]!["sc"]}", "named mask pair");
            AssertEqual("v1d1", (string?)mask["configs"]![1]!["key"], "config order");
            AssertEqual("SC 99", string.Join(",", mask["unnamed_ids"]!.Values<string>()), "unnamed mask ids");
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Ranges cover every asset exactly once, the converter plan follows the machine's memory and threads, and converted
    /// ranges (including one continued after the memory cap) merge into one manifest.
    /// </summary>
    private static void TestExportSlices()
    {
        foreach (var (total, count) in new[] { (1000, 1), (1000, 3), (7, 8), (0, 4), (52887, 14) })
        {
            var next = 0;
            for (var i = 0; i < count; i++)
            {
                var (start, end) = AnimeStudio.CLI.Studio.SliceRange(total, i, count);
                if (start != next || end < start)
                    throw new InvalidDataException($"Range {i}/{count} of {total} is [{start},{end}), expected to start at {next}.");
                next = end;
            }
            if (next != total)
                throw new InvalidDataException($"Ranges of {count} cover {next} of {total} assets.");
        }
        if (EndfieldDecompileGame.SlicesFor(50L << 20, 14) != 1 || EndfieldDecompileGame.SlicesFor(1200L << 20, 14) != 10 || EndfieldDecompileGame.SlicesFor(1200L << 20, 3) != 3
            || EndfieldDecompileGame.SlicesFor(50L << 20, 16, 16) != 16 || EndfieldDecompileGame.SlicesFor(50L << 20, 16, 2) != 2)
            throw new InvalidDataException("Unexpected range counts.");

        // Bundle ranges are balanced by bytes: one 900-byte bundle and ten 10-byte bundles split 2 ways put the big one alone.
        var offsets = new List<long> { 0 };
        for (var i = 0; i < 10; i++)
            offsets.Add(900 + i * 10);
        var firstHalf = AssetsManager.ByteBalancedRange(offsets, 1000, 0, 2);
        var secondHalf = AssetsManager.ByteBalancedRange(offsets, 1000, 1, 2);
        if (firstHalf != (0, 1) || secondHalf != (1, 11))
            throw new InvalidDataException($"Byte-balanced ranges were {firstHalf} and {secondHalf}.");
        foreach (var count in new[] { 1, 3, 7, 16 })
        {
            var next = 0;
            for (var i = 0; i < count; i++)
            {
                var (first, end) = AssetsManager.ByteBalancedRange(offsets, 1000, i, count);
                if (first != next || end < first)
                    throw new InvalidDataException($"Byte range {i}/{count} is [{first},{end}), expected to start at {next}.");
                next = end;
            }
            if (next != offsets.Count)
                throw new InvalidDataException($"Byte ranges of {count} cover {next} of {offsets.Count} bundles.");
        }

        const ulong GiB = 1UL << 30;
        var big = EndfieldDecompileGame.PlanConverters(100 * GiB, 128 * GiB, 16, null);
        var small = EndfieldDecompileGame.PlanConverters(9 * GiB, 16 * GiB, 8, null);
        var tiny = EndfieldDecompileGame.PlanConverters(2 * GiB, 8 * GiB, 4, null);
        var forced = EndfieldDecompileGame.PlanConverters(100 * GiB, 128 * GiB, 16, 4);
        if (big.Jobs != 16 || big.Cap < 5 * GiB || big.Cap > 6 * GiB
            || small.Jobs != 2 || small.Cap < 3 * GiB || small.Cap > 4 * GiB
            || tiny.Jobs != 1 || tiny.Cap != 3 * GiB
            || forced.Jobs != 4 || forced.Cap != 8 * GiB)
            throw new InvalidDataException($"Unexpected converter plans: {big}, {small}, {tiny}, {forced}.");

        var staging = Path.Combine(Path.GetTempPath(), "animestudio-slices-" + Guid.NewGuid().ToString("N"));
        try
        {
            // Range 0 stopped at its memory cap (resumeAt 5) and was continued from 5; range 1 ran whole.
            foreach (var (name, own, resumeAt) in new[] { ("000-0000000", "a", "5"), ("000-0000005", "b", "null"), ("001-0000000", "c", "null") })
            {
                var dir = Path.Combine(staging, ".slices", name);
                Directory.CreateDirectory(Path.Combine(dir, "Texture2D"));
                File.WriteAllText(Path.Combine(dir, "Texture2D", $"{own}.png"), "x");
                File.WriteAllText(Path.Combine(dir, "Texture2D", "shared.png"), "x");
                var manifest = Path.Combine(dir, "_export-manifest.jsonl");
                File.WriteAllLines(manifest, new[]
                {
                    $"{{\"kind\":\"output\",\"output\":\"Texture2D/{own}.png\"}}",
                    $"{{\"kind\":\"summary\",\"schemaVersion\":1,\"complete\":true,\"outputRoot\":\"x\",\"outputCount\":1,\"excludedCount\":0,\"exactOnly\":false,\"resumeAt\":{resumeAt}}}",
                });
                if (EndfieldDecompileGame.ReadResumeAt(manifest) != (resumeAt == "null" ? null : 5))
                    throw new InvalidDataException("resumeAt was not read back from the manifest summary.");
            }
            EndfieldDecompileGame.MergeSlices(staging);
            var files = Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(staging, f).Replace('\\', '/')).OrderBy(f => f, StringComparer.Ordinal).ToArray();
            if (!files.SequenceEqual(new[] { "Texture2D/a.png", "Texture2D/b.png", "Texture2D/c.png", "Texture2D/shared.png", "_export-manifest.jsonl" }))
                throw new InvalidDataException("Merged ranges: " + string.Join(", ", files));
            var merged = Path.Combine(staging, "_export-manifest.jsonl");
            var summary = JsonDocument.Parse(File.ReadLines(merged).Last()).RootElement;
            if (File.ReadAllLines(merged).Length != 4 || EndfieldDecompileGame.ReadBundleExportIssue(merged) != null
                || summary.GetProperty("outputCount").GetInt64() != 3 || summary.TryGetProperty("resumeAt", out _))
                throw new InvalidDataException("The merged manifest does not combine the range summaries.");
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    private static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "decompile-resume")
        {
            TestExportSlices();
            TestEndfieldFullDecompileResume();
            TestEndfieldUsmStreamingExport();
            TestEndfieldFacBoneTrs();
            Console.WriteLine("Full decompile resume and streaming video fixtures passed.");
            return 0;
        }
        if (args.Length == 1 && args[0] == "document-store")
        {
            DocumentStoreTests.Run();
            Console.WriteLine("Document store fixtures passed");
            return 0;
        }
        if (args.Length == 1 && args[0] == "wwise")
        {
            TestEndfieldAudioLanguageSelection();
            VideoDialogTests.Run();
            WwiseIndexTests.Run();
            return 0;
        }
        if (args.Length == 1 && args[0] == "resource-export")
        {
            ResourceExportTests.Run();
        WwiseIndexTests.Run();
            return 0;
        }
        if (args.Length == 1 && args[0] == "unity-project")
        {
            UnityProjectTests.Run();
            return 0;
        }
        if (args.Length == 1 && args[0] == "flatbuffers")
        {
            EndfieldFlatBufferTests.Run();
            return 0;
        }
        if (args.Length == 1 && args[0] == "spark-buffer")
        {
            EndfieldSparkBufferTests.Run();
            Console.WriteLine("SparkBuffer fixtures passed");
            return 0;
        }
        if (args.Length == 5 && args[0] == "fbx-export")
            return FbxExportProbe.Run(args[1], args[2], args[3], args[4]);
        if (args.Length == 1 && args[0] == "mesh-collision")
            return MeshCollisionTests.Run();
        if (args.Length == 1 && args[0] == "packed-dump-stress")
        {
            return RunPackedDumpStress();
        }
        if (args.Length >= 4 && string.Equals(args[0], "table-sweep", StringComparison.OrdinalIgnoreCase))
        {
            return RunTableSweep(args[1], args[2], args[3], args.Length >= 5 ? args[4] : null);
        }
        if (args.Length >= 2 && string.Equals(args[0], "document-store-fixture", StringComparison.OrdinalIgnoreCase))
        {
            return DocumentStoreTests.WriteFixture(args[1]);
        }
        if (args.Length >= 3 && string.Equals(args[0], "lua-sweep", StringComparison.OrdinalIgnoreCase))
        {
            return RunLuaSweep(args[1], args[2]);
        }
        TestStringCacheCollisionSafety();
        UnityProjectTests.Run();
        VideoDialogTests.Run();
        TestEndfieldFactoryDataTextDecoding();
        TestEndfieldStoryGraphs();
        TestCodeIndexViews();
        TestReleaseInfo();
        TestProtocolDatabase();
        TestProtocolWireAttributes();
        EndfieldFeatureCatalogueTests.Run();
        MessageFieldTrackerTests.Run();
        TestEndfieldFileTree();
        TestTexture2DNativeMipLayout();
        TestEnemySettlementBattleGraphPayload();
        TestObservedEnemySettlementBattleGraphVariants();
        TestEnemySettlementBattleGraphPayloadRejectsTrailingBytes();
        TestObservedEnemyCastSkillResponsePayload();
        TestTruncatedEnemyCastSkillResponseReportsExactCursor();
        TestObservedEnemySimpleAttackPayloads();
        TestObservedEnemyCheckGameplayTagPayload();
        TestObservedUIToggleSetValuePayload();
        TestExactGuideRemainingPayloads();
        TestExactGuideCameraBlendPayloads();
        TestExactCameraControlLockEnemyPayloads();
        TestExactAbilitySystemForEnemyPartPayload();
        TestExactEnemyPartsRootPayload();
        TestExactOnlyGateMarkerDetection();
        TestManagedReferenceRegistryValidation();
        TestManagedReferenceRegistryTypeTreeGate();
        TestValidationFailureRegistryRecovery();
        TestAbilitySystemModeWeaponVisibilityProfile();
        TestAbilitySystemSkillDataBundleExactSerializedLayout();
        TestLineFollowerSerializedTypeTreeLayout();
        TestEndfieldVfsTerrainTypeRegistry();
        TestEndfieldVfsUnknownTypePreservation();
        TestEndfieldVfsIntegrityGuards();
        TestEndfieldVfsCatalogInvariants();
        TestEndfieldVfsMd5Verification();
        TestEndfieldVfsAuditSyntheticFixtures();
        TestEndfieldVfsExtractDecoderTable();
        TestEndfieldBundleAssetSelection();
        TestFfmpegResolution();
        TestEndfieldVfsExtractCoverageAndResume();
        TestHistoricalTrailerAndPathHash();
        TestLegacyChunkDigestRule();
        TestCabMapsUseListedBundlesOnly();
        TestEndfieldFullDecompileResume();
        TestEndfieldUsmStreamingExport();
        TestEndfieldJsonLipBlocks();
        TestEndfieldAudioAuditConditionalMissing();
        IFixPatchDecoderTests.Run();
        EndfieldIrradianceVolumeTests.Run();
        EndfieldDynamicSceneTreeTests.Run((root, file, bytes) => WriteAuditBlock(root, EndfieldVfsBlockType.DynamicStreaming, file, bytes));
        EndfieldServerAssetsTests.Run();
        StreamExtensionsTests.Run();
        BundleFileTests.Run();
        VFSDirectoryInfoTests.Run();
        VFSFileType5Tests.Run();
        VFSFile0x80Tests.Run();
        HGShaderCodeArchiveTests.Run();
        VFSInnerStructureTests.Run();
        TestEndfieldCompressDataRecords();
        TestEndfieldCompressDataRejectsMalformedContainers();
        TestEndfieldCompressDataCliOutput();
        TestEndfieldLuaDecoderObservedWrappers();
        TestLuaBlockPlainDocumentOutput();
        TestEndfieldLuaDecoderRejectsMalformedFrames();
        TestEndfieldUsmInspectionAndFramingGuards();
        EndfieldSparkBufferTests.Run();
        EndfieldAkpkTests.Run();
        EndfieldAclClipTests.Run();
        NativeLibraryTests.Run();
        CabMapFallbackTests.Run();
        ResourceExportTests.Run();
        WwiseIndexTests.Run();
        DocumentStoreTests.Run();
        Il2CppTests.Run();
        TestMissingChunksFromSupplementCache();
        Console.WriteLine("Managed-reference and VFS recovery tests passed.");
        return 0;
    }

    private static void TestStringCacheCollisionSafety()
    {
        const string first = "asset/test_956a9f617d.asset";
        const string second = "asset/test_9f360143da.asset";
        AssertEqual(CRC.CalculateDigestUTF8(first), CRC.CalculateDigestUTF8(second),
            "AssetMap CRC32 collision fixture");

        var firstEntry = new AssetEntry { Container = first };
        var secondEntry = new AssetEntry { Container = second };
        AssertEqual(first, firstEntry.Container, "first AssetMap container");
        AssertEqual(second, secondEntry.Container, "distinct colliding AssetMap container");
        AssertEqual(false, ReferenceEquals(firstEntry.Container, secondEntry.Container),
            "colliding AssetMap paths remain distinct");
        AssertEqual(true, ReferenceEquals(firstEntry.Container, StringCache.Get(new string(first.ToCharArray()))),
            "exact AssetMap path still interns");
        AssertEqual<string?>(null, StringCache.Get(null), "null AssetMap path");
    }

    private static void TestTexture2DNativeMipLayout()
    {
        const int clothNormalPayloadLength = 5_592_432;
        AssertEqual(
            true,
            Texture2DNativeMipLayout.TryCreate(
                TextureFormat.BC5,
                2048,
                2048,
                12,
                0,
                1,
                2,
                clothNormalPayloadLength,
                out var bc5Mips),
            "BC5 native mip layout support");
        AssertEqual(12, bc5Mips.Count, "BC5 native mip count");
        AssertEqual(4_194_304, bc5Mips[0].ByteSize, "BC5 first mip block bytes");
        AssertEqual(4_194_304, bc5Mips[1].Offset, "BC5 second mip offset");
        AssertEqual(16, bc5Mips[^1].ByteSize, "BC5 terminal 1x1 block bytes");
        AssertEqual(clothNormalPayloadLength, bc5Mips[^1].Offset + bc5Mips[^1].ByteSize, "BC5 exact payload end");

        AssertEqual(
            true,
            Texture2DNativeMipLayout.TryCreate(
                TextureFormat.BC7,
                3,
                5,
                1,
                0,
                1,
                2,
                32,
                out var bc7OddDimensions),
            "BC7 shared block layout support");
        AssertEqual(32, bc7OddDimensions[0].ByteSize, "BC7 rounded-up block dimensions");
        AssertEqual(
            true,
            Texture2DNativeMipLayout.TryCreate(
                TextureFormat.BC5,
                1,
                1,
                1,
                0,
                1,
                2,
                16,
                out var onePixel),
            "BC5 minimum block layout");
        AssertEqual(16, onePixel[0].ByteSize, "BC5 minimum block bytes");
        AssertEqual(
            false,
            Texture2DNativeMipLayout.TryCreate(
                TextureFormat.RGBA32,
                4,
                4,
                1,
                0,
                1,
                2,
                64,
                out _),
            "unsupported native mip format remains unvalidated");

        AssertThrowsWithMessage<InvalidDataException>(
            () => Texture2DNativeMipLayout.TryCreate(TextureFormat.BC5, 2048, 2048, 12, 0, 1, 2, clothNormalPayloadLength - 1, out _),
            "totals 5592432 bytes",
            "BC5 truncated payload rejection");
        AssertThrowsWithMessage<InvalidDataException>(
            () => Texture2DNativeMipLayout.TryCreate(TextureFormat.BC5, 2048, 2048, 12, 0, 1, 2, clothNormalPayloadLength + 1, out _),
            "payload has 5592433 bytes",
            "BC5 trailing payload rejection");
        AssertThrowsWithMessage<InvalidDataException>(
            () => Texture2DNativeMipLayout.TryCreate(TextureFormat.BC5, 0, 2048, 12, 0, 1, 2, clothNormalPayloadLength, out _),
            "positive",
            "BC5 invalid dimensions rejection");
        AssertThrowsWithMessage<InvalidDataException>(
            () => Texture2DNativeMipLayout.TryCreate(TextureFormat.BC5, 2048, 2048, 13, 0, 1, 2, clothNormalPayloadLength, out _),
            "exceeds the 12-level chain",
            "BC5 excessive mip count rejection");
        AssertThrowsWithMessage<InvalidDataException>(
            () => Texture2DNativeMipLayout.TryCreate(TextureFormat.BC5, 2048, 2048, 12, 1, 1, 2, clothNormalPayloadLength, out _),
            "unstripped",
            "BC5 stripped mip rejection");
        AssertThrowsWithMessage<InvalidDataException>(
            () => Texture2DNativeMipLayout.TryCreate(TextureFormat.BC5, 2048, 2048, 12, 0, 2, 2, clothNormalPayloadLength, out _),
            "single-image",
            "BC5 multiple-image rejection");
        AssertThrowsWithMessage<InvalidDataException>(
            () => Texture2DNativeMipLayout.TryCreate(TextureFormat.BC5, 2048, 2048, 12, 0, 1, 3, clothNormalPayloadLength, out _),
            "single-image",
            "BC5 non-2D rejection");
    }

    private static int RunLuaSweep(string inputPath, string outputPath)
    {
        var raw = File.ReadAllBytes(inputPath);
        var text = raw.Length >= 2 && raw[0] == 0xFF && raw[1] == 0xFE
            ? System.Text.Encoding.Unicode.GetString(raw, 2, raw.Length - 2)
            : System.Text.Encoding.UTF8.GetString(raw);
        var rows = new List<Dictionary<string, object?>>();
        var wrapperCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var statusCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var failureCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var totalSourceBytes = 0L;
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var jsonLine = line.TrimEnd('\r').TrimStart();
            if (!jsonLine.StartsWith("{", StringComparison.Ordinal))
            {
                continue;
            }
            using var document = JsonDocument.Parse(jsonLine);
            var root = document.RootElement;
            var fileName = root.GetProperty("fileName").GetString() ?? string.Empty;
            var source = Convert.FromBase64String(root.GetProperty("dataBase64").GetString() ?? string.Empty);
            totalSourceBytes += source.Length;
            var row = new Dictionary<string, object?>
            {
                ["fileName"] = fileName,
                ["sourceLength"] = source.Length,
                ["declaredLength"] = root.TryGetProperty("length", out var declared) ? declared.GetInt64() : null,
            };
            try
            {
                var result = EndfieldLuaDecoder.Decode(source, fileName);
                var variant = result.WrapperVariant == EndfieldLuaWrapperVariant.Base64Xxtea
                    ? "base64_xxtea"
                    : "plain_utf8";
                Increment(wrapperCounts, variant);
                Increment(statusCounts, result.TerminalStatus);
                row["wrapperVariant"] = variant;
                row["terminalStatus"] = result.TerminalStatus;
                row["sourceSha256"] = result.SourceSha256;
                row["decodedSha256"] = result.DecodedSha256;
                row["decodedLength"] = result.DecodedBytes.Length;
                row["cipherLength"] = result.CipherBytes.Length;
                if (result.CipherBytes.Length != 0)
                {
                    row["cipherSha256"] = result.CipherSha256;
                }
                if (result.LexicalIndex is not null)
                {
                    row["lexical"] = new Dictionary<string, object?>
                    {
                        ["valid"] = result.LexicalIndex.IsValid,
                        ["tokenCount"] = result.LexicalIndex.TokenCount,
                        ["identifierCount"] = result.LexicalIndex.IdentifierCount,
                        ["callCount"] = result.LexicalIndex.CallCount,
                        ["stringCount"] = result.LexicalIndex.StringCount,
                    };
                }
            }
            catch (EndfieldLuaDecodeException e)
            {
                Increment(failureCounts, e.Code);
                row["terminalStatus"] = "failed";
                row["failure"] = new Dictionary<string, object?>
                {
                    ["code"] = e.Code,
                    ["offset"] = e.Offset,
                    ["message"] = e.Message,
                };
            }
            rows.Add(row);
        }

        var report = new Dictionary<string, object?>
        {
            ["schemaVersion"] = "lua-vfs-certification-v1",
            ["source"] = new Dictionary<string, object?>
            {
                ["streamJsonl"] = inputPath,
                ["sourceEncoding"] = raw.Length >= 2 && raw[0] == 0xFF && raw[1] == 0xFE ? "utf-16le" : "utf-8",
            },
            ["totals"] = new Dictionary<string, object?>
            {
                ["inputRows"] = rows.Count,
                ["sourceBytes"] = totalSourceBytes,
                ["decodedRows"] = rows.Count(row => row.ContainsKey("decodedSha256")),
                ["failures"] = rows.Count(row => row.ContainsKey("failure")),
            },
            ["wrapperVariants"] = wrapperCounts,
            ["terminalStatuses"] = statusCounts,
            ["failuresByCode"] = failureCounts,
            ["rows"] = rows,
        };
        var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
        var parent = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
        }
        File.WriteAllText(outputPath, json, new UTF8Encoding(false));
        Console.WriteLine($"Lua certification: {rows.Count} rows, {wrapperCounts.GetValueOrDefault("base64_xxtea")} Base64+XXTEA, {wrapperCounts.GetValueOrDefault("plain_utf8")} plain UTF-8, {rows.Count(row => row.ContainsKey("failure"))} failures");
        return rows.Any(row => row.ContainsKey("failure")) ? 1 : 0;
    }

    private static int RunTableSweep(
        string primaryAssetsPath,
        string fallbackAssetsPath,
        string outputPath,
        string? inputSetSha256)
    {
        var rows = new List<Dictionary<string, object?>>();
        var sourceCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var statusCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var declaredBytes = 0L;
        var actualBytes = 0L;
        EndfieldVfsBlockMainInfo blockInfo;

        try
        {
            var loader = new EndfieldVfsLoader(primaryAssetsPath, fallbackAssetsPath);
            blockInfo = loader.LoadBlockInfo(EndfieldVfsBlockType.Table);
            foreach (var chunk in blockInfo.Chunks)
            {
                foreach (var file in chunk.Files)
                {
                    declaredBytes = checked(declaredBytes + file.Length);
                    var row = new Dictionary<string, object?>
                    {
                        ["virtualPath"] = file.FileName,
                        ["chunk"] = chunk.FileName,
                        ["offset"] = file.Offset,
                        ["declaredLength"] = file.Length,
                        ["encrypted"] = file.UseEncrypt,
                        ["status"] = "failed",
                    };
                    string? chunkPath = null;
                    byte[]? data = null;
                    try
                    {
                        chunkPath = loader.ResolveChunkPath(EndfieldVfsBlockType.Table, chunk);
                        var primaryVfs = Path.GetFullPath(Path.Combine(primaryAssetsPath, "VFS"))
                            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                            + Path.DirectorySeparatorChar;
                        var fallbackVfs = Path.GetFullPath(Path.Combine(fallbackAssetsPath, "VFS"))
                            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                            + Path.DirectorySeparatorChar;
                        var fullChunkPath = Path.GetFullPath(chunkPath);
                        var source = fullChunkPath.StartsWith(primaryVfs, StringComparison.OrdinalIgnoreCase)
                            ? "primary"
                            : fullChunkPath.StartsWith(fallbackVfs, StringComparison.OrdinalIgnoreCase)
                                ? "fallback"
                                : "unknown";
                        row["source"] = source;
                        row["physicalChunk"] = fullChunkPath;
                        Increment(sourceCounts, source);
                        data = loader.ExtractFileToBytes(
                            EndfieldVfsBlockType.Table,
                            chunk,
                            file,
                            verifyMd5: true);
                        row["actualBytesRead"] = data.Length;
                        actualBytes = checked(actualBytes + data.Length);
                        var parsed = EndfieldSparkBuffer.ParseBytes(data);
                        row["status"] = "boundary_verified";
                        row["rootName"] = parsed.Name;
                        row["exactEof"] = true;
                        Increment(statusCounts, "boundary_verified");
                    }
                    catch (EndfieldSparkBufferException exception)
                    {
                        row["actualBytesRead"] = data?.Length ?? 0;
                        row["exactEof"] = false;
                        row["diagnostic"] = new Dictionary<string, object?>
                        {
                            ["code"] = "sparkbuffer_parse_failed",
                            ["message"] = exception.Message,
                        };
                        Increment(statusCounts, "failed");
                    }
                    catch (Exception exception)
                    {
                        row["actualBytesRead"] = data?.Length ?? 0;
                        row["exactEof"] = false;
                        row["diagnostic"] = new Dictionary<string, object?>
                        {
                            ["code"] = exception is EndfieldVfsException
                                ? "vfs_read_failed"
                                : "unexpected_failure",
                            ["message"] = exception.Message,
                        };
                        Increment(statusCounts, "failed");
                    }
                    rows.Add(row);
                }
            }
        }
        catch (Exception exception)
        {
            var failureReport = new Dictionary<string, object?>
            {
                ["schemaVersion"] = "table-sparkbuffer-sweep-v1",
                ["inputSetSha256"] = inputSetSha256 ?? string.Empty,
                ["status"] = "failed",
                ["failure"] = exception.Message,
                ["rows"] = rows,
            };
            WriteJsonReport(outputPath, failureReport);
            Console.Error.WriteLine($"Table/SparkBuffer sweep failed: {exception.Message}");
            return 1;
        }

        var failed = statusCounts.GetValueOrDefault("failed");
        var reportComplete = failed == 0 && rows.Count == blockInfo.GroupFileInfoNum;
        var report = new Dictionary<string, object?>
        {
            ["schemaVersion"] = "table-sparkbuffer-sweep-v1",
            ["inputSetSha256"] = inputSetSha256,
            ["primaryAssets"] = Path.GetFullPath(primaryAssetsPath),
            ["fallbackAssets"] = Path.GetFullPath(fallbackAssetsPath),
            ["block"] = new Dictionary<string, object?>
            {
                ["numericId"] = blockInfo.BlockTypeValue,
                ["name"] = blockInfo.BlockType.GetName(),
                ["groupConfigName"] = blockInfo.GroupConfigName,
                ["groupConfigHashName"] = blockInfo.GroupConfigHashName,
                ["metadataVersion"] = blockInfo.Version,
                ["declaredFileCount"] = blockInfo.GroupFileInfoNum,
                ["declaredChunkCount"] = blockInfo.Chunks.Count,
                ["declaredLogicalBytes"] = declaredBytes,
                ["declaredChunkBytes"] = blockInfo.GroupChunksLength,
            },
            ["totals"] = new Dictionary<string, object?>
            {
                ["fileCount"] = rows.Count,
                ["boundaryVerified"] = statusCounts.GetValueOrDefault("boundary_verified"),
                ["failed"] = failed,
                ["declaredBytes"] = declaredBytes,
                ["actualBytesRead"] = actualBytes,
                ["sourceCounts"] = sourceCounts,
                ["statusCounts"] = statusCounts,
            },
            ["complete"] = reportComplete,
            ["rows"] = rows,
        };
        WriteJsonReport(outputPath, report);
        Console.WriteLine(
            $"Table/SparkBuffer sweep: {rows.Count}/{blockInfo.GroupFileInfoNum} files, "
            + $"{statusCounts.GetValueOrDefault("boundary_verified")} boundary_verified, {failed} failed, "
            + $"{declaredBytes} declared bytes, {actualBytes} bytes read");
        return reportComplete ? 0 : 1;
    }

    private static void WriteJsonReport(string outputPath, Dictionary<string, object?> report)
    {
        var parent = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
        }
        File.WriteAllText(
            outputPath,
            JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }),
            new UTF8Encoding(false));
    }

    private static void Increment(Dictionary<string, int> counts, string key)
    {
        counts[key] = counts.GetValueOrDefault(key) + 1;
    }

    private static void TestEndfieldLuaDecoderObservedWrappers()
    {
        // Exact bytes from the installed VFS corpus. The outer payload is
        // UTF-8 Base64; the 8-byte ciphertext decrypts to one LF byte plus
        // the XXTEA logical-length word.
        var observed = EndfieldLuaDecoder.Decode(
            System.Text.Encoding.UTF8.GetBytes("opkmRFNE6wo="),
            "Data/LuaScripts/Const/DialogConst.lua");
        AssertEqual(EndfieldLuaWrapperVariant.Base64Xxtea, observed.WrapperVariant, "observed Lua wrapper");
        AssertBytesEqual(new byte[] { 0x0A }, observed.DecodedBytes, "observed Lua plaintext");
        AssertEqual("decoded_lua_lexical_index", observed.TerminalStatus, "observed Lua terminal status");
        if (observed.LexicalIndex is null || !observed.LexicalIndex.IsValid)
        {
            throw new InvalidOperationException("observed Lua source must pass lexical validation");
        }
        AssertEqual(0, observed.LexicalIndex.TokenCount, "empty observed Lua token count");

        var markdown = EndfieldLuaDecoder.Decode(
            System.Text.Encoding.UTF8.GetBytes("# ChangePortableDeviceCtrl\r\n\r\n说明\n"),
            "Data/LuaScripts/UI/Panels/ChangePortableDevice/ChangePortableDeviceCtrl.md");
        AssertEqual(EndfieldLuaWrapperVariant.PlainUtf8, markdown.WrapperVariant, "observed plain wrapper");
        AssertBytesEqual(
            System.Text.Encoding.UTF8.GetBytes("# ChangePortableDeviceCtrl\r\n\r\n说明\n"),
            markdown.DecodedBytes,
            "plain wrapper preserves bytes");
        AssertEqual("plain_utf8_non_lua", markdown.TerminalStatus, "plain wrapper terminal status");
        if (markdown.CipherBytes.Length != 0 || markdown.LexicalIndex is not null)
        {
            throw new InvalidOperationException("plain wrapper must not claim XXTEA or Lua semantics");
        }
    }

    private static void TestLuaBlockPlainDocumentOutput()
    {
        var root = Directory.CreateTempSubdirectory("animestudio-lua-document-");
        try
        {
            var relativeName = Path.Combine("docs", "Readme.md");
            var payload = Encoding.UTF8.GetBytes("# Notes\r\n\r\nRésumé\r\n");
            var path = EndfieldDumpProcessors.ProcessLuaFile(payload, relativeName, root.FullName);
            AssertEqual(Path.Combine(root.FullName, "Lua", relativeName), path, "plaintext Lua block output name");
            AssertBytesEqual(payload, File.ReadAllBytes(path), "plaintext Lua block output bytes");
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static void TestEndfieldLuaDecoderRejectsMalformedFrames()
    {
        AssertThrowsWithMessage<EndfieldLuaDecodeException>(
            () => EndfieldLuaDecoder.Decode(
                System.Text.Encoding.UTF8.GetBytes("not!"),
                "Data/LuaScripts/Bad.lua"),
            "lua.wrapper.base64.character",
            "strict Lua wrapper rejects invalid Base64 characters");
        AssertThrowsWithMessage<EndfieldLuaDecodeException>(
            () => EndfieldLuaDecoder.Decode(
                System.Text.Encoding.UTF8.GetBytes("AAAA"),
                "Data/LuaScripts/Short.lua"),
            "lua.wrapper.xxtea.frame",
            "strict Lua wrapper rejects short XXTEA frames");

        var corruptedCipher = Convert.FromBase64String("opkmRFNE6wo=");
        corruptedCipher[0] ^= 0x80;
        AssertThrowsWithMessage<EndfieldLuaDecodeException>(
            () => EndfieldLuaDecoder.Decode(
                System.Text.Encoding.UTF8.GetBytes(Convert.ToBase64String(corruptedCipher)),
                "Data/LuaScripts/Corrupt.lua"),
            "lua.xxtea.",
            "strict Lua wrapper rejects wrong-key/corrupt output");

        var lexical = EndfieldLuaLexicalScanner.Scan("return broken(");
        AssertEqual(false, lexical.IsValid, "lexical negative fixture status");
        AssertEqual("lua.lexical.unclosed_delimiter", lexical.DiagnosticCode, "lexical negative fixture diagnostic");
        AssertEqual(13, lexical.DiagnosticOffset, "lexical negative fixture offset");
    }

    private static void TestEndfieldUsmInspectionAndFramingGuards()
    {
        var valid = BuildSyntheticUsm(
            BuildUsmBlock("CRID", 0, payloadLength: 0),
            BuildUsmBlock("@SFV", 0, payloadLength: 16));
        var inspection = EndfieldUsmConverter.Inspect(valid);
        AssertEqual((long)valid.Length, inspection.ByteLength, "USM inspected byte length");
        AssertEqual(2, inspection.BlockCount, "USM inspected block count");
        AssertEqual(1, inspection.BlockCounts["@SFV"], "USM video block count");
        AssertEqual((byte)0, inspection.VideoStreamIds[0], "USM video stream identity");

        var unknown = (byte[])valid.Clone();
        unknown[32] = (byte)'Z';
        AssertThrowsWithMessage<EndfieldVfsException>(
            () => EndfieldUsmConverter.Inspect(unknown),
            "unknown block id",
            "USM rejects unknown outer block");

        var missingFirstCrid = BuildSyntheticUsm(
            BuildUsmBlock("@SFV", 0, payloadLength: 0),
            BuildUsmBlock("CRID", 0, payloadLength: 0));
        AssertThrowsWithMessage<EndfieldVfsException>(
            () => EndfieldUsmConverter.Inspect(missingFirstCrid),
            "first block must be CRID",
            "USM requires CRID as the first outer block");

        var truncated = valid[..^1];
        AssertThrowsWithMessage<EndfieldVfsException>(
            () => EndfieldUsmConverter.Inspect(truncated),
            "overruns input",
            "USM rejects short final block");

        var invalidHeader = BuildSyntheticUsm(
            BuildUsmBlock("CRID", 0, payloadLength: 20, headerSize: 4),
            BuildUsmBlock("@SFV", 0, payloadLength: 0));
        AssertThrowsWithMessage<EndfieldVfsException>(
            () => EndfieldUsmConverter.Inspect(invalidHeader),
            "invalid header size",
            "USM rejects undersized block header");

        var unobservedHeader = BuildSyntheticUsm(
            BuildUsmBlock("CRID", 0, payloadLength: 4, headerSize: 20),
            BuildUsmBlock("@SFV", 0, payloadLength: 0));
        AssertThrowsWithMessage<EndfieldVfsException>(
            () => EndfieldUsmConverter.Inspect(unobservedHeader),
            "expected=24",
            "USM rejects unobserved block header size");

        var multipleVideoStreams = BuildSyntheticUsm(
            BuildUsmBlock("CRID", 0, payloadLength: 0),
            BuildUsmBlock("@SFV", 0, payloadLength: 0),
            BuildUsmBlock("@SFV", 1, payloadLength: 0));
        AssertThrowsWithMessage<EndfieldVfsException>(
            () => EndfieldUsmConverter.Inspect(multipleVideoStreams),
            "multiple video streams",
            "USM rejects silently merged video streams");

        var multipleAudioStreams = BuildSyntheticUsm(
            BuildUsmBlock("CRID", 0, payloadLength: 0),
            BuildUsmBlock("@SFV", 0, payloadLength: 0),
            BuildUsmBlock("@SFA", 0, payloadLength: 0),
            BuildUsmBlock("@SFA", 1, payloadLength: 0));
        AssertThrowsWithMessage<EndfieldVfsException>(
            () => EndfieldUsmConverter.Inspect(multipleAudioStreams),
            "multiple audio streams",
            "USM rejects silently merged audio streams");
    }

    private static byte[] BuildSyntheticUsm(params byte[][] blocks)
    {
        using var output = new MemoryStream();
        foreach (var block in blocks)
        {
            output.Write(block);
        }
        return output.ToArray();
    }

    private static byte[] BuildUsmBlock(string id, byte streamId, int payloadLength, int headerSize = 24)
    {
        var body = new byte[headerSize + payloadLength];
        BinaryPrimitives.WriteUInt16BigEndian(body.AsSpan(0, 2), checked((ushort)headerSize));
        body[4] = streamId;
        var idBytes = Encoding.ASCII.GetBytes(id);
        using var output = new MemoryStream();
        output.Write(idBytes);
        var size = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(size, checked((uint)body.Length));
        output.Write(size);
        output.Write(body);
        return output.ToArray();
    }

    private static void TestEndfieldVfsTerrainTypeRegistry()
    {
        AssertEqual((byte)22, (byte)EndfieldVfsBlockType.Terrain, "Terrain VFS type ID");
        AssertEqual("Terrain", EndfieldVfsBlockType.Terrain.GetName(), "Terrain VFS type name");
        AssertEqual(
            "F84BF5E6",
            EndfieldVfsHash.VfsBlockHash("Terrain", EndfieldVfsKeys.UnityHashSecret),
            "Terrain VFS block hash");
        if (!EndfieldVfsBlockTypes.TryParseCliValue("terrain", out var parsed)
            || parsed != EndfieldVfsBlockType.Terrain)
        {
            throw new InvalidOperationException("Terrain must be selectable by the VFS CLI parser");
        }
        if (!EndfieldVfsBlockTypes.AllDumpable.Contains(EndfieldVfsBlockType.Terrain))
        {
            throw new InvalidOperationException("Terrain must be listed among dumpable VFS types");
        }
    }

    private static void TestEndfieldVfsUnknownTypePreservation()
    {
        const byte blockTypeValue = 222;
        const byte chunkTypeValue = blockTypeValue;
        const byte fileTypeValue = blockTypeValue;
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
        {
            writer.Write(4); // current installed metadata code version
            writer.Write(24764758); // current populated-block metadata version
            writer.Write((ushort)0);
            writer.Write(0L);
            writer.Write(1);
            writer.Write(4L);
            writer.Write(blockTypeValue);
            writer.Write(1); // chunk count
            writer.Write(new byte[16]);
            writer.Write(new byte[16]);
            writer.Write(4L);
            writer.Write(chunkTypeValue);
            writer.Write(0); // MainTag for code version 4
            writer.Write(1); // file count
            writer.Write((ushort)1);
            writer.Write((byte)'x');
            writer.Write(0L);
            writer.Write(new byte[16]);
            writer.Write(new byte[16]);
            writer.Write(0L);
            writer.Write(4L);
            writer.Write(fileTypeValue);
            writer.Write((byte)0); // not encrypted
            writer.Write(0); // FileTag for code version 4
        }

        var parsed = EndfieldVfsLoader.ParseBlockInfo(stream.ToArray(), verifyCrc: false);
        AssertEqual(EndfieldVfsBlockType.Raw, parsed.BlockType, "unknown block enum compatibility");
        AssertEqual(blockTypeValue, parsed.BlockTypeValue, "unknown block ID preservation");
        AssertEqual($"Unknown({blockTypeValue})", EndfieldVfsBlockTypes.GetName(parsed.BlockTypeValue), "unknown block display name");
        AssertEqual(chunkTypeValue, parsed.Chunks[0].BlockTypeValue, "unknown chunk ID preservation");
        AssertEqual(fileTypeValue, parsed.Chunks[0].Files[0].BlockTypeValue, "unknown file ID preservation");
        AssertEqual($"Unknown({fileTypeValue})", EndfieldVfsBlockTypes.GetName(parsed.Chunks[0].Files[0].BlockTypeValue), "unknown file display name");
    }

    private static void TestEndfieldVfsIntegrityGuards()
    {
        AssertThrows<EndfieldVfsException>(
            () => EndfieldVfsLoader.ParseBlockInfo(new byte[] { 11, 0 }, verifyCrc: false),
            "VFS rejects truncated metadata");
        var truncatedMetadata = BuildVfsMetadata(writer =>
        {
            writer.Write(1); // chunk count
            WriteVfsChunk(writer, 1, ("truncated", 0, 1));
        });
        AssertThrows<EndfieldVfsException>(
            () => EndfieldVfsLoader.ParseBlockInfo(truncatedMetadata[..^1], verifyCrc: false),
            "VFS rejects truncation inside a file record");
        AssertThrows<EndfieldVfsException>(
            () => EndfieldVfsLoader.ParseBlockInfo(BuildVfsMetadata(writer => writer.Write(1)), verifyCrc: false),
            "VFS rejects a chunk count larger than remaining metadata");
        AssertThrows<EndfieldVfsException>(
            () => EndfieldVfsLoader.ParseBlockInfo(BuildVfsMetadata(writer => writer.Write(int.MaxValue)), verifyCrc: false),
            "VFS rejects a chunk count overflow");
        AssertThrows<EndfieldVfsException>(
            () => EndfieldVfsLoader.ParseBlockInfo(
                BuildVfsMetadata(writer =>
                {
                    writer.Write(1); // chunk count
                    WriteVfsChunk(writer, -1);
                }),
                verifyCrc: false),
            "VFS rejects a negative chunk length");
        AssertThrows<EndfieldVfsException>(
            () => EndfieldVfsLoader.ParseBlockInfo(
                BuildVfsMetadata(writer =>
                {
                    writer.Write(1); // chunk count
                    WriteVfsChunk(writer, 4, ("out-of-range", 3, 2));
                }),
                verifyCrc: false),
            "VFS rejects a file range beyond its chunk");
        AssertThrows<EndfieldVfsException>(
            () => EndfieldVfsLoader.ParseBlockInfo(
                BuildVfsMetadata(writer =>
                {
                    writer.Write(1); // chunk count
                    WriteVfsChunk(writer, 8, ("first", 0, 5), ("overlap", 4, 2));
                }),
                verifyCrc: false),
            "VFS rejects overlapping file ranges");
        AssertThrows<EndfieldVfsException>(
            () => EndfieldVfsLoader.ParseBlockInfo(
                BuildVfsMetadata(writer =>
                {
                    writer.Write(1); // chunk count
                    WriteVfsChunk(writer, 4, ("negative", 0, -1));
                }),
                verifyCrc: false),
            "VFS rejects a negative file length");
        AssertThrows<EndfieldVfsException>(
            () => EndfieldVfsLoader.ParseBlockInfo(
                BuildVfsMetadata(writer =>
                {
                    writer.Write(1); // chunk count
                    WriteVfsChunkHeader(writer, 0, fileCount: int.MaxValue);
                }),
                verifyCrc: false),
            "VFS rejects a file count overflow");

        AssertThrows<EndfieldVfsException>(
            () => EndfieldVfsLoader.CopyRange(
                new MemoryStream(new byte[] { 1, 2, 3 }),
                new MemoryStream(),
                4,
                cipher: null),
            "VFS rejects a short chunk range read");

        var root = Path.Combine(Path.GetTempPath(), $"animestudio-vfs-integrity-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var loader = new EndfieldVfsLoader(root);
            var missingChunk = new EndfieldVfsChunkInfo
            {
                BlockType = EndfieldVfsBlockType.Terrain,
                BlockTypeValue = (byte)EndfieldVfsBlockType.Terrain,
                Length = 1,
            };
            AssertThrows<EndfieldVfsChunkNotFoundException>(
                () => loader.ResolveChunkPath(EndfieldVfsBlockType.Terrain, missingChunk),
                "VFS reports a missing chunk");

            var contained = EndfieldDumpProcessors.ResolveContainedPath(root, "Table/ok.json");
            if (!contained.StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("VFS output containment accepted an unexpected path");
            }
            AssertThrows<EndfieldVfsException>(
                () => EndfieldDumpProcessors.ResolveContainedPath(root, "../escape.json"),
                "VFS rejects output path traversal");

            WriteEncryptedVfsBlockWithMissingChunk(root);
            AssertCliFailsForSelectedVfsFile(
                new[] { "dump", "--streaming-assets", root, "--block-type", "Terrain", "--output", Path.Combine(root, "dump") },
                "VFS dump fails when a selected chunk is missing");
            AssertCliFailsForSelectedVfsFile(
                new[] { "stream", "--streaming-assets", root, "--block-type", "Terrain" },
                "VFS stream fails when a selected chunk is missing");
            AssertCliFailsForSelectedVfsFile(
                new[] { "vfs-index", "--streaming-assets", root, "--block-type", "Terrain", "--output", Path.Combine(root, "index.json") },
                "VFS index fails when a selected chunk is missing");
            var failedIndexPath = Path.Combine(root, "index.json");
            if (File.Exists(failedIndexPath)
                || Directory.GetFiles(root, ".index.json.*.tmp", SearchOption.TopDirectoryOnly).Length != 0)
            {
                throw new InvalidOperationException("failed VFS index must not publish or retain a temporary output");
            }

            var failedJsonlPath = Path.Combine(root, "index.jsonl");
            AssertCliFailsForSelectedVfsFile(
                new[] { "vfs-index", "--jsonl", "--streaming-assets", root, "--block-type", "Terrain", "--output", failedJsonlPath },
                "VFS JSONL index fails when a selected chunk is missing");
            if (File.Exists(failedJsonlPath)
                || Directory.GetFiles(root, ".index.jsonl.*.tmp", SearchOption.TopDirectoryOnly).Length != 0)
            {
                throw new InvalidOperationException("failed JSONL VFS index must not publish or retain a temporary output");
            }

            var partialIndexPath = Path.Combine(root, "partial-index.json");
            var partialJsonlPath = Path.Combine(root, "partial-index.jsonl");
            foreach (var useJsonLines in new[] { false, true })
            {
                var partialPath = useJsonLines ? partialJsonlPath : partialIndexPath;
                var indexArgs = new List<string>
                {
                    "vfs-index", "--allow-missing-chunks", "--verify-md5", "-s", root, "-b", "Terrain", "-o", partialPath,
                };
                if (useJsonLines)
                    indexArgs.Add("--jsonl");
                if (!EndfieldVfsCli.TryRun(indexArgs.ToArray(), out var partialExit) || partialExit != 0)
                    throw new InvalidOperationException("partial VFS index must publish metadata for a missing chunk");

                var records = useJsonLines ? File.ReadAllLines(partialPath) : Array.Empty<string>();
                var header = JsonSerializer.Deserialize<JsonElement>(useJsonLines ? records.First() : File.ReadAllText(partialPath));
                var summary = useJsonLines ? JsonSerializer.Deserialize<JsonElement>(records.Last()) : header.GetProperty("summary");
                var chunk = useJsonLines
                    ? records.Select(line => JsonSerializer.Deserialize<JsonElement>(line))
                        .Single(row => row.GetProperty("recordType").GetString() == "chunk")
                    : header.GetProperty("blocks")[0].GetProperty("chunks")[0];
                if (!header.GetProperty("allowMissingChunks").GetBoolean()
                    || chunk.GetProperty("exists").GetBoolean()
                    || chunk.GetProperty("source").GetString() != "missing"
                    || summary.GetProperty("missingChunkCount").GetInt32() != 1
                    || summary.GetProperty("missingPayloadFileCount").GetInt32() != 1
                    || summary.GetProperty("missingPayloadBytes").GetInt64() != 1)
                    throw new InvalidOperationException("partial VFS index must retain missing chunk, file, and byte counts");
            }

            var blockName = EndfieldVfsHash.VfsBlockHash("Terrain", EndfieldVfsKeys.UnityHashSecret);
            var chunkPath = Path.Combine(
                root,
                "VFS",
                blockName,
                "00000000000000000000000000000000.chk");
            File.WriteAllBytes(chunkPath, new byte[] { 0x42 });
            var jsonlPath = Path.Combine(root, "index.jsonl");
            AssertCliFailsForSelectedVfsFile(
                new[] { "dump", "--verify-md5", "--streaming-assets", root, "--block-type", "Terrain", "--output", Path.Combine(root, "verify-dump") },
                "VFS dump verifies selected chunk and file MD5 values");
            AssertCliFailsForSelectedVfsFile(
                new[] { "stream", "--verify-md5", "--streaming-assets", root, "--block-type", "Terrain" },
                "VFS stream verifies selected chunk and file MD5 values");
            AssertCliFailsForSelectedVfsFile(
                new[] { "vfs-index", "--verify-md5", "--streaming-assets", root, "--block-type", "Terrain", "--output", Path.Combine(root, "verify-index.json") },
                "VFS index verifies selected chunk and file MD5 values");
            var previousPartialIndex = File.ReadAllBytes(partialIndexPath);
            AssertCliFailsForSelectedVfsFile(
                new[] { "vfs-index", "--allow-missing-chunks", "--verify-md5", "-s", root, "-b", "Terrain", "-o", partialIndexPath },
                "Partial VFS index rejects a present chunk that fails MD5 verification");
            if (!previousPartialIndex.SequenceEqual(File.ReadAllBytes(partialIndexPath)))
                throw new InvalidOperationException("failed partial index must preserve the previous output");
            AssertCliFailsForSelectedVfsFile(
                new[] { "dump", "--allow-missing-chunks", "-s", root, "-b", "Terrain", "-o", Path.Combine(root, "partial-dump") },
                "Missing-chunk tolerance belongs to VFS indexing only");
            if (!EndfieldVfsCli.TryRun(
                    new[] { "vfs-index", "--streaming-assets", root, "--block-type", "Terrain", "--output", failedIndexPath },
                    out var successfulIndexExit)
                || successfulIndexExit != 0
                || !File.Exists(failedIndexPath)
                || Directory.GetFiles(root, ".index.json.*.tmp", SearchOption.TopDirectoryOnly).Length != 0)
            {
                throw new InvalidOperationException("successful VFS index must atomically publish its final output");
            }

            if (!EndfieldVfsCli.TryRun(
                    new[] { "vfs-index", "--jsonl", "--streaming-assets", root, "--block-type", "Terrain", "--output", jsonlPath },
                    out var successfulJsonlExit)
                || successfulJsonlExit != 0
                || !File.Exists(jsonlPath)
                || Directory.GetFiles(root, ".index.jsonl.*.tmp", SearchOption.TopDirectoryOnly).Length != 0)
            {
                throw new InvalidOperationException("successful JSONL VFS index must atomically publish its final output");
            }

            var voiceRoot = Path.Combine(Path.GetTempPath(), $"animestudio-vfs-voice-{Guid.NewGuid():N}");
            var auditAudioRoot = Path.Combine(Path.GetTempPath(), $"animestudio-vfs-audit-audio-{Guid.NewGuid():N}");
            Directory.CreateDirectory(voiceRoot);
            Directory.CreateDirectory(auditAudioRoot);
            try
            {
                WriteEncryptedVfsBlockWithMissingChunk(voiceRoot, EndfieldVfsBlockType.AudioEnglish);
                if (!EndfieldVfsCli.TryRun(
                        new[] { "stream", "--verify-md5", "--streaming-assets", voiceRoot },
                        out var voiceExit)
                    || voiceExit != 0)
                {
                    throw new InvalidOperationException("default-all verification must exclude English voice failures");
                }

                WriteEncryptedVfsBlockWithMissingChunk(auditAudioRoot, EndfieldVfsBlockType.AuditAudio);
                if (!EndfieldVfsCli.TryRun(
                        new[] { "stream", "--verify-md5", "--streaming-assets", auditAudioRoot },
                        out var auditAudioExit)
                    || auditAudioExit != 0)
                {
                    throw new InvalidOperationException(
                        "default-all verification must exclude wholly absent AuditAudio chunks");
                }
                if (!EndfieldVfsCli.TryRun(
                        new[] { "stream", "--verify-md5", "--streaming-assets", auditAudioRoot, "--block-type", "audit-audio" },
                        out var explicitAuditAudioExit)
                    || explicitAuditAudioExit != 0)
                {
                    throw new InvalidOperationException(
                        "explicit AuditAudio verification must conditionally ignore wholly absent chunks");
                }

                WriteAuditBlock(auditAudioRoot, EndfieldVfsBlockType.AuditAudio,
                    "audit/present-but-corrupt.pck", new byte[] { 0x41, 0x42 }, chunkContentMd5: 0);
                AssertCliFailsForSelectedVfsFile(
                    new[] { "stream", "--verify-md5", "--streaming-assets", auditAudioRoot },
                    "present AuditAudio must re-enter normal integrity verification");
            }
            finally
            {
                if (Directory.Exists(voiceRoot))
                {
                    Directory.Delete(voiceRoot, recursive: true);
                }
                if (Directory.Exists(auditAudioRoot))
                {
                    Directory.Delete(auditAudioRoot, recursive: true);
                }
            }
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static void TestEndfieldVfsCatalogInvariants()
    {
        var valid = BuildVfsMetadata(2, 8, writer =>
        {
            writer.Write(1); // chunk count
            WriteVfsChunk(writer, 8, ("first", 0, 5), ("second", 5, 3));
        });
        var parsed = EndfieldVfsLoader.ParseBlockInfo(valid, verifyCrc: false);
        AssertEqual(2, parsed.GroupFileInfoNum, "VFS group file count invariant");
        AssertEqual(8L, parsed.GroupChunksLength, "VFS group chunk length invariant");

        AssertThrowsWithMessage<EndfieldVfsException>(
            () => EndfieldVfsLoader.ParseBlockInfo(
                BuildVfsMetadata(1, 8, writer =>
                {
                    writer.Write(1);
                    WriteVfsChunk(writer, 8, ("first", 0, 5), ("second", 5, 3));
                }),
                verifyCrc: false),
            "group_file_info_num",
            "VFS rejects a group file count mismatch");
        AssertThrowsWithMessage<EndfieldVfsException>(
            () => EndfieldVfsLoader.ParseBlockInfo(
                BuildVfsMetadata(2, 7, writer =>
                {
                    writer.Write(1);
                    WriteVfsChunk(writer, 8, ("first", 0, 5), ("second", 5, 3));
                }),
                verifyCrc: false),
            "group_chunks_length",
            "VFS rejects a group chunk length mismatch");
        AssertThrowsWithMessage<EndfieldVfsException>(
            () => EndfieldVfsLoader.ParseBlockInfo(
                BuildVfsMetadata(2, 2, writer =>
                {
                    writer.Write(1);
                    WriteVfsChunkWithTypes(writer, 2, (byte)EndfieldVfsBlockType.Terrain, 21, ("first", 0, 1), ("second", 1, 1));
                }),
                verifyCrc: false),
            "does not match block type",
            "VFS rejects a file type inconsistent with its block");
        AssertThrowsWithMessage<EndfieldVfsException>(
            () => EndfieldVfsLoader.ParseBlockInfo(
                BuildVfsMetadata(1, 1, writer =>
                {
                    writer.Write(1);
                    WriteVfsChunkWithTypes(writer, 1, 21, 21, ("first", 0, 1));
                }),
                verifyCrc: false),
            "chunk 0 type",
            "VFS rejects a chunk type inconsistent with its block");
        AssertThrowsWithMessage<EndfieldVfsException>(
            () => EndfieldVfsLoader.ParseBlockInfo(
                BuildVfsMetadata(2, 2, writer =>
                {
                    writer.Write(1);
                    WriteVfsChunk(writer, 2, ("duplicate", 0, 1), ("duplicate", 1, 1));
                }),
                verifyCrc: false),
            "duplicate virtual filename",
            "VFS rejects duplicate virtual filenames");

        using var invalidUtf8 = new MemoryStream();
        using (var writer = new BinaryWriter(invalidUtf8, System.Text.Encoding.UTF8, true))
        {
            writer.Write(11);
            writer.Write((ushort)1);
            writer.Write((byte)0xff);
            writer.Write(0L);
            writer.Write(0);
            writer.Write(0L);
            writer.Write((byte)EndfieldVfsBlockType.Terrain);
            writer.Write(0); // chunk count
        }
        AssertThrowsWithMessage<EndfieldVfsException>(
            () => EndfieldVfsLoader.ParseBlockInfo(invalidUtf8.ToArray(), verifyCrc: false),
            "invalid UTF-8",
            "VFS rejects invalid UTF-8 metadata strings");
    }

    private static void TestEndfieldVfsMd5Verification()
    {
        var root = Path.Combine(Path.GetTempPath(), $"animestudio-vfs-md5-{Guid.NewGuid():N}");
        var blockName = EndfieldVfsHash.VfsBlockHash("Terrain", EndfieldVfsKeys.UnityHashSecret);
        var blockDirectory = Path.Combine(root, "VFS", blockName);
        var chunkName = "00000000000000000000000000000000.chk";
        var chunkPath = Path.Combine(blockDirectory, chunkName);
        Directory.CreateDirectory(blockDirectory);
        try
        {
            var payload = new byte[] { 0x42 };
            File.WriteAllBytes(chunkPath, payload);
            var digest = UInt128FromLittleEndian(System.Security.Cryptography.MD5.HashData(payload));
            var chunk = new EndfieldVfsChunkInfo
            {
                Md5Name = 0,
                ContentMd5 = digest,
                Length = payload.Length,
                BlockType = EndfieldVfsBlockType.Terrain,
                BlockTypeValue = (byte)EndfieldVfsBlockType.Terrain,
            };
            var file = new EndfieldVfsFileInfo
            {
                FileName = "payload.bin",
                Offset = 0,
                Length = payload.Length,
                FileDataMd5 = digest,
                BlockType = EndfieldVfsBlockType.Terrain,
                BlockTypeValue = (byte)EndfieldVfsBlockType.Terrain,
            };
            var loader = new EndfieldVfsLoader(root);

            loader.VerifyChunkContentMd5(EndfieldVfsBlockType.Terrain, chunk);
            var verifiedPayload = loader.ExtractFileToBytes(EndfieldVfsBlockType.Terrain, chunk, file, verifyMd5: true);
            if (!payload.SequenceEqual(verifiedPayload))
            {
                throw new InvalidOperationException("VFS verified payload differed from the source bytes");
            }

            // The second check uses the cached physical digest, even after the source changes.
            File.WriteAllBytes(chunkPath, new byte[] { 0x43 });
            loader.VerifyChunkContentMd5(EndfieldVfsBlockType.Terrain, chunk);
            AssertThrowsWithMessage<EndfieldVfsException>(
                () => loader.ExtractFileToBytes(EndfieldVfsBlockType.Terrain, chunk, file, verifyMd5: true),
                "DataMd5 for",
                "VFS rejects a mismatched decrypted file digest");

            var badChunk = new EndfieldVfsChunkInfo
            {
                Md5Name = chunk.Md5Name,
                ContentMd5 = 0,
                Length = chunk.Length,
                BlockType = chunk.BlockType,
                BlockTypeValue = chunk.BlockTypeValue,
            };
            AssertThrowsWithMessage<EndfieldVfsException>(
                () => loader.VerifyChunkContentMd5(EndfieldVfsBlockType.Terrain, badChunk),
                "ContentMd5 for",
                "VFS rejects a mismatched raw chunk digest");
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static void TestEndfieldVfsAuditSyntheticFixtures()
    {
        TestEndfieldVfsAuditCurrentMetadataAndDeterminism();

        var cases = new (string Name, Action<string> Setup, string Expected)[]
        {
            ("crc", root =>
            {
                PrepareAuditCatalog(root);
                WriteAuditMetadata(root, EndfieldVfsBlockType.Terrain,
                    BuildAuditMetadata(EndfieldVfsBlockType.Terrain, writer => writer.Write(0)), corruptCrc: true);
            }, "CRC mismatch"),
            ("unsupported-version", root =>
            {
                PrepareAuditCatalog(root);
                WriteAuditMetadata(root, EndfieldVfsBlockType.Terrain,
                    BuildUnsupportedAuditMetadata());
            }, "unsupported code version"),
            ("count-overflow", root =>
            {
                PrepareAuditCatalog(root);
                WriteAuditMetadata(root, EndfieldVfsBlockType.Terrain,
                    BuildAuditMetadata(EndfieldVfsBlockType.Terrain, writer => writer.Write(int.MaxValue)));
            }, "chunk_count count"),
            ("bounds", root =>
            {
                PrepareAuditCatalog(root);
                var metadata = BuildAuditMetadata(EndfieldVfsBlockType.Terrain, writer =>
                {
                    writer.Write(1);
                    WriteAuditChunkHeader(writer, 4, 1);
                    WriteAuditFile(writer, "out-of-range", 3, 2, 0, 0, EndfieldVfsBlockType.Terrain);
                });
                WriteAuditMetadata(root, EndfieldVfsBlockType.Terrain, metadata);
            }, "invalid file range"),
            ("overlap", root =>
            {
                PrepareAuditCatalog(root);
                var metadata = BuildAuditMetadata(EndfieldVfsBlockType.Terrain, writer =>
                {
                    writer.Write(1);
                    WriteAuditChunkHeader(writer, 8, 2);
                    WriteAuditFile(writer, "first", 0, 5, 0, 0, EndfieldVfsBlockType.Terrain);
                    WriteAuditFile(writer, "overlap", 4, 2, 0, 0, EndfieldVfsBlockType.Terrain);
                });
                WriteAuditMetadata(root, EndfieldVfsBlockType.Terrain, metadata);
            }, "overlapping file ranges"),
            ("duplicate-path", root =>
            {
                PrepareAuditCatalog(root);
                var metadata = BuildAuditMetadata(EndfieldVfsBlockType.Terrain, writer =>
                {
                    writer.Write(1);
                    WriteAuditChunkHeader(writer, 2, 2);
                    WriteAuditFile(writer, "duplicate", 0, 1, 0, 0, EndfieldVfsBlockType.Terrain);
                    WriteAuditFile(writer, "duplicate", 1, 1, 0, 0, EndfieldVfsBlockType.Terrain);
                });
                WriteAuditMetadata(root, EndfieldVfsBlockType.Terrain, metadata);
            }, "duplicate virtual filename"),
            ("normalized-duplicate-path", root =>
            {
                PrepareAuditCatalog(root);
                var physical = new byte[2];
                var chunkDigest = UInt128FromLittleEndian(System.Security.Cryptography.MD5.HashData(physical));
                var fileDigest = UInt128FromLittleEndian(System.Security.Cryptography.MD5.HashData(new byte[1]));
                var metadata = BuildAuditMetadata(EndfieldVfsBlockType.Terrain, 2, 2, writer =>
                {
                    writer.Write(1);
                    WriteAuditChunkHeader(writer, 2, 2, chunkDigest);
                    WriteAuditFile(writer, "same/path.bin", 0, 1, 0, fileDigest, EndfieldVfsBlockType.Terrain);
                    WriteAuditFile(writer, "same\\path.bin", 1, 1, 0, fileDigest, EndfieldVfsBlockType.Terrain);
                });
                WriteAuditMetadata(root, EndfieldVfsBlockType.Terrain, metadata);
                var blockDirectory = Path.Combine(root, "VFS",
                    EndfieldVfsHash.VfsBlockHash(EndfieldVfsBlockType.Terrain.GetName(), EndfieldVfsKeys.UnityHashSecret));
                File.WriteAllBytes(Path.Combine(blockDirectory, "00000000000000000000000000000000.chk"), physical);
            }, "duplicate_logical_path"),
            ("short-read", root =>
            {
                PrepareAuditCatalog(root);
                var payload = new byte[] { 0x41 };
                WriteAuditBlock(root, EndfieldVfsBlockType.Terrain, "short.bin", payload,
                    declaredChunkLength: 2);
            }, "chunk length mismatch"),
            ("chunk-hash-mismatch", root =>
            {
                PrepareAuditCatalog(root);
                var payload = new byte[] { 0x41, 0x42 };
                WriteAuditBlock(root, EndfieldVfsBlockType.Terrain, "hash.bin", payload,
                    chunkContentMd5: 0);
            }, "chunk ContentMd5 mismatch"),
            ("file-hash-mismatch", root =>
            {
                PrepareAuditCatalog(root);
                var payload = new byte[] { 0x41, 0x42 };
                WriteAuditBlock(root, EndfieldVfsBlockType.Terrain, "hash.bin", payload,
                    fileDataMd5: 0);
            }, "file_data_md5_mismatch"),
            ("file-chunk-identity-mismatch", root =>
            {
                PrepareAuditCatalog(root);
                var payload = new byte[] { 0x41, 0x42 };
                WriteAuditBlock(root, EndfieldVfsBlockType.Terrain, "identity.bin", payload,
                    fileChunkMd5: 1);
            }, "file_chunk_identity_mismatch"),
            ("missing-chunk", root =>
            {
                PrepareAuditCatalog(root);
                var payload = new byte[] { 0x41, 0x42 };
                WriteAuditBlock(root, EndfieldVfsBlockType.Terrain, "missing.bin", payload,
                    writeChunk: false);
            }, "missing_both"),
            ("path-traversal", root =>
            {
                PrepareAuditCatalog(root);
                var payload = new byte[] { 0x41, 0x42 };
                WriteAuditBlock(root, EndfieldVfsBlockType.Terrain, "../escape.bin", payload);
            }, "unsafe_logical_path"),
            ("overlay-conflict", root =>
            {
                var fallback = Path.Combine(root, "fallback");
                PrepareAuditCatalog(root);
                PrepareAuditCatalog(fallback);
                WriteAuditBlock(root, EndfieldVfsBlockType.Terrain, "primary.bin", new byte[] { 0x41 });
                WriteAuditBlock(fallback, EndfieldVfsBlockType.Terrain, "fallback.bin", new byte[] { 0x42 });
            }, "overlay_conflict"),
        };

        foreach (var testCase in cases)
        {
            var root = Path.Combine(Path.GetTempPath(), $"animestudio-vfs-audit-{testCase.Name}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            try
            {
                testCase.Setup(root);
                var fallback = testCase.Name == "overlay-conflict"
                    ? Path.Combine(root, "fallback")
                    : null;
                var artifacts = RunAudit(root, testCase.Name, fallback, expectSuccess: false);
                var ledger = ReadGzipText(artifacts.Ledger);
                var summary = File.ReadAllText(artifacts.Summary);
                if (!ledger.Contains(testCase.Expected, StringComparison.Ordinal)
                    && !summary.Contains(testCase.Expected, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"vfs-audit {testCase.Name}: expected ledger diagnostic {testCase.Expected}");
                }
                AssertAuditPublished(artifacts, testCase.Name);
            }
            finally
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, recursive: true);
                }
            }
        }

        TestEndfieldVfsAuditUnknownIdAndExcludedVoice();
        TestEndfieldVfsAuditMissingAuditAudioExclusion();
        TestEndfieldVfsAuditUninstalledBlocks();
    }

    private static void TestEndfieldVfsExtractCoverageAndResume()
    {
        var root = Path.Combine(Path.GetTempPath(), $"animestudio-vfs-extract-{Guid.NewGuid():N}");
        var output = Path.Combine(root, "out");
        Directory.CreateDirectory(root);
        try
        {
            PrepareAuditCatalog(root);
            WriteAuditBlock(root, EndfieldVfsBlockType.Terrain, "Data/Terrain/t.bin", new byte[] { 0x10, 0x20 });
            WriteAuditBlock(root, EndfieldVfsBlockType.Lua, "Data/Lua/README.md", "# notes\n"u8.ToArray());
            // Not a SparkBuffer table: decoding fails, the payload is still written raw and the error recorded.
            WriteAuditBlock(root, EndfieldVfsBlockType.Table, "Data/Table/broken.bytes", new byte[] { 1, 2, 3 });
            WriteAuditBlock(root, EndfieldVfsBlockType.JsonData, "Data/Json/missing.json", new byte[] { 0x7b }, writeChunk: false);

            const byte unknownType = 222;
            const string unknownName = "SyntheticUnknown";
            var unknownHash = EndfieldVfsHash.VfsBlockHash(unknownName, EndfieldVfsKeys.UnityHashSecret);
            var unknownPayload = "{}"u8.ToArray();
            var unknownMd5 = UInt128FromLittleEndian(System.Security.Cryptography.MD5.HashData(unknownPayload));
            WriteAuditMetadata(root, unknownHash, BuildAuditMetadata(unknownName, unknownType, 1, unknownPayload.Length, writer =>
            {
                writer.Write(1);
                WriteAuditChunkHeader(writer, unknownPayload.Length, 1, unknownMd5, (EndfieldVfsBlockType)unknownType);
                WriteAuditFile(writer, "Data/Unknown/x.json", 0, unknownPayload.Length, 0, unknownMd5, (EndfieldVfsBlockType)unknownType);
            }));
            File.WriteAllBytes(Path.Combine(root, "VFS", unknownHash, "00000000000000000000000000000000.chk"), unknownPayload);

            var options = new EndfieldVfsExtract.Options { Primary = root, Output = output, VerifyMd5 = true, Jobs = 2 };
            var first = EndfieldVfsExtract.Extract(options, TextWriter.Null);
            EndfieldVfsExtract.BlockCoverage Block(List<EndfieldVfsExtract.BlockCoverage> run, string name) =>
                run.Single(b => b.BlockType == name);

            AssertEqual(1, Block(first, "Terrain").Raw, "vfs-extract writes Terrain raw");
            AssertEqual(1, Block(first, "Lua").Decoded, "vfs-extract decodes Lua");
            AssertEqual(1, Block(first, "Table").Raw, "vfs-extract keeps an undecodable table raw");
            AssertEqual(1, Block(first, "JsonData").Missing, "vfs-extract reports a missing chunk");
            var unknown = Block(first, "Unknown(222)");
            AssertEqual(false, unknown.KnownBlockType, "unknown block type is flagged");
            AssertEqual(1, unknown.Raw, "unknown block type is extracted, not skipped");
            AssertEqual(1, unknown.Formats["json"], "unknown block payload is sniffed");
            AssertBytesEqual(new byte[] { 0x10, 0x20 }, File.ReadAllBytes(Path.Combine(output, "Terrain", "Data", "Terrain", "t.bin")), "raw payload is byte-exact");
            AssertBytesEqual(unknownPayload, File.ReadAllBytes(Path.Combine(output, $"Unknown_222_{unknownHash}", "Data", "Unknown", "x.json")), "unknown payload is byte-exact");
            var failures = File.ReadAllText(Path.Combine(output, EndfieldVfsExtract.StateDirectoryName, "failures.jsonl"));
            if (!failures.Contains("broken.bytes", StringComparison.Ordinal) || !failures.Contains("sparkbuffer-json:", StringComparison.Ordinal))
                throw new InvalidOperationException("vfs-extract did not record the table decoder failure");
            var summary = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, EndfieldVfsExtract.StateDirectoryName, "summary.json"))).RootElement;
            AssertEqual(1, summary.GetProperty("unknownBlockCount").GetInt32(), "summary counts unknown blocks");

            var second = EndfieldVfsExtract.Extract(options, TextWriter.Null);
            AssertEqual(1, Block(second, "Terrain").Resumed, "completed raw file is resumed");
            AssertEqual(1, Block(second, "Lua").Resumed, "completed decoded file is resumed");
            AssertEqual(1, Block(second, "JsonData").Missing, "missing file is retried, not resumed");
            var failureLines = File.ReadAllLines(Path.Combine(output, EndfieldVfsExtract.StateDirectoryName, "failures.jsonl"));
            AssertEqual(2, failureLines.Length, "only current missing and decoder failures appear after retry");

            var raw = Path.Combine(output, "Terrain", "Data", "Terrain", "t.bin");
            File.WriteAllBytes(raw, [0x10]);
            File.AppendAllText(Path.Combine(output, EndfieldVfsExtract.StateDirectoryName, "ledger.jsonl"), "{\"key\":");
            var third = EndfieldVfsExtract.Extract(options, TextWriter.Null);
            AssertEqual(0, Block(third, "Terrain").Resumed, "truncated payload is extracted again");
            AssertBytesEqual([0x10, 0x20], File.ReadAllBytes(raw), "repaired raw payload");
            var fourth = EndfieldVfsExtract.Extract(options, TextWriter.Null);
            AssertEqual(1, Block(fourth, "Terrain").Resumed, "ledger remains appendable after a torn row");
            AssertEqual(1, Block(fourth, "Terrain").Raw, "resumed output still counts toward raw coverage");

            AssertEqual(2, EndfieldVfsExtract.Run(["vfs-extract", "-s", root, "-o", output, "--verify-md5"]),
                "missing and decoder fallback files cause a nonzero standalone exit");
            options.KeepContainers = true;
            AssertThrowsWithMessage<InvalidDataException>(() => EndfieldVfsExtract.Extract(options, TextWriter.Null), "different inputs",
                "a changed keep-containers policy requires a fresh output");
            AssertThrowsWithMessage<InvalidDataException>(() => EndfieldVfsExtract.Run(["vfs-extract", "-s", root, "--block-hash", "DEADBEEF"]),
                "block directories are missing", "an absent requested VFS block cannot produce a successful empty result");
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private static void TestHistoricalTrailerAndPathHash()
    {
        var metadata = BuildAuditMetadata(EndfieldVfsBlockType.Lua, writer => writer.Write(0));
        byte[] extended = [.. metadata[..^10], 3, 0, 0, 0, .. metadata[^10..], 0, 0, 0, 0];
        BinaryPrimitives.WriteUInt32LittleEndian(extended.AsSpan(extended.Length - 4), EndfieldCrc32.Compute(extended.AsSpan(0, extended.Length - 4)));
        AssertEqual(14, EndfieldVfsLoader.ParseBlockInfo(extended, true).MetadataTrailer.Length, "historical VFS metadata records the protocol and trailer");
        extended[^18] = 42;
        BinaryPrimitives.WriteUInt32LittleEndian(extended.AsSpan(extended.Length - 4), EndfieldCrc32.Compute(extended.AsSpan(0, extended.Length - 4)));
        AssertThrows<EndfieldVfsException>(() => EndfieldVfsLoader.ParseBlockInfo(extended, true), "unknown trailing protocol rejected");

        var payload = new byte[40];
        BinaryPrimitives.WriteInt32LittleEndian(payload, 32);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(8), 12);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(12), 1);
        BinaryPrimitives.WriteUInt64LittleEndian(payload.AsSpan(16), 7);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(32), 2);
        payload[36] = (byte)'A';
        using var output = new StringWriter();
        EndfieldPathHashIndex.WriteJson(payload, output);
        AssertEqual("{\"count\":1,\"entries\":[{\"hash\":\"0000000000000007\",\"path\":\"A\"}]}", output.ToString(), "path hash payload");
        AssertThrows<InvalidDataException>(() => EndfieldPathHashIndex.WriteJson(payload.AsSpan(0, 39), TextWriter.Null), "truncated path hash string rejected");
    }

    private static void TestCabMapsUseListedBundlesOnly()
    {
        var root = Path.Combine(Path.GetTempPath(), $"animestudio-cabmap-slots-{Guid.NewGuid():N}");
        var persistent = Path.Combine(root, "Endfield_Data", "Persistent");
        var streaming = Path.Combine(root, "Endfield_Data", "StreamingAssets");
        try
        {
            // The Persistent metadata lists an updated chunk (1) in the overlay and an unchanged chunk (2) that stays in
            // StreamingAssets. Chunk 2 also keeps a replaced bundle at an unlisted offset, and the overlay folder holds a
            // staged chunk (3) the metadata does not list. Only the listed slots may reach a CAB map.
            var metadata = BuildAuditMetadata(EndfieldVfsBlockType.Bundle, 3, 300, writer =>
            {
                writer.Write(2);
                WriteAuditChunkHeader(writer, 100, 1, blockType: EndfieldVfsBlockType.Bundle, chunkName: 1);
                WriteAuditFile(writer, "Data/Bundles/a.ab", 0, 100, 0, 0, EndfieldVfsBlockType.Bundle);
                WriteAuditChunkHeader(writer, 200, 2, blockType: EndfieldVfsBlockType.Bundle, chunkName: 2);
                WriteAuditFile(writer, "Data/Bundles/b.ab", 0, 50, 0, 0, EndfieldVfsBlockType.Bundle);
                WriteAuditFile(writer, "Data/Bundles/c.ab", 150, 50, 0, 0, EndfieldVfsBlockType.Bundle);
            });
            WriteAuditMetadata(persistent, EndfieldVfsBlockType.Bundle, metadata);
            WriteAuditMetadata(streaming, EndfieldVfsBlockType.Bundle, metadata);
            var hash = EndfieldVfsHash.VfsBlockHash(EndfieldVfsBlockType.Bundle.GetName(), EndfieldVfsKeys.UnityHashSecret);
            string Chunk(UInt128 name) => EndfieldVfsFormatting.UInt128LittleEndianHex(name) + ".chk";
            File.WriteAllBytes(Path.Combine(persistent, "VFS", hash, Chunk(1)), new byte[100]);
            File.WriteAllBytes(Path.Combine(persistent, "VFS", hash, Chunk(3)), new byte[10]);
            File.WriteAllBytes(Path.Combine(streaming, "VFS", hash, Chunk(2)), new byte[200]);

            var input = EndfieldVfsInput.Find(root)!;
            var loader = new EndfieldVfsLoader(input.Primary, input.Fallback);
            var bundles = loader.DiscoverCatalog().Where(entry => entry.CanonicalInfo?.BlockType == EndfieldVfsBlockType.Bundle).ToList();
            var maps = EndfieldDecompileGame.CabMapRoots(loader, input, bundles).ToDictionary(map => map.Name);
            AssertEqual("endfield-bundle,endfield-persistent", string.Join(",", maps.Keys.Order(StringComparer.Ordinal)), "one map per root");
            AssertEqual(string.Join(";", new[] { 0L, 150L }.Select(offset => $"{Path.Combine(streaming, "VFS", hash, Chunk(2))}@{offset}")),
                string.Join(";", maps["endfield-bundle"].Bundles.Select(slot => $"{slot.Source}@{slot.Offset}")), "StreamingAssets slots");
            AssertEqual($"{Path.Combine(persistent, "VFS", hash, Chunk(1))}@0",
                string.Join(";", maps["endfield-persistent"].Bundles.Select(slot => $"{slot.Source}@{slot.Offset}")), "overlay slots exclude the staged chunk");

            var resolved = EndfieldDecompileGame.ResolveBundleChunks(loader,
                bundles.SelectMany(entry => entry.CanonicalInfo!.Chunks.Select(chunk => (entry, chunk)))).ToList();
            AssertEqual("1:present,2:present", string.Join(",", resolved.Select(item =>
                $"{item.Chunk.Md5Name}:{(item.Path != null && item.Missing == null ? "present" : "missing")}")), "both listed chunks resolve");
            File.Delete(Path.Combine(streaming, "VFS", hash, Chunk(2)));
            var partial = EndfieldDecompileGame.ResolveBundleChunks(loader,
                bundles.SelectMany(entry => entry.CanonicalInfo!.Chunks.Select(chunk => (entry, chunk)))).ToList();
            AssertEqual(true, partial[1].Path == null && partial[1].Missing!.Contains(Chunk(2), StringComparison.Ordinal),
                "a chunk absent from a partial download is reported, not exported");

            var filter = maps["endfield-persistent"].Bundles.Select(slot => new AnimeStudio.AssetsManager.AssetFilterDataItem { Source = slot.Source, Offset = slot.Offset });
            var overlayFiles = Directory.GetFiles(Path.Combine(persistent, "VFS", hash), "*.chk");
            AssertEqual(Chunk(1), string.Join(",", AnimeStudio.AssetsHelper.FilesWithSelectedBundles(overlayFiles, filter).Select(Path.GetFileName)),
                "map builds open only chunks with listed bundles");
            AssertEqual(overlayFiles.Length, AnimeStudio.AssetsHelper.FilesWithSelectedBundles(overlayFiles, null).Length, "no filter keeps every input");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static void TestLegacyChunkDigestRule()
    {
        var payload = System.Text.Encoding.UTF8.GetBytes("return { legacy = true }");
        var prefix = new byte[] { 0x55, 0x66 };
        // (legacy trailer, ContentMd5 over decrypted bytes, accepted)
        foreach (var (legacy, overDecrypted, accepted) in new[] { (true, true, true), (false, false, true), (false, true, false), (true, false, false) })
        {
            var label = $"legacy={legacy} decryptedDigest={overDecrypted}";
            var root = Path.Combine(Path.GetTempPath(), $"animestudio-vfs-legacy-digest-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            try
            {
                PrepareAuditCatalog(root);
                WriteEncryptedAuditBlock(root, EndfieldVfsBlockType.Lua, "Data/LuaScripts/a.lua", payload, 0x0102030405060708L,
                    legacyTrailer: legacy, contentMd5OverDecrypted: overDecrypted, clearPrefix: prefix);
                var loader = new EndfieldVfsLoader(root);
                var block = loader.LoadBlockInfo(EndfieldVfsBlockType.Lua);
                var chunk = block.Chunks.Single();
                AssertEqual(legacy ? 14 : 10, block.MetadataTrailer.Length, $"{label}: trailer length");
                AssertEqual(legacy ? EndfieldVfsChunkDigestRule.DecryptedBytes : EndfieldVfsChunkDigestRule.StoredBytes,
                    chunk.ContentMd5Rule, $"{label}: digest rule follows the metadata format");
                if (accepted)
                {
                    loader.VerifyChunkContentMd5(EndfieldVfsBlockType.Lua, chunk);
                    AssertBytesEqual(payload, loader.ExtractFileToBytes(EndfieldVfsBlockType.Lua, chunk, chunk.Files.Single(), verifyMd5: true),
                        $"{label}: verified extraction");
                }
                else
                {
                    AssertThrowsWithMessage<EndfieldVfsException>(
                        () => loader.VerifyChunkContentMd5(EndfieldVfsBlockType.Lua, chunk), "ContentMd5 for", $"{label}: digest rejected");
                }
                var audit = RunAudit(root, "legacy", fallback: null, expectSuccess: accepted);
                var ledger = ReadGzipText(audit.Ledger);
                if (accepted != !ledger.Contains("chunk_content_md5_mismatch", StringComparison.Ordinal))
                    throw new InvalidOperationException($"{label}: vfs-audit disagrees with the loader");
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static void TestEndfieldFacBoneTrs()
    {
        var data = new byte[192];
        void Write(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(offset), value);
        Write(0, 32);
        Write(4, 1);
        Write(8, 12);
        Write(12, 1);
        Write(16, 101);
        Write(24, 2);
        Write(28, 32);
        Write(32, 89);
        Write(40, 1);
        Write(44, 64);
        Write(48, 89);
        Write(56, 1);
        Write(60, 128);
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(64), 1.25f);
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(128), -2.5f);
        using var output = new StringWriter();
        EndfieldFacBoneTrs.WriteJson(data, output);
        using var json = JsonDocument.Parse(output.ToString());
        var bones = json.RootElement.GetProperty("units")[0].GetProperty("bones");
        AssertEqual(2, bones.GetArrayLength(), "same-name authored bones are retained");
        AssertEqual(-2.5f, bones[1].GetProperty("frames")[0][0].GetSingle(), "second bone retains its own matrix");
        AssertThrows<InvalidDataException>(() => EndfieldFacBoneTrs.WriteJson(data.AsSpan(0, 191), TextWriter.Null),
            "truncated transform payload is rejected");
    }

    private static void TestEndfieldFullDecompileResume()
    {
        var root = Path.Combine(Path.GetTempPath(), $"animestudio-full-decompile-{Guid.NewGuid():N}");
        var install = Path.Combine(root, "game");
        var streaming = Path.Combine(install, "Endfield_Data", "StreamingAssets");
        var output = Path.Combine(root, "out");
        var args = new[] { "decompile-game", install, "-o", output, "--steps", "vfs,report" };
        try
        {
            byte[] content = [1, 2, 3];
            var hash = EndfieldVfsHash.VfsBlockHash("Terrain", EndfieldVfsKeys.UnityHashSecret);
            WriteAuditBlock(streaming, EndfieldVfsBlockType.Terrain, "Data/terrain.bin", content, writeChunk: false);
            AssertEqual(2, EndfieldDecompileGame.Run(args), "missing payload prevents a successful run");
            var saved = EndfieldDecompileTask.Load(output);
            AssertEqual(install, saved.GameFolder, "task retains the input folder");
            AssertEqual("vfs,report", string.Join(",", saved.Steps), "task retains the selected stages");
            AssertEqual(false, saved.ReleaseOnline, "release queries are opt-in");
            var releaseOutput = Path.Combine(root, "release");
            // The synthetic install has no launcher channel, so this exercises the option without going online.
            var releaseArgs = new[] { "decompile-game", install, "-o", releaseOutput, "--steps", "release", "--release-online" };
            AssertEqual(0, EndfieldDecompileGame.Run(releaseArgs), "write release identity and attempted launcher lookup");
            AssertEqual(true, EndfieldDecompileTask.Load(releaseOutput).ReleaseOnline, "task retains the launcher lookup option");
            var releaseFile = Path.Combine(releaseOutput, "release", "release.json");
            File.Delete(releaseFile);
            AssertEqual(0, EndfieldDecompileGame.Run(["decompile-game", "--resume", releaseOutput]), "rebuild release identity on resume");
            using (var release = JsonDocument.Parse(File.ReadAllText(releaseFile)))
                AssertEqual(true, release.RootElement.TryGetProperty("online", out _), "resumed release identity retains the opted-in launcher lookup");
            var resume = new[] { "decompile-game", "--resume", output };
            AssertEqual(2, EndfieldDecompileGame.Run(resume), "missing payload still fails after resume");
            File.WriteAllBytes(Path.Combine(streaming, "VFS", hash, new string('0', 32) + ".chk"), content);
            AssertEqual(0, EndfieldDecompileGame.Run(resume), "saved task resumes when its payload arrives");
            AssertEqual("", File.ReadAllText(Path.Combine(output, "failures.jsonl")), "resolved failures clear");
            using (var report = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "decompile-report.json"))))
            {
                AssertEqual(true, report.RootElement.GetProperty("selectionComplete").GetBoolean(), "requested coverage is complete");
                AssertEqual(false, report.RootElement.GetProperty("fullRunComplete").GetBoolean(), "selected output is not a full game extraction");
                AssertEqual(0, report.RootElement.GetProperty("vfs").GetProperty("decryptionFailures").GetInt32(), "raw payload reports no crypto failure");
            }
            var noMetadata = Path.Combine(root, "no-metadata");
            AssertEqual(2, EndfieldDecompileGame.Run(["decompile-game", install, "-o", noMetadata, "--steps", "il2cpp,vfs", "--il2cpp-outputs", "cs,isil"]),
                "unavailable IL2CPP is recorded independently");
            AssertBytesEqual(content, File.ReadAllBytes(Path.Combine(noMetadata, "vfs", "Terrain", "Data", "terrain.bin")),
                "the requested VFS extraction still runs");
            var index = Path.Combine(root, "index.jsonl");
            EndfieldVfsCli.WriteIndexJsonLines(streaming, null, index, verifyMd5: true);
            using (var receipt = JsonDocument.Parse(File.ReadLines(index).Last()))
                AssertEqual(1, receipt.RootElement.GetProperty("verifiedFileCount").GetInt32(), "index includes verified payload count");
            var file = Path.Combine(output, "vfs", "Terrain", "Data", "terrain.bin");
            var ledger = Path.Combine(output, "vfs", "_extract", "ledger.jsonl");
            File.AppendAllText(ledger, "{\"key\":");
            File.Delete(file);
            AssertEqual(0, EndfieldDecompileGame.Run(resume), "interrupted ledger rows and missing outputs recover");
            AssertBytesEqual(content, File.ReadAllBytes(file), "restored output bytes");
            File.WriteAllBytes(file, new byte[content.Length]);
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(1));
            AssertEqual(0, EndfieldDecompileGame.Run(resume), "a same-size edited output is rebuilt");
            AssertBytesEqual(content, File.ReadAllBytes(file), "rebuilt bytes match the verified source");

            var cachedIndexRun = Path.Combine(root, "cached-index");
            AssertEqual(0, EndfieldDecompileGame.Run(["decompile-game", install, "-o", cachedIndexRun, "--steps", "index"]),
                "write a complete checksum index");
            var cachedIndex = Path.Combine(cachedIndexRun, "index", "vfs-index.jsonl");
            File.WriteAllText(cachedIndex, "{\"recordType\":");
            AssertEqual(0, EndfieldDecompileGame.Run(["decompile-game", "--resume", cachedIndexRun]),
                "a torn index is verified and rebuilt on resume");
            using (var indexSummary = JsonDocument.Parse(File.ReadLines(cachedIndex).Last()))
                AssertEqual(1, indexSummary.RootElement.GetProperty("verifiedFileCount").GetInt32(), "rebuilt index verifies the source");
            AssertEqual(2, EndfieldDecompileGame.Run([.. args, "--require-fully-decoded"]), "strict completion rejects raw or partial output");

            // A game update (here the Terrain block changes): the output records what each step read, so the run follows the
            // update without --adopt-existing and extracts the changed file again instead of keeping the old bytes.
            WriteAuditBlock(streaming, EndfieldVfsBlockType.Terrain, "Data/terrain.bin", [4, 5, 6]);
            EndfieldDecompileGame.Run(args);
            AssertBytesEqual(new byte[] { 4, 5, 6 }, File.ReadAllBytes(file), "a game update re-extracts the changed file");
            // Asked explicitly, the output is continued: finished steps are kept and --redo rebuilds the named ones.
            EndfieldDecompileGame.Run([.. args, "--adopt-existing", "--redo", "vfs"]);
            EndfieldDecompileGame.Run(args);

            Directory.CreateDirectory(Path.Combine(streaming, "VFS", "DEADBEEF"));
            var unreadable = Path.Combine(root, "unreadable");
            AssertEqual(2, EndfieldDecompileGame.Run(["decompile-game", install, "-o", unreadable, "--steps", "vfs,report"]),
                "unreadable block prevents a successful run");
            if (!File.ReadAllText(Path.Combine(unreadable, "decompile-report.json")).Contains("DEADBEEF", StringComparison.Ordinal))
                throw new InvalidOperationException("Unreadable block disappeared from the report.");

            WriteAuditBlock(streaming, EndfieldVfsBlockType.InitialBundle, "Data/first.ab", [1]);
            var withoutMaps = Path.Combine(root, "without-maps");
            AssertEqual(2, EndfieldDecompileGame.Run(["decompile-game", install, "-o", withoutMaps, "--steps", "assets,report"]),
                "asset extraction requires a complete CAB map stage");
            if (!File.ReadAllText(Path.Combine(withoutMaps, "failures.jsonl")).Contains("Build the CAB maps", StringComparison.Ordinal))
                throw new InvalidOperationException("Missing CAB map prerequisite was not reported.");
            AssertThrowsWithMessage<ArgumentException>(() => EndfieldDecompileGame.Run(["decompile-game", install, "-o", Path.Combine(install, "unsafe"), "--steps", "report"]),
                "outside the game", "full extraction refuses to write inside the installation");

            var manifest = Path.Combine(root, "exports.jsonl");
            File.WriteAllText(manifest, "{\"kind\":\"summary\",\"complete\":true,\"excludedCount\":3}\n");
            if (EndfieldDecompileGame.ReadBundleExportIssue(manifest)?.Contains("excluded 3", StringComparison.Ordinal) != true)
                throw new InvalidOperationException("An exact-only exclusion was counted as a complete bundle.");
            File.WriteAllText(manifest, "{\"kind\":\"summary\",\"complete\":true,\"excludedCount\":0}\n");
            AssertEqual<string?>(null, EndfieldDecompileGame.ReadBundleExportIssue(manifest), "complete bundle manifest is accepted");
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private static void TestEndfieldUsmStreamingExport()
    {
        var root = Path.Combine(Path.GetTempPath(), $"animestudio-usm-stream-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var video = BuildUsmBlock("@SFV", 0, 16);
            "DKIF"u8.CopyTo(video.AsSpan(32));
            var data = BuildSyntheticUsm(BuildUsmBlock("CRID", 0, 0), video);
            using var stream = new MemoryStream(data);
            var result = EndfieldUsmConverter.ConvertFile(stream, Path.Combine(root, "result"), useConverters: false);
            AssertEqual(Path.Combine(root, "result.ivf"), result.Single(), "stream fallback detects the video format");
            AssertBytesEqual(video[32..], File.ReadAllBytes(result[0]), "stream fallback writes the complete payload");
            AssertThrows<EndfieldVfsException>(() => EndfieldDumpProcessors.ResolveContainedPath(root,
                Path.Combine("..", Path.GetFileName(root) + "-sibling", "out.mp4"), rejectReparsePoints: true),
                "sibling directory prefix does not pass export containment");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void TestFfmpegResolution()
    {
        var root = Path.Combine(Path.GetTempPath(), $"animestudio-ffmpeg-{Guid.NewGuid():N}");
        try
        {
            var empty = Path.Combine(root, "empty");
            Directory.CreateDirectory(empty);
            AssertEqual<string?>(null, EndfieldUsmConverter.ResolveFfmpeg(null, empty, empty, empty), "no ffmpeg anywhere");

            var package = Path.Combine(root, "local", "Microsoft", "WinGet", "Packages", "Gyan.FFmpeg.Essentials_x", "ffmpeg-9.0-essentials_build", "bin");
            Directory.CreateDirectory(package);
            File.WriteAllBytes(Path.Combine(package, "ffmpeg.exe"), Array.Empty<byte>());
            AssertEqual<string?>(Path.Combine(package, "ffmpeg.exe"),
                EndfieldUsmConverter.ResolveFfmpeg(null, empty, empty, Path.Combine(root, "local")), "WinGet package install with a stale PATH");

            var onPath = Path.Combine(root, "path");
            Directory.CreateDirectory(onPath);
            File.WriteAllBytes(Path.Combine(onPath, "ffmpeg.exe"), Array.Empty<byte>());
            AssertEqual<string?>(Path.Combine(onPath, "ffmpeg.exe"),
                EndfieldUsmConverter.ResolveFfmpeg(Path.Combine(root, "missing.exe"), empty, empty + Path.PathSeparator + onPath, Path.Combine(root, "local")), "PATH wins over WinGet");

            var configured = Path.Combine(root, "custom.exe");
            File.WriteAllBytes(configured, Array.Empty<byte>());
            AssertEqual<string?>(configured, EndfieldUsmConverter.ResolveFfmpeg(configured, empty, onPath, null), "ANIMESTUDIO_FFMPEG wins");
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private static void TestEndfieldBundleAssetSelection()
    {
        using var references = new MemoryStream();
        using var refWriter = new BinaryWriter(references);
        var path = Encoding.Unicode.GetBytes("assets/guides/press.asset");
        var zipped = new byte[BrotliEncoder.GetMaxCompressedLength(path.Length)];
        if (!BrotliEncoder.TryCompress(path, zipped, out var length))
            throw new InvalidOperationException("Could not compress the test asset path.");
        Section(refWriter, zipped[..length]);
        var nameOffset = (int)references.Length;
        Section(refWriter, Encoding.Unicode.GetBytes("main/example.ab"));
        var emptyDependencies = (int)references.Length;
        refWriter.Write(0);

        var asset = new byte[24];
        var bundle = new byte[48];
        for (var offset = 8; offset <= 16; offset += 4)
            BinaryPrimitives.WriteInt32LittleEndian(bundle.AsSpan(offset), emptyDependencies);
        BinaryPrimitives.WriteInt32LittleEndian(bundle.AsSpan(4), nameOffset);
        using var binary = new MemoryStream();
        using var writer = new BinaryWriter(binary);
        writer.Write(0xff11ff11u);
        const string layout = "2954fa80-23c1-1579-2b22-4ecfd6d70418";
        writer.Write(layout.Length);
        writer.Write(Encoding.Unicode.GetBytes(layout));
        writer.Write(0xf1f2f3f4u);
        writer.Write(0);
        writer.Write(0);
        Bucket(writer, asset);
        Bucket(writer, bundle);
        writer.Write(4 + bundle.Length);
        writer.Write(1);
        writer.Write(bundle);
        Section(writer, references.ToArray());
        writer.Write((int)references.Length);
        using var payload = new MemoryStream();
        using (var compressor = new BrotliStream(payload, CompressionLevel.Fastest, leaveOpen: true))
            compressor.Write(binary.ToArray());

        var (names, count) = EndfieldBundleManifest.FindBundles(payload.ToArray(), p => p.StartsWith("assets/guides/", StringComparison.Ordinal));
        AssertEqual(1, count, "Unity asset path selected");
        AssertEqual("main/example.ab", names.Single(), "Unity asset resolves through the ordered bundle index");
        AssertEqual(0, EndfieldBundleManifest.FindBundles(payload.ToArray(), _ => false).AssetCount, "nonmatching paths resolve nothing");
        var options = EndfieldVfsExtract.Parse(new[] { "vfs-extract", "-s", "sample", "--asset-path-regex", "^assets/guides/" });
        AssertEqual(true, options.AssetPatterns.Single().IsMatch("Assets/Guides/press.asset"), "asset selection in CLI is case insensitive");

        static void Section(BinaryWriter w, byte[] bytes)
        {
            w.Write(bytes.Length);
            w.Write(bytes);
        }

        static void Bucket(BinaryWriter w, byte[] record)
        {
            w.Write(12 + record.Length);
            w.Write(1);
            w.Write(12);
            w.Write(1);
            w.Write(record);
        }
    }

    private static void TestEndfieldVfsExtractDecoderTable()
    {
        foreach (var blockType in Enum.GetValues<EndfieldVfsBlockType>())
        {
            var decoder = EndfieldVfsExtract.DecoderFor((byte)blockType);
            if (decoder is not ("raw" or "sparkbuffer-json" or "lua" or "usm" or "akpk" or "compress-data" or "bundle-manifest"))
                throw new InvalidOperationException($"unexpected decoder {decoder} for {blockType}");
        }
        AssertEqual("raw", EndfieldVfsExtract.DecoderFor(23), "unknown block type 23 is extracted raw");
        AssertEqual("akpk", EndfieldVfsExtract.DecoderFor((byte)EndfieldVfsBlockType.AudioKorean), "voice blocks are AKPK");
        // ExtendData files each have their own decoder; the resume ledger re-decodes a file kept raw once its decoder exists.
        AssertEqual("fac-bone-trs", EndfieldVfsExtract.FileDecoder("compress-data", "Main/FacBone/FacBoneTRS.bin"), "FacBoneTRS.bin is decoded");
        AssertEqual("path-hash-index", EndfieldVfsExtract.FileDecoder("compress-data", "Main/StringPathHash.bin"), "StringPathHash.bin is decoded");
        AssertEqual("raw", EndfieldVfsExtract.FileDecoder("compress-data", "Main/Unknown.bin"), "unknown ExtendData files stay raw");
        AssertEqual("bundle-manifest", EndfieldVfsExtract.FileDecoder("bundle-manifest", "Bundles/Windows/manifest.hgmmap"), "other blocks use the block decoder");
        AssertEqual("unityfs", EndfieldVfsExtract.SniffFormat("UnityFS\0"u8), "UnityFS signature");
        AssertEqual("json", EndfieldVfsExtract.SniffFormat("\uFEFF  [1]"u8), "BOM-prefixed JSON");
        AssertEqual("binary", EndfieldVfsExtract.SniffFormat(new byte[] { 0x99, 0x01 }), "opaque binary");
        AssertEqual("empty", EndfieldVfsExtract.SniffFormat(ReadOnlySpan<byte>.Empty), "empty payload");
        AssertEqual(".ivf", EndfieldUsmConverter.DetectVideoExtension("DKIF\0\0"u8.ToArray()), "VP9 IVF stream");
        AssertEqual(".m2v", EndfieldUsmConverter.DetectVideoExtension(new byte[] { 0, 0, 1, 0xB3 }), "MPEG-2 stream");
        AssertEqual(".h264", EndfieldUsmConverter.DetectVideoExtension(new byte[] { 0, 0, 0, 1, 0x67 }), "H.264 stream");
        try
        {
            EndfieldVfsExtract.Parse(new[] { "vfs-extract", "-s", "x", "--block-hash", "XYZ" });
            throw new InvalidOperationException("invalid --block-hash was accepted");
        }
        catch (ArgumentException)
        {
        }
    }

    private static void TestEndfieldVfsAuditCurrentMetadataAndDeterminism()
    {
        var root = Path.Combine(Path.GetTempPath(), $"animestudio-vfs-audit-positive-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            PrepareAuditCatalog(root);
            WriteAuditBlock(root, EndfieldVfsBlockType.Terrain, "terrain.bin", new byte[] { 0x10, 0x20 });
            WriteEncryptedAuditBlock(root, EndfieldVfsBlockType.JsonData, "encrypted.bin",
                new byte[] { 0x31, 0x32, 0x33 }, 0x1020304050607080L);
            var first = RunAudit(root, "first", fallback: null, expectSuccess: true);
            var second = RunAudit(root, "second", fallback: null, expectSuccess: true);

            AssertBytesEqual(File.ReadAllBytes(first.Summary), File.ReadAllBytes(second.Summary),
                "vfs-audit summary is deterministic");
            AssertBytesEqual(File.ReadAllBytes(first.Ledger), File.ReadAllBytes(second.Ledger),
                "vfs-audit ledger is deterministic");
            AssertBytesEqual(File.ReadAllBytes(first.Report), File.ReadAllBytes(second.Report),
                "vfs-audit report is deterministic");
            AssertAuditPublished(first, "current metadata format");
            var summary = File.ReadAllText(first.Summary);
            if (!summary.Contains("\"failureCount\": 0", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("valid current-format vfs-audit fixture unexpectedly failed");
            }
            var ledger = ReadGzipText(first.Ledger);
            if (!ledger.Contains("\"status\":\"verified\"", StringComparison.Ordinal)
                || !ledger.Contains("\"blockName\":\"Terrain\"", StringComparison.Ordinal)
                || !ledger.Contains("\"encrypted\":true", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("valid current-format vfs-audit row was not verified");
            }
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static void TestEndfieldVfsAuditUnknownIdAndExcludedVoice()
    {
        var root = Path.Combine(Path.GetTempPath(), $"animestudio-vfs-audit-special-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            PrepareAuditCatalog(root);
            const byte unknownType = 222;
            const string unknownName = "SyntheticUnknown";
            var unknownHash = EndfieldVfsHash.VfsBlockHash(unknownName, EndfieldVfsKeys.UnityHashSecret);
            WriteAuditMetadata(root, unknownHash,
                BuildAuditMetadata(unknownName, unknownType, writer => writer.Write(0)));
            WriteAuditBlock(root, EndfieldVfsBlockType.AudioEnglish, "voice/present.pck", new byte[] { 0x42 });
            WriteAuditBlock(root, EndfieldVfsBlockType.AudioJapanese, "voice/missing.pck",
                new byte[] { 0x43 }, writeChunk: false);

            var artifacts = RunAudit(root, "special", fallback: null, expectSuccess: true);
            var ledger = ReadGzipText(artifacts.Ledger);
            if (!ledger.Contains("\"blockName\":\"Unknown(222)\"", StringComparison.Ordinal)
                || !ledger.Contains("\"blockTypeValue\":222", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("unknown VFS block ID was not preserved by vfs-audit");
            }
            if (!ledger.Contains("voice/present.pck", StringComparison.Ordinal)
                || !ledger.Contains("voice/missing.pck", StringComparison.Ordinal)
                || !ledger.Contains("\"status\":\"excluded_missing_voice\"", StringComparison.Ordinal)
                || !ledger.Contains("\"boundaryStatus\":\"boundary_verified\"", StringComparison.Ordinal)
                || ledger.Contains("\"status\":\"excluded_voice\"", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "present voice did not verify normally or missing voice lacked its conditional exclusion row");
            }
            AssertAuditPublished(artifacts, "unknown/excluded voice");
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static void TestEndfieldJsonLipBlocks()
    {
        var root = Path.Combine(Path.GetTempPath(), $"animestudio-jsonlip-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            PrepareAuditCatalog(root);
            var languages = new[] { "Chinese", "English", "Japanese", "Korean" };
            for (var index = 0; index < languages.Length; index++)
            {
                var block = (EndfieldVfsBlockType)(105 + index);
                AssertEqual("JsonLip" + languages[index], block.GetName(), "JsonLip catalog name");
                AssertEqual(block, EndfieldVfsBlockTypes.FromByte((byte)block), "JsonLip raw ID");
                WriteAuditBlock(root, block, $"Data/Json/LipSync/{languages[index]}/line.json",
                    new byte[] { 0x01, 0x00 }, writeChunk: index == 0);
            }
            var artifacts = RunAudit(root, "jsonlip", fallback: null, expectSuccess: true);
            var ledger = ReadGzipText(artifacts.Ledger);
            foreach (var language in languages)
                if (!ledger.Contains("\"blockName\":\"JsonLip" + language + "\"", StringComparison.Ordinal))
                    throw new InvalidOperationException("JsonLip catalog row missing: " + language);
            if (!ledger.Contains("excluded_missing_voice", StringComparison.Ordinal))
                throw new InvalidOperationException("Absent language LipSync must retain exclusion rows");
            if (!EndfieldVfsCli.TryRun(new[] { "dump", "-s", root, "-b", "json-data",
                    "-o", Path.Combine(root, "out"), "--verify-md5", "--packed-game-store", Path.Combine(root, "packed.sqlite") }, out var exit) || exit != 0)
                throw new InvalidOperationException("JsonData selection must include the installed JsonLip block");
            using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.Combine(root, "packed.sqlite")};Mode=ReadOnly;Pooling=False"))
            {
                connection.Open(); using var command = connection.CreateCommand();
                command.CommandText = "SELECT COUNT(*) FROM objects WHERE type='Json/LipSync'";
                AssertEqual(1L, (long)command.ExecuteScalar()!, "JsonLip packed publication");
            }
            WriteAuditBlock(root, EndfieldVfsBlockType.JsonLipEnglish,
                "Data/Json/LipSync/English/bad.json", new byte[] { 0x02 }, chunkContentMd5: 0);
            RunAudit(root, "present-corrupt-jsonlip", fallback: null, expectSuccess: false);
            AssertCliFailsForSelectedVfsFile(new[] { "stream", "-s", root, "-b", "json-lip-english", "--verify-md5" },
                "Present JsonLip chunks must re-enter integrity checks");
            WriteAuditBlock(root, EndfieldVfsBlockType.JsonLipEnglish,
                "Data/Json/LipSync/English/line.json", new byte[] { 0x02 });
            var digest = UInt128FromLittleEndian(System.Security.Cryptography.MD5.HashData(new byte[] { 0x01, 0x00 }));
            WriteAuditMetadata(root, EndfieldVfsBlockType.JsonLipChinese,
                BuildAuditMetadata(EndfieldVfsBlockType.JsonLipChinese, 2, 4, writer =>
                {
                    writer.Write(2);
                    for (var index = 0; index < 2; index++)
                    {
                        WriteAuditChunkHeader(writer, 2, 1, digest, EndfieldVfsBlockType.JsonLipChinese, (UInt128)index);
                        WriteAuditFile(writer, $"Data/Json/LipSync/Chinese/line{index}.json", 0, 2,
                            (UInt128)index, digest, EndfieldVfsBlockType.JsonLipChinese);
                    }
                }));
            RunAudit(root, "partly-absent-jsonlip", fallback: null, expectSuccess: false);
            AssertCliFailsForSelectedVfsFile(new[] { "stream", "-s", root, "-b", "json-lip-chinese", "--verify-md5" },
                "Partly absent JsonLip blocks must fail");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    private static void TestEndfieldVfsAuditMissingAuditAudioExclusion()
    {
        var root = Path.Combine(Path.GetTempPath(), $"animestudio-vfs-audit-missing-audit-audio-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            PrepareAuditCatalog(root);
            WriteAuditBlock(root, EndfieldVfsBlockType.AuditAudio, "audit/missing.pck",
                new byte[] { 0x41, 0x42 }, writeChunk: false);

            var artifacts = RunAudit(root, "missing-audit-audio", fallback: null, expectSuccess: true);
            var ledger = ReadGzipText(artifacts.Ledger);
            var summary = File.ReadAllText(artifacts.Summary);
            if (!ledger.Contains("\"boundaryStatus\":\"excluded_missing_audio\"", StringComparison.Ordinal)
                || !ledger.Contains("audit/missing.pck", StringComparison.Ordinal)
                || !summary.Contains("\"failureCount\": 0", StringComparison.Ordinal)
                || !summary.Contains("\"excludedFileCount\": 1", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "wholly absent AuditAudio did not emit one explicit non-failing exclusion row");
            }
            AssertAuditPublished(artifacts, "missing AuditAudio exclusion");
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    // A client need not install every block (the current build ships no
    // Audit* group). A block with no directory in either root is recorded as
    // not installed; a block directory whose metadata is unreadable still
    // fails the audit.
    private static void TestEndfieldVfsAuditUninstalledBlocks()
    {
        var absent = new HashSet<EndfieldVfsBlockType>
        {
            EndfieldVfsBlockType.AuditStreaming,
            EndfieldVfsBlockType.AuditDynamicStreaming,
            EndfieldVfsBlockType.AuditIV,
            EndfieldVfsBlockType.AuditAudio,
            EndfieldVfsBlockType.AuditVideo,
            EndfieldVfsBlockType.Table,
        };

        void WithCatalog(string name, Func<EndfieldVfsBlockType, bool> include, Action<string> body)
        {
            var root = Path.Combine(Path.GetTempPath(), $"animestudio-vfs-audit-{name}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            try
            {
                foreach (var blockType in EndfieldVfsBlockTypes.AllDumpable.Where(include))
                {
                    WriteAuditMetadata(root, blockType,
                        BuildAuditMetadata(blockType, writer => writer.Write(0)));
                }
                body(root);
            }
            finally
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
            }
        }

        WithCatalog("uninstalled", type => !absent.Contains(type), root =>
        {
            var artifacts = RunAudit(root, "uninstalled", fallback: null, expectSuccess: true);
            var summary = File.ReadAllText(artifacts.Summary);
            var ledger = ReadGzipText(artifacts.Ledger);
            if (!summary.Contains("\"failureCount\": 0", StringComparison.Ordinal)
                || !summary.Contains($"\"notInstalledBlockCount\": {absent.Count}", StringComparison.Ordinal)
                || !summary.Contains("\"missingBlockCount\": 0", StringComparison.Ordinal)
                || !summary.Contains("\"fullAuditPassed\": true", StringComparison.Ordinal)
                || CountOccurrences(ledger, "\"boundaryStatus\":\"not_installed\"") != absent.Count)
            {
                throw new InvalidOperationException("uninstalled blocks did not pass as not-installed rows");
            }
            AssertAuditPublished(artifacts, "uninstalled blocks");
        });

        WithCatalog("empty-block-dir", type => type != EndfieldVfsBlockType.AuditVideo, root =>
        {
            var hash = EndfieldVfsHash.VfsBlockHash(EndfieldVfsBlockType.AuditVideo.GetName(), EndfieldVfsKeys.UnityHashSecret);
            Directory.CreateDirectory(Path.Combine(root, "VFS", hash));
            var artifacts = RunAudit(root, "empty-block-dir", fallback: null, expectSuccess: false);
            var summary = File.ReadAllText(artifacts.Summary);
            if (!summary.Contains("\"notInstalledBlockCount\": 0", StringComparison.Ordinal)
                || !summary.Contains("\"missingBlockCount\": 1", StringComparison.Ordinal)
                || !summary.Contains("\"block\": \"AuditVideo\"", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("a block directory without metadata did not fail the audit by name");
            }
        });

        // Every audio block absent: each is a not-installed row, none a failure.
        WithCatalog("audio-uninstalled", type => !absent.Contains(type) && !type.GetName().Contains("Audio", StringComparison.Ordinal), root =>
        {
            var output = Path.Combine(root, "audio-audit.json");
            var exit = EndfieldAudioCli.RunAudit(new[]
            {
                "audio-audit", "--streaming-assets", root,
                "--hirc-only", "--output", output,
            });
            var report = File.ReadAllText(output);
            if (exit != 0
                || CountOccurrences(report, "\"status\": \"not_installed\"") != 8
                || !report.Contains("\"notInstalled\": 8", StringComparison.Ordinal)
                || !report.Contains("\"missingBlocks\": 0", StringComparison.Ordinal)
                || !report.Contains("\"failures\": 0", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"audio-audit did not record uninstalled blocks: exit={exit} report={report}");
            }
        });
    }

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal); index >= 0;
             index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
            count++;
        return count;
    }

    private static void TestEndfieldAudioAuditConditionalMissing()
    {
        var root = Path.Combine(Path.GetTempPath(), $"animestudio-audio-audit-missing-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            WriteAuditBlock(root, EndfieldVfsBlockType.AudioEnglish, "voice/missing.pck",
                new byte[] { 0x41, 0x42 }, writeChunk: false);
            var output = Path.Combine(root, "missing.json");
            var missingExit = EndfieldAudioCli.RunAudit(new[]
            {
                "audio-audit", "--streaming-assets", root,
                "--block", "audio-english", "--hirc-only", "--output", output,
            });
            var missingReport = File.ReadAllText(output);
            if (missingExit != 0
                || !missingReport.Contains("\"status\": \"excluded_missing_voice\"", StringComparison.Ordinal)
                || !missingReport.Contains("\"excluded\": 1", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "missing language-audio chunks were not conditionally ignored with an explicit terminal row");
            }

            WriteAuditBlock(root, EndfieldVfsBlockType.AudioEnglish, "voice/present-but-invalid.pck",
                new byte[] { 0x41, 0x42 });
            var invalidExit = EndfieldAudioCli.RunAudit(new[]
            {
                "audio-audit", "--streaming-assets", root,
                "--block", "audio-english", "--hirc-only",
                "--output", Path.Combine(root, "present-invalid.json"),
            });
            if (invalidExit == 0)
            {
                throw new InvalidOperationException(
                    "present language-audio payload did not re-enter normal AKPK verification");
            }
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static (string Summary, string Ledger, string Report) RunAudit(
        string root,
        string suffix,
        string? fallback,
        bool expectSuccess)
    {
        var summary = Path.Combine(root, $"audit-{suffix}-summary.json");
        var ledger = Path.Combine(root, $"audit-{suffix}-ledger.jsonl.gz");
        var report = Path.Combine(root, $"audit-{suffix}-report.md");
        var args = new List<string>
        {
            "vfs-audit",
            "--streaming-assets", root,
            "--summary-json", summary,
            "--ledger-jsonl-gz", ledger,
            "--report-md", report,
        };
        if (!string.IsNullOrEmpty(fallback))
        {
            args.Add("--fallback-assets");
            args.Add(fallback);
        }

        if (!EndfieldVfsCli.TryRun(args.ToArray(), out var exitCode))
        {
            throw new InvalidOperationException($"vfs-audit {suffix} was not recognized by the CLI");
        }
        if ((exitCode == 0) != expectSuccess)
        {
            throw new InvalidOperationException(
                $"vfs-audit {suffix}: expected success={expectSuccess}, got exit code {exitCode}");
        }
        return (summary, ledger, report);
    }

    private static void AssertAuditPublished((string Summary, string Ledger, string Report) artifacts, string label)
    {
        foreach (var path in new[] { artifacts.Summary, artifacts.Ledger, artifacts.Report })
        {
            if (!File.Exists(path) || new FileInfo(path).Length == 0)
            {
                throw new InvalidOperationException($"{label}: vfs-audit did not publish {path}");
            }
        }
        var parent = Path.GetDirectoryName(artifacts.Summary)
            ?? throw new InvalidOperationException("vfs-audit output has no parent");
        foreach (var output in new[] { artifacts.Summary, artifacts.Ledger, artifacts.Report })
        {
            var prefix = "." + Path.GetFileName(output) + ".";
            if (Directory.GetFiles(parent, prefix + "*.tmp", SearchOption.TopDirectoryOnly).Length != 0)
            {
                throw new InvalidOperationException($"{label}: vfs-audit left a temporary file for {output}");
            }
        }
    }

    private static string ReadGzipText(string path)
    {
        using var input = File.OpenRead(path);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip, new System.Text.UTF8Encoding(false));
        return reader.ReadToEnd();
    }

    /// <summary>
    /// A chunk the metadata lists but the folder lacks is reported with its VFS path and length, is read from the
    /// missing-file cache (a supplement searched after the local folders), and the online options round-trip through
    /// a saved task. No network: the cache is filled by hand.
    /// </summary>
    private static void TestMissingChunksFromSupplementCache()
    {
        var root = Path.Combine(Path.GetTempPath(), $"animestudio-missing-{Guid.NewGuid():N}");
        var game = Path.Combine(root, "game");
        var cache = Path.Combine(root, "cache");
        Directory.CreateDirectory(game);
        try
        {
            PrepareAuditCatalog(game);
            var payload = "{\"hello\":1}"u8.ToArray();
            WriteAuditBlock(game, EndfieldVfsBlockType.JsonData, "Data/Json/a.json", payload, writeChunk: false);
            var hash = EndfieldVfsHash.VfsBlockHash(EndfieldVfsBlockType.JsonData.GetName(), EndfieldVfsKeys.UnityHashSecret);
            const string chunk = "00000000000000000000000000000000.chk";
            var input = new EndfieldVfsInput(game, game, null);
            var missing = EndfieldVfsMissingChunks.Find(input);
            AssertEqual(1, missing.Count, "one listed chunk is missing");
            AssertEqual($"VFS/{hash}/{chunk}", missing[0].RelativePath, "missing chunk path below the assets folder");
            AssertEqual((long)payload.Length, missing[0].Length, "missing chunk length from the metadata");
            AssertEqual("game", missing[0].Layer, "missing chunk layer");
            AssertEqual("JsonData", missing[0].BlockType, "missing chunk block type");

            var log = new StringWriter();
            var unchanged = EndfieldMissingFiles.Prepare(game, input, new MissingFilesOptions(), log);
            AssertEqual(0, unchanged.Supplements.Count, "without online options no cache is used");
            AssertEqual(true, log.ToString().Contains("--check-missing", StringComparison.Ordinal), "the local report names the online options");

            Directory.CreateDirectory(Path.Combine(cache, "VFS", hash));
            File.WriteAllBytes(Path.Combine(cache, "VFS", hash, chunk), payload);
            var withCache = input with { Supplements = new[] { cache } };
            AssertEqual(0, EndfieldVfsMissingChunks.Find(withCache).Count, "the cached chunk is found");
            var loader = withCache.CreateLoader();
            var entry = loader.DiscoverCatalog().Single(e => e.HashDirectory == hash);
            AssertEqual(Path.Combine(cache, "VFS", hash, chunk), loader.ResolveChunkPath(entry, entry.CanonicalInfo!.Chunks[0]), "the cache supplies the chunk");
            var output = Path.Combine(root, "out");
            var extracted = EndfieldVfsExtract.Extract(new EndfieldVfsExtract.Options { Primary = game, Supplements = withCache.Supplements, Output = output, VerifyMd5 = true, Jobs = 1 }, TextWriter.Null)
                .Single(b => b.BlockType == "JsonData");
            AssertEqual(0, extracted.Missing, "vfs-extract reads the cached chunk");
            AssertBytesEqual(payload, File.ReadAllBytes(Directory.EnumerateFiles(Path.Combine(output, "JsonData"), "a.json", SearchOption.AllDirectories).Single()), "cached chunk extracts byte-exact");

            var local = Path.Combine(game, "VFS", hash, chunk);
            File.WriteAllBytes(local, payload);
            AssertEqual(local, loader.ResolveChunkPath(entry, entry.CanonicalInfo.Chunks[0]), "local chunks win over the cache");

            var options = new MissingFilesOptions();
            var args = new[] { "x", "--server", "cn", "--platform", "android", "--game-version", "1.7.2", "--online-cache", cache, "--download-missing", "--other" };
            var consumed = new List<string>();
            for (var i = 1; i < args.Length; i++)
                if (!options.TryParse(args, ref i))
                    consumed.Add(args[i]);
            AssertEqual("--other", string.Join(",", consumed), "only the online options are consumed");
            AssertEqual(("cn", "android", "1.7.2", cache, true, true), (options.Server, options.Platform, options.GameVersion, options.CacheRoot, options.Download, options.Online), "online options parse");
            var source = EndfieldMissingFiles.ResolveSource(game, new MissingFilesOptions { GameVersion = "1.7.2" });
            AssertEqual(("global", "pc", "1.7.2"), (source.Server, source.Platform, source.Version), "the build defaults to global pc");
            AssertThrowsWithMessage<ArgumentException>(() => EndfieldMissingFiles.ResolveSource(game, new MissingFilesOptions()), "--game-version",
                "an undetectable version asks for --game-version");
            AssertThrowsWithMessage<ArgumentException>(() => EndfieldMissingFiles.Resolve(game, input, new MissingFilesOptions { GameVersion = "1.7.2", CacheRoot = Path.Combine(game, "cache") }, TextWriter.Null),
                "inside the game folder", "a cache inside the game folder is refused");

            // A block's own metadata in the cache is its update layer: it replaces the base layer's metadata, as a
            // resource release does, and its chunks resolve from every layer.
            var update = Path.Combine(root, "update-cache");
            var updated = "{\"updated\":2}"u8.ToArray();
            WriteAuditBlock(update, EndfieldVfsBlockType.JsonData, "Data/Json/b.json", updated);
            var withUpdate = new EndfieldVfsInput(game, game, null) { Supplements = new[] { update, cache } };
            File.Delete(local);
            var updateEntry = withUpdate.CreateLoader().DiscoverCatalog().Single(e => e.HashDirectory == hash);
            AssertEqual(Path.Combine(update, "VFS", hash, hash + ".blc"), updateEntry.UpdateMetadataPath, "cached block metadata is the update layer");
            AssertEqual("Data/Json/b.json", updateEntry.CanonicalInfo!.Chunks.Single().Files.Single().FileName.Replace('\\', '/'), "the update layer's metadata replaces the base layer's");
            AssertEqual(0, EndfieldVfsMissingChunks.Find(withUpdate).Count, "the update layer's chunk is found");
            AssertEqual(0, EndfieldVfsMissingChunks.Find(new EndfieldVfsInput(game, game, null) { Supplements = new[] { cache } })
                .Count(m => m.Layer == "Persistent"), "without block metadata in the cache the base layer's metadata stays");
            var updateOutput = Path.Combine(root, "out-update");
            var updatedBlock = EndfieldVfsExtract.Extract(new EndfieldVfsExtract.Options { Primary = game, Supplements = withUpdate.Supplements, Output = updateOutput, VerifyMd5 = true, Jobs = 1 }, TextWriter.Null)
                .Single(b => b.BlockType == "JsonData");
            AssertEqual((0, 1), (updatedBlock.Missing, updatedBlock.Files), "vfs-extract reads the block through its update layer");
            AssertBytesEqual(updated, File.ReadAllBytes(Directory.EnumerateFiles(Path.Combine(updateOutput, "JsonData"), "b.json", SearchOption.AllDirectories).Single()), "update layer file extracts byte-exact");

            TestReleaseComparisonAndMissingMetadata(root);

            // Android: the player's built-in resources are read out of the APK for the bundle export.
            var apk = Path.Combine(root, "base.apk");
            using (var zip = System.IO.Compression.ZipFile.Open(apk, System.IO.Compression.ZipArchiveMode.Create))
            {
                using (var stream = zip.CreateEntry("assets/bin/Data/unity default resources").Open())
                    stream.Write(new byte[] { 1, 2, 3 });
                using (var stream = zip.CreateEntry("assets/bin/Data/Resources/unity_builtin_extra").Open())
                    stream.Write(new byte[] { 4, 5 });
                zip.CreateEntry("assets/bin/Data/other");
            }
            var builtins = EndfieldApkPlayerData.Extract(apk, Path.Combine(root, "apk-player-data"), TextWriter.Null);
            AssertEqual("unity default resources,unity_builtin_extra", string.Join(",", builtins.Select(Path.GetFileName)), "the APK's player built-in resources are extracted");
            AssertBytesEqual(new byte[] { 4, 5 }, File.ReadAllBytes(builtins[1]), "built-in resources are copied byte-exact");

            var task = new EndfieldDecompileTask { GameFolder = game, Steps = new[] { "vfs" }, Server = "cn", Platform = "android", GameVersion = "1.7.2", OnlineCache = cache, DownloadMissing = true, FallbackAssets = update, Apk = apk, VfsBlocks = "Table,Lua" };
            var saved = string.Join(" ", task.Arguments(output));
            AssertEqual(true, saved.Contains("--vfs-blocks Table,Lua", StringComparison.Ordinal), "a saved task resumes with the same vfs blocks");
            AssertEqual(true, saved.Contains($"--server cn --platform android --game-version 1.7.2 --online-cache {cache}", StringComparison.Ordinal) && saved.EndsWith("--download-missing", StringComparison.Ordinal),
                "a saved task resumes with the same build and cache");
            AssertEqual(true, saved.Contains($"--fallback-assets {update} --apk {apk}", StringComparison.Ordinal), "a saved task resumes with the same base layer and APK");
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Block metadata missing locally is reported; a block only the cache holds (with its own metadata) is part of the
    /// catalogue; the comparison with a release folder finds same, changed, release-only and local-only blocks; chunk files
    /// no metadata lists are reported. Nothing is changed.
    /// </summary>
    private static void TestReleaseComparisonAndMissingMetadata(string root)
    {
        var game = Path.Combine(root, "release-game");
        var release = Path.Combine(root, "release-metadata");
        var cache = Path.Combine(root, "release-cache");
        string Hash(EndfieldVfsBlockType type) => EndfieldVfsHash.VfsBlockHash(type.GetName(), EndfieldVfsKeys.UnityHashSecret);
        var json = "{\"a\":1}"u8.ToArray();
        var table = new byte[] { 1, 2, 3, 4 };
        PrepareAuditCatalog(game);
        WriteAuditBlock(game, EndfieldVfsBlockType.JsonData, "Data/Json/a.json", json);
        WriteAuditBlock(release, EndfieldVfsBlockType.JsonData, "Data/Json/a.json", json);
        WriteAuditBlock(release, EndfieldVfsBlockType.Terrain, "Data/Terrain/t.bin", new byte[] { 9 }, writeChunk: false);
        WriteAuditBlock(release, EndfieldVfsBlockType.Table, "Data/Table/t.bytes", table, writeChunk: false);
        Directory.Delete(Path.Combine(game, "VFS", Hash(EndfieldVfsBlockType.Table)), recursive: true);
        var lua = Path.Combine(game, "VFS", Hash(EndfieldVfsBlockType.Lua));
        File.Delete(Path.Combine(lua, Hash(EndfieldVfsBlockType.Lua) + ".blc"));
        var stray = Path.Combine(game, "VFS", Hash(EndfieldVfsBlockType.JsonData), "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF.chk");
        File.WriteAllBytes(stray, new byte[] { 5, 5 });

        var input = new EndfieldVfsInput(game, game, null);
        var missingMetadata = EndfieldVfsMissingChunks.Find(input).Single(m => m.IsMetadata);
        AssertEqual($"VFS/{Hash(EndfieldVfsBlockType.Lua)}/{Hash(EndfieldVfsBlockType.Lua)}.blc", missingMetadata.RelativePath, "a block folder without metadata reports its metadata file");

        var compared = EndfieldVfsReleaseCheck.Compare(input, release).ToDictionary(b => b.HashDirectory);
        AssertEqual(EndfieldVfsBlockState.Same, compared[Hash(EndfieldVfsBlockType.JsonData)].State, "same chunks compare as the same");
        AssertEqual((EndfieldVfsBlockState.Differs, 1), (compared[Hash(EndfieldVfsBlockType.Terrain)].State, compared[Hash(EndfieldVfsBlockType.Terrain)].OnlyRelease),
            "other chunks compare as changed");
        AssertEqual((EndfieldVfsBlockState.ReleaseOnly, (long)table.Length), (compared[Hash(EndfieldVfsBlockType.Table)].State, compared[Hash(EndfieldVfsBlockType.Table)].ReleaseBytes),
            "a block only the release has");
        AssertEqual(EndfieldVfsBlockState.LocalOnly, compared[Hash(EndfieldVfsBlockType.Audio)].State, "a block the release does not update");
        var unused = EndfieldVfsReleaseCheck.FindUnusedChunks(input);
        AssertEqual(stray, unused.Single().Path, "a chunk file no metadata lists is reported");
        AssertEqual(false, unused.Single().InCache, "a local unused chunk is not a cache file");

        // Adopting the release-only Table block: its metadata and chunk in the cache make it part of the catalogue.
        WriteAuditBlock(cache, EndfieldVfsBlockType.Table, "Data/Table/t.bytes", table);
        var withCache = input with { Supplements = new[] { cache } };
        var entry = withCache.CreateLoader().DiscoverCatalog().Single(e => e.HashDirectory == Hash(EndfieldVfsBlockType.Table));
        AssertEqual(true, entry.UpdateMetadataPath != null && entry.CanonicalInfo != null, "a block only the cache holds is catalogued from its metadata");
        AssertEqual(0, EndfieldVfsMissingChunks.Find(withCache).Count(m => m.HashDirectory == Hash(EndfieldVfsBlockType.Table)), "the cached block's chunk is found");
        AssertEqual(true, EndfieldVfsReleaseCheck.Compare(withCache, release).Single(b => b.HashDirectory == Hash(EndfieldVfsBlockType.Table)).Adopted, "the comparison marks the adopted block");
        AssertEqual(true, File.Exists(stray) && Directory.Exists(lua), "the comparison changes nothing");
    }

    private static void PrepareAuditCatalog(string root)
    {
        foreach (var blockType in EndfieldVfsBlockTypes.AllDumpable)
        {
            WriteAuditMetadata(root, blockType,
                BuildAuditMetadata(blockType, writer => writer.Write(0)));
        }
    }

    private static int RunPackedDumpStress()
    {
        // Limit the shared pool so an unbounded dump cannot hide starvation
        // behind hundreds of replacement threads. Run this mode in a process
        // with an external timeout, since the regression is a deadlock.
        ThreadPool.GetMaxThreads(out _, out var completionThreads);
        ThreadPool.GetMinThreads(out _, out var minimumCompletionThreads);
        var workers = Math.Clamp(Environment.ProcessorCount, 1, 8);
        if (!ThreadPool.SetMinThreads(1, minimumCompletionThreads)
            || !ThreadPool.SetMaxThreads(workers * 2 + 2, completionThreads))
            throw new InvalidOperationException("Cannot bound the stress-test thread pool");
        var root = Path.Combine(Path.GetTempPath(), "animestudio-packed-dump-" + Guid.NewGuid());
        try
        {
            const int fileCount = 2048;
            var data = Encoding.UTF8.GetBytes("{\"value\":\"" + new string('x', 256) + "\"}");
            var chunk = Enumerable.Range(0, fileCount).SelectMany(_ => data).ToArray();
            var chunkDigest = UInt128FromLittleEndian(System.Security.Cryptography.MD5.HashData(chunk));
            var dataDigest = UInt128FromLittleEndian(System.Security.Cryptography.MD5.HashData(data));
            var blockType = EndfieldVfsBlockType.JsonLipChinese;
            WriteAuditMetadata(root, blockType, BuildAuditMetadata(blockType, fileCount, chunk.Length, writer =>
            {
                writer.Write(1);
                WriteAuditChunkHeader(writer, chunk.Length, fileCount, chunkDigest, blockType);
                for (var index = 0; index < fileCount; index++)
                    WriteAuditFile(writer, $"Data/Json/LipSync/Chinese/line{index:D4}.bytes",
                        index * data.Length, data.Length, 0, dataDigest, blockType);
            }));
            var blockDirectory = Path.Combine(root, "VFS",
                EndfieldVfsHash.VfsBlockHash(blockType.GetName(), EndfieldVfsKeys.UnityHashSecret));
            File.WriteAllBytes(Path.Combine(blockDirectory, "00000000000000000000000000000000.chk"), chunk);
            var storePath = Path.Combine(root, "packed.sqlite");
            if (!EndfieldVfsCli.TryRun(new[] { "dump", "-s", root, "-o", Path.Combine(root, "out"),
                    "-b", "json-data", "--packed-game-store", storePath }, out var exitCode) || exitCode != 0)
                throw new InvalidOperationException("Packed dump stress fixture failed");
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={storePath};Mode=ReadOnly;Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM objects WHERE type='Json/LipSync'";
            AssertEqual((long)fileCount, (long)command.ExecuteScalar()!, "all parallel packed rows are published");
            command.CommandText = "SELECT DISTINCT sha256 FROM objects";
            AssertEqual(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data)).ToLowerInvariant(),
                (string)command.ExecuteScalar()!, "packed bytes retain their digest");
            Console.WriteLine("Packed dump concurrency stress passed.");
            return 0;
        }
        finally
        {
            var expectedParent = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
            if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(root)), expectedParent, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Unsafe packed dump fixture cleanup target");
            Directory.Delete(root, recursive: true);
        }
    }

    private static void WriteAuditBlock(
        string root,
        EndfieldVfsBlockType blockType,
        string fileName,
        byte[] payload,
        long? declaredChunkLength = null,
        UInt128? chunkContentMd5 = null,
        UInt128? fileDataMd5 = null,
        UInt128? fileChunkMd5 = null,
        bool writeChunk = true)
    {
        var chunkName = "00000000000000000000000000000000.chk";
        var dataMd5 = UInt128FromLittleEndian(System.Security.Cryptography.MD5.HashData(payload));
        var chunkMd5 = chunkContentMd5 ?? dataMd5;
        var metadata = BuildAuditMetadata(blockType, 1, declaredChunkLength ?? payload.Length, writer =>
        {
            writer.Write(1);
            WriteAuditChunkHeader(writer, declaredChunkLength ?? payload.Length, 1, chunkMd5, blockType);
            WriteAuditFile(writer, fileName, 0, payload.Length, fileChunkMd5 ?? 0, fileDataMd5 ?? dataMd5, blockType);
        });
        WriteAuditMetadata(root, blockType, metadata);
        if (writeChunk)
        {
            var blockDirectory = Path.Combine(root, "VFS",
                EndfieldVfsHash.VfsBlockHash(blockType.GetName(), EndfieldVfsKeys.UnityHashSecret));
            Directory.CreateDirectory(blockDirectory);
            File.WriteAllBytes(Path.Combine(blockDirectory, chunkName), payload);
        }
    }

    private static void WriteEncryptedAuditBlock(
        string root,
        EndfieldVfsBlockType blockType,
        string fileName,
        byte[] decodedPayload,
        long ivSeed,
        bool legacyTrailer = false,
        bool contentMd5OverDecrypted = false,
        byte[]? clearPrefix = null)
    {
        clearPrefix ??= Array.Empty<byte>();
        var encryptedPayload = (byte[])decodedPayload.Clone();
        var nonce = new byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(nonce.AsSpan(0, 4), EndfieldVfsLoader.VfsProtoVersion);
        BinaryPrimitives.WriteInt64LittleEndian(nonce.AsSpan(4, 8), ivSeed);
        var cipher = new EndfieldChaCha20(EndfieldVfsKeys.ChaChaKey, nonce, 1);
        cipher.ApplyKeystream(encryptedPayload);
        byte[] physicalPayload = [.. clearPrefix, .. encryptedPayload];
        byte[] decryptedChunk = [.. clearPrefix, .. decodedPayload];
        var dataMd5 = UInt128FromLittleEndian(System.Security.Cryptography.MD5.HashData(decodedPayload));
        var contentMd5 = UInt128FromLittleEndian(System.Security.Cryptography.MD5.HashData(
            contentMd5OverDecrypted ? decryptedChunk : physicalPayload));
        var metadata = BuildAuditMetadata(blockType.GetName(), (byte)blockType, 1, physicalPayload.Length, writer =>
        {
            writer.Write(1);
            WriteAuditChunkHeader(writer, physicalPayload.Length, 1, contentMd5, blockType);
            WriteAuditFile(writer, fileName, clearPrefix.Length, encryptedPayload.Length, 0, dataMd5, blockType,
                encrypted: true, ivSeed: ivSeed);
        }, legacyTrailer);
        WriteAuditMetadata(root, blockType, metadata);
        var blockDirectory = Path.Combine(root, "VFS",
            EndfieldVfsHash.VfsBlockHash(blockType.GetName(), EndfieldVfsKeys.UnityHashSecret));
        File.WriteAllBytes(Path.Combine(blockDirectory, "00000000000000000000000000000000.chk"), physicalPayload);
    }

    private static byte[] BuildAuditMetadata(EndfieldVfsBlockType blockType, Action<BinaryWriter> body) =>
        BuildAuditMetadata(blockType, 0, 0, body);

    private static byte[] BuildAuditMetadata(
        EndfieldVfsBlockType blockType,
        int groupFileCount,
        long groupChunksLength,
        Action<BinaryWriter> body) =>
        BuildAuditMetadata(blockType.GetName(), (byte)blockType, groupFileCount, groupChunksLength, body);

    private static byte[] BuildAuditMetadata(string groupConfigName, byte blockTypeValue, Action<BinaryWriter> body)
        => BuildAuditMetadata(groupConfigName, blockTypeValue, 0, 0, body);

    private static byte[] BuildUnsupportedAuditMetadata()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
        writer.Write(6);
        writer.Write(24764758);
        return stream.ToArray();
    }

    private static byte[] BuildAuditMetadata(
        string groupConfigName,
        byte blockTypeValue,
        int groupFileCount,
        long groupChunksLength,
        Action<BinaryWriter> body,
        bool legacyTrailer = false)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
        {
            writer.Write(4); // current installed metadata code version
            writer.Write(24764758); // current populated-block metadata version
            var name = System.Text.Encoding.UTF8.GetBytes(groupConfigName);
            writer.Write((ushort)name.Length);
            writer.Write(name);
            var directoryValue = uint.Parse(
                EndfieldVfsHash.VfsBlockHash(groupConfigName, EndfieldVfsKeys.UnityHashSecret),
                System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture);
            writer.Write((long)unchecked((int)BinaryPrimitives.ReverseEndianness(directoryValue)));
            writer.Write(groupFileCount);
            writer.Write(groupChunksLength);
            writer.Write(blockTypeValue);
            body(writer);
            if (legacyTrailer) writer.Write(EndfieldVfsLoader.VfsProtoVersion); // earliest catalogue builds
            writer.Write(new byte[] { 0xE4, 0xC2, 0x96, 0x6A, 0, 0, 0, 0, 0, 0 });
        }
        return stream.ToArray();
    }

    private static void WriteAuditMetadata(
        string root,
        EndfieldVfsBlockType blockType,
        byte[] metadata,
        bool corruptCrc = false)
    {
        var hash = EndfieldVfsHash.VfsBlockHash(blockType.GetName(), EndfieldVfsKeys.UnityHashSecret);
        WriteAuditMetadata(root, hash, metadata, corruptCrc);
    }

    private static void WriteAuditMetadata(
        string root,
        string hashDirectory,
        byte[] metadata,
        bool corruptCrc = false)
    {
        var blockDirectory = Path.Combine(root, "VFS", hashDirectory);
        Directory.CreateDirectory(blockDirectory);
        var withCrc = new byte[metadata.Length + 4];
        Buffer.BlockCopy(metadata, 0, withCrc, 0, metadata.Length);
        var crc = unchecked((int)EndfieldCrc32.Compute(metadata));
        if (corruptCrc) crc ^= 1;
        Buffer.BlockCopy(BitConverter.GetBytes(crc), 0, withCrc, metadata.Length, 4);
        var nonce = new byte[12];
        var encrypted = (byte[])withCrc.Clone();
        var cipher = new EndfieldChaCha20(EndfieldVfsKeys.ChaChaKey, nonce, 1);
        cipher.ApplyKeystream(encrypted);
        var blockBytes = new byte[nonce.Length + encrypted.Length];
        Buffer.BlockCopy(nonce, 0, blockBytes, 0, nonce.Length);
        Buffer.BlockCopy(encrypted, 0, blockBytes, nonce.Length, encrypted.Length);
        File.WriteAllBytes(Path.Combine(blockDirectory, $"{hashDirectory}.blc"), blockBytes);
    }

    private static void WriteAuditChunkHeader(
        BinaryWriter writer,
        long chunkLength,
        int fileCount,
        UInt128 chunkContentMd5 = default,
        EndfieldVfsBlockType blockType = EndfieldVfsBlockType.Terrain,
        UInt128 chunkName = default)
    {
        WriteUInt128LittleEndian(writer, chunkName);
        WriteUInt128LittleEndian(writer, chunkContentMd5);
        writer.Write(chunkLength);
        writer.Write((byte)blockType);
        writer.Write(0); // MainTag for code version 4
        writer.Write(fileCount);
    }

    private static void WriteAuditFile(
        BinaryWriter writer,
        string fileName,
        long offset,
        long length,
        UInt128 chunkMd5,
        UInt128 dataMd5,
        EndfieldVfsBlockType blockType,
        bool encrypted = false,
        long ivSeed = 0)
    {
        var name = System.Text.Encoding.UTF8.GetBytes(fileName);
        writer.Write((ushort)name.Length);
        writer.Write(name);
        writer.Write(unchecked((long)EndfieldVfsHash.Hash64(
            System.Text.Encoding.UTF8.GetBytes(fileName), EndfieldVfsKeys.UnityHashSecret, 0)));
        WriteUInt128LittleEndian(writer, chunkMd5);
        WriteUInt128LittleEndian(writer, dataMd5);
        writer.Write(offset);
        writer.Write(length);
        writer.Write((byte)blockType);
        writer.Write(encrypted ? (byte)1 : (byte)0);
        if (encrypted) writer.Write(ivSeed);
        writer.Write(0); // FileTag for code version 4
    }

    private static void WriteUInt128LittleEndian(BinaryWriter writer, UInt128 value)
    {
        Span<byte> bytes = stackalloc byte[16];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[..8], (ulong)value);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[8..], (ulong)(value >> 64));
        writer.Write(bytes);
    }

    private static UInt128 UInt128FromLittleEndian(byte[] bytes)
    {
        var low = BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(0, 8));
        var high = BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(8, 8));
        return ((UInt128)high << 64) | low;
    }

    private static void WriteEncryptedVfsBlockWithMissingChunk(string root) =>
        WriteEncryptedVfsBlockWithMissingChunk(root, EndfieldVfsBlockType.Terrain);

    private static void WriteEncryptedVfsBlockWithMissingChunk(string root, EndfieldVfsBlockType blockType)
    {
        var blockName = EndfieldVfsHash.VfsBlockHash(blockType.GetName(), EndfieldVfsKeys.UnityHashSecret);
        var blockDirectory = Path.Combine(root, "VFS", blockName);
        Directory.CreateDirectory(blockDirectory);

        var metadata = BuildVfsMetadata((byte)blockType, 1, 1, writer =>
        {
            writer.Write(1); // chunk count
            WriteVfsChunkWithTypes(writer, 1, (byte)blockType, (byte)blockType, ("missing.bin", 0, 1));
        });
        var withCrc = new byte[metadata.Length + 4];
        Buffer.BlockCopy(metadata, 0, withCrc, 0, metadata.Length);
        Buffer.BlockCopy(BitConverter.GetBytes((int)EndfieldCrc32.Compute(metadata)), 0, withCrc, metadata.Length, 4);

        var nonce = new byte[12];
        var encrypted = (byte[])withCrc.Clone();
        var cipher = new EndfieldChaCha20(EndfieldVfsKeys.ChaChaKey, nonce, 1);
        cipher.ApplyKeystream(encrypted);
        var blockBytes = new byte[nonce.Length + encrypted.Length];
        Buffer.BlockCopy(nonce, 0, blockBytes, 0, nonce.Length);
        Buffer.BlockCopy(encrypted, 0, blockBytes, nonce.Length, encrypted.Length);
        File.WriteAllBytes(Path.Combine(blockDirectory, $"{blockName}.blc"), blockBytes);
    }

    private static void AssertCliFailsForSelectedVfsFile(string[] args, string label)
    {
        if (!EndfieldVfsCli.TryRun(args, out var exitCode) || exitCode == 0)
        {
            throw new InvalidOperationException($"{label}: expected a nonzero exit code, got {exitCode}");
        }
    }

    private static byte[] BuildVfsMetadata(Action<BinaryWriter> body) =>
        BuildVfsMetadata((byte)EndfieldVfsBlockType.Terrain, 0, 0, body);

    private static byte[] BuildVfsMetadata(int groupFileCount, long groupChunksLength, Action<BinaryWriter> body)
        => BuildVfsMetadata((byte)EndfieldVfsBlockType.Terrain, groupFileCount, groupChunksLength, body);

    private static byte[] BuildVfsMetadata(
        byte blockTypeValue,
        int groupFileCount,
        long groupChunksLength,
        Action<BinaryWriter> body)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
        {
            writer.Write(11); // current metadata format: code version is implicit
            writer.Write((ushort)0);
            writer.Write(0L);
            writer.Write(groupFileCount);
            writer.Write(groupChunksLength);
            writer.Write(blockTypeValue);
            body(writer);
        }
        return stream.ToArray();
    }

    private static void WriteVfsChunk(BinaryWriter writer, long chunkLength, params (string Name, long Offset, long Length)[] files)
    {
        WriteVfsChunkWithTypes(writer, chunkLength, (byte)EndfieldVfsBlockType.Terrain, (byte)EndfieldVfsBlockType.Terrain, files);
    }

    private static void WriteVfsChunkWithTypes(
        BinaryWriter writer,
        long chunkLength,
        byte chunkTypeValue,
        byte fileTypeValue,
        params (string Name, long Offset, long Length)[] files)
    {
        WriteVfsChunkHeader(writer, chunkLength, files.Length, chunkTypeValue);
        foreach (var file in files)
        {
            var name = System.Text.Encoding.UTF8.GetBytes(file.Name);
            writer.Write((ushort)name.Length);
            writer.Write(name);
            writer.Write(0L); // file name hash
            writer.Write(new byte[16]); // file chunk MD5
            writer.Write(new byte[16]); // file data MD5
            writer.Write(file.Offset);
            writer.Write(file.Length);
            writer.Write(fileTypeValue);
            writer.Write((byte)0); // not encrypted
        }
    }

    private static void WriteVfsChunkHeader(BinaryWriter writer, long chunkLength, int fileCount) =>
        WriteVfsChunkHeader(writer, chunkLength, fileCount, (byte)EndfieldVfsBlockType.Terrain);

    private static void WriteVfsChunkHeader(BinaryWriter writer, long chunkLength, int fileCount, byte chunkTypeValue)
    {
        writer.Write(new byte[16]); // chunk MD5 name
        writer.Write(new byte[16]); // chunk content MD5
        writer.Write(chunkLength);
        writer.Write(chunkTypeValue);
        writer.Write(fileCount);
    }

    private static void TestEndfieldCompressDataRecords()
    {
        var first = "{\"$type\":\"NodeCanvas.BehaviourTrees.BehaviourTree\",\"name\":\"first\"}";
        var second = "{\"type\":\"NodeCanvas.BehaviourTrees.BehaviourTree\",\"name\":\"second\",\"nodes\":[]}";
        var container = BuildCompressData(first, second);
        var decoded = EndfieldCompressData.Decode(container);

        AssertEqual(2, decoded.Records.Count, "CompressData record count");
        AssertEqual(4 + 2 * 4, decoded.Records[0].SourceOffset, "CompressData first offset");
        AssertEqual(first, decoded.Records[0].JsonText, "CompressData first text");
        AssertEqual("NodeCanvas.BehaviourTrees.BehaviourTree", decoded.Records[0].RootType, "CompressData first root type");
        AssertEqual("NodeCanvas.BehaviourTrees.BehaviourTree", decoded.Records[1].RootType, "CompressData type-field root type");
        AssertEqual("second", decoded.Records[1].Json["name"]?.ToObject<string>(), "CompressData second JSON");
        AssertEqual(decoded.Records[1].SourceOffset, decoded.Records[0].SourceOffset + 8 + decoded.Records[0].CompressedLength, "CompressData adjacent records");
    }

    private static void TestEndfieldCompressDataRejectsMalformedContainers()
    {
        var valid = BuildCompressData("{\"$type\":\"Tree\"}", "{\"$type\":\"Tree2\"}");

        var firstOffsetInvalid = (byte[])valid.Clone();
        WriteUInt32(firstOffsetInvalid, 4, 0);
        AssertThrows<EndfieldCompressDataException>(
            () => EndfieldCompressData.Decode(firstOffsetInvalid),
            "CompressData rejects offset-table gaps");

        var offsetsNotIncreasing = (byte[])valid.Clone();
        WriteUInt32(offsetsNotIncreasing, 8, ReadUInt32(offsetsNotIncreasing, 4));
        AssertThrows<EndfieldCompressDataException>(
            () => EndfieldCompressData.Decode(offsetsNotIncreasing),
            "CompressData rejects non-monotonic offsets");

        var recordLengthMismatch = BuildCompressData("{\"$type\":\"Tree\"}");
        var recordOffset = ReadUInt32(recordLengthMismatch, 4);
        WriteUInt32(recordLengthMismatch, (int)recordOffset, ReadUInt32(recordLengthMismatch, (int)recordOffset) + 1);
        AssertThrows<EndfieldCompressDataException>(
            () => EndfieldCompressData.Decode(recordLengthMismatch),
            "CompressData rejects compressed-length gaps");

        var decodedLengthMismatch = BuildCompressData("{\"$type\":\"Tree\"}");
        recordOffset = ReadUInt32(decodedLengthMismatch, 4);
        WriteUInt32(decodedLengthMismatch, (int)recordOffset + 4, ReadUInt32(decodedLengthMismatch, (int)recordOffset + 4) + 1);
        AssertThrows<EndfieldCompressDataException>(
            () => EndfieldCompressData.Decode(decodedLengthMismatch),
            "CompressData rejects decoded-length mismatch");

        AssertThrows<EndfieldCompressDataException>(
            () => EndfieldCompressData.Decode(BuildContainer((new byte[] { 0x00 }, 2u))),
            "CompressData rejects malformed Brotli");
        AssertThrows<EndfieldCompressDataException>(
            () => EndfieldCompressData.Decode(BuildContainer((CompressBrotli(new byte[] { 0x7b }), 1u))),
            "CompressData rejects odd UTF-16LE");
        AssertThrows<EndfieldCompressDataException>(
            () => EndfieldCompressData.Decode(BuildContainer((CompressBrotli(new byte[] { 0x00, 0xd8 }), 2u))),
            "CompressData rejects invalid UTF-16LE");
        AssertThrows<EndfieldCompressDataException>(
            () => EndfieldCompressData.Decode(BuildCompressData("not-json")),
            "CompressData rejects invalid JSON");
        AssertThrows<EndfieldCompressDataException>(
            () => EndfieldCompressData.Decode(BuildCompressData("{\"$type\":\"Tree\"}//comment")),
            "CompressData rejects JSON comments");
        AssertThrows<EndfieldCompressDataException>(
            () => EndfieldCompressData.Decode(BuildCompressData("{\"$type\":\"Tree\"}{\"extra\":true}")),
            "CompressData rejects trailing JSON");
        AssertThrows<EndfieldCompressDataException>(
            () => EndfieldCompressData.Decode(BuildContainer((CompressBrotli(System.Text.Encoding.Unicode.GetBytes("{\"$type\":\"Tree\"}")).Concat(new byte[] { 0 }).ToArray(), 32u))),
            "CompressData rejects trailing Brotli bytes");
        AssertThrows<EndfieldCompressDataException>(
            () => EndfieldCompressData.Decode(new byte[] { 0, 0, 0, 0, 1 }),
            "CompressData rejects empty-container trailing bytes");
    }

    private static void TestEndfieldCompressDataCliOutput()
    {
        var root = Path.Combine(Path.GetTempPath(), $"animestudio-compress-data-test-{Guid.NewGuid():N}");
        var output = Path.Combine(root, "decoded");
        var input = Path.Combine(root, "CompressData.bin");
        Directory.CreateDirectory(root);
        try
        {
            Directory.CreateDirectory(output); // An existing empty directory is allowed.
            File.WriteAllBytes(input, BuildCompressData("{\"$type\":\"Tree\",\"id\":1}"));
            if (!EndfieldVfsCli.TryRun(
                    new[] { "extend-data", "--input", input, "--output", output },
                    out var exitCode)
                || exitCode != 0)
            {
                throw new InvalidOperationException($"CompressData CLI failed with exit code {exitCode}");
            }

            AssertEqual(true, File.Exists(Path.Combine(output, "000000.json")), "CompressData CLI numbered output");
            var manifest = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(Path.Combine(output, "manifest.json")));
            AssertEqual(1, manifest["recordCount"]?.ToObject<int>(), "CompressData CLI manifest count");
            AssertEqual("000000.json", manifest["records"]?[0]?["output"]?.ToObject<string>(), "CompressData CLI manifest output");
            AssertEqual(
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(input))),
                manifest["sourceSha256"]?.ToObject<string>(),
                "CompressData CLI source hash");

            if (!EndfieldVfsCli.TryRun(
                    new[] { "extend-data", "--input", input, "--output", output },
                    out var rerunExitCode)
                || rerunExitCode == 0)
            {
                throw new InvalidOperationException("CompressData CLI must reject a non-empty output directory");
            }
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static byte[] BuildCompressData(params string[] jsonTexts) =>
        BuildContainer(jsonTexts.Select(text =>
            (CompressBrotli(System.Text.Encoding.Unicode.GetBytes(text)), (uint)System.Text.Encoding.Unicode.GetByteCount(text))).ToArray());

    private static byte[] BuildContainer(params (byte[] compressed, uint uncompressedLength)[] records)
    {
        var firstOffset = 4 + records.Length * 4;
        var offsets = new int[records.Length];
        var nextOffset = firstOffset;
        for (var i = 0; i < records.Length; i++)
        {
            offsets[i] = nextOffset;
            nextOffset += 8 + records[i].compressed.Length;
        }

        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
        {
            writer.Write(records.Length);
            foreach (var offset in offsets)
            {
                writer.Write(offset);
            }
            foreach (var record in records)
            {
                writer.Write(record.compressed.Length);
                writer.Write(record.uncompressedLength);
                writer.Write(record.compressed);
            }
        }
        return stream.ToArray();
    }

    private static byte[] CompressBrotli(byte[] data)
    {
        using var stream = new MemoryStream();
        using (var brotli = new BrotliStream(stream, CompressionLevel.Optimal, true))
        {
            brotli.Write(data, 0, data.Length);
        }
        return stream.ToArray();
    }

    private static uint ReadUInt32(byte[] data, int offset) =>
        BitConverter.ToUInt32(data, offset);

    private static void WriteUInt32(byte[] data, int offset, uint value) =>
        Buffer.BlockCopy(BitConverter.GetBytes(value), 0, data, offset, sizeof(uint));

    private static void AssertThrows<T>(Action action, string label) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException($"{label}: expected {typeof(T).Name}, got {exception.GetType().Name}", exception);
        }

        throw new InvalidOperationException($"{label}: expected {typeof(T).Name}");
    }

    private static void AssertThrowsWithMessage<T>(Action action, string expectedFragment, string label)
        where T : Exception
    {
        try
        {
            action();
        }
        catch (T exception)
        {
            if (exception.Message.IndexOf(expectedFragment, StringComparison.OrdinalIgnoreCase) < 0)
            {
                throw new InvalidOperationException(
                    $"{label}: expected diagnostic containing '{expectedFragment}', got '{exception.Message}'");
            }
            return;
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException($"{label}: expected {typeof(T).Name}, got {exception.GetType().Name}", exception);
        }

        throw new InvalidOperationException($"{label}: expected {typeof(T).Name}");
    }

    private static void TestObservedEnemySettlementBattleGraphVariants()
    {
        var payloads = new[]
        {
            Words(
                0x3e99999a, 0x00000000, 0xb8509cb1, 0xc4707c7f,
                0x1b7ecf33, 0xf6d09833, 0x40a00000, 0x40a00000,
                0x00000000, 0x40a00000, 0x40a00000, 0x42700000,
                0x41200000, 0x00000000, 0x00000000),
            Words(
                0x3e99999a, 0x00000000, 0x00000000, 0x00000000,
                0x1b7ecf33, 0xf6d09833, 0x40a00000, 0x40a00000,
                0x00000002, 0x40a00000, 0x40a00000, 0x42700000,
                0x41200000, 0x00000000, 0x00000001, 0x00000000,
                0xdee80001, 0x4c7f6e70, 0x00000000, 0xdee80003,
                0x4c7f6e70),
            Words(
                0x3e99999a, 0x00000000, 0x0a98a2a3, 0xc0181181,
                0x1b7ecf33, 0xf6d09833, 0x41000000, 0x41000000,
                0x00000002, 0x40a00000, 0x40a00000, 0x42700000,
                0x41200000, 0x00000000, 0x00000001, 0x00000000,
                0x6fd402eb, 0x3a466e2c, 0x00000001, 0xa220020e,
                0x3a466e36, 0x6fd402ec, 0x3a466e2c),
            Words(
                0x3e99999a, 0x00000000, 0x00000000, 0x00000000,
                0x1b7ecf33, 0xf6d09833, 0x41000000, 0x41000000,
                0x00000000, 0x40a00000, 0x40a00000, 0x42700000,
                0x41200000, 0x00000000, 0x00000001, 0x00000000,
                0xec7c0018, 0x396d0d54, 0x00000003, 0x4d880a68,
                0x268b1c4b, 0x44c40003, 0x721ee060, 0xec7c0019,
                0x396d0d54, 0x4d880a69, 0x268b1c4b),
        };

        for (var i = 0; i < payloads.Length; i++)
        {
            var decoded = Exporter.DecodeManagedReferencePayloadForTesting(
                "EnemySettlementBattleGraph/EnemySettlementBattleGraphData",
                "Beyond.Gameplay.AI",
                "Gameplay.Beyond",
                payloads[i]);
            AssertFlag(decoded, "$decoded", true, $"observed settlement payload variant {i + 1}");
        }
    }

    private static void TestEnemySettlementBattleGraphPayload()
    {
        var payload = Words(
            0x3e99999a,
            0x00000000,
            0x00000000,
            0x00000000,
            0x1b7ecf33,
            0xf6d09833,
            0x00000000,
            0x00000000,
            0x00000000,
            0x41200000,
            0x40a00000,
            0x42700000,
            0x41200000,
            0x00000000,
            0x00000000);
        var decoded = Exporter.DecodeManagedReferencePayloadForTesting(
            "EnemySettlementBattleGraph/EnemySettlementBattleGraphData",
            "Beyond.Gameplay.AI",
            "Gameplay.Beyond",
            payload);

        AssertFlag(decoded, "$decoded", true, "settlement payload decoded");
        AssertEqual(
            "Beyond.Gameplay.AI.EnemySettlementBattleGraph/EnemySettlementBattleGraphData",
            decoded["layout"] as string,
            "settlement layout");
        AssertEqual(0.3f, Convert.ToSingle(decoded["baseInterval"]), "base interval");
        AssertEqual(10f, Convert.ToSingle(decoded["onHitTimeout"]), "on-hit timeout");
        AssertEqual(5f, Convert.ToSingle(decoded["sightRadius"]), "sight radius");
        AssertEqual(60f, Convert.ToSingle(decoded["sightAngle"]), "sight angle");
        AssertEqual(10f, Convert.ToSingle(decoded["leaveDis"]), "leave distance");
    }

    private static void TestEnemySettlementBattleGraphPayloadRejectsTrailingBytes()
    {
        var valid = Words(
            0x3e99999a,
            0, 0, 0,
            0x1b7ecf33,
            0xf6d09833,
            0, 0, 0,
            0x41200000,
            0x40a00000,
            0x42700000,
            0x41200000,
            0, 0);
        var payload = valid.Concat(new byte[4]).ToArray();
        var decoded = Exporter.DecodeManagedReferencePayloadForTesting(
            "EnemySettlementBattleGraph/EnemySettlementBattleGraphData",
            "Beyond.Gameplay.AI",
            "Gameplay.Beyond",
            payload);

        AssertFlag(decoded, "$decoded", false, "trailing bytes must reject exact layout");
        AssertFlag(decoded, "$heuristic", true, "rejected layout remains heuristic");
    }

    private static void TestObservedEnemyCastSkillResponsePayload()
    {
        // Exact 56-byte registry payload from BB_eny_0077_agshield,
        // RefId 2669506000975823080 in the pinned export.
        var payload = Words(
            0x3dcccccd,
            0x00000021,
            0x5f796e65,
            0x37373030,
            0x7367615f,
            0x6c656968,
            0x6b735f64,
            0x306c6c69,
            0x75735f31,
            0x65656363,
            0x00000064,
            0x00000003,
            0x00000001,
            0x00000000);
        var decoded = Exporter.DecodeManagedReferencePayloadForTesting(
            "EnemyCastSkillResponse/EnemyCastSkillResponseData",
            "Beyond.Gameplay.AI",
            "Gameplay.Beyond",
            payload);

        AssertFlag(decoded, "$decoded", true, "observed cast-skill response payload decoded");
        AssertEqual(0.1f, Convert.ToSingle(decoded["baseInterval"]), "cast-skill response base interval");
        AssertEqual(
            "eny_0077_agshield_skill01_succeed",
            decoded["skillId"] as string,
            "cast-skill response skill id");
        AssertEqual(true, Convert.ToBoolean(decoded["interruptSkill"]), "cast-skill response interrupt flag");
        AssertEqual(false, Convert.ToBoolean(decoded["waitFinish"]), "cast-skill response wait-finish flag");
    }

    private static void TestTruncatedEnemyCastSkillResponseReportsExactCursor()
    {
        var payload = Words(
            0x3dcccccd,
            0x00000021,
            0x5f796e65,
            0x37373030,
            0x7367615f,
            0x6c656968,
            0x6b735f64,
            0x306c6c69,
            0x75735f31,
            0x65656363,
            0x00000064,
            0x00000003,
            0x00000001);
        var failure = Exporter.DecodeEnemyCastSkillResponseFailureForTesting(payload);
        AssertEqual(true, Convert.ToBoolean(failure["cursorAvailable"]), "failure cursor is available");
        AssertEqual(payload.Length, Convert.ToInt32(failure["relativeCursor"]), "failure relative cursor");
        AssertEqual("waitFinish", failure["activeField"] as string, "failure active field");
        AssertEqual("interruptSkill", failure["lastCompletedField"] as string, "failure last completed field");
        AssertEqual(4, Convert.ToInt32(failure["requestedBytes"]), "failure requested bytes");
    }

    private static void TestObservedUIToggleSetValuePayload()
    {
        // Exact 120-byte registry payload from guide_group_make_battle_turret_ct,
        // RefId 7093480650259824651 in the pinned export.
        var payload = Words(
            0x0000000f,
            0x00000008,
            0x31653133,
            0x39386336,
            0x00000000,
            0x00000000,
            0x00000000,
            0x00000001,
            0x00000001,
            0x00000010,
            0x00000000,
            0x00000000,
            0x0000002f,
            0x42636146,
            0x646c6975,
            0x7473694c,
            0x656c6553,
            0x61507463,
            0x2f6c656e,
            0x6e69614d,
            0x6e6f432f,
            0x746e6574,
            0x7079542f,
            0x676f5465,
            0x00656c67,
            0xffffffff,
            0x00000000,
            0x00000000,
            0x00000001,
            0xffffffff);
        var decoded = Exporter.DecodeManagedReferencePayloadForTesting(
            "UIToggleSetValue",
            "Beyond.Gameplay.Actions",
            "Gameplay.Beyond",
            payload);

        AssertFlag(decoded, "$decoded", true, "observed UI toggle payload decoded");
        var actionBase = decoded["actionBase"] as OrderedDictionary
            ?? throw new InvalidOperationException("UI toggle action base missing");
        AssertEqual("31e16c89", actionBase["key"] as string, "UI toggle action key");
        var togglePath = decoded["_togglePath"] as OrderedDictionary
            ?? throw new InvalidOperationException("UI toggle path parameter missing");
        AssertEqual(
            "FacBuildListSelectPanel/Main/Content/TypeToggle",
            togglePath["value"] as string,
            "UI toggle path value");
        var isOn = decoded["_isOn"] as OrderedDictionary
            ?? throw new InvalidOperationException("UI toggle bool parameter missing");
        AssertEqual(true, Convert.ToBoolean(isOn["value"]), "UI toggle enabled value");
    }

    private static void TestExactGuideRemainingPayloads()
    {
        var portableDevice = Exporter.DecodeManagedReferencePayloadForTesting(
            "CheckIsPortableDeviceActive",
            "Beyond.Gameplay",
            "Gameplay.Beyond",
            Words(
                0x00000008, 0x33336665, 0x36326263, 0x00000000,
                0x00000001, 0x00000001, 0x00000000, 0x00000000,
                0x0000001d, 0x6d657469, 0x7665645f, 0x5f656369,
                0x6c6c6162, 0x5f6e6f6f, 0x79636572, 0x5f656c63,
                0x00000031, 0xffffffff));
        AssertFlag(portableDevice, "$decoded", true, "portable-device condition decoded");
        var itemId = portableDevice["_itemId"] as OrderedDictionary
            ?? throw new InvalidOperationException("portable-device item parameter missing");
        AssertEqual("item_device_balloon_recycle_1", itemId["value"] as string, "portable-device item ID");

        var depotPanel = Exporter.DecodeManagedReferencePayloadForTesting(
            "OnDomainDepotMainPanelOpen",
            "Beyond.Gameplay.Conditions",
            "Gameplay.Beyond",
            Words(
                0x00000008, 0x37623961, 0x31623165, 0x00000000,
                0x00000001, 0x00000001, 0x00000000, 0x00000000,
                0x00000008, 0x616d6f64, 0x325f6e69, 0xffffffff,
                0x00000000, 0x00000000, 0x00000000, 0xffffffff));
        AssertFlag(depotPanel, "$decoded", true, "domain-depot panel condition decoded");
        var domainId = depotPanel["_domainId"] as OrderedDictionary
            ?? throw new InvalidOperationException("domain-depot ID parameter missing");
        AssertEqual("domain_2", domainId["value"] as string, "domain-depot ID");
        var waitAnimation = depotPanel["_waitAnimationIn"] as OrderedDictionary
            ?? throw new InvalidOperationException("domain-depot animation parameter missing");
        AssertEqual(false, Convert.ToBoolean(waitAnimation["value"]), "domain-depot wait-animation flag");

        var blueprintTab = Exporter.DecodeManagedReferencePayloadForTesting(
            "OnFacBlueprintTabOpen",
            "Beyond.Gameplay.Conditions",
            "Gameplay.Beyond",
            Words(
                0x00000008, 0x34366431, 0x32616539, 0x00000000,
                0x00000001, 0x00000001, 0x00000000, 0x00000000,
                0x00000001, 0xffffffff));
        AssertFlag(blueprintTab, "$decoded", true, "blueprint-tab condition decoded");
        var tabType = blueprintTab["_tabType"] as OrderedDictionary
            ?? throw new InvalidOperationException("blueprint-tab parameter missing");
        var tabTypeValue = tabType["value"] as OrderedDictionary
            ?? throw new InvalidOperationException("blueprint-tab value missing");
        AssertEqual(1, Convert.ToInt32(tabTypeValue["value"]), "blueprint-tab type");

        AssertGuideActionBaseOnlyDecoded(
            "ClearManualCraftFilterRecord",
            Words(
                0x0000000f, 0x00000008, 0x36336130, 0x39613238,
                0x00000000, 0x00000000, 0x00000000, 0x00000001,
                0x00000001, 0xffffffff));
        AssertGuideActionBaseOnlyDecoded(
            "FacResetBlueprintFilter",
            Words(
                0x00000011, 0x00000008, 0x39656364, 0x31396562,
                0x00000000, 0x00000000, 0x00000000, 0x00000001,
                0x00000001, 0xffffffff));

        var scrollCellArea = Exporter.DecodeManagedReferencePayloadForTesting(
            "GenUIScrollListCellArea",
            "Beyond.Gameplay.Actions",
            "Gameplay.Beyond",
            Words(
                0x00000005, 0x00000008, 0x36316635, 0x32376630,
                0x00000000, 0x00000000, 0x00000000, 0x00000001,
                0x00000001, 0xffffffff, 0x00000000, 0x00000000,
                0x00000049, 0x65766e49, 0x726f746e, 0x6e615079,
                0x432f6c65, 0x65746e6f, 0x492f746e, 0x426d6574,
                0x6f4e6761, 0x492f6564, 0x426d6574, 0x462f6761,
                0x426c6c75, 0x74492f67, 0x61426d65, 0x6e6f4367,
                0x746e6574, 0x6574492f, 0x73694c6d, 0x00000074,
                0xffffffff, 0x00000000, 0x00000000, 0x00000023,
                0xffffffff, 0x00000000, 0x00000000, 0x00000026,
                0xffffffff));
        AssertFlag(scrollCellArea, "$decoded", true, "scroll-cell action decoded");
        var listPath = scrollCellArea["_listPath"] as OrderedDictionary
            ?? throw new InvalidOperationException("scroll-cell list path missing");
        AssertEqual(
            "InventoryPanel/Content/ItemBagNode/ItemBag/FullBg/ItemBagContent/ItemList",
            listPath["value"] as string,
            "scroll-cell list path");
        AssertGuideParamIntValue(scrollCellArea, "_startIndex", 35, "scroll-cell start index");
        AssertGuideParamIntValue(scrollCellArea, "_endIndex", 38, "scroll-cell end index");
    }

    private static void AssertGuideActionBaseOnlyDecoded(string className, byte[] payload)
    {
        var decoded = Exporter.DecodeManagedReferencePayloadForTesting(
            className,
            "Beyond.Gameplay.Actions",
            "Gameplay.Beyond",
            payload);
        AssertFlag(decoded, "$decoded", true, $"{className} action decoded");
        _ = decoded["actionBase"] as OrderedDictionary
            ?? throw new InvalidOperationException($"{className} action base missing");
    }

    private static void AssertGuideParamIntValue(
        OrderedDictionary decoded,
        string fieldName,
        int expected,
        string label
    )
    {
        var parameter = decoded[fieldName] as OrderedDictionary
            ?? throw new InvalidOperationException($"{fieldName} parameter missing");
        var value = parameter["value"] as OrderedDictionary
            ?? throw new InvalidOperationException($"{fieldName} value missing");
        AssertEqual(expected, Convert.ToInt32(value["value"]), label);
    }

    private static void TestExactGuideCameraBlendPayloads()
    {
        var blendToPayload = Convert.FromBase64String(
            "FwAAAAgAAABmNzExZjU4NQAAAAAAAAAAAAAAAAEAAAABAAAA/////wAAAAAAAAAAWJ2YxCpZh0MlLb1C/////wAAAAAAAAAAhoNAQbYDpEMAAAAA/////wAAAAAAAAAAAAAAAP////8AAAAAAAAAAAAAAAD/////AAAAAAAAAAAAAHBC/////wAAAAAAAAAAAAAgQP////8AAAAAAAAAAAEAAAD/////AAAAAAAAAAAAAAAA/////wAAAAAAAAAAAABAQP////8AAAAAAAAAAAAAAAD/////AAAAAAAAAAABAAAA/////wAAAAAAAAAAAAAAAP////8AAAAAAAAAAAAAAAD/////AAAAAAAAAAAAAAAA/////wAAAAAAAAAAAAAAAP////8AAAAAAAAAAAAAAAD/////");
        var blendTo = Exporter.DecodeManagedReferencePayloadForTesting(
            "BlendToCameraTransformWithoutBack",
            "Beyond.Gameplay.Actions",
            "Gameplay.Beyond",
            blendToPayload);
        AssertFlag(blendTo, "$decoded", true, "camera blend-to action decoded");
        AssertFlag(blendTo, "exactTypeTreeDecoded", true, "camera blend-to exact marker");
        var alternativePoses = blendTo["_alternativeCameraPoses"] as OrderedDictionary
            ?? throw new InvalidOperationException("camera alternative-pose parameter missing");
        var poseValues = alternativePoses["value"] as List<OrderedDictionary>
            ?? throw new InvalidOperationException("camera alternative-pose list missing");
        AssertEqual(0, poseValues.Count, "camera alternative-pose count");
        var blendToCurve = blendTo["blendCurveKey"] as OrderedDictionary
            ?? throw new InvalidOperationException("camera blend-to curve parameter missing");
        AssertEqual(string.Empty, blendToCurve["value"] as string, "camera blend-to curve key");

        var blendOut = Exporter.DecodeManagedReferencePayloadForTesting(
            "BlendOutFromCamera",
            "Beyond.Gameplay.Actions",
            "Gameplay.Beyond",
            Convert.FromBase64String(
                "GAAAAAgAAAA4YzZhYWJmMgAAAAAAAAAAAAAAAAEAAAABAAAA/////wAAAAAAAAAAAAAAQP////8AAAAAAAAAAAAAAAD/////AAAAAAAAAAABAAAA/////wAAAAAAAAAAAAAAAP////8AAAAAAAAAAAAAAAD/////AAAAAAAAAAAAAAAA/////w=="));
        AssertFlag(blendOut, "$decoded", true, "camera blend-out action decoded");
        var blendOutCurve = blendOut["blendCurveKey"] as OrderedDictionary
            ?? throw new InvalidOperationException("camera blend-out curve parameter missing");
        AssertEqual(string.Empty, blendOutCurve["value"] as string, "camera blend-out curve key");
        AssertGuideParamIntValue(blendOut, "_resetType", 0, "camera blend-out reset type");

        AssertNotExactAndVisiblyIncomplete(
            Exporter.DecodeManagedReferencePayloadForTesting(
                "BlendToCameraTransformWithoutBack",
                "Beyond.Gameplay.Actions",
                "Gameplay.Beyond",
                AppendWord(blendToPayload, 0)),
            "camera blend-to trailing bytes");
    }

    private static void TestExactCameraControlLockEnemyPayloads()
    {
        var payloads = new[]
        {
            Convert.FromBase64String(
                "AQAAAAAAAAABAAAAAQAAAAAA8MEAAPBBAAAAAM3MDD8AAAA/mpkZP5qZmT4DAAAAzcxMPgIAAAAAAAAAZmbmPmILtjpiC7Y6AAAAAAAAAACrqqo+//8zQzMzMz9iC7Y6Ygu2OgAAAACrqqo+AAAAAAIAAAACAAAABAAAAAIAAAAAAAAAAAAAAKeSFkCnkhZAAAAAAAAAAAA4WhA9AACAPwAAgD9JJGQ+SSRkPgAAAADA9mY9AAAAAAIAAAACAAAABAAAAJqZmT4AAABAAACAPwcAAAACAAAAAAAAAAAAAAAAAABAAAAAQAAAAAAAAAAAAAAAAAAAgD8AAIA/AAAAAAAAAAAAAAAAAAAAAAAAAAACAAAAAgAAAAQAAAABAAAAAACAPwIAAAAAAAAAzWqqPgAAAEBOY/07AAAAAAAAAAAAAAAA0kVwQoEeTD8AAAAAAAAAAAAAAAAAAAAAAAAAAAIAAAACAAAABAAAAA=="),
            Convert.FromBase64String(
                "AQAAAAEAAAAAAAAAAAAAAAAA8MEAAPBBAAAAAM3MDD8AAAA/mpkZP5qZGT8DAAAAzcxMPgIAAAAAAAAAZmbmPmILtjpiC7Y6AAAAAAAAAACrqqo+//8zQzMzMz9iC7Y6Ygu2OgAAAACrqqo+AAAAAAIAAAACAAAABAAAAAIAAAAAAAAAAAAAAKeSFkCnkhZAAAAAAAAAAAA4WhA9AACAPwAAgD9JJGQ+SSRkPgAAAADA9mY9AAAAAAIAAAACAAAABAAAAJqZmT4AAABAAACAPwAAAAAAAAAAAgAAAAIAAAAEAAAAAAAAAM3MTD4CAAAAAAAAAM3MTD4AAAAAAAAAAAAAAAAAAAAAAAAAAAAANEMAAAA/AAAAAAAAAAAAAAAAAAAAAAAAAAACAAAAAgAAAAQAAAA="),
        };

        for (var i = 0; i < payloads.Length; i++)
        {
            var decoded = Exporter.DecodeManagedReferencePayloadForTesting(
                "CameraControlLockEnemyConfig",
                "Beyond.Gameplay.View",
                "Gameplay.Beyond",
                payloads[i]);
            AssertFlag(decoded, "$decoded", true, $"lock-enemy camera payload {i + 1} decoded");
            AssertFlag(decoded, "exactTypeTreeDecoded", true, $"lock-enemy camera payload {i + 1} exact marker");
            AssertEqual(true, Convert.ToBoolean(decoded["limitToInputType"]), $"lock-enemy camera payload {i + 1} input limit");
            var durationCurve = decoded["changeDurationByDeltaYaw"] as OrderedDictionary
                ?? throw new InvalidOperationException("lock-enemy duration curve missing");
            var durationKeys = durationCurve["keyframes"] as List<OrderedDictionary>
                ?? throw new InvalidOperationException("lock-enemy duration keyframes missing");
            AssertEqual(2, durationKeys.Count, $"lock-enemy camera payload {i + 1} duration key count");
            var enteringCurve = decoded["enteringCurve"] as OrderedDictionary
                ?? throw new InvalidOperationException("lock-enemy entering curve missing");
            var enteringKeys = enteringCurve["keyframes"] as List<OrderedDictionary>
                ?? throw new InvalidOperationException("lock-enemy entering keyframes missing");
            AssertEqual(i == 0 ? 2 : 0, enteringKeys.Count, $"lock-enemy camera payload {i + 1} entering key count");
        }

        var invalidBool = (byte[])payloads[0].Clone();
        Buffer.BlockCopy(BitConverter.GetBytes(2), 0, invalidBool, 0, sizeof(int));
        AssertNotExactAndVisiblyIncomplete(
            Exporter.DecodeManagedReferencePayloadForTesting(
                "CameraControlLockEnemyConfig",
                "Beyond.Gameplay.View",
                "Gameplay.Beyond",
                invalidBool),
            "lock-enemy camera invalid bool");
    }

    private static void TestExactAbilitySystemForEnemyPartPayload()
    {
        // Exact 940-byte registry payload from data_eny_0081_ruanyi in the pinned export.
        var payload940 = Convert.FromBase64String(
                "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
                "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
                "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
                "AAAAAAAAAAEAAACgAAAAAAAAAAAAAAABAAAAAAAAAAEAAAAAAMhCAQAAAAAAoEEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
                "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAACAPwAAgD8AAIA/AQAAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAQAA" +
                "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
                "AAAAAAAAAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAAAAAAAAAA/AAAAPwAAgD8AAAAAAABoQgAAgD8AAAAAAAAAAAAAAAAA" +
                "AEBAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
                "AQAAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
                "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAABAAAAAAAAAAAAAAABAAAAAAAAAAAAAAABAAAAAAAAAAAA" +
                "AAAAAAAA/////wAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAIA/AAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
                "AAAAAAAAAAEAAAAAAAAAAgAAAAEAAAAAAAAAAMB5RBQAAAAAAAAAAMB5RAEAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAMhB" +
                "AAAAAAAAAAAAAAAAAACAPwAAAAAAAAAAAQAAAAAAAACXAAAAAQAAAA==");
        var decoded = Exporter.DecodeManagedReferencePayloadForTesting(
            "AbilitySystemForEnemyPartData",
            "Beyond.Gameplay.Core",
            "Gameplay.Beyond",
            payload940);

        AssertFlag(
            decoded,
            "$decoded",
            true,
            $"enemy-part ability payload decoded ({decoded["exactTypeTreeDecodeFailure"]})");
        AssertFlag(decoded, "exactTypeTreeDecoded", true, "enemy-part ability exact marker");
        AssertEqual(
            "all inherited AbilitySystemData and derived enemy-part fields consumed",
            decoded["observedPayloadStatus"] as string,
            "enemy-part ability exact status");
        AssertEqual(true, Convert.ToBoolean(decoded["defaultEnabled"]), "enemy-part ability enabled flag");
        AssertEqual(false, Convert.ToBoolean(decoded["asIndividualInExcludeTargetProcessor"]), "enemy-part exclusion flag");
        var attributes = decoded["partAttributes"] as List<OrderedDictionary>
            ?? throw new InvalidOperationException("enemy-part attributes missing");
        AssertEqual(2, attributes.Count, "enemy-part attribute count");
        var firstType = attributes[0]["attributeType"] as OrderedDictionary
            ?? throw new InvalidOperationException("enemy-part first attribute type missing");
        var secondType = attributes[1]["attributeType"] as OrderedDictionary
            ?? throw new InvalidOperationException("enemy-part second attribute type missing");
        AssertEqual(1, Convert.ToInt32(firstType["value"]), "enemy-part first attribute type");
        AssertEqual(20, Convert.ToInt32(secondType["value"]), "enemy-part second attribute type");
        AssertEqual(999f, Convert.ToSingle(attributes[0]["value"]), "enemy-part first attribute value");
        AssertEqual(999f, Convert.ToSingle(attributes[1]["value"]), "enemy-part second attribute value");

        // Exact 928-byte registry payload from the exhaustive Persistent sweep.
        var variant928 = Exporter.DecodeManagedReferencePayloadForTesting(
            "AbilitySystemForEnemyPartData",
            "Beyond.Gameplay.Core",
            "Gameplay.Beyond",
            Convert.FromBase64String(
                "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
                "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
                "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAIA/AAAAQAEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
                "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAABAAAAAQAAAAAAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
                "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAACAPwAAgD8AAIA/AQAAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAQAA" +
                "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
                "AAAAAAAAAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAAAAAAAAAA/AAAAPwAAgD8AAAAAAABoQgAAgD8AAAAAAAAAAAAAAAAA" +
                "AEBAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
                "AQAAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
                "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAABAAAAAAAAAAAAAAABAAAAAAAAAAAAAAABAAAAAAAAAAAA" +
                "AAAAAAAA/////wAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAIA/AAAAAAAAAAABAAAAAAAAAAAAAAAA" +
                "AAAAAAAAAAAAAAAAAAAAAQAAAAEAAAABAAAAAABIQgAAAAAAAAAAAQAAAJgAAAAAAAAAAAAAAAAAAAAAAAdDAAAAAAAAAAABAAAA" +
                "AAAAAAAAAAABAAAAAAAAAAAAAACYAAAAAAAAAA=="));
        AssertEqual(
            "all inherited AbilitySystemData and derived enemy-part fields consumed",
            variant928["observedPayloadStatus"] as string,
            $"928-byte enemy-part exact status ({variant928["exactTypeTreeDecodeFailure"]})");
        AssertFlag(variant928, "exactTypeTreeDecoded", true, "928-byte enemy-part exact marker");
        var healthType = variant928["healthType"] as OrderedDictionary
            ?? throw new InvalidOperationException("928-byte enemy-part health type missing");
        AssertEqual(1, Convert.ToInt32(healthType["value"]), "928-byte enemy-part health type value");
        AssertEqual("unresolved", healthType["nameStatus"] as string, "928-byte enemy-part health type semantic status");

        AssertNotExactAndVisiblyIncomplete(
            Exporter.DecodeManagedReferencePayloadForTesting(
                "AbilitySystemForEnemyPartData",
                "Beyond.Gameplay.Core",
                "Gameplay.Beyond",
                AppendWord(payload940, 0)),
            "enemy-part ability trailing bytes");
    }

    private static void TestExactEnemyPartsRootPayload()
    {
        // Exact 92-byte registry payload from data_eny_0081_ruanyi in the pinned export.
        var payload = Convert.FromBase64String(
                "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAQAAAAgAAACXAAAAmAAAAJkAAACaAAAAmwAAAJwAAAA0AAAANAAAAA4AAABCaXAwMDFf" +
                "Ul9UaGlnaAAAAQAAANiH14o=");
        var decoded = Exporter.DecodeManagedReferencePayloadForTesting(
            "EnemyPartsRootComponentData",
            "Beyond.Gameplay.Core",
            "Gameplay.Beyond",
            payload);

        AssertFlag(decoded, "$decoded", true, "enemy-parts root payload decoded");
        AssertFlag(decoded, "exactTypeTreeDecoded", true, "enemy-parts root exact marker");
        AssertEqual(
            "all EnemyPartsRootComponentData TypeTree fields consumed",
            decoded["observedPayloadStatus"] as string,
            "enemy-parts root exact status");
        var mountPointData = decoded["mountPointData"] as OrderedDictionary
            ?? throw new InvalidOperationException("enemy-parts root mount-point dictionary missing");
        var mountPointEntries = mountPointData["entries"] as List<OrderedDictionary>
            ?? throw new InvalidOperationException("enemy-parts root mount-point entries missing");
        AssertEqual(0, mountPointEntries.Count, "enemy-parts root mount-point count");
        AssertEqual(true, Convert.ToBoolean(decoded["snapMountPointToSurface"]), "enemy-parts root snap flag");
        var snapMountPoints = decoded["needToSnapMountPoints"] as List<OrderedDictionary>
            ?? throw new InvalidOperationException("enemy-parts root snap mount-points missing");
        AssertEqual(8, snapMountPoints.Count, "enemy-parts root snap mount-point count");
        AssertEqual(151, Convert.ToInt32(snapMountPoints[0]["value"]), "enemy-parts root first snap mount-point");
        AssertEqual("Bip001_R_Thigh", decoded["partName"] as string, "enemy-parts root part name");
        var partTags = decoded["partTags"] as List<OrderedDictionary>
            ?? throw new InvalidOperationException("enemy-parts root tags missing");
        AssertEqual(1, partTags.Count, "enemy-parts root tag count");
        var tagId = partTags[0]["tagId"] as OrderedDictionary
            ?? throw new InvalidOperationException("enemy-parts root tag ID missing");
        AssertEqual("0x8ad787d8", tagId["hex"] as string, "enemy-parts root tag ID");

        var invalidBool = (byte[])payload.Clone();
        Buffer.BlockCopy(BitConverter.GetBytes(2), 0, invalidBool, 24, sizeof(int));
        AssertNotExactAndVisiblyIncomplete(
            Exporter.DecodeManagedReferencePayloadForTesting(
                "EnemyPartsRootComponentData",
                "Beyond.Gameplay.Core",
                "Gameplay.Beyond",
                invalidBool),
            "enemy-parts root invalid bool");

        AssertNotExactAndVisiblyIncomplete(
            Exporter.DecodeManagedReferencePayloadForTesting(
                "EnemyPartsRootComponentData",
                "Beyond.Gameplay.Core",
                "Gameplay.Beyond",
                payload[..^4]),
            "enemy-parts root truncated payload");
    }

    private static void TestObservedEnemySimpleAttackPayloads()
    {
        // Exact 56-byte registry payload from BB_eny_0029_lbmob_defend.
        var longPayload = Words(
            0x3dcccccd,
            0x00000024,
            0x5f796e65,
            0x39323030,
            0x6d626c5f,
            0x615f626f,
            0x63617474,
            0x726f636b,
            0x65735f65,
            0x656c7474,
            0x746e656d,
            0x40400000,
            0x00000000,
            0x00000000);
        var longDecoded = Exporter.DecodeManagedReferencePayloadForTesting(
            "EnemySimpleAttackBehavior/EnemySimpleAttackBehaviorData",
            "Beyond.Gameplay.AI",
            "Gameplay.Beyond",
            longPayload);
        AssertFlag(longDecoded, "$decoded", true, "observed long simple-attack payload decoded");
        AssertEqual(
            "eny_0029_lbmob_attackcore_settlement",
            longDecoded["skillId"] as string,
            "long simple-attack skill id");
        AssertEqual(3f, Convert.ToSingle(longDecoded["skillRange"]), "long simple-attack range");
        AssertEqual(false, Convert.ToBoolean(longDecoded["changeCD"]), "long simple-attack change-CD flag");
        AssertEqual(0f, Convert.ToSingle(longDecoded["cd"]), "long simple-attack CD");

        // Exact 44-byte nonzero-tail payload from BB_eny_0117_klhound_cardefend.
        var nonzeroTailPayload = Words(
            0x3dcccccd,
            0x00000017,
            0x5f796e65,
            0x37313130,
            0x686c6b5f,
            0x646e756f,
            0x696b735f,
            0x00316c6c,
            0x40000000,
            0x00000001,
            0x40a00000);
        var nonzeroTailDecoded = Exporter.DecodeManagedReferencePayloadForTesting(
            "EnemySimpleAttackBehavior/EnemySimpleAttackBehaviorData",
            "Beyond.Gameplay.AI",
            "Gameplay.Beyond",
            nonzeroTailPayload);
        AssertFlag(nonzeroTailDecoded, "$decoded", true, "observed nonzero-tail simple-attack payload decoded");
        AssertEqual(
            "eny_0117_klhound_skill1",
            nonzeroTailDecoded["skillId"] as string,
            "nonzero-tail simple-attack skill id");
        AssertEqual(2f, Convert.ToSingle(nonzeroTailDecoded["skillRange"]), "nonzero-tail simple-attack range");
        AssertEqual(true, Convert.ToBoolean(nonzeroTailDecoded["changeCD"]), "nonzero-tail simple-attack change-CD flag");
        AssertEqual(5f, Convert.ToSingle(nonzeroTailDecoded["cd"]), "nonzero-tail simple-attack CD");
    }

    private static void TestObservedEnemyCheckGameplayTagPayload()
    {
        // Exact 20-byte registry payload from BB_eny_0075_lbroshan.
        var payload = Words(
            0x00000000,
            0x00000000,
            0x00000001,
            0x00000001,
            0x9df293d9);
        var decoded = Exporter.DecodeManagedReferencePayloadForTesting(
            "EnemyCheckGameplayTag/EnemyCheckGameplayTagData",
            "Beyond.Gameplay.AI",
            "Gameplay.Beyond",
            payload);

        AssertFlag(decoded, "$decoded", true, "observed gameplay-tag check payload decoded");
        var tagInfo = decoded["tagInfo"] as List<OrderedDictionary>
            ?? throw new InvalidOperationException("gameplay-tag check list missing");
        AssertEqual(1, tagInfo.Count, "gameplay-tag check count");
        AssertEqual(true, Convert.ToBoolean(tagInfo[0]["invert"]), "gameplay-tag check invert flag");
        var tag = tagInfo[0]["tag"] as OrderedDictionary
            ?? throw new InvalidOperationException("gameplay-tag check value missing");
        var tagId = tag["tagId"] as OrderedDictionary
            ?? throw new InvalidOperationException("gameplay-tag check ID missing");
        AssertEqual("0x9df293d9", tagId["hex"] as string, "gameplay-tag check ID");
    }

    private static void TestManagedReferenceRegistryValidation()
    {
        var valid = BuildRegistryType(BuildEntry(
            1,
            "EnemySettlementBattleGraph/EnemySettlementBattleGraphData",
            "Beyond.Gameplay.AI",
            "Gameplay.Beyond"));
        AssertEqual(
            true,
            Exporter.TryValidateManagedReferenceRegistry(valid, out var validDiagnostic),
            $"valid registry: {validDiagnostic?["reason"]}");

        var corrupt = BuildRegistryType(BuildEntry(
            9626766541,
            "",
            "\u0002",
            "eny_0046_lbshamman_attackcore_settlement"));
        AssertEqual(
            false,
            Exporter.TryValidateManagedReferenceRegistry(corrupt, out var corruptDiagnostic),
            "corrupt registry rejection");
        AssertEqual("invalidTypeHeader", corruptDiagnostic["reason"] as string, "corrupt registry diagnostic");

        var nullSentinel = BuildRegistryType(BuildEntry(-1, "", "", ""));
        AssertEqual(
            true,
            Exporter.TryValidateManagedReferenceRegistry(nullSentinel, out _),
            "null sentinel registry");
    }

    private static void TestExactOnlyGateMarkerDetection()
    {
        // The managed-reference decoders upgrade a result that ExactOnlyGate
        // would stub. They must ask the gate itself: an earlier private marker
        // list checked only $heuristic/$unparsed/$partial, so a node marked
        // $inferred was reported exact, never upgraded, and then removed by the
        // gate -- the export kept nothing for it.
        foreach (var marker in new[] { "$inferred", "$partial", "$unparsed", "$heuristic", "$unknown" })
        {
            var marked = new OrderedDictionary { { marker, true }, { "offset", 0 } };
            AssertEqual(
                true,
                ExactOnlyGate.ContainsNonExactMarker(marked),
                $"gate detects {marker}");
        }

        var exact = new OrderedDictionary { { "$decoded", true }, { "value", 1 } };
        AssertEqual(false, ExactOnlyGate.ContainsNonExactMarker(exact), "gate leaves exact nodes alone");

        var falseMarker = new OrderedDictionary { { "$inferred", false } };
        AssertEqual(
            false,
            ExactOnlyGate.ContainsNonExactMarker(falseMarker),
            "a marker set to false is not a marker");

        var nested = new OrderedDictionary
        {
            { "$decoded", true },
            { "items", new List<OrderedDictionary> { exact, new OrderedDictionary { { "$inferred", true } } } },
        };
        AssertEqual(
            true,
            ExactOnlyGate.ContainsNonExactMarker(nested),
            "gate detects a marker nested under a list");
    }

    private static void TestManagedReferenceRegistryTypeTreeGate()
    {
        var ordinaryReferences = new TypeTree
        {
            m_Nodes = new List<TypeTreeNode>
            {
                new("Example", "Base", 0, false),
                new("BipedReferences", "references", 1, false),
                new("PPtr<Transform>", "root", 2, false),
                new("int", "m_FileID", 3, false),
                new("SInt64", "m_PathID", 3, false),
            },
        };
        AssertEqual(
            false,
            Exporter.IsFinalTopLevelTypeTreeField(
                ordinaryReferences,
                "references",
                "ManagedReferencesRegistry"),
            "ordinary references field is not a managed registry");

        var managedRegistry = new TypeTree
        {
            m_Nodes = new List<TypeTreeNode>
            {
                new("Example", "Base", 0, false),
                new("int", "value", 1, false),
                new("ManagedReferencesRegistry", "references", 1, false),
                new("int", "version", 2, false),
                new("vector", "RefIds", 2, false),
            },
        };
        AssertEqual(
            true,
            Exporter.IsFinalTopLevelTypeTreeField(
                managedRegistry,
                "references",
                "ManagedReferencesRegistry"),
            "final managed registry field recognized");

        managedRegistry.m_Nodes.Add(new TypeTreeNode("int", "trailing", 1, false));
        AssertEqual(
            false,
            Exporter.IsFinalTopLevelTypeTreeField(
                managedRegistry,
                "references",
                "ManagedReferencesRegistry"),
            "non-final managed registry field rejected");
    }

    private static void TestValidationFailureRegistryRecovery()
    {
        var rawData = Convert.FromBase64String(
            "AAAAAAAAAAAAAAAAAQAAAAEAAADP1NXnFRjhgB8AAABCQl9lbnlfMDA0Nl9sYnNoYW1tYW5fY2FyZGVmZW5kAAAAAAASAAAA5aGU6Ziy546p5rOV5oCq54mpAAAAAAAAXV9+cUetnYAAAAAAAAAAAAAAAAAAAAAAAAAAAAEAAAC4zx2wAQAAAAEHFGlae401AQAAAKWVSHcBAAAAAQAAAKUDIAtmORkGAgAAAAIAAAClAyALZjkZBj8AAABFbmVteVNldHRsZW1lbnRCYXR0bGVCZWhhdmlvci9FbmVteVNldHRsZW1lbnRCYXR0bGVCZWhhdmlvckRhdGEAEgAAAEJleW9uZC5HYW1lcGxheS5BSQAADwAAAEdhbWVwbGF5LkJleW9uZADNzMw9AgAAAAAAAAABAAAAAgAAACgAAABlbnlfMDA0Nl9sYnNoYW1tYW5fYXR0YWNrY29yZV9zZXR0bGVtZW50AACgQCoAAABlbnlfMDA0Nl9sYnNoYW1tYW5fYXR0YWNrcGxheWVyX3NldHRsZW1lbnQAAAAAIEEBBxRpWnuNNTkAAABFbmVteVNldHRsZW1lbnRCYXR0bGVHcmFwaC9FbmVteVNldHRsZW1lbnRCYXR0bGVHcmFwaERhdGEAAAASAAAAQmV5b25kLkdhbWVwbGF5LkFJAAAPAAAAR2FtZXBsYXkuQmV5b25kAJqZmT4AAAAAAAAAAAAAAAAzz34bM5jQ9gAAoEAAAKBAAAAAAAAAoEAAAKBAAABwQgAAIEEAAAAAAAAAAA==");
        var references = Exporter.RecoverManagedReferencesForTesting(
            rawData,
            168,
            439445549081428901,
            3858876083966576385);
        AssertFlag(references, "$decoded", true, "validation-failure registry fully decoded");
        var entries = references["RefIds"] as List<OrderedDictionary>
            ?? throw new InvalidOperationException("recovered validation-failure entries missing");
        AssertEqual(2, entries.Count, "recovered validation-failure entry count");
        AssertEqual(439445549081428901L, Convert.ToInt64(entries[0]["rid"]), "first recovered registry RID");
        AssertEqual(3858876083966576385L, Convert.ToInt64(entries[1]["rid"]), "second recovered registry RID");
        var secondType = entries[1]["type"] as OrderedDictionary
            ?? throw new InvalidOperationException("second recovered registry type missing");
        AssertEqual(
            "EnemySettlementBattleGraph/EnemySettlementBattleGraphData",
            secondType["class"] as string,
            "second recovered registry class");
    }

    private static void TestAbilitySystemModeWeaponVisibilityProfile()
    {
        var observedEmptyProfile = Exporter.DecodeAbilitySystemModeConfigForTesting(
            BuildAbilitySystemModeConfigPayload(false));
        var observedMode = GetOnlyMode(observedEmptyProfile);
        AssertEqual("Patrol", observedMode["modeId"] as string, "observed mode id");
        AssertEqual(
            false,
            Convert.ToBoolean(observedMode["overrideWeaponVisibilityProfile"]),
            "observed weapon visibility override");
        var observedProfile = observedMode["weaponVisibilityProfile"] as OrderedDictionary
            ?? throw new InvalidOperationException("observed weapon visibility profile missing");
        var observedSlots = observedProfile["slots"] as List<OrderedDictionary>
            ?? throw new InvalidOperationException("observed weapon visibility slots missing");
        AssertEqual(
            0,
            observedSlots.Count,
            "observed empty weapon visibility slots");

        var populatedProfile = Exporter.DecodeAbilitySystemModeConfigForTesting(
            BuildAbilitySystemModeConfigPayload(true, (2, true, false)));
        var populatedMode = GetOnlyMode(populatedProfile);
        var profile = populatedMode["weaponVisibilityProfile"] as OrderedDictionary
            ?? throw new InvalidOperationException("populated weapon visibility profile missing");
        var slots = profile["slots"] as List<OrderedDictionary>
            ?? throw new InvalidOperationException("populated weapon visibility slots missing");
        AssertEqual(1, slots.Count, "populated weapon visibility slot count");
        AssertEqual(2, Convert.ToInt32(slots[0]["weaponIndex"]), "weapon visibility slot index");
        AssertEqual(true, Convert.ToBoolean(slots[0]["showWhenIdle"]), "weapon visible while idle");
        AssertEqual(false, Convert.ToBoolean(slots[0]["showWhenFight"]), "weapon hidden while fighting");
    }

    private static void TestAbilitySystemSkillDataBundleExactSerializedLayout()
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            for (var i = 0; i < 6; i++)
            {
                writer.Write(0);
            }
            WriteAlignedAsciiString(writer, "normal_skill");
            WriteAlignedAsciiString(writer, "ultimate_skill");
            WriteAlignedAsciiString(writer, "plunge_start");
            WriteAlignedAsciiString(writer, "plunge_end");
            WriteAlignedAsciiString(writer, "dodge_skill");
            writer.Write(2);
            writer.Write(1);
            writer.Write(9);
            writer.Write(0);
            writer.Write(1);
            writer.Write(0);
            writer.Write(1);
            writer.Write(1);
            writer.Write(1);
            WriteAlignedAsciiString(writer, "combo_power");
            writer.Write(12.5d);
            WriteAlignedAsciiString(writer, "ready");
            writer.Write(1);
            WriteAlignedAsciiString(writer, "combo_skill");
            WriteAlignedAsciiString(writer, "combo_node");
            writer.Write(1);
            writer.Write(3);
            writer.Write(1);
            WriteAlignedAsciiString(writer, "normal_skill");
            WriteAlignedAsciiString(writer, "HUD_ENEMY");
            writer.Write(1);
            WriteAlignedAsciiString(writer, "normal_skill");
            writer.Write(1);
            writer.Write(4);
        }

        var decoded = Exporter.DecodeAbilitySystemSkillDataBundleForTesting(stream.ToArray());
        AssertEqual(true, Convert.ToBoolean(decoded["enableComboSkillBlackboard"]), "combo blackboard enabled");
        AssertEqual("combo_skill", decoded["comboSkillId"] as string, "combo skill id");
        AssertEqual("HUD_ENEMY", decoded["hudPanelName"] as string, "HUD panel name");
        var blackboard = decoded["comboSkillBlackboard"] as OrderedDictionary
            ?? throw new InvalidOperationException("combo skill blackboard missing");
        AssertEqual(1, Convert.ToInt32(blackboard["count"]), "combo skill blackboard count");
        var conditions = decoded["comboSkillConditions"] as OrderedDictionary
            ?? throw new InvalidOperationException("combo skill conditions missing");
        AssertEqual(1, Convert.ToInt32(conditions["count"]), "combo skill condition count");
        var conditionEntries = conditions["entries"] as List<OrderedDictionary>
            ?? throw new InvalidOperationException("combo skill condition entries missing");
        AssertEqual(true, Convert.ToBoolean(conditionEntries[0]["comboSkillConditionImmediately"]), "combo skill condition immediate flag");
        var overrides = decoded["activeSkillTypeOverrides"] as OrderedDictionary
            ?? throw new InvalidOperationException("active skill type overrides missing");
        var entries = overrides["entries"] as List<OrderedDictionary>
            ?? throw new InvalidOperationException("active skill type override entries missing");
        AssertEqual(1, entries.Count, "active skill type override count");
        AssertEqual(4, Convert.ToInt32(entries[0]["value"]), "active skill type override value");
    }

    private static void TestLineFollowerSerializedTypeTreeLayout()
    {
        // Exact 100-byte payload from the pinned StreamingAssets corpus. The
        // TypeTree row's nominal byteSize is 26, but its two aligned UInt8
        // fields make the observed serialized stride 32 bytes.
        var payload = Convert.FromBase64String(
            "AwAAAAAAAACULMCGLCZLuwAAAACXAAAAAAAAAJgAAAACAAAAAAAAAJQsiVQIU1PKAAAAAJcAAAAAAAAAmAAAAAIAAAAAAAAAlCzs+EDebQkAAAAAlwAAAAAAAACYAAAAAgAAAA==");
        var typeTree = new TypeTree
        {
            m_Nodes = new List<TypeTreeNode>
            {
                new() { m_Level = 0, m_Type = "LineFollower", m_Name = "Base", m_ByteSize = -1, m_MetaFlag = 0x8000 },
                new() { m_Level = 1, m_Type = "LineFollowerData", m_Name = "data", m_ByteSize = -1, m_MetaFlag = 0x8000 },
                new() { m_Level = 2, m_Type = "Array", m_Name = "Array", m_ByteSize = -1, m_TypeFlags = 1, m_MetaFlag = 0x8000 },
                new() { m_Level = 3, m_Type = "int", m_Name = "size", m_ByteSize = 4 },
                new() { m_Level = 3, m_Type = "LineFollowerData", m_Name = "data", m_ByteSize = 26, m_MetaFlag = 0x8000 },
                new() { m_Level = 4, m_Type = "PPtr<$LineRenderer>", m_Name = "line", m_ByteSize = 12 },
                new() { m_Level = 5, m_Type = "int", m_Name = "m_FileID", m_ByteSize = 4, m_MetaFlag = 0x800001 },
                new() { m_Level = 5, m_Type = "SInt64", m_Name = "m_PathID", m_ByteSize = 8, m_MetaFlag = 0x800001 },
                new() { m_Level = 4, m_Type = "UInt8", m_Name = "useConfigSourceMountPoint", m_ByteSize = 1, m_MetaFlag = 0x4100 },
                new() { m_Level = 4, m_Type = "int", m_Name = "source", m_ByteSize = 4 },
                new() { m_Level = 4, m_Type = "UInt8", m_Name = "useConfigTargetMountPoint", m_ByteSize = 1, m_MetaFlag = 0x4100 },
                new() { m_Level = 4, m_Type = "int", m_Name = "target", m_ByteSize = 4 },
                new() { m_Level = 4, m_Type = "int", m_Name = "positionNum", m_ByteSize = 4 },
            },
            m_StringBuffer = Array.Empty<byte>(),
        };

        var decoded = TypeTreeHelper.ReadTypePayload(typeTree, payload, 0, payload.Length, out var bytesRead);
        AssertEqual((long)payload.Length, bytesRead, "LineFollower TypeTree bytes consumed");
        var rows = decoded["data"] as List<object>
            ?? throw new InvalidOperationException("LineFollower TypeTree rows missing");
        AssertEqual(3, rows.Count, "LineFollower TypeTree row count");
    }

    private static OrderedDictionary GetOnlyMode(OrderedDictionary modeConfig)
    {
        var modes = modeConfig["modes"] as List<OrderedDictionary>
            ?? throw new InvalidOperationException("decoded mode list missing");
        AssertEqual(1, modes.Count, "mode count");
        return modes[0];
    }

    private static byte[] BuildAbilitySystemModeConfigPayload(
        bool overrideWeaponVisibilityProfile,
        params (int WeaponIndex, bool ShowWhenIdle, bool ShowWhenFight)[] slots)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(1);
        WriteAlignedAsciiString(writer, "Patrol");
        writer.Write(1);
        WriteAlignedAsciiString(writer, "default");
        WriteAlignedAsciiString(writer, "");
        writer.Write(1);
        writer.Write(1);
        WriteAlignedAsciiString(writer, "common_enemy_passive_patrol");
        writer.Write(1);
        writer.Write(1f);
        writer.Write(1);
        writer.Write(360f);
        writer.Write(0);
        writer.Write(1);
        writer.Write(0);
        writer.Write(0);
        writer.Write(1);
        WriteAlignedAsciiString(writer, "isWalk");
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);
        WriteAlignedAsciiString(writer, "");
        writer.Write(0);
        WriteAlignedAsciiString(writer, "");
        writer.Write(0);
        writer.Write(overrideWeaponVisibilityProfile ? 1 : 0);
        writer.Write(slots.Length);
        foreach (var slot in slots)
        {
            writer.Write(slot.WeaponIndex);
            writer.Write(slot.ShowWhenIdle ? 1 : 0);
            writer.Write(slot.ShowWhenFight ? 1 : 0);
        }
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);
        return stream.ToArray();
    }

    private static void WriteAlignedAsciiString(BinaryWriter writer, string value)
    {
        var bytes = System.Text.Encoding.ASCII.GetBytes(value);
        writer.Write(bytes.Length);
        writer.Write(bytes);
        while ((writer.BaseStream.Position & 3) != 0)
        {
            writer.Write((byte)0);
        }
    }

    private static OrderedDictionary BuildRegistryType(params OrderedDictionary[] entries)
    {
        return new OrderedDictionary
        {
            {
                "references",
                new OrderedDictionary
                {
                    { "version", 2 },
                    { "RefIds", entries.ToList() },
                }
            },
        };
    }

    private static OrderedDictionary BuildEntry(long rid, string className, string namespaceName, string assemblyName)
    {
        return new OrderedDictionary
        {
            { "rid", rid },
            {
                "type",
                new OrderedDictionary
                {
                    { "class", className },
                    { "ns", namespaceName },
                    { "asm", assemblyName },
                }
            },
            { "data", new OrderedDictionary() },
        };
    }

    private static byte[] Words(params uint[] words)
    {
        var bytes = new byte[words.Length * sizeof(uint)];
        Buffer.BlockCopy(words, 0, bytes, 0, bytes.Length);
        if (!BitConverter.IsLittleEndian)
        {
            for (var offset = 0; offset < bytes.Length; offset += sizeof(uint))
            {
                Array.Reverse(bytes, offset, sizeof(uint));
            }
        }
        return bytes;
    }

    private static byte[] AppendWord(byte[] payload, int value)
    {
        var result = new byte[payload.Length + sizeof(int)];
        Buffer.BlockCopy(payload, 0, result, 0, payload.Length);
        Buffer.BlockCopy(BitConverter.GetBytes(value), 0, result, payload.Length, sizeof(int));
        return result;
    }

    private static void AssertNotExactAndVisiblyIncomplete(OrderedDictionary dictionary, string label)
    {
        AssertFlag(dictionary, "exactTypeTreeDecoded", false, $"{label} exact marker");
        var visiblyIncomplete = new[] { "$partial", "$unparsed", "$heuristic" }
            .Any(key => dictionary.Contains(key) && dictionary[key] is bool flag && flag);
        AssertEqual(true, visiblyIncomplete, $"{label} visible incomplete marker");
    }

    private static void AssertFlag(OrderedDictionary dictionary, string key, bool expected, string label)
    {
        var actual = dictionary.Contains(key) && dictionary[key] is bool flag && flag;
        AssertEqual(expected, actual, label);
    }

    private static void AssertEqual<T>(T expected, T actual, string label)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"{label}: expected {expected}, got {actual}");
        }
    }

    private static void AssertBytesEqual(byte[] expected, byte[] actual, string label)
    {
        if (!expected.SequenceEqual(actual))
        {
            throw new InvalidOperationException($"{label}: byte sequences differ");
        }
    }
}

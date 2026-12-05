using System.Security.Cryptography;
using System.Text;
using AnimeStudio.CLI;
using Newtonsoft.Json.Linq;

// export-resources builds the resources repository tree from a decompile-game output: one status row per logical
// file, committed text outputs, exact MemoryPack JSON in place of the raw binary, media kept local with a reason,
// the type map split per assembly, and the same bytes on every run.
static class ResourceExportTests
{
    public static void Run()
    {
        var root = Path.Combine(Path.GetTempPath(), $"animestudio-resources-{Guid.NewGuid():N}");
        try
        {
            var source = Path.Combine(root, "decompiled");
            WriteFixture(source);
            var repository = Path.Combine(root, "repository");

            var summary = EndfieldResourceExport.Export(source, repository, "pc", "9.9.9", TextWriter.Null);
            Expect(summary.Files == 6, $"six logical files get a status row (got {summary.Files})");
            Expect(summary.Decoded == 3 && summary.Undecoded == 2 && summary.Failed == 1 && summary.Raw == 0,
                $"statuses decoded 3, undecoded 2, failed 1 (got {summary.Decoded}/{summary.Undecoded}/{summary.Failed}/{summary.Raw})");

            var pc = Path.Combine(repository, "pc");
            Expect(File.ReadAllText(Path.Combine(pc, "files", "Lua", "a.lua")) == "return 1\n", "decoded Lua is committed byte for byte");
            Expect(File.Exists(Path.Combine(pc, "files", "JsonData", "Data", "Json", "a.bytes.json")), "exact MemoryPack JSON is committed");
            Expect(!File.Exists(Path.Combine(pc, "files", "JsonData", "Data", "Json", "a.bytes")), "the raw MemoryPack binary stays local");
            Expect(!File.Exists(Path.Combine(pc, "files", "Lua", "img.png")), "media stays local");

            var status = Rows(Path.Combine(pc, "coverage", "files")).ToDictionary(r => (string)r["key"]!, r => r);
            Expect((string?)status["AAA/Data/Json/a.bytes"]["status"] == "decoded", "MemoryPack file is decoded");
            Expect((string?)status["BBB/notrun.lua"]["extractStatus"] == "not-extracted", "indexed file outside the run is reported");
            Expect((string?)status["CCC/bundle1"]["extractStatus"] == "bundle-converted", "exported bundle chunk is linked");
            Expect((string?)status["CCC/bundle2"]["status"] == "failed" && (string?)status["CCC/bundle2"]["extractStatus"] == "missing-chunk", "absent chunk fails");
            var local = Rows(Path.Combine(pc, "coverage", "local-only")).Select(r => ((string)r["path"]!, (string)r["reason"]!)).ToList();
            Expect(local.Contains(("vfs/Lua/img.png", "media-or-binary-ext")), "media output is listed with its reason");
            Expect(local.Contains(("vfs/JsonData/Data/Json/a.bytes", "original-memorypack")), "raw MemoryPack output is listed");
            Expect(local.Contains(("il2cpp/DummyDll/Game.dll", "media-or-binary-ext")), "DummyDll stays local");

            var header = JObject.Parse(File.ReadAllText(Path.Combine(pc, "il2cpp", "il2cpp-map.header.json")));
            Expect((int)header["typeCount"]! == 3 && header["types"] == null, "type map header keeps the totals, not the types");
            Expect(Rows(Path.Combine(pc, "il2cpp", "types"), "Game.part000.jsonl").Count == 2, "types are split per assembly");
            Expect(File.Exists(Path.Combine(pc, "il2cpp", "memorypack-schema.json")), "MemoryPack schema is committed");
            Expect(File.Exists(Path.Combine(pc, "release", "release.json")) && File.Exists(Path.Combine(pc, "story", "network-mask.json")),
                "the server's step outputs are committed");
            var skillSource = Path.Combine(source, "server-configs", "CommonSkillConfig.json");
            var skills = EndfieldCommonSkillConfig.Runtime(pc);
            Expect((string?)skills["config"]?["Character"]?["skillConfigs"]?[0]?["skillId"] == "authored_skill",
                "server configurations follow the Character key in the original Unity dictionary");
            Expect(JToken.DeepEquals(JToken.Parse(File.ReadAllText(skillSource)),
                JToken.Parse(File.ReadAllText(Path.Combine(pc, "server-configs", "CommonSkillConfig.json")))),
                "the CommonSkillConfig source and provenance survive resource export");
            ExpectThrows<InvalidDataException>(() => EndfieldCommonSkillConfig.Project(JObject.Parse("""{"_keyData":[8,8],"_valueData":[{},{}]}""")),
                "duplicate Character dictionary keys fail the projection");
            Expect(File.ReadAllBytes(Path.Combine(pc, "protocol", "protocol.sqlite")).Length == 5, "a small step database is committed byte for byte");
            Expect(File.ReadAllBytes(Path.Combine(pc, "story", "decoded-dialogue", "x", "dlg.json")).Length == 4, "story TextAssets keep their bytes (their manifests hash them)");
            var manifest = JObject.Parse(File.ReadAllText(Path.Combine(pc, EndfieldResourceExport.ManifestName)));
            Expect((string?)manifest["label"] == "9.9.9" && (string?)manifest["decompileInput"] == "identity-1", "export manifest records label and input");
            Expect(File.ReadAllText(Path.Combine(repository, "README.md")).Contains("| pc | 9.9.9 |"), "README lists the platform");
            Expect(File.ReadAllText(Path.Combine(repository, ".gitattributes")).Contains("* -text"), "game files are stored byte for byte");

            var first = TreeHash(repository);
            EndfieldResourceExport.Export(source, repository, "pc", "9.9.9", TextWriter.Null);
            Expect(TreeHash(repository) == first, "a second export writes identical bytes");

            var foreign = Path.Combine(repository, "android");
            Directory.CreateDirectory(foreign);
            File.WriteAllText(Path.Combine(foreign, "notes.txt"), "kept");
            ExpectThrows<IOException>(() => EndfieldResourceExport.Export(source, repository, "android", null, TextWriter.Null), "a folder it did not write is never replaced");
            Expect(File.Exists(Path.Combine(foreign, "notes.txt")), "the foreign folder is untouched");
            ExpectThrows<ArgumentException>(() => EndfieldResourceExport.Export(source, Path.Combine(source, "repo"), "pc", null, TextWriter.Null), "the repository cannot be inside the decompile output");
            Console.WriteLine("Resource export tests passed.");
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private static void WriteFixture(string source)
    {
        void Write(string relative, string text)
        {
            var path = Path.Combine(source, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }
        void WriteBytes(string relative, byte[] bytes)
        {
            var path = Path.Combine(source, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
        }

        var raw = new byte[] { 0x92, 0x00, 0x01, 0x02 };
        WriteBytes("vfs/JsonData/Data/Json/a.bytes", raw);
        Write("vfs/Lua/a.lua", "return 1\n");
        WriteBytes("vfs/Lua/img.png", new byte[] { 0x89, 0x50, 0x4E, 0x47 });
        var decodedJson = "{\"id\":1}";
        Write("json-decoded/JsonData/a.bytes.json", decodedJson);
        Write("json-decoded/JsonData/decode-results.jsonl",
            $"{{\"Path\":\"a.bytes\",\"Exact\":true,\"Consumed\":4,\"Size\":4,\"OutputLength\":{decodedJson.Length}}}\n");
        Write("vfs/_extract/ledger.jsonl", string.Join("\n",
            "{\"key\":\"AAA/Data/Json/a.bytes\",\"blockType\":\"JsonData\",\"status\":\"raw\",\"length\":4,\"chunk\":\"c1.chk\",\"outputs\":[\"JsonData/Data/Json/a.bytes\"],\"outputLengths\":[4]}",
            "{\"key\":\"BBB/a.lua\",\"blockType\":\"Lua\",\"status\":\"decoded\",\"length\":9,\"chunk\":\"c2.chk\",\"outputs\":[\"Lua/a.lua\"],\"outputLengths\":[9]}",
            "{\"key\":\"BBB/img.png\",\"blockType\":\"Lua\",\"status\":\"decoded\",\"length\":4,\"chunk\":\"c2.chk\",\"outputs\":[\"Lua/img.png\"],\"outputLengths\":[4]}",
            "{\"key\":\"BBB/torn") + "\n");
        Write("vfs/_extract/summary.json", "{\r\n  \"files\": 3\r\n}");
        Write("index/vfs-index.jsonl", string.Join("\n",
            "{\"recordType\":\"header\",\"format\":1}",
            "{\"recordType\":\"block\",\"blockType\":\"JsonData\",\"hashDirectory\":\"AAA\"}",
            "{\"recordType\":\"block\",\"blockType\":\"Lua\",\"hashDirectory\":\"BBB\"}",
            "{\"recordType\":\"block\",\"blockType\":\"Bundle\",\"hashDirectory\":\"CCC\"}",
            "{\"recordType\":\"chunk\",\"chunkId\":\"c1\",\"hashDirectory\":\"AAA\",\"fileName\":\"c1.chk\",\"exists\":true}",
            "{\"recordType\":\"chunk\",\"chunkId\":\"c2\",\"hashDirectory\":\"BBB\",\"fileName\":\"c2.chk\",\"exists\":true}",
            "{\"recordType\":\"chunk\",\"chunkId\":\"c3\",\"hashDirectory\":\"CCC\",\"fileName\":\"x.chk\",\"exists\":true}",
            "{\"recordType\":\"chunk\",\"chunkId\":\"c4\",\"hashDirectory\":\"CCC\",\"fileName\":\"y.chk\",\"exists\":false}",
            "{\"recordType\":\"file\",\"blockName\":\"JsonData\",\"fileName\":\"Data/Json/a.bytes\",\"chunkId\":\"c1\",\"length\":4}",
            "{\"recordType\":\"file\",\"blockName\":\"Lua\",\"fileName\":\"a.lua\",\"chunkId\":\"c2\",\"length\":9}",
            "{\"recordType\":\"file\",\"blockName\":\"Lua\",\"fileName\":\"img.png\",\"chunkId\":\"c2\",\"length\":4}",
            "{\"recordType\":\"file\",\"blockName\":\"Lua\",\"fileName\":\"notrun.lua\",\"chunkId\":\"c2\",\"length\":3}",
            "{\"recordType\":\"file\",\"blockName\":\"Bundle\",\"fileName\":\"bundle1\",\"chunkId\":\"c3\",\"length\":100}",
            "{\"recordType\":\"file\",\"blockName\":\"Bundle\",\"fileName\":\"bundle2\",\"chunkId\":\"c4\",\"length\":100}",
            "{\"recordType\":\"summary\",\"files\":6}") + "\n");
        Write("assets/Bundle/CCC/x/Mesh/m.obj", "v 0");
        Write("assets/Bundle/CCC/x/.done", "[{\"Path\":\"Mesh/m.obj\",\"Length\":3}]");
        Write("il2cpp/il2cpp-map.json", "{\"format\":1,\"types\":[" +
            "{\"assembly\":\"Game.dll\",\"fullName\":\"A\"},{\"assembly\":\"Game.dll\",\"fullName\":\"B\"},{\"assembly\":\"Other.dll\",\"fullName\":\"C\"}]}");
        Write("il2cpp/memorypack-schema.json", "{\"types\":[]}");
        WriteBytes("il2cpp/DummyDll/Game.dll", new byte[] { 0x4D, 0x5A, 0x00, 0x00 });
        Write("release/release.json", "{\"format\":\"x\"}");
        WriteBytes("protocol/protocol.sqlite", new byte[] { 0x53, 0x51, 0x4C, 0x00, 0x01 });
        Write("story/network-mask.json", "{}");
        Write("server-configs/CommonSkillConfig.json", """{"assetPath":"assets/beyond/dynamicassets/gamedata/gameplayconfig/commonskillconfig.asset","config":{"_keyData":[16,8],"_valueData":[{},{"skillConfigs":[{"skillId":"authored_skill","skillType":3}]}]}}""");
        WriteBytes("story/decoded-dialogue/x/dlg.json", new byte[] { 0x7B, 0x0D, 0x0A, 0x7D });
        Write("_decompile/state.json", "{\"InputIdentity\":\"identity-1\"}");
        Write("decompile-report.json", "{}");
    }

    private static List<JObject> Rows(string directory, string pattern = "*.jsonl") =>
        Directory.EnumerateFiles(directory, pattern, SearchOption.AllDirectories)
            .SelectMany(File.ReadLines).Where(l => l.Length > 0).Select(JObject.Parse).ToList();

    private static string TreeHash(string root)
    {
        var text = new StringBuilder();
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            text.Append(Path.GetRelativePath(root, file)).Append(':').Append(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))).Append('\n');
        return text.ToString();
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("Resource export: " + message);
    }

    private static void ExpectThrows<T>(Action action, string message) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }
        throw new InvalidOperationException("Resource export: " + message);
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    /// <summary>
    /// <c>export-server-assets</c>: writes the client data a LR-S style server reads, in that server's layout, from a
    /// published resources platform folder (<c>export-resources</c> output). Tables become
    /// <c>assets/tables/&lt;Table&gt;.json</c>: maps as <c>[{"Key": …, "Value": …}]</c> lists with the declared key type,
    /// <c>I18nText</c> as its English string, <c>float</c> fields as their shortest binary32 text. Configs become
    /// <c>assets/configs/&lt;Name&gt;.json</c> from the MemoryPack JSON they are built from. Types come from the table
    /// schemas the export carries, not from the values.
    /// </summary>
    internal static class EndfieldServerAssets
    {
        internal const string Command = "export-server-assets";
        internal const string TablesFolder = "assets/tables";
        internal const string ConfigsFolder = "assets/configs";

        /// <summary>Server configs this command builds and the JSON data they come from (paths under files/JsonData/Data/Json).</summary>
        internal static readonly IReadOnlyDictionary<string, string> Configs = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["LevelConfigTable.json"] = "LevelConfig/*.json, keyed by m_id",
            ["MapMarkDataTable.json"] = "GameplayConfig/LevelMapMark.json",
            ["TeleportValidationDataTable.json"] = "GameplayConfig/*TeleportValidationDataTable.json, merged",
            ["WorldEntityRegistry.json"] = "GameplayConfig/WorldEntityRegistry.json",
            ["InteractiveTemplates.json"] = "Interactive/InteractiveData/*.json: each template's (and variant's) saved properties",
            ["InteractiveRewards.json"] = "LevelData/**/*.json: each placed interactive's reward_id property (chests, collectibles)",
        };

        internal const string Help = """
            Usage: AnimeStudio.CLI.exe export-server-assets <PLATFORM_FOLDER> -o <SERVER_REPOSITORY> [OPTIONS]

            Write the client tables and configs a LR-S style server reads, in its layout, from a resources platform
            folder written by export-resources (for example endfield-resources/pc):
              assets/tables/<Table>.json    a config table; maps as [{"Key": ..., "Value": ...}] lists (declared key
                                            type), I18nText as English text, float fields as shortest binary32 text
              assets/configs/<Name>.json    LevelConfigTable (LevelConfig/*), MapMarkDataTable (LevelMapMark),
                                            TeleportValidationDataTable (all *TeleportValidationDataTable files
                                            merged), WorldEntityRegistry, InteractiveTemplates (each interactive
                                            template's and variant's saved properties: name, id, type, default),
                                            InteractiveRewards (each placed interactive's reward_id, from LevelData),
                                            and any table whose root is one bean (ActivityConst, GlobalConst, ...)
            Every table and config already in the server's folders is rewritten from this release, and so is every
            one the server's code declares (a "<Name>.json" in gamesv/src/Assets.zig or gamesv/src/Assets/**/*.zig:
            under Assets/Tables a table, elsewhere a config), so adding a table to the server is adding its Zig file.
            Other files are left alone and listed.

            Options:
              -o, --output <SERVER_REPOSITORY>   Server repository root (required).
                  --table <NAME>                 Also write this table (repeatable), for example CharGrowthTable.
                  --config <NAME>                Also write this config (repeatable), for example LevelConfigTable.
                  --no-declared                  Don't add the tables and configs the server's code declares.
                  --check                        After writing, check every field a declared struct requires (a
                                                 top-level field without a default in a file with
                                                 `pub const file = "<Name>.json";`) is in every row, and list the
                                                 written files no code reads. Exits with 1 when a field is missing.
            """;

        internal sealed record Result(IReadOnlyList<string> Tables, IReadOnlyList<string> Configs, IReadOnlyList<string> Kept, IReadOnlyList<string> Added);

        /// <summary>A table or config the server's code names, and the fields its root struct requires (when it has one).</summary>
        internal sealed record Declaration(string Name, bool IsConfig, IReadOnlyList<string> Fields);

        /// <summary>Missing required fields (or files) and written files no code reads.</summary>
        internal sealed record CheckReport(IReadOnlyList<string> Problems, IReadOnlyList<string> Unread);

        public static int Run(string[] args)
        {
            string? source = null, server = null;
            var tables = new List<string>();
            var configs = new List<string>();
            bool declared = true, check = false;
            for (var i = 1; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "-o":
                    case "--output":
                        server = Next(args, ref i);
                        break;
                    case "--table":
                        tables.Add(Next(args, ref i));
                        break;
                    case "--config":
                        configs.Add(Next(args, ref i));
                        break;
                    case "--no-declared":
                        declared = false;
                        break;
                    case "--check":
                        check = true;
                        break;
                    default:
                        if (args[i].StartsWith('-') || source != null)
                            throw new ArgumentException($"Unexpected argument '{args[i]}'. See export-server-assets --help.");
                        source = args[i];
                        break;
                }
            }
            if (source == null || server == null)
                throw new ArgumentException("export-server-assets needs a platform folder and -o <SERVER_REPOSITORY>.");

            var result = Export(source, server, tables, configs, declared);
            if (result.Added.Count != 0)
                Console.WriteLine($"Added {result.Added.Count} the server declares: {string.Join(", ", result.Added)}");
            Console.WriteLine($"Wrote {result.Tables.Count} tables to {TablesFolder}: {string.Join(", ", result.Tables)}");
            Console.WriteLine($"Wrote {result.Configs.Count} configs to {ConfigsFolder}: {string.Join(", ", result.Configs)}");
            foreach (var kept in result.Kept)
                Console.WriteLine($"Kept {kept}: no AnimeStudio source for it in this export.");
            if (!check)
                return 0;

            var report = Check(server);
            foreach (var unread in report.Unread)
                Console.WriteLine($"Unread {unread}: no code in gamesv/src/Assets names it.");
            foreach (var problem in report.Problems)
                Console.WriteLine($"Missing {problem}");
            Console.WriteLine(report.Problems.Count == 0 ? "Check: every declared field is present." : $"Check: {report.Problems.Count} problems.");
            return report.Problems.Count == 0 ? 0 : 1;
        }

        private static string Next(string[] args, ref int i)
        {
            if (i + 1 >= args.Length)
                throw new ArgumentException($"{args[i]} needs a value.");
            return args[++i];
        }

        internal static Result Export(string platform, string server, IEnumerable<string> extraTables, IEnumerable<string> extraConfigs, bool declared = true)
        {
            var tableDir = Path.Combine(platform, "files", "Table", "Table");
            var schemaDir = Path.Combine(platform, "tables", "schemas");
            var jsonDir = Path.Combine(platform, "files", "JsonData", "Data", "Json");
            if (!Directory.Exists(tableDir) || !Directory.Exists(schemaDir))
                throw new DirectoryNotFoundException($"{platform} is not an export-resources platform folder (files/Table/Table and tables/schemas are needed).");

            var tablesOut = Path.Combine(server, TablesFolder);
            var configsOut = Path.Combine(server, ConfigsFolder);
            var declarations = declared ? Declarations(server) : Array.Empty<Declaration>();
            var listedTables = Listed(tablesOut).ToHashSet(StringComparer.Ordinal);
            var listedConfigs = Listed(configsOut).ToHashSet(StringComparer.Ordinal);
            var declaredTables = declarations.Where(d => !d.IsConfig).Select(d => d.Name);
            var declaredConfigs = declarations.Where(d => d.IsConfig).Select(d => d.Name);
            var tableNames = listedTables.Concat(extraTables.Select(Bare)).Concat(declaredTables).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToList();
            var configNames = listedConfigs.Concat(extraConfigs.Select(Bare)).Concat(declaredConfigs).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToList();
            var added = declarations.Select(d => d.Name).Where(n => !listedTables.Contains(n) && !listedConfigs.Contains(n)).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToList();
            var kept = configNames.Where(n => !HasRecipe(tableDir, schemaDir, n)).Select(n => $"{ConfigsFolder}/{n}.json").ToList();
            configNames.RemoveAll(n => !HasRecipe(tableDir, schemaDir, n));

            var text = new Lazy<IReadOnlyDictionary<string, string>>(() => English(tableDir));
            var outputs = new List<(string Path, JToken Value, int Indent)>();
            foreach (var name in tableNames)
                outputs.Add((Path.Combine(tablesOut, name + ".json"), Table(tableDir, schemaDir, name, text), 2));
            foreach (var name in configNames)
                outputs.Add((Path.Combine(configsOut, name + ".json"), Config(tableDir, schemaDir, jsonDir, name, text), 2));

            // Everything is converted before the first file is replaced, so a failure leaves the server unchanged.
            Directory.CreateDirectory(tablesOut);
            Directory.CreateDirectory(configsOut);
            foreach (var (path, value, indent) in outputs)
                File.WriteAllText(path, Serialize(value, indent), new UTF8Encoding(false));
            return new Result(tableNames, configNames, kept, added);
        }

        private static readonly Regex JsonName = new("\"([A-Za-z0-9_]+)\\.json\"", RegexOptions.CultureInvariant);
        private static readonly Regex RootFile = new("^pub const file = \"([A-Za-z0-9_]+)\\.json\";", RegexOptions.Multiline | RegexOptions.CultureInvariant);
        private static readonly Regex RootField = new("^([A-Za-z_][A-Za-z0-9_]*):([^\\n]*)$", RegexOptions.Multiline | RegexOptions.CultureInvariant);

        /// <summary>
        /// The tables and configs the server's code names: every <c>"&lt;Name&gt;.json"</c> in <c>gamesv/src/Assets.zig</c> and
        /// <c>gamesv/src/Assets/**/*.zig</c> (under <c>Assets/Tables</c> a table, elsewhere a config). A file whose root is the
        /// struct of a file (<c>pub const file = "…";</c> at the start of a line) also gives the top-level fields without a
        /// default, which <c>std.json</c> requires in every row.
        /// </summary>
        internal static IReadOnlyList<Declaration> Declarations(string server)
        {
            var source = Path.Combine(server, "gamesv", "src");
            var folder = Path.Combine(source, "Assets");
            var files = new List<string>();
            if (File.Exists(Path.Combine(source, "Assets.zig")))
                files.Add(Path.Combine(source, "Assets.zig"));
            if (Directory.Exists(folder))
                files.AddRange(Directory.EnumerateFiles(folder, "*.zig", SearchOption.AllDirectories));

            var found = new Dictionary<string, Declaration>(StringComparer.Ordinal);
            foreach (var file in files.OrderBy(f => f, StringComparer.Ordinal))
            {
                var text = File.ReadAllText(file).Replace("\r\n", "\n");
                var relative = Path.GetRelativePath(folder, file).Replace('\\', '/');
                var isTable = relative == "Tables.zig" || relative.StartsWith("Tables/", StringComparison.Ordinal);
                var root = RootFile.Match(text);
                foreach (Match match in JsonName.Matches(text))
                {
                    var name = match.Groups[1].Value;
                    var fields = root.Success && root.Groups[1].Value == name ? RequiredFields(text) : Array.Empty<string>();
                    if (found.TryGetValue(name, out var known))
                        found[name] = new Declaration(name, known.IsConfig && !isTable, known.Fields.Count >= fields.Count ? known.Fields : fields);
                    else
                        found[name] = new Declaration(name, !isTable, fields);
                }
            }
            return found.Values.OrderBy(d => d.Name, StringComparer.Ordinal).ToList();
        }

        private static IReadOnlyList<string> RequiredFields(string text) => RootField.Matches(text)
            .Where(m => !m.Groups[2].Value.Contains('=') && !m.Groups[1].Value.Equals("test", StringComparison.Ordinal))
            .Select(m => m.Groups[1].Value)
            .ToList();

        /// <summary>Checks the written files against <see cref="Declarations"/>.</summary>
        internal static CheckReport Check(string server)
        {
            var declarations = Declarations(server);
            var problems = new List<string>();
            foreach (var declaration in declarations.Where(d => d.Fields.Count != 0))
            {
                var folder = declaration.IsConfig ? ConfigsFolder : TablesFolder;
                var path = Path.Combine(server, folder, declaration.Name + ".json");
                if (!File.Exists(path))
                {
                    problems.Add($"{folder}/{declaration.Name}.json: the file isn't written");
                    continue;
                }

                var root = Read(path);
                var rows = root is JArray list
                    ? list.OfType<JObject>().Select(row => row["Value"]).OfType<JObject>().ToList()
                    : root is JObject single ? new List<JObject> { single } : new List<JObject>();
                foreach (var field in declaration.Fields)
                {
                    var lacking = rows.Count(row => row[field] == null);
                    if (lacking != 0)
                        problems.Add($"{folder}/{declaration.Name}.json: '{field}' is missing from {lacking} of {rows.Count} rows");
                }
            }

            var names = declarations.Select(d => d.Name).ToHashSet(StringComparer.Ordinal);
            var unread = Listed(Path.Combine(server, TablesFolder)).Where(n => !names.Contains(n)).Select(n => $"{TablesFolder}/{n}.json")
                .Concat(Listed(Path.Combine(server, ConfigsFolder)).Where(n => !names.Contains(n)).Select(n => $"{ConfigsFolder}/{n}.json"))
                .OrderBy(n => n, StringComparer.Ordinal).ToList();
            return new CheckReport(problems, unread);
        }

        /// <summary>A config is built by a recipe of <see cref="Configs"/>, or is a table whose root is one bean (a <c>*Const</c>).</summary>
        private static bool HasRecipe(string tableDir, string schemaDir, string name)
        {
            if (Configs.ContainsKey(name + ".json"))
                return true;
            var schema = Path.Combine(schemaDir, name + ".json");
            return File.Exists(Path.Combine(tableDir, name + ".json")) && File.Exists(schema) && (string?)Read(schema)["root"]?["type"] == "bean";
        }

        private static IEnumerable<string> Listed(string folder) => Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!)
            : Enumerable.Empty<string>();

        private static string Bare(string name) => name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? name[..^5] : name;

        internal static string Serialize(JToken value, int indent)
        {
            var output = new StringWriter { NewLine = "\n" };
            using (var writer = new JsonTextWriter(output) { CloseOutput = false, Formatting = Formatting.Indented, Indentation = indent })
                value.WriteTo(writer);
            output.Write('\n');
            return output.ToString();
        }

        private static JToken Read(string path)
        {
            using var reader = new JsonTextReader(new StreamReader(path, Encoding.UTF8)) { DateParseHandling = DateParseHandling.None, FloatParseHandling = FloatParseHandling.Double };
            return JToken.ReadFrom(reader);
        }

        /// <summary>I18nTextTable_EN: text id -> English text.</summary>
        private static IReadOnlyDictionary<string, string> English(string tableDir)
        {
            var path = Path.Combine(tableDir, "I18nTextTable_EN.json");
            if (!File.Exists(path))
                throw new FileNotFoundException("I18nText fields need the English text table.", path);
            return ((JObject)Read(path)).Properties().ToDictionary(p => p.Name, p => (string?)p.Value ?? "", StringComparer.Ordinal);
        }

        internal static JToken Table(string tableDir, string schemaDir, string name, Lazy<IReadOnlyDictionary<string, string>> text)
        {
            var dataPath = Path.Combine(tableDir, name + ".json");
            var schemaPath = Path.Combine(schemaDir, name + ".json");
            if (!File.Exists(dataPath) || !File.Exists(schemaPath))
                throw new FileNotFoundException($"Table {name} is not in this export (needs files/Table/Table/{name}.json and tables/schemas/{name}.json).");
            var schema = new Schema((JObject)Read(schemaPath));
            var root = (JObject)schema.Json["root"]!;
            var data = Read(dataPath);
            return (string?)root["type"] == "map"
                ? schema.Convert(data, $"map<{(string)root["key"]!},{(string)root["value"]!}>", text, name)
                : schema.Convert(data, (string)root["value"]!, text, name);
        }

        private static JToken Config(string tableDir, string schemaDir, string jsonDir, string name, Lazy<IReadOnlyDictionary<string, string>> text)
        {
            switch (name)
            {
                case "LevelConfigTable":
                {
                    var levels = new SortedDictionary<string, JToken>(StringComparer.Ordinal);
                    foreach (var file in Directory.EnumerateFiles(Path.Combine(jsonDir, "LevelConfig"), "*.json"))
                    {
                        var level = Data(file);
                        var id = (string?)level["m_id"] ?? throw new InvalidDataException($"{file} has no m_id.");
                        if (!levels.TryAdd(id, level))
                            throw new InvalidDataException($"Level {id} is defined twice.");
                    }
                    return new JObject(levels.Select(l => new JProperty(l.Key, l.Value)));
                }
                case "MapMarkDataTable":
                    return Data(Path.Combine(jsonDir, "GameplayConfig", "LevelMapMark.json"));
                case "WorldEntityRegistry":
                    return Data(Path.Combine(jsonDir, "GameplayConfig", "WorldEntityRegistry.json"));
                case "InteractiveTemplates":
                    return InteractiveTemplates(Path.Combine(jsonDir, "Interactive", "InteractiveData"));
                case "InteractiveRewards":
                    return InteractiveRewards(Path.Combine(jsonDir, "LevelData"));
                case "TeleportValidationDataTable":
                {
                    var merged = new JObject();
                    foreach (var file in Directory.EnumerateFiles(Path.Combine(jsonDir, "GameplayConfig"), "*TeleportValidationDataTable.json").OrderBy(f => f, StringComparer.Ordinal))
                    {
                        foreach (var (id, entry) in Pairs(Data(file)["teleportValidationDatas"], file))
                        {
                            if (merged.ContainsKey(id))
                                throw new InvalidDataException($"Teleport validation {id} is defined twice ({Path.GetFileName(file)}).");
                            merged.Add(id, entry);
                        }
                    }
                    return new JObject(new JProperty("teleportValidationDatas", merged));
                }
                default:
                    return Table(tableDir, schemaDir, name, text);
            }
        }

        /// <summary>
        /// Every interactive template's saved properties (the state the server keeps per instance), keyed by template
        /// id, variants included with their base's properties: <c>{"id": {"saveProperties": [{"key", "id", "type",
        /// "default"}]}}</c>. <c>id</c> is the template's <c>propertyKeyToIdMap</c> entry, <c>type</c> the client's
        /// parameter type, <c>default</c> the first value's raw 64 bits.
        /// </summary>
        internal static JObject InteractiveTemplates(string dataDir)
        {
            var templates = new SortedDictionary<string, JToken>(StringComparer.Ordinal);
            var variants = new List<(string Id, JObject Template)>();
            foreach (var file in Directory.EnumerateFiles(dataDir, "*.json").OrderBy(f => f, StringComparer.Ordinal))
            {
                var data = Data(file);
                var id = (string?)data["id"] ?? throw new InvalidDataException($"{file} has no id.");
                var keyToId = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var (key, value) in Pairs(data["propertyKeyToIdMap"], file))
                    keyToId[key] = (int)value;

                var properties = new JArray();
                foreach (var property in (JArray?)data["saveProperties"] ?? new JArray())
                {
                    var key = (string)property["key"]!;
                    if (!keyToId.TryGetValue(key, out var number))
                        throw new InvalidDataException($"{file}: saved property {key} has no id.");
                    var values = (JArray?)property["value"]?["valueArray"];
                    properties.Add(new JObject(
                        new JProperty("key", key),
                        new JProperty("id", number),
                        new JProperty("type", (int)property["value"]!["type"]!),
                        new JProperty("default", values is { Count: > 0 } ? (long)values[0]["valueBit64"]! : 0L)));
                }

                var template = new JObject(new JProperty("saveProperties", properties));
                if (!templates.TryAdd(id, template))
                    throw new InvalidDataException($"Interactive template {id} is defined twice.");
                foreach (var variant in (JArray?)data["templateVariant"] ?? new JArray())
                {
                    if (variant is JArray { Count: 2 } pair && pair[0].Type == JTokenType.String)
                        variants.Add(((string)pair[0]!, template));
                }
            }
            // A template of its own wins over a variant of the same name.
            foreach (var (variantId, template) in variants)
                templates.TryAdd(variantId, template.DeepClone());
            return new JObject(templates.Select(t => new JProperty(t.Key, t.Value)));
        }

        /// <summary>
        /// The <c>reward_id</c> property of every interactive placed in the levels (treasure chests, collectibles),
        /// keyed by the instance's <c>levelLogicId</c>: <c>{"rewardIds": {"2100010036": "reward_eco_…"}}</c>. An
        /// instance placed twice must name the same reward.
        /// </summary>
        internal static JObject InteractiveRewards(string levelDataDir)
        {
            var rewards = new SortedDictionary<ulong, string>();
            foreach (var file in Directory.EnumerateFiles(levelDataDir, "*.json", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
            {
                var level = Data(file) as JObject ?? throw new InvalidDataException($"{file} is not a level.");
                foreach (var interactive in (JArray?)level["interactives"] ?? new JArray())
                {
                    foreach (var property in (JArray?)interactive["properties"] ?? new JArray())
                    {
                        if ((string?)property["key"] != "reward_id")
                            continue;
                        var values = (JArray?)property["value"]?["valueArray"];
                        var reward = values is { Count: 1 } ? (string?)values[0]["valueString"] : null;
                        var id = (ulong)interactive["levelLogicId"]!;
                        if (string.IsNullOrEmpty(reward))
                            throw new InvalidDataException($"{file}: interactive {id} has a reward_id that isn't one string.");
                        if (rewards.TryGetValue(id, out var known) && known != reward)
                            throw new InvalidDataException($"Interactive {id} names both {known} and {reward}.");
                        rewards[id] = reward;
                    }
                }
            }
            return new JObject(new JProperty("rewardIds", new JObject(rewards.Select(r => new JProperty(r.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), r.Value)))));
        }

        /// <summary>A MemoryPack JSON file's value: the <c>data</c> of a <c>{"$root": type, "data": …}</c> wrapper, or the file itself.</summary>
        private static JToken Data(string path)
        {
            var token = Read(path);
            return token is JObject o && o.ContainsKey("$root") ? o["data"]! : token;
        }

        /// <summary>A dictionary written either as an object or as MemoryPack's list of [key, value] pairs.</summary>
        private static IEnumerable<(string Key, JToken Value)> Pairs(JToken? token, string file)
        {
            switch (token)
            {
                case JObject o:
                    foreach (var p in o.Properties())
                        yield return (p.Name, p.Value);
                    break;
                case JArray a when a.All(pair => pair is JArray { Count: 2 } p && p[0].Type == JTokenType.String):
                    foreach (var pair in a)
                        yield return ((string)pair[0]!, pair[1]!);
                    break;
                default:
                    throw new InvalidDataException($"{file}: teleportValidationDatas is neither an object nor a key/value list.");
            }
        }

        /// <summary>One table's declared beans and enums, and the conversion of its values by declared type.</summary>
        private sealed class Schema
        {
            private static readonly HashSet<string> Integers = new(StringComparer.Ordinal) { "int", "long", "short", "byte", "sbyte", "uint", "ulong", "ushort" };
            private readonly Dictionary<string, Dictionary<string, string>> _beans = new(StringComparer.Ordinal);
            internal JObject Json { get; }

            internal Schema(JObject json)
            {
                Json = json;
                foreach (var bean in json["beans"]!.Cast<JObject>())
                    _beans[(string)bean["name"]!] = bean["fields"]!.Cast<JObject>().ToDictionary(f => (string)f["name"]!, f => (string)f["type"]!, StringComparer.Ordinal);
            }

            internal JToken Convert(JToken value, string type, Lazy<IReadOnlyDictionary<string, string>> text, string path)
            {
                if (value.Type == JTokenType.Null)
                    return value;
                var (outer, args) = Split(type);
                switch (outer)
                {
                    case "map":
                    {
                        var keyType = args[0];
                        var result = new JArray();
                        foreach (var (key, item) in Entries(value, path))
                        {
                            JToken typedKey = Integers.Contains(keyType) ? new JValue(long.Parse(key, System.Globalization.CultureInfo.InvariantCulture)) : new JValue(key);
                            result.Add(new JObject(new JProperty("Key", typedKey), new JProperty("Value", Convert(item, args[1], text, $"{path}/{key}"))));
                        }
                        return result;
                    }
                    case "array" or "list" or "set":
                        return value is JArray items
                            ? new JArray(items.Select((item, i) => Convert(item, args[0], text, $"{path}[{i}]")))
                            : throw new InvalidDataException($"{path}: expected a list for {type}.");
                    case "float":
                        return value.Type is JTokenType.Float or JTokenType.Integer ? new JValue((float)value.Value<double>()) : value;
                    case "I18nText":
                        return new JValue(Text(value, text));
                }
                if (value is JObject obj && _beans.TryGetValue(type, out var fields))
                {
                    var result = new JObject();
                    foreach (var property in obj.Properties())
                        result.Add(property.Name, fields.TryGetValue(property.Name, out var fieldType)
                            ? Convert(property.Value, fieldType, text, $"{path}/{property.Name}")
                            : property.Value.DeepClone());
                    return result;
                }
                return value.DeepClone();
            }

            private static string Text(JToken value, Lazy<IReadOnlyDictionary<string, string>> text)
            {
                if (value is not JObject o)
                    return (string?)value ?? "";
                if ((string?)o["text"] is { Length: > 0 } inline)
                    return inline;
                var id = o["id"]?.ToString(Formatting.None) ?? "0";
                return id == "0" ? "" : text.Value.TryGetValue(id, out var english) ? english : "";
            }

            private static IEnumerable<(string Key, JToken Value)> Entries(JToken value, string path) => value switch
            {
                JObject o => o.Properties().Select(p => (p.Name, p.Value)),
                JArray { Count: 0 } => Enumerable.Empty<(string, JToken)>(),
                _ => throw new InvalidDataException($"{path}: expected a map."),
            };

            /// <summary>"map&lt;int,array&lt;X&gt;&gt;" -> ("map", ["int", "array&lt;X&gt;"]); a plain name has no arguments.</summary>
            internal static (string Outer, string[] Args) Split(string type)
            {
                var open = type.IndexOf('<');
                if (open < 0 || !type.EndsWith('>'))
                    return (type, Array.Empty<string>());
                var inner = type[(open + 1)..^1];
                var args = new List<string>();
                var depth = 0;
                var start = 0;
                for (var i = 0; i < inner.Length; i++)
                {
                    if (inner[i] == '<') depth++;
                    else if (inner[i] == '>') depth--;
                    else if (inner[i] == ',' && depth == 0)
                    {
                        args.Add(inner[start..i].Trim());
                        start = i + 1;
                    }
                }
                args.Add(inner[start..].Trim());
                return (type[..open], args.ToArray());
            }
        }
    }
}

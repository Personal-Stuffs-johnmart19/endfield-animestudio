#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    /// <summary>
    /// The client's own feature catalogue, extracted rather than written: every game system of the
    /// <c>UnlockSystemType</c> enum with its system configs (GameSystemConfigTable: id, localized name and description,
    /// icon, red-dot key; a system can have several), the UI jumps bound to it (SystemJumpTable: the panel phase each opens), every config
    /// table row that names it, and the Lua UI panels with the jumps that open them. Output:
    /// features/features.sqlite and features/features.json.
    /// </summary>
    internal static class EndfieldFeatureCatalogue
    {
        internal const string OutputFolder = "features";
        internal const string DatabaseFile = "features.sqlite";
        internal const string JsonFile = "features.json";
        internal const string SystemEnum = "UnlockSystemType";
        internal const int SchemaVersion = 1;

        private const string Tables = """
            CREATE TABLE meta(key TEXT PRIMARY KEY, value TEXT);
            CREATE TABLE systems(name TEXT PRIMARY KEY, value INTEGER, configs INTEGER, jumps INTEGER, references_count INTEGER);
            CREATE TABLE system_configs(system_id TEXT PRIMARY KEY, system TEXT, system_value INTEGER, title TEXT, description TEXT, icon TEXT, red_dot TEXT);
            CREATE TABLE jumps(id TEXT PRIMARY KEY, system TEXT, system_value INTEGER, phase_id TEXT, phase_args TEXT, pre_jump_id TEXT, description TEXT, icon TEXT);
            CREATE TABLE system_references(system TEXT, system_value INTEGER, tbl TEXT, row_key TEXT, field TEXT);
            CREATE TABLE ui_panels(name TEXT PRIMARY KEY, lua_files INTEGER, jumps INTEGER, systems TEXT);
            """;

        internal sealed record Counts(int Systems, int Configs, int Jumps, int References, int Panels, string? Language);

        /// <summary>
        /// Builds the catalogue. <paramref name="tableDir"/> holds the decoded config tables (&lt;name&gt;.json);
        /// <paramref name="tableSchemas"/> is tables/table-schemas.sqlite (which fields name a system, and the enum);
        /// <paramref name="panelsDir"/> is the decoded Lua UI/Panels folder, when present.
        /// </summary>
        internal static Counts Write(string tableDir, string tableSchemas, string? panelsDir, string outputDir, string language = "EN")
        {
            JObject? Load(string name)
            {
                var file = Path.Combine(tableDir, name + ".json");
                return File.Exists(file) ? JObject.Parse(File.ReadAllText(file, Encoding.UTF8)) : null;
            }

            // The enum and the fields that hold a system, from the declared table schemas.
            var enumItems = new SortedDictionary<long, string>();
            var systemFields = new List<(string Table, string Field, bool Array)>();
            using (var schemas = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = tableSchemas, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
            {
                schemas.Open();
                using (var command = schemas.CreateCommand())
                {
                    // The table that declares the most items (every table carries the enum it uses).
                    command.CommandText = """
                        SELECT name, value FROM enum_items WHERE enum = $enum AND tbl = (
                            SELECT tbl FROM enums WHERE name = $enum ORDER BY item_count DESC, tbl LIMIT 1) ORDER BY ordinal
                        """;
                    command.Parameters.AddWithValue("$enum", SystemEnum);
                    using var reader = command.ExecuteReader();
                    while (reader.Read())
                        enumItems.TryAdd(reader.GetInt64(1), reader.GetString(0));
                }
                using (var command = schemas.CreateCommand())
                {
                    // Fields of a map table's row bean (the level a row key identifies).
                    command.CommandText = """
                        SELECT f.tbl, f.name, f.type FROM bean_fields f JOIN tables t ON t.name = f.tbl AND t.value_type = f.bean
                        WHERE t.root_type = 'map' AND (f.type = $enum OR f.type = 'array<' || $enum || '>') ORDER BY f.tbl, f.ordinal
                        """;
                    command.Parameters.AddWithValue("$enum", SystemEnum);
                    using var reader = command.ExecuteReader();
                    while (reader.Read())
                        systemFields.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2).StartsWith("array<", StringComparison.Ordinal)));
                }
            }
            if (enumItems.Count == 0)
                throw new InvalidDataException($"No table declares the {SystemEnum} enum.");
            string? SystemName(long value) => enumItems.TryGetValue(value, out var name) ? name : null;

            var text = Load("I18nTextTable_" + language);
            string? Text(JToken? i18n)
            {
                if (i18n is not JObject value)
                    return null;
                if ((string?)value["text"] is { Length: > 0 } inline)
                    return inline;
                return value["id"] is { } id && text?[id.ToString()] is { } found ? ((string?)found)?.TrimEnd() : null;
            }

            var references = new List<(long Value, string Table, string Key, string Field)>();
            foreach (var (table, field, array) in systemFields)
                if (Load(table) is { } rows)
                    foreach (var row in rows.Properties())
                    {
                        var values = array ? (row.Value[field] as JArray ?? new JArray()).Values<long?>() : new[] { (long?)row.Value[field] };
                        foreach (var value in values.OfType<long>().Distinct())
                            references.Add((value, table, row.Name, field));
                    }

            var jumps = new List<JObject>();
            foreach (var row in (Load("SystemJumpTable") ?? new JObject()).Properties())
            {
                var value = (long?)row.Value["bindSystem"] ?? 0;
                jumps.Add(new JObject
                {
                    ["id"] = (string?)row.Value["id"] ?? row.Name,
                    ["system"] = SystemName(value),
                    ["system_value"] = value,
                    ["phase_id"] = (string?)row.Value["phaseId"],
                    ["phase_args"] = (string?)row.Value["phaseArgs"],
                    ["pre_jump_id"] = (string?)row.Value["preJumpId"],
                    ["description"] = Text(row.Value["desc"]),
                    ["icon"] = (string?)row.Value["iconId"],
                });
            }

            // One system can have several configs (Gacha: the cash shop and headhunting).
            var configs = new List<(long Value, JObject Config)>();
            foreach (var row in (Load("GameSystemConfigTable") ?? new JObject()).Properties().OrderBy(r => r.Name, StringComparer.Ordinal))
                if ((long?)row.Value["unlockSystemType"] is { } value && row.Value is JObject config)
                    configs.Add((value, config));

            var panels = new SortedDictionary<string, int>(StringComparer.Ordinal);
            if (panelsDir != null && Directory.Exists(panelsDir))
                foreach (var folder in Directory.EnumerateDirectories(panelsDir))
                    panels[Path.GetFileName(folder)] = Directory.EnumerateFiles(folder, "*.lua", SearchOption.AllDirectories).Count();

            Directory.CreateDirectory(outputDir);
            var path = Path.Combine(outputDir, DatabaseFile);
            var temporary = path + ".partial";
            if (File.Exists(temporary))
                File.Delete(temporary);
            var catalogue = new JArray();
            using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = temporary, Pooling = false }.ToString()))
            {
                connection.Open();
                Execute(connection, "PRAGMA journal_mode=OFF;" + Tables + "BEGIN;");
                using (var insert = Command(connection, "INSERT INTO system_configs VALUES ($1, $2, $3, $4, $5, $6, $7)"))
                    foreach (var (value, config) in configs)
                        Run(insert, (string?)config["systemId"], SystemName(value), value, Text(config["systemName"]), Text(config["systemDesc"]),
                            (string?)config["systemIcon"], (string?)config["redDotName"]);
                using (var insert = Command(connection, "INSERT INTO systems VALUES ($1, $2, $3, $4, $5)"))
                    foreach (var (value, name) in enumItems)
                    {
                        var systemConfigs = configs.Where(c => c.Value == value).Select(c => c.Config).ToList();
                        var systemJumps = jumps.Where(j => (long)j["system_value"]! == value).ToList();
                        var systemReferences = references.Where(r => r.Value == value).ToList();
                        Run(insert, name, value, systemConfigs.Count, systemJumps.Count, systemReferences.Count);
                        catalogue.Add(new JObject
                        {
                            ["name"] = name,
                            ["value"] = value,
                            ["configs"] = new JArray(systemConfigs.Select(config => new JObject
                            {
                                ["system_id"] = (string?)config["systemId"],
                                ["title"] = Text(config["systemName"]),
                                ["description"] = Text(config["systemDesc"]),
                                ["icon"] = (string?)config["systemIcon"],
                                ["red_dot"] = (string?)config["redDotName"],
                            })),
                            ["panels"] = new JArray(systemJumps.Select(j => (string?)j["phase_id"]).Where(p => !string.IsNullOrEmpty(p)).Distinct().Order(StringComparer.Ordinal)),
                            ["jumps"] = new JArray(systemJumps.Select(j => (string?)j["id"]).Order(StringComparer.Ordinal)),
                            ["referenced_by"] = new JArray(systemReferences.GroupBy(r => r.Table + "." + r.Field).OrderBy(g => g.Key, StringComparer.Ordinal)
                                .Select(g => new JObject { ["field"] = g.Key, ["rows"] = new JArray(g.Select(r => r.Key).Order(StringComparer.Ordinal)) })),
                        });
                    }
                using (var insert = Command(connection, "INSERT INTO jumps VALUES ($1, $2, $3, $4, $5, $6, $7, $8)"))
                    foreach (var jump in jumps.OrderBy(j => (string?)j["id"], StringComparer.Ordinal))
                        Run(insert, (string?)jump["id"], (string?)jump["system"], (long?)jump["system_value"], (string?)jump["phase_id"], (string?)jump["phase_args"],
                            (string?)jump["pre_jump_id"], (string?)jump["description"], (string?)jump["icon"]);
                using (var insert = Command(connection, "INSERT INTO system_references VALUES ($1, $2, $3, $4, $5)"))
                    foreach (var reference in references.OrderBy(r => r.Table, StringComparer.Ordinal).ThenBy(r => r.Key, StringComparer.Ordinal).ThenBy(r => r.Value))
                        Run(insert, SystemName(reference.Value), reference.Value, reference.Table, reference.Key, reference.Field);
                using (var insert = Command(connection, "INSERT INTO ui_panels VALUES ($1, $2, $3, $4)"))
                    foreach (var (panel, files) in panels)
                    {
                        var opening = jumps.Where(j => (string?)j["phase_id"] == panel).ToList();
                        Run(insert, panel, files, opening.Count,
                            string.Join(",", opening.Select(j => (string?)j["system"]).OfType<string>().Distinct().Order(StringComparer.Ordinal)));
                    }
                using (var insert = Command(connection, "INSERT INTO meta VALUES ($1, $2)"))
                {
                    Run(insert, "schema_version", SchemaVersion.ToString());
                    Run(insert, "language", text == null ? "" : language);
                    Run(insert, "enum", SystemEnum);
                }
                Execute(connection, """
                    COMMIT;
                    CREATE INDEX jumps_system ON jumps(system);
                    CREATE INDEX jumps_phase ON jumps(phase_id);
                    CREATE INDEX system_references_system ON system_references(system);
                    CREATE VIRTUAL TABLE search USING fts5(kind, name, text);
                    INSERT INTO search SELECT 'system', name, name FROM systems;
                    INSERT INTO search SELECT 'config', system_id, coalesce(system, '') || ' ' || coalesce(title, '') || ' ' || coalesce(description, '') FROM system_configs;
                    INSERT INTO search SELECT 'jump', id, coalesce(system, '') || ' ' || coalesce(phase_id, '') || ' ' || coalesce(description, '') FROM jumps;
                    INSERT INTO search SELECT 'panel', name, coalesce(systems, '') FROM ui_panels;
                    ANALYZE;
                    """);
            }
            SqliteConnection.ClearAllPools();
            File.Move(temporary, path, overwrite: true);
            var json = new JObject
            {
                ["schema_version"] = SchemaVersion,
                ["language"] = text == null ? null : language,
                ["systems"] = catalogue,
                ["unbound_jumps"] = jumps.Count(j => j["system"]?.Type != JTokenType.String),
            };
            File.WriteAllText(Path.Combine(outputDir, JsonFile), json.ToString(Formatting.Indented), new UTF8Encoding(false));
            return new Counts(enumItems.Count, configs.Count, jumps.Count, references.Count, panels.Count, text == null ? null : language);
        }

        private static void Execute(SqliteConnection connection, string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        private static SqliteCommand Command(SqliteConnection connection, string sql)
        {
            var command = connection.CreateCommand();
            command.CommandText = sql;
            var count = Regex.Matches(sql, @"\$\d+").Select(m => m.Value).Distinct().Count();
            for (var i = 1; i <= count; i++)
                command.Parameters.Add(new SqliteParameter("$" + i, null));
            return command;
        }

        private static void Run(SqliteCommand command, params object?[] values)
        {
            for (var i = 0; i < values.Length; i++)
                command.Parameters[i].Value = values[i] ?? DBNull.Value;
            command.ExecuteNonQuery();
        }
    }
}

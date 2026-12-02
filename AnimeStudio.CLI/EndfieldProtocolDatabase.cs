#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    /// <summary>
    /// Writes protocol/protocol.sqlite, the corpus's protocol database built from AnimeStudio's own outputs: messages,
    /// fields with their ProtoMember wire name, packing and data format, and enums (il2cpp/protocol/schema.json), request/reply pairs (by name, and from the client's network mask),
    /// the Lua lines that name a message (decoded Lua under vfs/), send sites and handlers (il2cpp/code-index.sqlite) and
    /// the message fields client code fills or reads through their accessors. Inputs that are missing leave their tables
    /// empty; <c>meta</c> records which were read.
    /// </summary>
    internal static class EndfieldProtocolDatabase
    {
        internal const string OutputFolder = "protocol";
        internal const string OutputFile = "protocol.sqlite";
        internal const int SchemaVersion = 2;

        private static readonly Regex MessageName = new(@"\b((?:CS|SC)_[A-Z0-9_]{3,})\b", RegexOptions.CultureInvariant);

        private const string Tables = """
            CREATE TABLE meta(key TEXT PRIMARY KEY, value TEXT);
            CREATE TABLE messages(name TEXT PRIMARY KEY, direction TEXT, system TEXT, packet_id INTEGER, field_count INTEGER);
            CREATE TABLE fields(message TEXT, number INTEGER, name TEXT, type TEXT, repeated INTEGER, cs_type TEXT, wire_name TEXT, packed INTEGER, data_format INTEGER);
            CREATE TABLE enums(enum TEXT, member TEXT, value INTEGER);
            CREATE TABLE pairs(request TEXT, response TEXT, rule TEXT, config TEXT);
            CREATE TABLE lua_refs(message TEXT, file TEXT, line INTEGER, text TEXT);
            CREATE TABLE send_sites(message TEXT, method_id INTEGER, method TEXT, image TEXT, va TEXT, via TEXT);
            CREATE TABLE handlers(message TEXT, method_id INTEGER, method TEXT, image TEXT, va TEXT);
            CREATE TABLE client_field_use(message TEXT, use TEXT, field TEXT, evidence TEXT, methods INTEGER);
            """;

        internal sealed record Counts(int Messages, int Pairs, int LuaRefs, int SendSites, int Handlers, int FieldUses);

        /// <summary>
        /// Builds the database at <paramref name="path"/>. <paramref name="luaRoot"/> is searched for *.lua (file paths are
        /// written relative to <paramref name="luaBase"/>); <paramref name="networkMask"/> is story/network-mask.json.
        /// </summary>
        internal static Counts Write(string schemaPath, string? codeIndex, string? luaRoot, string luaBase, string? networkMask, string path)
        {
            var schema = JObject.Parse(File.ReadAllText(schemaPath));
            var messages = schema["messages"] as JObject ?? throw new InvalidDataException("The protocol schema has no messages.");
            var packetIds = schema["packet_ids"] as JObject ?? new JObject();
            var temporary = path + ".partial";
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            if (File.Exists(temporary))
                File.Delete(temporary);
            SqliteConnection.ClearAllPools();
            int luaRefs = 0, pairs = 0, sendSites = 0, handlers = 0, fieldUses = 0;
            using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = temporary, Pooling = false }.ToString()))
            {
                connection.Open();
                Execute(connection, "PRAGMA journal_mode=OFF;" + Tables + "BEGIN;");
                var meta = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["schema_version"] = SchemaVersion.ToString(), ["schema"] = Path.GetFileName(schemaPath) };

                using (var insert = Command(connection, "INSERT INTO messages VALUES ($1, $2, $3, $4, $5)"))
                using (var insertField = Command(connection, "INSERT INTO fields VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9)"))
                    foreach (var message in messages.Properties())
                    {
                        var name = message.Name;
                        var direction = name.StartsWith("CS_", StringComparison.Ordinal) ? "request" : name.StartsWith("SC_", StringComparison.Ordinal) ? "response" : "data";
                        var fields = message.Value["fields"] as JArray ?? new JArray();
                        Run(insert, name, direction, direction == "data" ? null : SystemOf(name), (long?)packetIds[name], fields.Count);
                        foreach (var field in fields.OfType<JObject>())
                            Run(insertField, name, (long?)field["number"], (string?)field["name"], (string?)field["type"], (bool?)field["repeated"] == true ? 1 : 0, (string?)field["cs_type"],
                                (string?)field["wire_name"], (bool?)field["packed"] is { } packed ? (packed ? 1 : 0) : (int?)null, (long?)field["data_format"]);
                    }
                if (schema["enums"] is JObject enums)
                    using (var insert = Command(connection, "INSERT INTO enums VALUES ($1, $2, $3)"))
                        foreach (var item in enums.Properties())
                            foreach (var member in (item.Value as JArray ?? new JArray()).OfType<JObject>())
                                Run(insert, item.Name, (string?)member["name"], (long?)member["value"]);

                using (var insert = Command(connection, "INSERT INTO pairs VALUES ($1, $2, $3, $4)"))
                {
                    foreach (var request in messages.Properties().Select(p => p.Name).Where(n => n.StartsWith("CS_", StringComparison.Ordinal)))
                        foreach (var response in ResponsesByName(request, messages))
                        {
                            Run(insert, request, response, "name", null);
                            pairs++;
                        }
                    if (networkMask != null && File.Exists(networkMask))
                    {
                        meta["network_mask"] = Path.GetFileName(networkMask);
                        foreach (var config in (JObject.Parse(File.ReadAllText(networkMask))["configs"] as JArray ?? new JArray()).OfType<JObject>())
                            foreach (var pair in (config["messages"] as JArray ?? new JArray()).OfType<JObject>())
                            {
                                // Ids the schema does not name stay as numbers, so the mask is complete.
                                Run(insert, (string?)pair["cs"] ?? "#" + (long?)pair["cs_id"], (string?)pair["sc"] ?? "#" + (long?)pair["sc_id"], "network_mask", (string?)config["key"]);
                                pairs++;
                            }
                    }
                }

                if (luaRoot != null && Directory.Exists(luaRoot))
                {
                    meta["lua"] = Path.GetRelativePath(luaBase, luaRoot).Replace('\\', '/');
                    using var insert = Command(connection, "INSERT INTO lua_refs VALUES ($1, $2, $3, $4)");
                    foreach (var file in Directory.EnumerateFiles(luaRoot, "*.lua", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                    {
                        var relative = Path.GetRelativePath(luaBase, file).Replace('\\', '/');
                        var number = 0;
                        foreach (var line in File.ReadLines(file, Encoding.UTF8))
                        {
                            number++;
                            foreach (var name in MessageName.Matches(line).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
                                if (messages.ContainsKey(name))
                                {
                                    var text = line.Trim();
                                    Run(insert, name, relative, number, text.Length <= 200 ? text : text[..200]);
                                    luaRefs++;
                                }
                        }
                    }
                }

                if (codeIndex != null && File.Exists(codeIndex))
                {
                    meta["code_index"] = Path.GetFileName(codeIndex);
                    Execute(connection, $"ATTACH DATABASE '{codeIndex.Replace("'", "''")}' AS code;");
                    sendSites = Execute(connection, """
                        INSERT INTO send_sites SELECT message, method_id, type_name || '.' || method, image, va, via FROM code.send_sites
                            WHERE message IN (SELECT name FROM messages) ORDER BY message, method_id;
                        """);
                    // A handler takes a protocol message as a parameter (as the corpus counts them, CS_ and SC_ alike):
                    // one row per message named in the parameter list of a method outside Proto.
                    using (var read = connection.CreateCommand())
                    using (var insert = Command(connection, "INSERT INTO handlers VALUES ($1, $2, $3, $4, $5)"))
                    {
                        read.CommandText = "SELECT id, type_name, name, parameters, va, image FROM code.methods WHERE parameters LIKE '%Proto.%' AND type_name NOT GLOB 'Proto.*' ORDER BY id";
                        using var reader = read.ExecuteReader();
                        var rows = new List<object?[]>();
                        while (reader.Read())
                        {
                            var parameters = reader.IsDBNull(3) ? "" : reader.GetString(3);
                            foreach (var name in Regex.Matches(parameters, @"\bProto\.((?:CS|SC)_[A-Z0-9_]+)\b").Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal))
                                if (messages.ContainsKey(name))
                                    rows.Add(new object?[] { name, reader.GetInt64(0), reader.GetString(1) + "." + reader.GetString(2), reader.IsDBNull(5) ? null : reader.GetString(5), reader.IsDBNull(4) ? null : reader.GetString(4) });
                        }
                        reader.Close();
                        foreach (var row in rows.OrderBy(r => (string)r[0]!, StringComparer.Ordinal).ThenBy(r => (long)r[1]!))
                        {
                            Run(insert, row);
                            handlers++;
                        }
                    }
                    // Fields filled (set_) or read (get_) by direct calls from client code outside Proto. Accessors the
                    // compiler inlined into plain field writes are not seen.
                    fieldUses = Execute(connection, """
                        INSERT INTO client_field_use
                        SELECT substr(callee.type_name, 7), CASE WHEN callee.name GLOB 'set_*' THEN 'fills' ELSE 'reads' END,
                            substr(callee.name, 5), 'call', count(DISTINCT caller.id)
                        FROM code.code_calls c
                        JOIN code.methods callee ON callee.address = c.target
                        JOIN code.methods caller ON caller.address = c.address
                        WHERE callee.type_name GLOB 'Proto.[A-Z]*' AND callee.type_name NOT GLOB 'Proto.*.*'
                          AND (callee.name GLOB 'set_*' OR callee.name GLOB 'get_*')
                          AND caller.type_name NOT GLOB 'Proto.*'
                          AND substr(callee.type_name, 7) IN (SELECT name FROM messages)
                        GROUP BY 1, 2, 3 ORDER BY 1, 2, 3;
                        """);
                    // Plain loads and stores of message fields (inlined accessors), from a code index that records them.
                    using (var probe = connection.CreateCommand())
                    {
                        probe.CommandText = "SELECT count(*) FROM code.sqlite_master WHERE name = 'field_accesses'";
                        if (Convert.ToInt64(probe.ExecuteScalar()) > 0)
                            fieldUses += Execute(connection, """
                                INSERT INTO client_field_use
                                SELECT a.message, CASE a.access WHEN 'write' THEN 'fills' ELSE 'reads' END, a.field, 'inline', count(DISTINCT m.id)
                                FROM code.field_accesses a JOIN code.methods m ON m.address = a.address
                                WHERE m.type_name NOT GLOB 'Proto.*' AND a.message IN (SELECT name FROM messages)
                                GROUP BY 1, 2, 3 ORDER BY 1, 2, 3;
                                """);
                    }
                }

                using (var insert = Command(connection, "INSERT INTO meta VALUES ($1, $2)"))
                    foreach (var (key, value) in meta)
                        Run(insert, key, value);
                Execute(connection, "COMMIT;");
                if (meta.ContainsKey("code_index"))
                    Execute(connection, "DETACH DATABASE code;");
                Execute(connection, """
                    CREATE INDEX fields_message ON fields(message);
                    CREATE INDEX pairs_request ON pairs(request);
                    CREATE INDEX lua_refs_message ON lua_refs(message);
                    CREATE INDEX send_sites_message ON send_sites(message);
                    CREATE INDEX handlers_message ON handlers(message);
                    CREATE INDEX client_field_use_message ON client_field_use(message);
                    CREATE VIRTUAL TABLE search USING fts5(message, kind, text);
                    INSERT INTO search SELECT name, 'message', name || ' ' || coalesce(system, '') FROM messages;
                    INSERT INTO search SELECT message, 'field', name || ' ' || type FROM fields;
                    INSERT INTO search SELECT message, 'sender', method FROM send_sites;
                    INSERT INTO search SELECT message, 'handler', method FROM handlers;
                    INSERT INTO search SELECT message, 'lua', file || ' ' || text FROM lua_refs;
                    ANALYZE;
                    """);
            }
            SqliteConnection.ClearAllPools();
            File.Move(temporary, path, overwrite: true);
            return new Counts(messages.Count, pairs, luaRefs, sendSites, handlers, fieldUses);
        }

        /// <summary>The second name part (CS_FACTORY_OP → FACTORY), as the corpus groups messages; MISC for short names.</summary>
        internal static string SystemOf(string name)
        {
            var parts = name.Split('_');
            return parts.Length > 2 ? parts[1] : "MISC";
        }

        /// <summary>The corpus's name rule: SC_&lt;base&gt;, SC_&lt;base&gt;_RET, SC_&lt;base&gt;_RSP, and SC_&lt;x&gt;_RSP for CS_&lt;x&gt;_REQ.</summary>
        internal static IEnumerable<string> ResponsesByName(string request, JObject messages)
        {
            var baseName = request[3..];
            foreach (var candidate in new[] { "SC_" + baseName, "SC_" + baseName + "_RET", "SC_" + baseName + "_RSP" })
                if (messages.ContainsKey(candidate))
                    yield return candidate;
            if (baseName.EndsWith("_REQ", StringComparison.Ordinal) && messages.ContainsKey("SC_" + baseName[..^4] + "_RSP"))
                yield return "SC_" + baseName[..^4] + "_RSP";
        }

        private static int Execute(SqliteConnection connection, string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            return command.ExecuteNonQuery();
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

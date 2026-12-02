#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AnimeStudio.Endfield;
using Microsoft.Data.Sqlite;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    /// <summary>
    /// Writes the declared schema of every config table: each SparkBuffer table file carries its own type definitions
    /// (beans with typed fields, enums with values, and a root map or bean), so the schema is read, not inferred from
    /// values as the corpus's build-table-schemas.py does. Output: tables/table-schemas.sqlite and
    /// tables/schemas/&lt;table&gt;.json.
    /// </summary>
    internal static class EndfieldTableSchemas
    {
        internal const string OutputFolder = "tables";
        internal const string DatabaseFile = "table-schemas.sqlite";
        internal const string SchemasFolder = "schemas";
        internal const int SchemaVersion = 1;
        /// <summary>Path depth of the corpus's field listing (a row's fields are depth 1).</summary>
        internal const int FieldDepth = 3;

        private const string Tables = """
            CREATE TABLE meta(key TEXT PRIMARY KEY, value TEXT);
            CREATE TABLE tables(name TEXT PRIMARY KEY, file TEXT, root_name TEXT, root_type TEXT, key_type TEXT, value_type TEXT,
                rows INTEGER, bytes INTEGER, beans INTEGER, enums INTEGER, error TEXT);
            CREATE TABLE beans(tbl TEXT, name TEXT, hash TEXT, field_count INTEGER);
            CREATE TABLE bean_fields(tbl TEXT, bean TEXT, ordinal INTEGER, name TEXT, type TEXT);
            CREATE TABLE enums(tbl TEXT, name TEXT, hash TEXT, item_count INTEGER);
            CREATE TABLE enum_items(tbl TEXT, enum TEXT, ordinal INTEGER, name TEXT, value INTEGER);
            CREATE TABLE fields(tbl TEXT, path TEXT, type TEXT);
            """;

        internal sealed record Table(string Name, string File, long Bytes, JObject? Schema, int Rows, string? Error);
        internal sealed record Counts(int Tables, IReadOnlyList<(string Name, string Error)> Failures, int Beans, int Fields);

        /// <summary>The schema and row count of one table file.</summary>
        internal static Table Read(string file, byte[] data)
        {
            var name = Path.GetFileNameWithoutExtension(file.Replace('\\', '/').Split('/')[^1]);
            try
            {
                var schema = EndfieldSparkBuffer.ReadSchema(data);
                var rows = EndfieldSparkBuffer.ParseBytes(data).Data switch
                {
                    JObject map when (string?)schema["root"]!["type"] == "map" => map.Count,
                    null or { Type: JTokenType.Null } => 0,
                    _ => 1,
                };
                return new Table(name, file, data.LongLength, schema, rows, null);
            }
            catch (Exception e) when (e is EndfieldSparkBufferException or EndOfStreamException or IOException)
            {
                return new Table(name, file, data.LongLength, null, 0, e.Message);
            }
        }

        /// <summary>
        /// The dotted field paths of a table's rows, as the corpus lists them: a row's fields, nested bean fields, array
        /// elements as <c>name[]</c> and map values as <c>name{}</c>, to <see cref="FieldDepth"/>.
        /// </summary>
        internal static IEnumerable<(string Path, string Type)> FieldPaths(JObject schema)
        {
            var beans = new Dictionary<string, JObject>(StringComparer.Ordinal);
            foreach (var bean in (schema["beans"] as JArray ?? new JArray()).OfType<JObject>())
                beans[(string)bean["name"]!] = bean;
            var paths = new List<(string, string)>();
            void Walk(string type, string path, int depth)
            {
                if (path.Length > 0)
                    paths.Add((path, type));
                if (depth >= FieldDepth)
                    return;
                if (Container(type, "array<") is { } element)
                    Walk(element, path + "[]", depth + 1);
                else if (Container(type, "map<") is { } pair)
                    Walk(pair[(SplitMap(pair) + 1)..], path + "{}", depth + 1);
                else if (beans.TryGetValue(type, out var bean))
                    foreach (var field in (bean["fields"] as JArray ?? new JArray()).OfType<JObject>())
                        Walk((string)field["type"]!, path.Length == 0 ? (string)field["name"]! : path + "." + (string)field["name"]!, depth + 1);
            }
            Walk((string)schema["root"]!["value"]!, "", 0);
            return paths;

            static string? Container(string type, string prefix) =>
                type.StartsWith(prefix, StringComparison.Ordinal) && type.EndsWith('>') ? type[prefix.Length..^1] : null;
            // The comma between a map's key and value (a key is never itself generic).
            static int SplitMap(string pair) => pair.IndexOf(',');
        }

        internal static Counts Write(EndfieldFileTree input, string outputDir, Action<int, int>? progress, System.Threading.CancellationToken cancellationToken)
        {
            var schemasDir = Path.Combine(outputDir, SchemasFolder);
            if (Directory.Exists(schemasDir))
                Directory.Delete(schemasDir, recursive: true);
            Directory.CreateDirectory(schemasDir);
            var path = Path.Combine(outputDir, DatabaseFile);
            var temporary = path + ".partial";
            if (File.Exists(temporary))
                File.Delete(temporary);
            int tables = 0, beans = 0, fields = 0;
            var failures = new List<(string Name, string Error)>();
            using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = temporary, Pooling = false }.ToString()))
            {
                connection.Open();
                Execute(connection, "PRAGMA journal_mode=OFF;" + Tables + "BEGIN;");
                using var insertTable = Command(connection, "INSERT INTO tables VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11)");
                using var insertBean = Command(connection, "INSERT INTO beans VALUES ($1, $2, $3, $4)");
                using var insertField = Command(connection, "INSERT INTO bean_fields VALUES ($1, $2, $3, $4, $5)");
                using var insertEnum = Command(connection, "INSERT INTO enums VALUES ($1, $2, $3, $4)");
                using var insertItem = Command(connection, "INSERT INTO enum_items VALUES ($1, $2, $3, $4, $5)");
                using var insertPath = Command(connection, "INSERT INTO fields VALUES ($1, $2, $3)");
                var files = input.Files.OrderBy(f => f, StringComparer.Ordinal).ToList();
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var table in EndfieldFileTree.ProcessInOrder(files, file => Read(file, input.Read(file)), progress, cancellationToken))
                {
                    if (!names.Add(table.Name))
                        throw new InvalidDataException($"Two table files are named {table.Name}.");
                    tables++;
                    if (table.Schema is not { } schema)
                    {
                        failures.Add((table.Name, table.Error ?? "unreadable"));
                        Run(insertTable, table.Name, table.File, null, null, null, null, 0, table.Bytes, 0, 0, table.Error);
                        continue;
                    }
                    var root = (JObject)schema["root"]!;
                    var beanList = ((JArray)schema["beans"]!).OfType<JObject>().ToList();
                    var enumList = ((JArray)schema["enums"]!).OfType<JObject>().ToList();
                    Run(insertTable, table.Name, table.File, (string?)root["name"], (string?)root["type"], (string?)root["key"], (string?)root["value"],
                        table.Rows, table.Bytes, beanList.Count, enumList.Count, null);
                    foreach (var bean in beanList)
                    {
                        var beanFields = ((JArray)bean["fields"]!).OfType<JObject>().ToList();
                        Run(insertBean, table.Name, (string?)bean["name"], (string?)bean["hash"], beanFields.Count);
                        for (var i = 0; i < beanFields.Count; i++)
                            Run(insertField, table.Name, (string?)bean["name"], i, (string?)beanFields[i]["name"], (string?)beanFields[i]["type"]);
                        beans++;
                    }
                    foreach (var item in enumList)
                    {
                        var items = ((JArray)item["items"]!).OfType<JObject>().ToList();
                        Run(insertEnum, table.Name, (string?)item["name"], (string?)item["hash"], items.Count);
                        for (var i = 0; i < items.Count; i++)
                            Run(insertItem, table.Name, (string?)item["name"], i, (string?)items[i]["name"], (long?)items[i]["value"]);
                    }
                    foreach (var (fieldPath, type) in FieldPaths(schema))
                    {
                        Run(insertPath, table.Name, fieldPath, type);
                        fields++;
                    }
                    var document = new JObject { ["table"] = table.Name, ["rows"] = table.Rows };
                    document.Merge(schema);
                    File.WriteAllText(Path.Combine(schemasDir, SafeName(table.Name) + ".json"), document.ToString(Formatting.Indented), new UTF8Encoding(false));
                }
                using (var meta = Command(connection, "INSERT INTO meta VALUES ($1, $2)"))
                {
                    Run(meta, "schema_version", SchemaVersion.ToString());
                    Run(meta, "field_depth", FieldDepth.ToString());
                    Run(meta, "source", input.Description);
                }
                Execute(connection, """
                    COMMIT;
                    CREATE INDEX beans_tbl ON beans(tbl);
                    CREATE INDEX bean_fields_tbl ON bean_fields(tbl, bean);
                    CREATE INDEX enum_items_tbl ON enum_items(tbl, enum);
                    CREATE INDEX fields_tbl ON fields(tbl);
                    CREATE VIRTUAL TABLE field_search USING fts5(tbl, path, type);
                    INSERT INTO field_search SELECT tbl, path, type FROM fields;
                    ANALYZE;
                    """);
            }
            SqliteConnection.ClearAllPools();
            File.Move(temporary, path, overwrite: true);
            return new Counts(tables, failures, beans, fields);
        }

        private static string SafeName(string name) => string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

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

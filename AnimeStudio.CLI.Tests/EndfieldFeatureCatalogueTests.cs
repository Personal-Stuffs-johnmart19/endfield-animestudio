using System;
using System.IO;
using System.Linq;
using AnimeStudio.CLI;
using Microsoft.Data.Sqlite;
using Newtonsoft.Json.Linq;

/// <summary>The feature catalogue joins the unlock enum, system configs, jumps, table references and Lua panels.</summary>
internal static class EndfieldFeatureCatalogueTests
{
    public static void Run()
    {
        var root = Path.Combine(Path.GetTempPath(), "animestudio-features-" + Guid.NewGuid().ToString("N"));
        try
        {
            var tables = Path.Combine(root, "Table");
            Directory.CreateDirectory(tables);
            Directory.CreateDirectory(Path.Combine(root, "UI", "Panels", "Map"));
            Directory.CreateDirectory(Path.Combine(root, "UI", "Panels", "Mail"));
            File.WriteAllText(Path.Combine(root, "UI", "Panels", "Map", "MapCtrl.lua"), "return {}");
            var schemas = Path.Combine(root, "table-schemas.sqlite");
            using (var connection = new SqliteConnection("Data Source=" + schemas + ";Pooling=False"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = """
                    CREATE TABLE tables(name TEXT, root_type TEXT, value_type TEXT);
                    CREATE TABLE enums(tbl TEXT, name TEXT, item_count INTEGER);
                    CREATE TABLE enum_items(tbl TEXT, enum TEXT, ordinal INTEGER, name TEXT, value INTEGER);
                    CREATE TABLE bean_fields(tbl TEXT, bean TEXT, ordinal INTEGER, name TEXT, type TEXT);
                    INSERT INTO tables VALUES ('MapMarkTypeTable', 'map', 'MapMarkTypeData'), ('BattlePassConst', 'bean', 'BattlePassConst');
                    INSERT INTO enums VALUES ('MapMarkTypeTable', 'UnlockSystemType', 2), ('BattlePassConst', 'UnlockSystemType', 3);
                    INSERT INTO enum_items VALUES ('BattlePassConst', 'UnlockSystemType', 0, 'Map', 0), ('BattlePassConst', 'UnlockSystemType', 1, 'Mail', 10),
                        ('BattlePassConst', 'UnlockSystemType', 2, 'Gacha', 51), ('MapMarkTypeTable', 'UnlockSystemType', 0, 'Map', 0);
                    INSERT INTO bean_fields VALUES ('MapMarkTypeTable', 'MapMarkTypeData', 0, 'unlockSystemType', 'UnlockSystemType'),
                        ('BattlePassConst', 'BattlePassConst', 0, 'jumpForbidSystemWhiteList', 'array<UnlockSystemType>');
                    """;
                command.ExecuteNonQuery();
            }
            File.WriteAllText(Path.Combine(tables, "I18nTextTable_EN.json"), """{"11": "Headhunting ", "12": "Recruit operators.", "13": "Open the map"}""");
            File.WriteAllText(Path.Combine(tables, "GameSystemConfigTable.json"), """
                {"system_gacha": {"systemId": "system_gacha", "unlockSystemType": 51, "systemName": {"id": 11, "text": ""}, "systemDesc": {"id": 12, "text": ""}, "systemIcon": "btn_gacha", "redDotName": "Gacha"},
                 "system_cash_shop": {"systemId": "system_cash_shop", "unlockSystemType": 51, "systemName": {"id": 99, "text": "Inline"}, "systemDesc": {"id": 0, "text": ""}, "systemIcon": "", "redDotName": ""}}
                """);
            File.WriteAllText(Path.Combine(tables, "SystemJumpTable.json"), """
                {"jump_map": {"id": "jump_map", "bindSystem": 0, "phaseId": "Map", "phaseArgs": "", "preJumpId": "", "desc": {"id": 13, "text": ""}, "iconId": "i"},
                 "jump_odd": {"id": "jump_odd", "bindSystem": 777, "phaseId": "", "phaseArgs": "", "preJumpId": "", "desc": {"id": 0, "text": ""}, "iconId": ""}}
                """);
            File.WriteAllText(Path.Combine(tables, "MapMarkTypeTable.json"), """{"mark_a": {"unlockSystemType": 0}, "mark_b": {"unlockSystemType": 10}}""");

            var output = Path.Combine(root, "features");
            var counts = EndfieldFeatureCatalogue.Write(tables, schemas, Path.Combine(root, "UI", "Panels"), output);
            Check(counts.Systems == 3 && counts.Configs == 2 && counts.Jumps == 2 && counts.References == 2 && counts.Panels == 2 && counts.Language == "EN",
                $"counts {counts}");
            var catalogue = JObject.Parse(File.ReadAllText(Path.Combine(output, EndfieldFeatureCatalogue.JsonFile)));
            var gacha = catalogue["systems"]!.First(s => (string?)s["name"] == "Gacha");
            var configs = string.Join(";", gacha["configs"]!.Select(c => $"{c["system_id"]}={c["title"]}/{c["description"]}"));
            // Both configs of one system are kept; text resolves by id (trimmed) unless given inline.
            Check(configs == "system_cash_shop=Inline/;system_gacha=Headhunting/Recruit operators.", "configs " + configs);
            var map = catalogue["systems"]!.First(s => (string?)s["name"] == "Map");
            Check(string.Join(",", map["panels"]!.Values<string>()) == "Map" && (string?)map["referenced_by"]![0]!["rows"]![0] == "mark_a", "map system " + map);
            using var read = new SqliteConnection("Data Source=" + Path.Combine(output, EndfieldFeatureCatalogue.DatabaseFile) + ";Pooling=False");
            read.Open();
            string Query(string sql)
            {
                using var command = read.CreateCommand();
                command.CommandText = sql;
                using var reader = command.ExecuteReader();
                var rows = new System.Collections.Generic.List<string>();
                while (reader.Read())
                    rows.Add(string.Join("|", Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? "" : Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture))));
                return string.Join(";", rows);
            }
            // A jump to a value the enum does not name keeps its value and no system name.
            Check(Query("SELECT id, system, system_value, description FROM jumps ORDER BY id") == "jump_map|Map|0|Open the map;jump_odd||777|", "jumps");
            Check(Query("SELECT name, lua_files, jumps, systems FROM ui_panels ORDER BY name") == "Mail|0|0|;Map|1|1|Map", "panels");
            Check(Query("SELECT system, tbl, row_key FROM system_references ORDER BY row_key") == "Map|MapMarkTypeTable|mark_a;Mail|MapMarkTypeTable|mark_b", "references");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("Feature catalogue: " + message);
    }
}

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject FactoryGasMines(string tables, string json)
        {
            var mineTeamsPath = Path.Combine(json, "GameplayConfig", "GasMinePointTeamTable.json");
            var gasPath = Path.Combine(tables, "GasTable.json");
            if (!File.Exists(mineTeamsPath) || !File.Exists(gasPath))
                return new JObject { ["mines"] = new JArray() };

            var gas = Pairs(Data(gasPath), gasPath).Select(row => row.Key).ToHashSet(StringComparer.Ordinal);
            var teamsByLevel = Pairs(Data(mineTeamsPath), mineTeamsPath).SelectMany(team => team.Value)
                .GroupBy(team => (string?)team["levelId"] ?? "", StringComparer.Ordinal);
            var result = new SortedDictionary<ulong, JObject>();
            foreach (var teams in teamsByLevel)
            {
                string level = teams.Key;
                var levelPath = Path.Combine(json, "LevelConfig", level + ".json");
                var levelData = Data(levelPath);
                var scene = Field<int>(levelData, "m_idNum", JTokenType.Integer, levelPath);
                var mapName = Field<string>(levelData, "m_mapIdStr", JTokenType.String, levelPath);
                var mapPath = Path.Combine(json, "MapConfig", mapName + ".json");
                var mapData = Data(mapPath);
                var map = Field<int>(mapData, "mapId", JTokenType.Integer, mapPath);
                var chapter = Field<string>(mapData, "domainName", JTokenType.String, mapPath);
                var path = Path.Combine(json, "LevelData", level, level + "_lv_data_sub_factory.json");
                var data = Data(path);
                if (level.Length == 0 || scene <= 0 || map <= 0 || chapter.Length == 0 ||
                    Field<int>(data, "levelIdNum", JTokenType.Integer, path) != scene ||
                    Field<string>(data, "sceneId", JTokenType.String, path) != level ||
                    data["factoryMines"] is not JArray rows)
                    throw new InvalidDataException($"{path}: gas mine scene binding changed.");

                var actual = rows.Where(row => gas.Contains((string?)row["itemId"] ?? ""))
                    .ToDictionary(row => Field<ulong>(row, "logicMineDataId", JTokenType.Integer, path));
                foreach (var team in teams)
                {
                    if ((bool?)team["isGas"] != true || team["doodadCoreIds"] is not JArray ids)
                        throw new InvalidDataException($"{mineTeamsPath}: invalid gas mine team in {level}.");
                    foreach (ulong id in ids.Values<ulong>())
                    {
                        if (id / 100_000_000 != (ulong)scene || !actual.TryGetValue(id, out JToken? mine))
                            throw new InvalidDataException($"{path}: gas mine team points to unbound {id}.");
                        var pos = mine["trans"]?["voxelPosition"];
                        result.Add(id, new JObject
                        {
                            ["id"] = id, ["sceneId"] = scene, ["mapId"] = map, ["chapterId"] = chapter,
                            ["gasId"] = Field<string>(mine, "itemId", JTokenType.String, path),
                            ["cell"] = new JArray(new[] { "x", "y", "z" }.Select(axis => Field<int>(pos!, axis, JTokenType.Integer, path))),
                        });
                    }
                }
            }
            return new JObject { ["mines"] = new JArray(result.Values) };
        }
    }
}

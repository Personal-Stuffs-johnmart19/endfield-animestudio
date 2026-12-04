#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        // Map entity IDs reserve four decimal places for the object within its authored subscene.
        private const ulong LiquidLayerStride = 10_000;

        internal static JObject FactoryLiquidBodies(string tables, string json)
        {
            const string chapterPrefix = "FactoryChapterSimpleData_";
            var chapterDir = Path.Combine(json, "LevelGenForRuntime", "FactoryChapterSimpleData");
            var liquidTable = Path.Combine(tables, "LiquidTable.json");
            var liquidIds = Pairs(Data(liquidTable), liquidTable)
                .Where(row => (string?)row.Value["id"] == row.Key)
                .Select(row => row.Key).ToHashSet(StringComparer.Ordinal);
            var chapters = new Dictionary<(string Scene, ulong Layer), string>();
            foreach (string path in Directory.EnumerateFiles(chapterDir, chapterPrefix + "*.json"))
            {
                string chapter = Path.GetFileNameWithoutExtension(path)[chapterPrefix.Length..];
                var subScenes = Data(path)["subScenes"];
                var layers = subScenes switch
                {
                    JObject map => map.Properties().Select(p => ((JToken)new JValue(p.Name), p.Value)),
                    JArray pairs when pairs.All(pair => pair is JArray { Count: 2 }) =>
                        pairs.Select(p => (p[0]!, p[1]!)),
                    _ => throw new InvalidDataException($"{path}: expected a factory subscene map."),
                };
                foreach (var (key, layer) in layers)
                {
                    string scene = (string?)layer["levelId"] ?? "";
                    if (scene.Length == 0 ||
                        !ulong.TryParse((string?)key, NumberStyles.None, CultureInfo.InvariantCulture, out ulong layerId) ||
                        layerId == 0 || layerId % LiquidLayerStride != 0 ||
                        !chapters.TryAdd((scene, layerId), chapter))
                        throw new InvalidDataException($"{path}: invalid or duplicate factory subscene {scene}/{key}.");
                }
            }

            var mapIds = new Dictionary<string, int>(StringComparer.Ordinal);
            var bodies = new SortedDictionary<(int Scene, ulong Id), JObject>();
            var levelDir = Path.Combine(json, "LevelData");
            foreach (string path in Directory.EnumerateFiles(levelDir, "*.json", SearchOption.AllDirectories))
            {
                if (Data(path) is not JObject data || data["waterVolumes"] is not { Type: not JTokenType.Null } volumes)
                    continue;
                if (volumes is not JArray rows)
                    throw new InvalidDataException($"{path}: expected a waterVolumes array.");
                if (rows.Count == 0)
                    continue;

                int sceneId = Field<int>(data, "levelIdNum", JTokenType.Integer, path);
                string scene = Field<string>(data, "sceneId", JTokenType.String, path);
                if (!mapIds.TryGetValue(scene, out int mapId))
                {
                    var levelPath = Path.Combine(json, "LevelConfig", scene + ".json");
                    var level = Data(levelPath);
                    var map = Field<string>(level, "m_mapIdStr", JTokenType.String, levelPath);
                    var mapPath = Path.Combine(json, "MapConfig", map + ".json");
                    var mapConfig = Data(mapPath);
                    mapId = Field<int>(mapConfig, "mapId", JTokenType.Integer, mapPath);
                    if (mapId <= 0 || Field<int>(level, "m_idNum", JTokenType.Integer, levelPath) != sceneId ||
                        Field<string>(mapConfig, "mapIdStr", JTokenType.String, mapPath) != map)
                        throw new InvalidDataException($"{path}: invalid scene-to-map binding.");
                    mapIds.Add(scene, mapId);
                }
                foreach (var row in rows)
                {
                    ulong id = Field<ulong>(row, "id", JTokenType.Integer, path);
                    string source = $"{path} water body {id}";
                    ulong layerId = id - id % LiquidLayerStride;
                    int current = Field<int>(row, "amountCurrent", JTokenType.Integer, source);
                    int capacity = Field<int>(row, "amountMax", JTokenType.Integer, source);
                    string liquid = Field<string>(row, "waterItemType", JTokenType.String, source);
                    if (sceneId <= 0 || id / 100_000_000 != (ulong)sceneId ||
                        !chapters.TryGetValue((scene, layerId), out string? chapter))
                        throw new InvalidDataException($"{source}: no unambiguous factory subscene in {scene}.");
                    if (current < 0 || capacity <= 0 || current > capacity || !liquidIds.Contains(liquid))
                        throw new InvalidDataException($"{source}: invalid quantity, capacity or liquid item.");
                    if (row["points"] is not JArray { Count: >= 3 } points)
                        throw new InvalidDataException($"{source}: expected a liquid boundary polygon.");

                    var body = new JObject
                    {
                        ["id"] = id,
                        ["sceneId"] = sceneId,
                        ["mapId"] = mapId,
                        ["levelId"] = scene,
                        ["layerId"] = layerId,
                        ["chapterId"] = chapter,
                        ["liquidId"] = liquid,
                        ["amountCurrent"] = current,
                        ["amountMax"] = capacity,
                        ["isInfinite"] = Field<bool>(row, "isInfinite", JTokenType.Boolean, source),
                        ["isPrototype"] = Field<bool>(row, "isPrototype", JTokenType.Boolean, source),
                        ["parentId"] = Field<ulong>(row, "parentId", JTokenType.Integer, source),
                        ["intContainedWater"] = Field<bool>(row, "intContainedWater", JTokenType.Boolean, source),
                        ["heightMax"] = Coordinate(row["heightMax"], source),
                        ["pivot"] = Vector(row["pivot"], source),
                        ["obbCenter"] = Vector(row["obbCenter"], source),
                        ["obbRotation"] = Vector(row["obbRotation"], source, quaternion: true),
                        ["obbSize"] = Vector(row["obbSize"], source),
                        ["points"] = new JArray(points.Select(point => Vector(point, source))),
                    };
                    if (!bodies.TryAdd((sceneId, id), body))
                        throw new InvalidDataException($"{source}: duplicate liquid body ID in scene {sceneId}.");
                }
            }

            if (bodies.Count == 0)
                throw new InvalidDataException($"{levelDir}: no authored liquid bodies found. Extract LevelData and FactoryChapterSimpleData first.");
            return new JObject { ["bodies"] = new JArray(bodies.Values) };

            static T Field<T>(JToken row, string name, JTokenType type, string source)
            {
                if (row is not JObject data || data[name] is not { } token || token.Type != type)
                    throw new InvalidDataException($"{source}: expected {type} field {name}.");
                return token.Value<T>()!;
            }

            static JArray Vector(JToken? token, string source, bool quaternion = false)
            {
                if (token is not JObject value)
                    throw new InvalidDataException($"{source}: missing liquid boundary coordinates.");
                var vector = new JArray(Coordinate(value["x"], source), Coordinate(value["y"], source), Coordinate(value["z"], source));
                if (quaternion)
                    vector.Add(Coordinate(value["w"], source));
                return vector;
            }

            static float Coordinate(JToken? token, string source)
            {
                if (token?.Type is not (JTokenType.Integer or JTokenType.Float) || !float.IsFinite((float)token))
                    throw new InvalidDataException($"{source}: invalid liquid boundary coordinate.");
                return (float)token;
            }
        }
    }
}

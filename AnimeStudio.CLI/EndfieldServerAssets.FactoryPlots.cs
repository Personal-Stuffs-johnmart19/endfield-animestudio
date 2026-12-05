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
        internal static JObject FactoryPlots(string tables, string json)
        {
            const string prefix = "FactoryChapterSimpleData_";
            var directory = Path.Combine(json, "LevelGenForRuntime", "FactoryChapterSimpleData");
            var hubRows = Read(Path.Combine(tables, "FactoryMainRegionTable.json"));
            var regionRows = Read(Path.Combine(tables, "FactoryRegionTable.json"));
            var domains = Read(Path.Combine(tables, "DomainDataTable.json"));
            var buildings = Read(Path.Combine(tables, "FactoryBuildingTable.json"));
            var plots = new SortedDictionary<(int Scene, int Index), JObject>();
            foreach (var path in Directory.EnumerateFiles(directory, prefix + "*.json"))
            {
                var chapter = Path.GetFileNameWithoutExtension(path)[prefix.Length..];
                if (domains[chapter] is not JObject domain)
                    continue; // Blackbox maps supply their own scope and plot state.
                var layers = Data(path)["subScenes"] switch
                {
                    JObject map => map.Properties().Select(p => ((JToken)new JValue(p.Name), p.Value)),
                    JArray pairs when pairs.All(p => p is JArray { Count: 2 }) => pairs.Select(p => (p[0]!, p[1]!)),
                    _ => throw new InvalidDataException($"{path}: expected a factory subscene map."),
                };
                foreach (var (key, layer) in layers)
                {
                    var levelId = (string?)layer["levelId"];
                    if (layer["regions"] is not JArray { Count: > 0 } regions ||
                        !HasText(domain["levelGroup"], levelId))
                        continue;
                    var level = Data(Path.Combine(json, "LevelConfig", levelId + ".json"));
                    if ((int?)level["m_scope"] != 1 || (string?)level["m_id"] != levelId ||
                        (int?)level["m_idNum"] is not int scene || scene <= 0 ||
                        (string?)level["m_mapIdStr"] is not { Length: > 0 } mapName ||
                        !ulong.TryParse((string?)key, NumberStyles.None, CultureInfo.InvariantCulture, out ulong layerId) ||
                        layerId / 100_000_000 != (ulong)scene || layerId % 10_000 != 0)
                        throw new InvalidDataException($"{path}: invalid factory plot subscene {levelId}/{key}.");
                    var map = Data(Path.Combine(json, "MapConfig", mapName + ".json"));
                    if ((string?)map["mapIdStr"] != mapName || (string?)map["domainName"] != chapter ||
                        (int?)map["mapId"] is not int mapId || mapId <= 0 || !HasText(map["levelStrIds"], levelId))
                        throw new InvalidDataException($"{path}: invalid plot map for {levelId}.");
                    foreach (var region in regions)
                    {
                        var regionId = (string?)region["regionId"] ?? "";
                        if (regionId.Length == 0 || (string?)regionRows[regionId]?["levelId"] != levelId)
                            throw new InvalidDataException($"{path}: unknown plot region {regionId} in {levelId}.");
                        AddPanels(region, "areas", false);
                        AddPanels(region, "cropPanels", true);

                        void AddPanels(JToken owner, string field, bool crop)
                        {
                            if (owner[field] is not JArray panels)
                                throw new InvalidDataException($"{path}: missing {field} for {regionId}.");
                            foreach (var panel in panels)
                            {
                                if ((int?)panel["index"] is not int index || index < 0 ||
                                    (bool?)panel["isMain"] is not bool main || (main && crop) ||
                                    (float?)panel["coreRegionHeight"] is not float height || !float.IsFinite(height) ||
                                    panel["levelData"] is not JArray { Count: > 0 } levels || (int?)panel["levelCnt"] != levels.Count)
                                    throw new InvalidDataException($"{path}: invalid plot panel in {regionId}.");
                                int? maxCount = (int?)panel["maxCnt"];
                                if (crop && maxCount is not > 0)
                                    throw new InvalidDataException($"{path}: missing crop plot capacity for {regionId}/{index}.");
                                var hub = crop ? null : (hubRows[levelId!]?["list"] as JArray)?.SingleOrDefault(
                                    h => (string?)h["id"] == levelId && (int?)h["index"] == index)?["requireHubBuildingId"]?.Value<string>();
                                if (!crop && (string.IsNullOrEmpty(hub) || (string?)buildings[hub]?["id"] != hub))
                                    throw new InvalidDataException($"{path}: missing required hub for {regionId}/{index}.");
                                var tiers = new JArray();
                                foreach (var tier in levels)
                                {
                                    if ((int?)tier["level"] != tiers.Count + 1 || tier["levelBounds"] is not JArray { Count: > 0 } bounds)
                                        throw new InvalidDataException($"{path}: invalid plot tier for {regionId}/{index}.");
                                    tiers.Add(new JArray(bounds.Select(b => new JObject
                                    {
                                        ["start"] = Grid(b["start"], false, path),
                                        ["size"] = Grid(b["size"], true, path),
                                    })));
                                }
                                var exported = new JObject
                                {
                                    ["sceneId"] = scene,
                                    ["mapId"] = mapId,
                                    ["levelId"] = levelId,
                                    ["chapterId"] = chapter,
                                    ["layerId"] = layerId,
                                    ["regionId"] = regionId,
                                    ["index"] = index,
                                    ["kind"] = crop ? "crop" : main ? "main" : "sub",
                                    ["requiredHub"] = hub,
                                    ["height"] = height,
                                    ["tiers"] = tiers,
                                };
                                if (crop) exported["maxCount"] = maxCount;
                                if (!plots.TryAdd((scene, index), exported))
                                    throw new InvalidDataException($"{path}: duplicate plot in {levelId}/{index}.");
                            }
                        }
                    }
                }
            }
            if (plots.Count == 0)
                throw new InvalidDataException($"{directory}: no authored open-world factory plots found.");
            return new JObject { ["plots"] = new JArray(plots.Values) };

            static bool HasText(JToken? array, string? value) =>
                value != null && array is JArray list && list.Any(t => (string?)t == value);

            static JArray Grid(JToken? value, bool size, string path)
            {
                var result = new JArray();
                foreach (string axis in new[] { "x", "y", "z" })
                {
                    if (value is not JObject point || point[axis] is not { Type: JTokenType.Integer } word ||
                        (size && (int)word <= 0))
                        throw new InvalidDataException($"{path}: invalid grid bound on {axis}.");
                    result.Add((int)word);
                }
                return result;
            }
        }
    }
}

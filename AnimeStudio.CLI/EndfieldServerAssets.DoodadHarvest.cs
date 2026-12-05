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
        private const string DoodadTemplate = "int_doodad_common";

        private static readonly IReadOnlyDictionary<string, (string Doodad, string Reward, string Item)> ValleyOreVariants =
            new Dictionary<string, (string, string, string)>(StringComparer.Ordinal)
            {
                ["int_doodad_ore_cluster_originium"] = ("picks_originium_ore_cluster_1", "reward_doodad_originium_ore", "item_originium_ore"),
                ["int_doodad_ore_cluster_quartz"] = ("picks_quartz_sand_cluster_1", "reward_doodad_quartz_sand", "item_quartz_sand"),
            };

        private static readonly IReadOnlyDictionary<string, (string Doodad, string Reward, string Item)> WulingOreVariants =
            new Dictionary<string, (string, string, string)>(StringComparer.Ordinal)
            {
                ["int_doodad_ore_cluster_copper"] = ("picks_copper_ore_cluster_1", "reward_doodad_copper_ore", "item_copper_ore"),
            };

        private sealed record OreArea(string Scene, int Id, string Mission, string Quest,
            IReadOnlyDictionary<string, (string Doodad, string Reward, string Item)> Variants);

        private static readonly OreArea[] StandaloneOreAreas =
        {
            new("map01_lv001", 21, "e1m1", "e1m1_q#46", ValleyOreVariants),
            new("map02_lv005", 232, "sm2l5m1", "sm2l5m1_q#1", WulingOreVariants),
            new("map02_lv004", 234, "e8m1", "e8m1_q#2", WulingOreVariants),
            new("map02_lv006", 250, "sm2l6m1", "sm2l6m1_q#1", WulingOreVariants),
        };

        internal static JObject DoodadHarvest(string json, string tables)
        {
            var clusters = new JObject();
            var result = new JObject { ["clusters"] = clusters };
            var layers = new List<JToken>();
            var candidates = new List<(OreArea Area, JToken Layer, JToken Actor)>();
            foreach (var area in StandaloneOreAreas)
            {
                var directory = Path.Combine(json, "LevelData", area.Scene);
                if (!Directory.Exists(directory))
                    continue;
                var areaLayers = Directory.EnumerateFiles(directory, "*.json").OrderBy(f => f, StringComparer.Ordinal)
                    .Select(Data).ToArray();
                var placed = areaLayers.SelectMany(layer => (layer["interactives"] as JArray ?? new JArray())
                        .Where(actor => (string?)actor["entityDataIdKey"] is string template && area.Variants.ContainsKey(template))
                        .Select(actor => (Area: area, Layer: (JToken)layer, Actor: actor))).ToArray();
                if (placed.Length == 0)
                    continue;
                layers.AddRange(areaLayers);
                candidates.AddRange(placed);
            }
            if (candidates.Count == 0)
                return result;

            var areas = candidates.Select(candidate => candidate.Area).Distinct().ToArray();
            foreach (var area in areas)
            {
                var level = Data(Path.Combine(json, "LevelConfig", area.Scene + ".json"));
                var mission = Data(Path.Combine(json, "MissionRuntimeAsset", area.Mission + ".json"));
                if ((string?)level["m_id"] != area.Scene || (int?)level["m_idNum"] != area.Id ||
                    (int?)level["m_scope"] != 1 || (bool?)level["m_isDimensionLevel"] != false ||
                    (string?)mission["missionId"] != area.Mission || (string?)mission["levelId"] != area.Scene ||
                    !Pairs(mission["questDic"], area.Mission).Any(pair => pair.Key == area.Quest && (string?)pair.Value["questId"] == area.Quest) ||
                    mission["mainPathQuests"] is not JArray path || !path.Values<string>().Contains(area.Quest, StringComparer.Ordinal))
                    throw new InvalidDataException($"Ore in {area.Scene} requires the authored quest {area.Quest}.");
            }

            var interactive = Path.Combine(json, "Interactive");
            var aliasesPath = Path.Combine(interactive, "InteractiveTable.json");
            var aliases = Data(aliasesPath);
            var aliasMap = Pairs(aliases["interactiveDataDict"], aliasesPath).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            const string corePath = "Data/Json/Interactive/InteractiveData/data_int_doodad_common.json";
            if (!Pairs(aliases["coreTemplatePathDict"], aliasesPath).Any(row => row.Key == DoodadTemplate && (string?)row.Value == corePath))
                throw new InvalidDataException("The ore clusters require the common doodad template.");
            var core = Data(Path.Combine(interactive, "InteractiveData", "data_int_doodad_common.json"));
            var propertyIds = Pairs(core["propertyKeyToIdMap"], DoodadTemplate).ToDictionary(row => row.Key, row => (int)row.Value, StringComparer.Ordinal);
            var saveProperties = ((JArray)core["saveProperties"]!).ToDictionary(p => (string)p["key"]!, p => p["value"]!, StringComparer.Ordinal);
            if ((string?)core["id"] != DoodadTemplate || !Saved("hp_ratio", 2, 3, 10000) ||
                !Saved("state", 5, 3, 0) || !Saved("next_refresh_time", 9, 26, 0))
                throw new InvalidDataException("The common doodad harvest state layout has changed.");

            var variants = Pairs(core["templateVariant"], DoodadTemplate).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var doodads = Data(Path.Combine(tables, "DoodadGeneralTable.json"));
            var rewards = Data(Path.Combine(tables, "RewardTable.json"));
            foreach (var (alias, binding) in areas.SelectMany(area => area.Variants).Distinct())
            {
                var variant = variants.GetValueOrDefault(alias);
                var diff = variant?["diffProperties"] as JArray;
                var authored = diff?.SingleOrDefault(p => (string?)p["key"] == "doodad_id")?["value"];
                var doodad = doodads[binding.Doodad];
                var reward = rewards[binding.Reward];
                if ((string?)aliasMap.GetValueOrDefault(alias)?["templateId"] != DoodadTemplate || diff == null ||
                    !diff.All(p => (string?)p["key"] is "doodad_id" or "light_vfx_render") ||
                    (int?)authored?["type"] != 7 || authored?["valueArray"] is not JArray { Count: 1 } value ||
                    (string?)value[0]["valueString"] != binding.Doodad ||
                    (string?)doodad?["id"] != binding.Doodad || (bool?)doodad?["isBreakable"] != true ||
                    (bool?)doodad?["isPickable"] != false || (int?)doodad?["breakCount"] != 1 ||
                    (int?)doodad?["upgradeSource"] != 0 || (int?)doodad?["maxHp"] is not > 0 ||
                    doodad?["breakedDropRewardId"] is not JArray { Count: 1 } drops || (string?)drops[0] != binding.Reward ||
                    (string?)reward?["rewardId"] != binding.Reward || reward?["probItemBundles"] is not JArray { Count: 0 } ||
                    reward["itemBundles"] is not JArray { Count: 1 } items ||
                    (string?)items[0]["id"] != binding.Item || (int?)items[0]["count"] != 2)
                    throw new InvalidDataException($"The fixed ore harvest binding for {alias} has changed.");
            }

            var groupPath = Path.Combine(json, "LevelGenForRuntime", "DoodadGroupTable.json");
            var grouped = new HashSet<ulong>();
            foreach (var (_, list) in Pairs(Data(groupPath), groupPath))
                foreach (var group in (JArray)list)
                {
                    AddGroup(group);
                    grouped.Add((ulong)group["doodadGroupId"]!);
                    foreach (var (key, _) in Pairs(group["childDoodadIds"], groupPath))
                        grouped.Add(ulong.Parse(key, CultureInfo.InvariantCulture));
                }
            foreach (var layer in layers)
                foreach (var group in layer["doodadGroup"] as JArray ?? new JArray())
                    AddGroup(group);

            var registryPath = Path.Combine(json, "GameplayConfig", "WorldEntityRegistry.json");
            var registry = Pairs(Data(registryPath)["worldEntityBriefInfos"], registryPath)
                .ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var ordered = new SortedDictionary<ulong, JObject>();
            foreach (var (area, layer, actor) in candidates)
            {
                var id = (ulong)actor["levelLogicId"]!;
                var idText = id.ToString(CultureInfo.InvariantCulture);
                var alias = (string)actor["entityDataIdKey"]!;
                var gate = actor["progressLockCondition"];
                if (grouped.Contains(id) || (int?)layer["levelIdNum"] != area.Id || (string?)layer["sceneId"] != area.Scene ||
                    id / 100_000_000 != (ulong)area.Id || (int?)actor["entityType"] != 32 || (int?)actor["createState"] != 0 ||
                    (int?)actor["belongLevelScriptId"] != 0 || (int?)actor["dependencyGroupId"] != 0 ||
                    (bool?)actor["isClientOnly"] != false || (bool?)actor["isLocked"] != false ||
                    !Empty(actor["properties"]) || !Empty(actor["globalProperties"]) || !Empty(actor["mapProperties"]) ||
                    !Empty(actor["globalIntKeyList"]) || !Empty(actor["mapIntKeyList"]) ||
                    !HasKnownComponentProperties(actor["componentProperties"]) ||
                    (layer["interactiveLockData"] as JArray)?.Any(lockData => (ulong?)lockData["logicIdGlobal"] == id) == true ||
                    (string?)gate?["$type"] != "Beyond_Gameplay_SimpleConditionCheckQuestState" ||
                    (int?)gate?["compareOperator"] != 0 || (int?)gate?["compareTarget"] != 3 || (string?)gate?["questId"] != area.Quest)
                    continue;

                var entity = registry.GetValueOrDefault(idText);
                if ((int?)entity?["entityType"] != 32 || (string?)entity?["detailId"] != alias ||
                    !PositionMatches(actor["position"], entity["position"]))
                    throw new InvalidDataException($"Ore {id} in {area.Scene} disagrees with the world registry.");
                if (!ordered.TryAdd(id, new JObject
                {
                    ["templateId"] = alias,
                    ["rewardId"] = area.Variants[alias].Reward,
                    ["missionId"] = area.Mission,
                    ["questId"] = area.Quest,
                }))
                    throw new InvalidDataException($"Ore {id} in {area.Scene} is placed twice.");
            }
            foreach (var (id, row) in ordered)
                clusters.Add(id.ToString(CultureInfo.InvariantCulture), row);
            if (areas.Any(area => area.Id == 21))
            {
                AddStoryPlant(json, clusters, core, variants, doodads, rewards, registry, new(
                    "map01_lv005", 34, "f1m10", "int_doodad_corp_2", "picks_corp_2", "reward_doodad_corp_2",
                    "item_plant_sp_2", 2, "e2m1", "e2m1_q#3", 3));
                AddStoryPlant(json, clusters, core, variants, doodads, rewards, registry, new(
                    "map01_lv001", 21, "02", "int_doodad_flower_story_1", "picks_moss_story_1", "reward_doodad_moss_story_1",
                    "item_plant_moss_1", 1, "e1m1", "e1m1_q#46", 6));
            }
            return result;

            bool Saved(string key, int id, int type, int initial)
            {
                var property = saveProperties.GetValueOrDefault(key);
                return propertyIds.GetValueOrDefault(key) == id && (int?)property?["type"] == type &&
                    property?["valueArray"] is JArray { Count: 1 } values && (long?)values[0]["valueBit64"] == initial;
            }

            void AddGroup(JToken group)
            {
                grouped.Add((ulong)group["centerId"]!);
                foreach (var outer in ((JArray)group["outerId"]!).Values<ulong>())
                    grouped.Add(outer);
            }

            static bool Empty(JToken? value) => value is null || value.Type == JTokenType.Null || value is JArray { Count: 0 };

            static bool HasKnownComponentProperties(JToken? value) =>
                value is JArray { Count: 1 } components && components[0] is JArray { Count: 2 } pair &&
                (int?)pair[0] == 0 && pair[1] is JArray { Count: 1 } properties &&
                (string?)properties[0]["key"] == "check_angle_offset" && (int?)properties[0]["value"]?["type"] == 5 &&
                properties[0]["value"]?["valueArray"] is JArray { Count: 1 } values && (long?)values[0]["valueBit64"] == 0;
            // The registry and level exports can round the authored coordinates differently.
            static bool PositionMatches(JToken? authored, JToken? registered) =>
                new[] { "x", "y", "z" }.All(axis => (double?)authored?[axis] is double a &&
                    (double?)registered?[axis] is double b && Math.Abs(a - b) < 0.001);
        }
    }
}

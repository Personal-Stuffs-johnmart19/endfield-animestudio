#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject FarmingLessons(string tables, string json, string story)
        {
            const string valley = "f1m10";
            const string wuling = "f1m10d1";
            const string wulingLevel = "map02_lv002";
            const string valleyLevel = "map01_lv005";

            var valleyMission = ReadMission(valley, valleyLevel);
            var wulingMission = ReadMission(wuling, wulingLevel);
            var plots = (JArray)FactoryPlots(tables, json)["plots"]!;
            var areaCondition = Condition(wulingMission, wuling, 6, 1, "ReachDestination");
            var areaId = (string?)Value(areaCondition, "_areaId");
            if ((string?)Value(areaCondition, "_mapId") != wulingLevel || areaId != "f1m10d1_002")
                throw new InvalidDataException("The Wuling farming lesson no longer leads to the authored arrival area.");

            var area = Data(Path.Combine(json, "GameplayConfig", "MissionAreaTable.json"))["m_areas"]?["228"]?[areaId];
            var shape = area?["shape"];
            if ((string?)area?["missionAreaId"] != areaId || (ulong?)area["subDataParentId"] != 22800820000 ||
                (bool?)area["activeOnTravelLine"] != false || (int?)shape?["type"] != 2 ||
                (float?)shape["radius"] is not float radius || !float.IsFinite(radius) || radius <= 0 ||
                shape["position"] is not JObject position)
                throw new InvalidDataException("The Wuling farming arrival area no longer has its authored sphere.");

            var arrival = Objective(wuling, 6, areaCondition);
            arrival.Add("sceneId", 228);
            arrival.Add("center", new JArray(Coordinate("x"), Coordinate("y"), Coordinate("z")));
            arrival.Add("bounds", new JObject { ["sphere"] = radius });

            var gameplay = Path.Combine(json, "GameplayConfig");
            var proxies = NpcProxyDefinitions(gameplay)["proxies"]!;
            var registry = DialogIds(Path.Combine(gameplay, "DialogIdTable.json"))["dialogs"]!;
            var graphs = File.ReadLines(Path.Combine(story, EndfieldStoryGraphs.IndexFile))
                .Where(line => !string.IsNullOrWhiteSpace(line)).Select(JObject.Parse)
                .ToLookup(row => (string?)row["asset_name"], StringComparer.Ordinal);
            var amberRice = Dialogue(5, 6, "tianmin_map02_v1d0d0_beforeMission", 2);
            var seller = Dialogue(4, 5, "weiermolin_map02_default", 2);
            var report = Dialogue(8, 7, "tianmin_map02_default", 2);
            const string rice = "item_plant_sp_4";
            const string seed = "item_plant_sp_seed_4";
            var seedShop = SeedShop(Graph("dlg_f1m10d1_4"), rice, seed);
            seedShop.Add("sceneId", 228);
            seedShop.Add("sellerProxyId", seller["proxyId"]!);
            seedShop.Add("sellerSlot", seller["slot"]!);
            seedShop.Add("missionId", wuling);
            const int environmentSlot = 1;
            var environment = proxies[(string)seller["proxyId"]!]?["dialogueVariants"]?[environmentSlot - 1];
            if ((string?)environment?["dialogId"] != "dlg_f1m10d1_4" || (string?)environment["missionId"] != "")
                throw new InvalidDataException("Weiermolin no longer offers the same trade graph after the mission.");
            seedShop.Add("sellerEnvironmentSlot", environmentSlot);
            seedShop.Add("plantQuestId", amberRice["questId"]!);

            var (valleySubmission, valleyReport) = ValleyTartpepperSubmission(tables, gameplay, valleyMission, registry, proxies, Graph("dlg_f1m10_2"));
            return new JObject
            {
                ["seedShop"] = seedShop,
                ["valleySubmission"] = valleySubmission,
                ["valleyIntro"] = ValleyFarmingIntro(json, valleyMission, registry, Graph("dlg_f1m10_1")),
                ["routes"] = new JArray
                {
                    new JObject
                    {
                        ["missionId"] = valley,
                        ["backpack"] = new JArray(Backpack(valleyMission, valley, 8, 11)),
                        ["dialogues"] = new JArray(valleyReport),
                    },
                    new JObject
                    {
                        ["missionId"] = wuling,
                        ["backpack"] = new JArray(Backpack(wulingMission, wuling, 2, 4), Backpack(wulingMission, wuling, 3, 2)),
                        ["soil"] = Soil(wulingMission, wuling, 7, 3, wulingLevel),
                        ["arrival"] = arrival,
                        ["dialogues"] = new JArray(amberRice, seller, report),
                    },
                },
            };

            JObject Graph(string dialogId) => ReadDialogueGraph(story, graphs[dialogId].Single());

            JObject Dialogue(int number, int predecessor, string proxyId, int slot)
            {
                var condition = Condition(wulingMission, wuling, number, predecessor, "CheckTalkOptionFinish");
                if ((int?)Value(condition, "_finishId") != -1 ||
                    (string?)Value(condition, "_dialogId") is not { Length: > 0 } name ||
                    (int?)registry[name] is not int dialogId)
                    throw new InvalidDataException($"Invalid Wuling farming dialogue for q#{number}.");

                var proxy = proxies[proxyId];
                var placement = proxy?["placement"];
                var variants = proxy?["dialogueVariants"];
                if ((int?)proxy?["npcProxyType"] != 0 || (int?)proxy["proxyNumId"] is not int proxyNum ||
                    (string?)placement?["levelId"] != wulingLevel || (int?)placement["createState"] != 0 ||
                    (bool?)placement["controlByLevelScript"] != false ||
                    variants is not JArray choices || choices.Count < slot ||
                    (string?)choices[slot - 1]["dialogId"] != name)
                    throw new InvalidDataException($"{proxyId} does not offer the Wuling farming dialogue {name}.");

                var finishes = ((JArray)Graph(name)["nodes"]!).Where(node =>
                    (string?)node["$type"] == "Beyond.Gameplay.DialogTreeFinishNode" &&
                    ((int?)node["dialogFinishType"] ?? 0) == 0 && node["finishNum"] == null)
                    .Select(node => (int?)node["finishId"] ?? 0).Distinct().Order().ToArray();
                if (finishes.Length == 0)
                    throw new InvalidDataException($"{name} has no supported authored finish.");

                var result = Objective(wuling, number, condition);
                result.Add("sceneId", 228);
                result.Add("dialogId", dialogId);
                result.Add("proxyId", proxyId);
                result.Add("proxyNumId", proxyNum);
                result.Add("slot", slot);
                result.Add("finishes", new JArray(finishes));
                return result;
            }

            JObject SeedShop(JObject graph, string plant, string seed)
            {
                const string groupId = "shop_common_map02_lv001_1";
                const string goodsId = "shop_item_plant_sp_seed_4";

                if (!((JArray)graph["nodes"]!).Any(row => (string?)row["$type"] ==
                    "Beyond.Gameplay.DialogTreeOpenUINode" &&
                    row["_actionData"] is JObject action && (int?)action["panelType"] == 6 &&
                    (string?)action["param"] is string param && (string?)JObject.Parse(param)["shopGroupId"] == groupId))
                    throw new InvalidDataException("Weiermolin no longer opens the authored seed shop.");

                var group = Table("ShopGroupTable")[groupId];
                var goods = Table("ShopGoodsTable")[goodsId];
                if ((string?)group?["shopGroupId"] != groupId || group["shopIds"] is not JArray { Count: 1 } shopIds ||
                    (string?)shopIds[0] is not { Length: > 0 } shopId ||
                    group["unlockConditions"] is not JArray { Count: 1 } groupConditions ||
                    (string?)groupConditions[0]["conditionId"] is not { Length: > 0 } groupCondition ||
                    (string?)goods?["goodsId"] != goodsId || (string?)goods["shopId"] != shopId ||
                    (string?)goods["moneyId"] is not { Length: > 0 } currency || (long?)goods["price"] is not > 0 ||
                    (int?)goods["limitCount"] is not > 0 or > 100 || (int?)goods["limitCountRefreshType"] != 0 ||
                    (string?)goods["rewardId"] is not { Length: > 0 } reward ||
                    goods["unlockConditions"] is not JArray { Count: 1 } goodsConditions ||
                    (string?)goodsConditions[0]["conditionId"] != "m2l1_1_cond_4")
                    throw new InvalidDataException("The Wuling Amber Rice seed listing changed.");

                var shop = Table("ShopTable")[shopId];
                var questReward = Pairs(wulingMission["questDic"], wuling).Single(row => row.Key == $"{wuling}_q#5").Value["rewardId"];
                if ((string?)shop?["shopGroupId"] != groupId || shop["shopGoodsIds"] is not JArray ids ||
                    !ids.Values<string>().Contains(goodsId) ||
                    !SingleReward(reward, seed) || !SingleReward((string)questReward!, plant))
                    throw new InvalidDataException("The lesson and shop do not offer the expected Amber Rice and seed.");

                var textId = (long?)goodsConditions[0]["desc"]?["id"];
                var unlockHint = textId?.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (unlockHint == null || (string?)Table("I18nTextTable_EN")[unlockHint] != "Acquire the specified plant to unlock")
                    throw new InvalidDataException("The seed listing no longer requires acquiring its plant.");

                return new JObject
                {
                    ["groupId"] = groupId,
                    ["groupConditionId"] = groupCondition,
                    ["shopId"] = shopId,
                    ["goodsId"] = goodsId,
                    ["goodsConditionId"] = goodsConditions[0]["conditionId"]!,
                    ["currencyId"] = currency,
                    ["price"] = goods["price"]!,
                    ["limitCount"] = goods["limitCount"]!,
                    ["seedId"] = seed,
                    ["plantId"] = plant,
                };

                JToken Table(string name) => Read(Path.Combine(tables, name + ".json"));

                bool SingleReward(string id, string item)
                {
                    var row = Table("RewardTable")[id];
                    return row?["itemBundles"] is JArray { Count: 1 } items &&
                        (string?)items[0]["id"] == item && (int?)items[0]["count"] == 1 &&
                        row["probItemBundles"] is JArray { Count: 0 };
                }
            }

            float Coordinate(string axis) => (float?)position[axis] is float value && float.IsFinite(value)
                ? value : throw new InvalidDataException($"Invalid farming arrival position axis {axis}.");

            JObject Soil(JToken mission, string missionId, int quest, int predecessor, string level)
            {
                var condition = Condition(mission, missionId, quest, predecessor, "CheckFacSoilPlacedInPanel");
                if ((string?)Value(condition, "sceneName") != level ||
                    (int?)Value(condition, "panelIndex") is not int panel ||
                    (string?)Value(condition, "buildingId") is not { Length: > 0 } building ||
                    (int?)Value(condition, "_compareOperator") != 3 ||
                    (int?)Value(condition, "_progressToCompare") is not int count || count <= 0)
                    throw new InvalidDataException("Invalid farming soil target.");

                var plot = plots.SingleOrDefault(row => (string?)row["levelId"] == level &&
                    (string?)row["kind"] == "crop" && (int?)row["index"] == panel)
                    ?? throw new InvalidDataException("The farming soil target has no authored crop panel.");
                if (count > (int?)plot["maxCount"])
                    throw new InvalidDataException("The farming soil target exceeds the crop panel capacity.");

                var result = Objective(missionId, quest, condition);
                result.Add("sceneId", plot["sceneId"]!);
                result.Add("mapId", plot["mapId"]!);
                result.Add("chapterId", plot["chapterId"]!);
                result.Add("panelIndex", panel);
                result.Add("buildingId", building);
                result.Add("count", count);
                return result;
            }

            JToken ReadMission(string missionId, string level)
            {
                var file = Path.Combine(json, "MissionRuntimeAsset", missionId + ".json");
                var mission = Data(file);
                if ((string?)mission["missionId"] != missionId || (string?)mission["levelId"] != level)
                    throw new InvalidDataException($"{file} does not contain the expected farming lesson.");
                return mission;
            }
        }

        private static JObject Backpack(JToken mission, string missionId, int quest, int predecessor)
        {
            var condition = Condition(mission, missionId, quest, predecessor, "PlayerHasItemInItemBag");
            if ((int?)Value(condition, "_compareOperator") != 3 ||
                (int?)Value(condition, "_targetItemCount") is not int count || count <= 0 ||
                (string?)Value(condition, "_itemId") is not { Length: > 0 } item)
                throw new InvalidDataException($"Invalid farming backpack target for {missionId}_q#{quest}.");
            var result = Objective(missionId, quest, condition);
            result.Add("itemId", item);
            result.Add("count", count);
            return result;
        }

        private static JObject Condition(JToken mission, string id, int number, int predecessor, string type)
        {
            var key = $"{id}_q#{number}";
            var quest = Pairs(mission["questDic"], id).SingleOrDefault(row => row.Key == key).Value;
            if ((string?)quest?["questId"] != key || (bool?)quest["overrideLevelId"] != false ||
                (int?)quest["objectiveConditionNum"] != 1 ||
                quest["prevQuestIdList"] is not JArray { Count: 1 } previous ||
                (string?)previous[0] != $"{id}_q#{predecessor}" ||
                quest["objectiveList"] is not JArray { Count: 1 } objectives ||
                objectives[0]["condition"] is not JObject condition ||
                (string?)condition["$type"] != $"Beyond.Gameplay.{type}, Gameplay.Beyond" ||
                (string?)condition["uniqueId"] is not { Length: > 0 } ||
                (bool?)condition["useCurrentScope"] != false || (int?)condition["scopeMask"] != 1 ||
                (bool?)condition["useGraphScope"] != true)
                throw new InvalidDataException($"{key} no longer has the expected farming objective.");
            return condition;
        }

        private static JObject Objective(string mission, int quest, JObject condition) => new()
        {
            ["questId"] = $"{mission}_q#{quest}",
            ["conditionId"] = condition["uniqueId"]!,
        };

        private static JToken? Value(JObject condition, string member) => condition[member]?["constValue"];
    }
}

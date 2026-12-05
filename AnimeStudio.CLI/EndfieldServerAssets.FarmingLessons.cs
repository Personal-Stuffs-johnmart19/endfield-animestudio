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
            var amberRice = Dialogue(wulingMission, wuling, wulingLevel, 228, 5, 6, "tianmin_map02_v1d0d0_beforeMission", 2);
            var seller = Dialogue(wulingMission, wuling, wulingLevel, 228, 4, 5, "weiermolin_map02_default", 2);
            var report = Dialogue(wulingMission, wuling, wulingLevel, 228, 8, 7, "tianmin_map02_default", 2);
            const string rice = "item_plant_sp_4";
            const string seed = "item_plant_sp_seed_4";
            var questReward = (string)Pairs(wulingMission["questDic"], wuling).Single(row => row.Key == $"{wuling}_q#5").Value["rewardId"]!;
            var seedShop = SeedShop(Graph("dlg_f1m10d1_4"), rice, seed,
                "shop_common_map02_lv001_1", "shop_item_plant_sp_seed_4", "m2l1_1_cond_4", questReward);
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

            const string tartpepper = "item_plant_sp_2";
            const string tartpepperSeed = "item_plant_sp_seed_2";
            const string valleyGroup = "shop_common_map01_lv005_1";
            var valleyShop = SeedShop(Graph("dlg_f1m10_3"), tartpepper, tartpepperSeed,
                valleyGroup, "shop_common_map01_lv005_1_1_item_plant_sp_seed_2", "m1l5_1_cond_6");
            if (!OpensShop(Graph("dlg_f1m10_4"), valleyGroup))
                throw new InvalidDataException("The Valley seller no longer opens the same shop after the quest.");
            var valleySeedQuest = StockGoal(valleyMission, valley, 4, 13, tartpepperSeed, "domain_1");
            var valleyOptionalSeedQuest = StockGoal(valleyMission, valley, 15, 13, tartpepperSeed, "domain_1");
            var valleyKit = StockGoal(valleyMission, valley, 17, 6, "item_port_soil_sp_2", "domain_1");
            SetValleySeedSeller(valleyShop, proxies, gameplay, valley, valleyLevel);

            var valleyPlotTalk = Dialogue(valleyMission, valley, valleyLevel, 34, 5, 4, "weila_map01_f1m1002", 1);
            var proxyFile = Path.Combine(gameplay, "NpcProxyTable.json");
            var vera = Pairs(Data(proxyFile)["dataTable"], proxyFile).Single(row => row.Key == "weila_map01_f1m1002").Value;
            if ((bool?)vera["overrideInteractRange"] != false || (bool?)vera["doPatrol"] != false)
                throw new InvalidDataException("The Valley plot lesson no longer uses a stationary authored Vera offer.");
            valleyPlotTalk["previewPosition"] = new JArray(CommVector(vera["position"]));

            var valleySoil = Soil(valleyMission, valley, 12, 9, valleyLevel);
            var valleyTalkChoice = ValleySoilChoice(16, 17, "CheckTalkOptionFinish");
            var valleyKitChoice = ValleySoilChoice(20, 16, "PlayerHasItem");
            var valleyArrivalChoice = ValleySoilChoice(7, 20, "ReachDestination");
            var valleyGuideChoice = ValleySoilChoice(9, 7, "CheckGuideGroupComplete");
            var valleyPlotInstructions = Dialogue(valleyMission, valley, valleyLevel, 34, 16, 17, "weila_map01_f1m1002", 2, valleyTalkChoice);
            valleyPlotInstructions["previewPosition"] = new JArray(CommVector(vera["position"]));
            var valleyKitOrPlot = StockGoal(valleyMission, valley, 20, 16, "item_port_soil_sp_2", "domain_1", valleyKitChoice);
            var valleyCropArrival = ValleyCropArrival(valleyArrivalChoice);
            var guide = (JObject)valleyGuideChoice["subConditions"]![0]!;
            if ((string?)Value(guide, "_guideGroupId") != "guide_group_farm_intro" ||
                (int?)Value(guide, "_completeType") != 0)
                throw new InvalidDataException("The Valley plot guide no longer matches its initial completion alternative.");
            valleySoil["alternatives"] = new JArray(
                Alternative(16, valleyTalkChoice), Alternative(20, valleyKitChoice),
                Alternative(7, valleyArrivalChoice), Alternative(9, valleyGuideChoice));

            var (valleySubmission, valleyReport) = ValleyTartpepperSubmission(tables, gameplay, valleyMission, registry, proxies, Graph("dlg_f1m10_2"));
            return new JObject
            {
                ["seedShop"] = seedShop,
                ["valleySeedShop"] = valleyShop,
                ["valleySubmission"] = valleySubmission,
                ["valleyIntro"] = ValleyFarmingPerformance(json, valleyMission, registry, Graph("dlg_f1m10_1"),
                    11, 21, "011dcabe", "dlg_f1m10_1", 3400280000),
                ["valleyConclusion"] = ValleyFarmingPerformance(json, valleyMission, registry, Graph("dlg_f1m10_7"),
                    10, 12, "4d226979", "dlg_f1m10_7", 3400280002, terminal: true),
                ["routes"] = new JArray
                {
                    new JObject
                    {
                        ["missionId"] = valley,
                        ["backpack"] = new JArray(Backpack(valleyMission, valley, 8, 11), valleySeedQuest, valleyOptionalSeedQuest, valleyKit, valleyKitOrPlot),
                        ["arrival"] = valleyCropArrival,
                        ["soil"] = valleySoil,
                        ["dialogues"] = new JArray(valleyReport, valleyPlotTalk, valleyPlotInstructions),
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

            JObject Dialogue(JToken mission, string missionId, string level, int scene, int number, int predecessor, string proxyId, int slot, JObject? combination = null)
            {
                var condition = combination == null ? Condition(mission, missionId, number, predecessor, "CheckTalkOptionFinish")
                    : (JObject)combination["subConditions"]![0]!;
                if ((int?)Value(condition, "_finishId") != -1 ||
                    (string?)Value(condition, "_dialogId") is not { Length: > 0 } name ||
                    (int?)registry[name] is not int dialogId)
                    throw new InvalidDataException($"Invalid farming dialogue for q#{number}.");

                var proxy = proxies[proxyId];
                var placement = proxy?["placement"];
                var variants = proxy?["dialogueVariants"];
                if ((int?)proxy?["npcProxyType"] != 0 || (int?)proxy["proxyNumId"] is not int proxyNum ||
                    (string?)placement?["levelId"] != level || (int?)placement["createState"] != 0 ||
                    (bool?)placement["controlByLevelScript"] != false ||
                    variants is not JArray choices || choices.Count < slot ||
                    (string?)choices[slot - 1]["dialogId"] != name)
                    throw new InvalidDataException($"{proxyId} does not offer the farming dialogue {name}.");

                var finishes = ((JArray)Graph(name)["nodes"]!).Where(node =>
                    (string?)node["$type"] == "Beyond.Gameplay.DialogTreeFinishNode" &&
                    ((int?)node["dialogFinishType"] ?? 0) == 0 && node["finishNum"] == null)
                    .Select(node => (int?)node["finishId"] ?? 0).Distinct().Order().ToArray();
                if (finishes.Length == 0)
                    throw new InvalidDataException($"{name} has no supported authored finish.");

                var result = Objective(missionId, number, combination ?? condition);
                result.Add("sceneId", scene);
                result.Add("dialogId", dialogId);
                result.Add("proxyId", proxyId);
                result.Add("proxyNumId", proxyNum);
                result.Add("slot", slot);
                result.Add("finishes", new JArray(finishes));
                return result;
            }

            bool OpensShop(JObject graph, string groupId) => ((JArray)graph["nodes"]!).Any(row =>
                (string?)row["$type"] == "Beyond.Gameplay.DialogTreeOpenUINode" &&
                row["_actionData"] is JObject action && (int?)action["panelType"] == 6 &&
                (string?)action["param"] is string param && (string?)JObject.Parse(param)["shopGroupId"] == groupId);

            JObject SeedShop(JObject graph, string plant, string seed, string groupId, string goodsId, string conditionId, string? questReward = null)
            {
                if (!OpensShop(graph, groupId))
                    throw new InvalidDataException($"The authored dialogue no longer opens seed shop {groupId}.");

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
                    (string?)goodsConditions[0]["conditionId"] != conditionId)
                    throw new InvalidDataException($"The farming seed listing {goodsId} changed.");

                var shop = Table("ShopTable")[shopId];
                if ((string?)shop?["shopGroupId"] != groupId || shop["shopGoodsIds"] is not JArray ids ||
                    !ids.Values<string>().Contains(goodsId) ||
                    !SingleReward(reward, seed) || (questReward != null && !SingleReward(questReward, plant)))
                    throw new InvalidDataException($"The lesson or shop does not offer the expected {plant} and seed.");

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

            JObject ValleySoilChoice(int quest, int previous, string actionType)
            {
                var choice = Condition(valleyMission, valley, quest, previous, "CombineCondition");
                if ((string?)choice["conditionEvalString"] != "{0} or {1}" ||
                    choice["subConditions"] is not JArray { Count: 2 } branches ||
                    !MainCondition(branches[0], (string?)branches[0]["uniqueId"] ?? "", $"Beyond.Gameplay.{actionType}, Gameplay.Beyond") ||
                    !MainCondition(branches[1], (string?)branches[1]["uniqueId"] ?? "", "Beyond.Gameplay.CheckFacSoilPlacedInPanel, Gameplay.Beyond") ||
                    (string?)Value((JObject)branches[1], "sceneName") != valleyLevel ||
                    (int?)Value((JObject)branches[1], "panelIndex") != (int?)valleySoil["panelIndex"] ||
                    (string?)Value((JObject)branches[1], "buildingId") != (string?)valleySoil["buildingId"] ||
                    (int?)Value((JObject)branches[1], "_compareOperator") != 3 ||
                    (int?)Value((JObject)branches[1], "_progressToCompare") != (int?)valleySoil["count"])
                    throw new InvalidDataException($"The Valley farming alternative q#{quest} no longer uses the authored plot.");
                return choice;
            }

            JObject Alternative(int quest, JObject choice)
            {
                var objective = Objective(valley, quest, choice);
                objective["branches"] = new JArray(((JArray)choice["subConditions"]!).Select(row => row["uniqueId"]!));
                return objective;
            }

            JObject ValleyCropArrival(JObject choice)
            {
                const string areaId = "f1m10_003";
                var arrive = (JObject)choice["subConditions"]![0]!;
                if ((string?)Value(arrive, "_areaId") != areaId || (string?)Value(arrive, "_mapId") != valleyLevel)
                    throw new InvalidDataException("The Valley farm arrival no longer uses the authored plot approach.");
                var area = Data(Path.Combine(gameplay, "MissionAreaTable.json"))["m_areas"]?["34"]?[areaId];
                var shape = area?["shape"];
                if ((string?)area?["missionAreaId"] != areaId || (ulong?)area["subDataParentId"] != 3400280000 ||
                    (bool?)area["activeOnTravelLine"] != false || (int?)shape?["type"] != 1 ||
                    CommVector(shape["eulerAngles"]).Any(angle => angle != 0))
                    throw new InvalidDataException("The Valley farm approach no longer uses its authored axis-aligned box.");
                var half = CommVector(shape["size"]).Select(axis => axis / 2).ToArray();
                if (half.Any(axis => axis <= 0))
                    throw new InvalidDataException("The Valley farm approach contains a nonpositive extent.");
                var result = Objective(valley, 7, choice);
                result["sceneId"] = 34;
                result["center"] = new JArray(CommVector(shape["position"]));
                result["bounds"] = new JObject { ["box"] = new JArray(half) };
                result["previewOnly"] = true;
                return result;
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

        private static JObject StockGoal(JToken mission, string missionId, int quest, int previous, string item, string domain, JObject? combination = null)
        {
            var condition = combination == null ? Condition(mission, missionId, quest, previous, "PlayerHasItem")
                : (JObject)combination["subConditions"]![0]!;
            if ((string?)Value(condition, "_itemId") != item || (int?)Value(condition, "_comparer") != 3 ||
                (int?)Value(condition, "_progressToCompare") != 1)
                throw new InvalidDataException($"Invalid domain stock target for {missionId}_q#{quest}.");
            var result = Objective(missionId, quest, combination ?? condition);
            result.Add("itemId", item);
            result.Add("count", 1);
            result.Add("domainId", domain);
            return result;
        }

        private static void SetValleySeedSeller(JObject shop, JToken proxies, string gameplay, string missionId, string levelId)
        {
            const string story = "weiermolin_map01_001f1m10";
            const string environment = "weiermolin_map01_v0d8d0_003";
            const string npc = "weiermolin_map01";
            var file = Path.Combine(gameplay, "NpcProxyTable.json");
            var placements = Pairs(Data(file)["dataTable"], file).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            Check(story, "dlg_f1m10_3");
            Check(environment, "dlg_f1m10_4");
            var position = CommVector(placements[story]["position"]);
            if (!CommVectorMatches(position, CommVector(placements[environment]["position"])))
                throw new InvalidDataException("The Valley seed seller changes position between dialogue variants.");
            shop.Add("sceneId", 34);
            shop.Add("missionId", missionId);
            shop.Add("sellerProxyId", story);
            shop.Add("sellerSlot", 1);
            shop.Add("sellerEnvironmentProxyId", environment);
            shop.Add("sellerEnvironmentSlot", 1);
            shop.Add("sellerPosition", new JArray(position));
            shop.Add("plantQuestId", "f1m10_q#8");
            shop.Add("sellerQuestId", "f1m10_q#4");
            shop.Add("requiredQuestId", "f1m10_q#13");

            void Check(string proxyId, string dialogue)
            {
                var proxy = proxies[proxyId];
                var placed = placements[proxyId];
                if ((string?)proxy?["npcId"] != npc || (string?)proxy["placement"]?["levelId"] != levelId ||
                    (string?)proxy["dialogueVariants"]?[0]?["dialogId"] != dialogue ||
                    (bool?)placed["overrideInteractRange"] != false || (int?)placed["createState"] != 0 ||
                    (bool?)placed["controlByLevelScript"] != false)
                    throw new InvalidDataException($"The Valley seed seller no longer offers the authored dialogue {dialogue}.");
            }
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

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
        private const string SemyonTalkQuest = "e1m3_q#30";
        private const string SemyonShopGroup = "shop_common_map01_lv001_3";
        private const string SemyonTutorialSword = "wpn_sword_0008";

        internal static JObject ValleySemyon(string tableDir, string jsonDir, string storyDir)
        {
            const string missionId = "e1m3";
            const string levelId = "map01_lv001";
            const string approach = "e1m3_q#29";
            const string storyName = "dlg_e1m3_10";
            const string environmentName = "dlg_map01_lv001_env_10";
            const string before = "xiemiao_map01_e1m3BeforeSaved";
            const string saved = "xiemiao_map01_e1m3Saved";
            var result = new JObject { ["route"] = JValue.CreateNull() };
            var missionPath = Path.Combine(jsonDir, "MissionRuntimeAsset", missionId + ".json");
            if (!File.Exists(missionPath)) return result;

            var mission = Data(missionPath);
            var quests = Pairs(mission["questDic"], missionPath).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var mainPath = (mission["mainPathQuests"] as JArray)?.Values<string>().ToArray() ?? Array.Empty<string>();
            if (!(quests.ContainsKey(SemyonTalkQuest) || quests.ContainsKey(SemyonWeaponQuest) ||
                mainPath.Contains(SemyonTalkQuest) || mainPath.Contains(SemyonWeaponQuest))) return result;

            var start = Array.IndexOf(mainPath, SemyonTalkQuest) - 1;
            if ((string?)mission["missionId"] != missionId || (string?)mission["levelId"] != levelId || (int?)mission["scope"] != 0 ||
                start < 0 || !mainPath.Skip(start).Take(3).SequenceEqual(new[] { approach, SemyonTalkQuest, SemyonWeaponQuest }))
                throw new InvalidDataException("Semyon's Valley main quest sequence changed.");

            var talk = Objective(SemyonTalkQuest, approach, "08dc08c4", "Beyond.Gameplay.CheckTalkOptionFinish, Gameplay.Beyond", before);
            var guide = Objective(SemyonWeaponQuest, SemyonTalkQuest, "156589b5", "Beyond.Gameplay.CheckGuideGroupComplete, Gameplay.Beyond", saved);
            if ((string?)talk["_dialogId"]?["constValue"] != storyName || (int?)talk["_finishId"]?["constValue"] != -1 ||
                (string?)guide["_guideGroupId"]?["constValue"] != SemyonWeaponGuide || (int?)guide["_completeType"]?["constValue"] != 0)
                throw new InvalidDataException("Semyon's Valley objectives no longer use the authored dialogue and weapon guide.");
            var level = Data(Path.Combine(jsonDir, "LevelConfig", levelId + ".json"));
            if ((string?)level["m_id"] != levelId || (int?)level["m_scope"] != 1 || (bool?)level["m_isDimensionLevel"] != false ||
                (int?)level["m_idNum"] != 21)
                throw new InvalidDataException("Semyon's NPC bindings must belong to Valley MAIN scene 21.");

            var config = Path.Combine(jsonDir, "GameplayConfig");
            var placementPath = Path.Combine(config, "NpcProxyTable.json");
            var placements = Pairs(Data(placementPath)["dataTable"], placementPath).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var proxies = NpcProxyDefinitions(config)["proxies"]!;
            var storyProxy = Proxy(before, 792, storyName);
            var savedProxy = Proxy(saved, 1319, "", environmentName);

            var idTable = Path.Combine(config, "DialogIdTable.json");
            var briefs = Pairs(Data(idTable)["dialogBriefInfo"], idTable).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var numbers = DialogIds(idTable);
            var storyId = (int?)numbers["dialogs"]?[storyName];
            var environmentId = (int?)numbers["dialogs"]?[environmentName];
            if (storyId != 86 || environmentId != 2369 || (int?)briefs.GetValueOrDefault(storyName)?["dialogType"] != 2 ||
                (int?)briefs.GetValueOrDefault(environmentName)?["dialogType"] != 1 ||
                (string?)Only(briefs[environmentName]["npcProxyIds"]) != saved)
                throw new InvalidDataException("Semyon's story and shop dialogues no longer match their client registry bindings.");

            var sources = File.ReadLines(Path.Combine(storyDir, EndfieldStoryGraphs.IndexFile))
                .Where(line => line.Contains(storyName, StringComparison.Ordinal) || line.Contains(environmentName, StringComparison.Ordinal))
                .Select(JObject.Parse).ToLookup(row => (string?)row["asset_name"], StringComparer.Ordinal);
            var options = numbers["options"]!;
            var (storyOptions, storyFinish) = SemyonStoryDialogue(Graph(storyName), options);
            var environment = SemyonEnvironmentDialogue(Graph(environmentName), options);

            storyProxy["questId"] = SemyonTalkQuest;
            storyProxy["conditionId"] = talk["uniqueId"]!.DeepClone();
            storyProxy["slot"] = 1;
            storyProxy["dialogId"] = storyId;
            storyProxy["finishId"] = storyFinish;
            storyProxy["options"] = new JArray(storyOptions);
            savedProxy["environmentSlot"] = 2;
            savedProxy["dialogId"] = environmentId;
            foreach (var field in environment.Properties()) savedProxy.Add(field.Name, field.Value.DeepClone());

            var route = new JObject
            {
                ["missionId"] = missionId, ["sceneId"] = (int)level["m_idNum"]!, ["approachQuestId"] = approach,
                ["dialogue"] = storyProxy, ["savedProxy"] = savedProxy,
                ["shop"] = SemyonShop(name => Data(Path.Combine(tableDir, name + ".json"))),
            };
            if (quests.ContainsKey(SemyonFollowUpQuest) || mainPath.Contains(SemyonFollowUpQuest))
            {
                var objective = Objective(SemyonFollowUpQuest, SemyonWeaponQuest, "0caf2611", ServerPlaceholder, saved);
                if (mainPath.Skip(start + 3).FirstOrDefault() != SemyonFollowUpQuest ||
                    (int?)objective["_comparer"]?["constValue"] != 0 || (int?)objective["_progressToCompare"]?["constValue"] != 1)
                    throw new InvalidDataException("Semyon's follow-up no longer follows the weapon guide and its authored server objective.");
                route["followUp"] = SemyonFollowUp(jsonDir, levelId, (int)level["m_idNum"]!, Graph(SemyonFollowUpDialogue), numbers, briefs);
            }
            result["route"] = route;
            return result;

            JToken Objective(string id, string predecessor, string conditionId, string type, string proxy)
            {
                var quest = quests.GetValueOrDefault(id);
                var objective = Only(quest?["objectiveList"]);
                var condition = objective?["condition"];
                var tracking = Only(objective?["trackingInfoList"]);
                if ((string?)quest?["questId"] != id || (bool?)quest["overrideLevelId"] != false || (string?)quest["rewardId"] != "" ||
                    (int?)quest["objectiveConditionNum"] != 1 || (string?)Only(quest["prevQuestIdList"]) != predecessor ||
                    !MainCondition(condition, conditionId, type) || (string?)tracking?["$type"] != "Beyond.Gameplay.NpcProxyTrackingInfo, Gameplay.Beyond" ||
                    (bool?)tracking["useFilterCondition"] != false || (string?)tracking["sceneId"] != levelId || (string?)tracking["npcProxyId"] != proxy)
                    throw new InvalidDataException($"Semyon's {id} objective no longer tracks its authored Valley NPC.");
                return condition!;
            }

            JObject Proxy(string id, int expectedNumber, params string[] expectedDialogues)
            {
                var proxy = proxies[id];
                var placement = placements.GetValueOrDefault(id);
                if ((int?)proxy?["proxyNumId"] != expectedNumber || (string?)proxy["npcId"] != "xiemiao_map01" ||
                    (string?)proxy["mapId"] != "map01" || (int?)proxy["npcProxyType"] != 0 || (string?)placement?["levelId"] != levelId ||
                    (int?)placement["createState"] != 0 || (bool?)placement["controlByLevelScript"] != false ||
                    (bool?)placement["overrideInteractRange"] != false || (int?)placement["interactRangeType"] != 0 ||
                    proxy["dialogueVariants"] is not JArray variants || !variants.Select(row => (string?)row["dialogId"]).SequenceEqual(expectedDialogues) ||
                    variants.Any(row => (string?)row["missionId"] != missionId || (bool?)row["addDialogExOption"] != false))
                    throw new InvalidDataException($"Semyon's {id} placement or dialogue slot order changed.");
                var position = new[] { "x", "y", "z" }.Select(axis => (float?)placement["position"]?[axis] ?? float.NaN).ToArray();
                if (!position.All(float.IsFinite)) throw new InvalidDataException($"Semyon's NPC {id} has an invalid placed position.");
                return new JObject { ["proxyId"] = id, ["proxyNumId"] = expectedNumber, ["position"] = new JArray(position) };
            }

            JObject Graph(string name)
            {
                var source = sources[name].SingleOrDefault() ?? throw new InvalidDataException($"Missing Semyon dialogue {name} in the AnimeStudio manifest.");
                return ReadDialogueGraph(storyDir, source);
            }
        }

        internal static JObject SemyonShop(Func<string, JToken> table)
        {
            const string shopId = "shop_common_map01_lv001_3_1";
            const string currency = "item_domain_tundra_coupon";
            const string unlock = "unlock_map01_lv001_3_condition_1";
            var group = table("ShopGroupTable")[SemyonShopGroup];
            var shop = table("ShopTable")[shopId];
            var items = table("ItemTable");
            var types = table("ItemTypeTable");
            if ((string?)group?["shopGroupId"] != SemyonShopGroup || (int?)group["shopGroupType"] != 0 ||
                (string?)Only(group["shopIds"]) != shopId || (string?)Only(group["unlockConditions"])?["conditionId"] != unlock ||
                (int?)group["randGoodsBaseLimit"] != 0 || (int?)group["randGoodsDailyAddLimit"] != 0 ||
                (string?)shop?["shopId"] != shopId || (string?)shop["shopGroupId"] != SemyonShopGroup || (int?)shop["shopGroupNumber"] != 1 ||
                (int?)shop["shopRefreshType"] != 0 || (int?)shop["shopRefreshCycleType"] != 0 ||
                (bool?)shop["isShowWhenLock"] != false || shop["unlockConditions"] is not JArray { Count: 0 } ||
                shop["shopGoodsIds"] is not JArray { Count: > 0 } stock ||
                (string?)items[currency]?["id"] != currency || (int?)items[currency]?["type"] != 53 || (int?)types["53"]?["storageSpace"] != 1)
                throw new InvalidDataException("Semyon's shop is no longer a fixed local-coupon weapon shop with its authored group condition.");

            var goods = table("ShopGoodsTable");
            var rewards = table("RewardTable");
            var weapons = table("WeaponBasicTable");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var bindings = new JArray();
            foreach (var id in stock.Values<string>())
            {
                var row = id != null ? goods[id] : null;
                var rewardId = (string?)row?["rewardId"];
                var reward = rewardId != null ? rewards[rewardId] : null;
                var item = Only(reward?["itemBundles"]);
                if (id == null || !seen.Add(id) || (string?)row?["goodsId"] != id ||
                    (string?)row["shopId"] != shopId || (string?)row["moneyId"] != currency ||
                    (int?)row["price"] is not int price || price <= 0 || (float?)row["cnDiscount"] is not float discount ||
                    !float.IsFinite(discount) || discount is <= 0 or > 1 || (int?)row["limitCount"] != 1 ||
                    (int?)row["limitCountRefreshType"] != 0 || (bool?)row["isShowWhenLock"] != false ||
                    row["unlockConditions"] is not JArray { Count: 0 } ||
                    (string?)row["weaponGachaPoolId"] != "" || (string?)row["relatedWeaponGachPoolId"] != "" ||
                    rewardId == null || (string?)reward?["rewardId"] != rewardId || reward["probItemBundles"] is not JArray { Count: 0 } ||
                    (string?)item?["id"] is not { Length: > 0 } itemId || (int?)item["count"] != 1 ||
                    (string?)weapons[itemId]?["weaponId"] != itemId || (string?)items[itemId]?["id"] != itemId || (int?)items[itemId]?["type"] != 5)
                    throw new InvalidDataException($"Semyon's shop good {id} no longer matches its authored fixed price, stock or weapon reward.");

                bindings.Add(new JObject { ["goodsId"] = id, ["currencyId"] = currency, ["price"] = price,
                    ["cnDiscount"] = discount, ["limitCount"] = (int)row["limitCount"]!, ["limitRefreshType"] = (int)row["limitCountRefreshType"]!,
                    ["rewardId"] = rewardId, ["itemId"] = itemId, ["count"] = (int)item["count"]! });
            }
            if (!bindings.Any(row => (string?)row["itemId"] == SemyonTutorialSword))
                throw new InvalidDataException("Semyon's shop no longer contains the weapon used by its tutorial.");

            return new JObject { ["groupId"] = SemyonShopGroup, ["shopId"] = shopId, ["unlockConditionId"] = unlock, ["goods"] = bindings };
        }
    }
}

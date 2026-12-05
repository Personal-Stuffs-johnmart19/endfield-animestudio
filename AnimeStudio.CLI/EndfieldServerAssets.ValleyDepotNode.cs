#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject ValleyDepotNode(string tables, string json, string story)
        {
            const string levelId = "map01_lv005";
            const string chapter = "domain_1";
            const string depotId = "domain_1_lv005_depot_1";
            const string unlockMission = "f1m24";
            const string upgradeMission = "f1m24d1";
            const string prerequisite = "f1m24_q#2";
            const int scene = 34;
            const ulong actorId = 3400080569;
            var depotPath = Path.Combine(tables, "DomainDepotTable.json");
            if (!File.Exists(depotPath))
                return new JObject { ["node"] = null };
            var depot = Read(depotPath)[depotId];
            if (depot == null)
                return new JObject { ["node"] = null };

            var level = Data(Path.Combine(json, "LevelConfig", levelId + ".json"));
            var layer = Data(Path.Combine(json, "LevelData", levelId, levelId + "_lv_data_sub_fac.json"));
            var actor = layer["interactives"]?.SingleOrDefault(row => (ulong?)row["levelLogicId"] == actorId);
            var domain = Read(Path.Combine(tables, "DomainDataTable.json"))[chapter];
            var currency = (string?)domain?["domainGoldItemId"];
            Require((string?)depot["domainDepotId"] == depotId && (string?)depot["domainId"] == chapter &&
                (string?)depot["refLevelId"] == levelId && (int?)depot["levelObjId"] == 80569, "node registration");
            Require((string?)depot["unlockQuestId"] == prerequisite && (int?)depot["quickTransferStartLevel"] == 3,
                "unlock prerequisite");
            Require((string?)level["m_id"] == levelId && (int?)level["m_idNum"] == scene &&
                (int?)level["m_scope"] == 1 && (bool?)level["m_isDimensionLevel"] == false, "scene");
            Require((int?)layer["levelIdNum"] == scene && (string?)actor?["entityDataIdKey"] == "int_system_domain_depot" &&
                (int?)actor?["entityType"] == 32 && (bool?)actor?["isClientOnly"] == false, "actor");
            Require(currency == "item_domain_tundra_coupon", "currency");

            var levels = Read(Path.Combine(tables, "DomainDepotLevelTable.json"))[depotId]?["levelList"];
            var unlock = Objective(unlockMission, "f1m24_q#3", prerequisite, "7e92ea22", 3, 1, "80569");
            var upgrade = Objective(upgradeMission, "f1m24d1_q#1", null, "9d93f70f", 3, 2, "80569");
            var storyLayer = Data(Path.Combine(json, "LevelData", levelId, levelId + "_lv_data_sub_f1m24.json"));
            var config = Path.Combine(json, "GameplayConfig");
            var dialogs = DialogIds(Path.Combine(config, "DialogIdTable.json"));
            var teleports = Data(Path.Combine(config, "LevelScriptTeleportValidationDataTable.json"))["teleportValidationDatas"];
            var storyIndex = File.ReadLines(Path.Combine(story, EndfieldStoryGraphs.IndexFile))
                .Where(line => !string.IsNullOrWhiteSpace(line)).Select(JObject.Parse)
                .ToLookup(line => (string?)line["asset_name"], StringComparer.Ordinal);
            return new JObject
            {
                ["node"] = new JObject
                {
                    ["id"] = depotId, ["chapter"] = chapter, ["currency"] = currency, ["scene"] = scene,
                    ["actorId"] = actorId, ["actorPosition"] = new JArray(Position(actor?["position"])),
                    ["prerequisite"] = prerequisite, ["unlock"] = unlock, ["upgrade"] = upgrade,
                    ["levels"] = new JArray(Tier("1", 4500, 3000), Tier("2", 40000, 6000)),
                    ["talks"] = new JArray(
                        Talk(unlockMission, "f1m24_q#4", "f1m24_q#3", "3f272730", "bangni_map01_001",
                            3400390001, "06742410", "dlg_f1m24_2", "5ff89535", "ca889d48", "b6496712",
                            new[] { new[] { "option_dlg_f1m24_2_1_001", "option_dlg_f1m24_2_1_002" }, new[] { "option_dlg_f1m24_2_2_001" } }),
                        Talk(upgradeMission, "f1m24d1_q#2", "f1m24d1_q#1", "d66b8551", "bangni_map01_002",
                            3400390002, "b80f5b0a", "dlg_f1m24d1_1", "08a7a535", "3d0b78db", "fc9c94ca",
                            new[] { new[] { "option_dlg_f1m24d1_1_1_001" } })),
                },
            };

            JObject Tier(string id, int cost, int extraCapacity)
            {
                var row = levels?[id];
                Require((int?)row?["level"] == int.Parse(id, System.Globalization.CultureInfo.InvariantCulture) &&
                    (int?)row?["costDomainMoney"] == cost && (int?)row?["extraDepotLimit"] == extraCapacity &&
                    (string?)row?["timeId"] == "" && (bool?)row?["isFinalMaxLevel"] == false, "Operations Level " + id);
                return new JObject { ["level"] = row!["level"], ["cost"] = row["costDomainMoney"], ["extraCapacity"] = row["extraDepotLimit"] };
            }

            JObject Objective(string missionId, string questId, string? previous, string conditionId, int comparer, int target, string trackingId)
            {
                var path = Path.Combine(json, "MissionRuntimeAsset", missionId + ".json");
                var mission = Data(path);
                var quest = Pairs(mission["questDic"], path).Single(pair => pair.Key == questId).Value;
                var objective = Only(quest["objectiveList"]);
                var condition = objective?["condition"];
                var tracked = Only(objective?["trackingInfoList"]);
                Require((string?)mission["missionId"] == missionId && (string?)mission["levelId"] == levelId &&
                    (string?)quest["questId"] == questId && (int?)quest["objectiveConditionNum"] == 1, questId);
                Require((string?)quest["rewardId"] == "" && (bool?)quest["overrideLevelId"] == false &&
                    quest["prevQuestIdList"] is JArray predecessors &&
                    predecessors.Values<string>().SequenceEqual(previous == null ? Array.Empty<string>() : new[] { previous }), questId);
                Require(MainCondition(condition, conditionId, ServerPlaceholder) &&
                    (int?)condition?["_comparer"]?["constValue"] == comparer &&
                    (int?)condition?["_progressToCompare"]?["constValue"] == target, questId);
                Require((string?)tracked?["sceneId"] == levelId &&
                    ((string?)tracked?["npcProxyId"] ?? (string?)tracked?["entityLogicId"]) == trackingId, questId);
                return new JObject { ["mission"] = missionId, ["quest"] = questId, ["condition"] = conditionId, ["target"] = target };
            }

            JObject Talk(string missionId, string questId, string previous, string conditionId, string proxy,
                ulong scriptId, string actionId, string dialog, string receiptId, string taskId, string headerId, string[][] choices)
            {
                var objective = Objective(missionId, questId, previous, conditionId, 0, 1, proxy);
                var scriptBrief = (storyLayer["levelScriptBriefDataDict"] as JArray)?.Single(row => (ulong?)row[0] == scriptId)[1];
                Require((ulong?)scriptBrief?["scriptId"] == scriptId && (int?)scriptBrief?["levelScriptType"] == 1, "Bonnie script layer");
                var script = Data(Path.Combine(json, "LevelScriptData", levelId, FormattableString.Invariant($"{scriptId}.json")));
                var actions = script["actionMap"]?["dataMap"];
                var action = Only(actions?["actionList"]);
                var header = Only(actions?["headerList"]);
                var trigger = Only(script["triggerVolumes"])?[1];
                var shape = Only(trigger?["shapeList"]);
                var activate = Only(script["activeShapeList"]);
                var task = (script["taskMap"] as JArray)?.Single(row => (string?)row[0] == taskId)[1];
                var receipt = Only(task?["conditionDict"])?[1]?["condition"];
                var teleportId = $"TpForLs_{scriptId}_{actionId}";
                var teleport = Pairs(teleports, "TeleportValidationDataTable").Single(row => row.Key == teleportId).Value;
                Require((ulong?)script["scriptId"] == scriptId && (int?)script["startType"] == 1 && (int?)script["endType"] == 1, dialog);
                Require((string?)header?["$type"] == "Beyond_Gameplay_Actions_ScriptEvent_OnLeaderEnterTriggerVolume" &&
                    (string?)header?["_uid"] == headerId && (bool?)header?["_validate"]?["constValue"] == true &&
                    (int?)header?["_validate"]?["paramSource"] == 0 &&
                    (int?)header?["_triggerSlotIdFilter"]?["constValue"] == 80001 &&
                    (int?)header?["_triggerSlotIdFilter"]?["paramSource"] == 0 && (int?)header?["_nextID"] == 5, dialog);
                Require((string?)action?["$type"] == "Beyond_Gameplay_Actions_StartDialogAndTeleportAction" &&
                    (string?)action?["_uid"] == actionId && (int?)action?["_ID"] == 5 && (int?)action?["_nextID"] == -1, dialog);
                Require((string?)action?["_dialogId"]?["constValue"] == dialog && (int?)action?["levelIdStr"]?["paramSource"] == 1000 &&
                    (int?)action?["teleportUIType"]?["constValue"] == 2 && (string?)action?["teleportId"]?["constValue"] == teleportId, dialog);
                Require((int?)trigger?["slotId"] == 80001 && (int?)trigger?["triggerCountLimit"] == 1 &&
                    (int?)shape?["shapeType"] == 2 && (float?)shape?["radius"] == 20 &&
                    (int?)activate?["type"] == 2 && (float?)activate?["radius"] == 70, dialog);
                Require((string?)receipt?["$type"] == "Beyond_Gameplay_CheckTalkOptionFinish" &&
                    (string?)receipt?["uniqueId"] == receiptId && (string?)receipt?["_dialogId"]?["constValue"] == dialog &&
                    (int?)receipt?["_finishId"]?["constValue"] == -1, dialog);
                Require((string?)teleport["sceneId"] == levelId && (int?)teleport["teleportReason"] == 1002, dialog);
                var landing = Position(action!["position"]?["constValue"]);
                var rotation = Position(action["rotationEuler"]?["constValue"]);
                Require(landing.SequenceEqual(Position(teleport["position"])) && rotation.SequenceEqual(Position(teleport["rotationEuler"])),
                    "Bonnie teleport validation");

                var graph = ReadDialogueGraph(story, storyIndex[dialog].Single());
                var nodes = (JArray)graph["nodes"]!;
                var graphChoices = nodes.Where(node => (string?)node["$type"] == "Beyond.Gameplay.DialogTreeOptionNode")
                    .Select(node => ((JArray)node["_normalOptions"]!).Select(option => (string?)option["_optionId"]).ToArray()).ToArray();
                var finishes = nodes.Where(node => (string?)node["$type"] == "Beyond.Gameplay.DialogTreeFinishNode").ToArray();
                Require((int?)graph["derivedData"]?["_dialogType"] == 2 &&
                    graphChoices.Length == choices.Length && graphChoices.Zip(choices).All(pair => pair.First.SequenceEqual(pair.Second)) &&
                    finishes.Length == 1 && finishes[0]["finishNum"] == null && ((int?)finishes[0]["dialogFinishType"] ?? 0) == 0 &&
                    ((int?)finishes[0]["finishId"] ?? 0) == 0, "Bonnie dialogue path");

                var wireChoices = new JArray();
                foreach (var group in choices)
                {
                    var wireGroup = new JArray();
                    foreach (var option in group)
                        wireGroup.Add((int)dialogs["options"]![option]!);
                    wireChoices.Add(wireGroup);
                }
                return new JObject
                {
                    ["objective"] = objective, ["previous"] = previous, ["scriptId"] = scriptId, ["triggerSlot"] = 80001,
                    ["center"] = new JArray(Position(shape?["position"])), ["radius"] = shape!["radius"],
                    ["activeCenter"] = new JArray(Position(activate?["offset"])), ["activeRadius"] = activate!["radius"],
                    ["teleportId"] = teleportId,
                    ["landing"] = new JArray(landing), ["rotation"] = new JArray(rotation), ["task"] = taskId,
                    ["receipt"] = receiptId, ["dialog"] = dialogs["dialogs"]?[dialog], ["finish"] = 0,
                    ["choices"] = wireChoices,
                };
            }

            static float[] Position(JToken? vector) =>
                new[] { "x", "y", "z" }.Select(axis => (float?)vector?[axis] ?? 0f).ToArray();

            static void Require(bool valid, string name)
            {
                if (!valid) throw new InvalidDataException($"Valley Depot Node authored {name} changed.");
            }
        }
    }
}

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
        private const string BridgeMission = "e1m4";
        private const string BridgeLevel = "map01_lv001";
        private const int BridgeScene = 21;
        private const string BridgeWaveQuest = "e1m4_q#13";
        private const string BridgeApproachQuest = "e1m4_q#1";
        private const string BridgeEncounterQuest = "e1m4_q#3";
        private const string BridgeAftermathQuest = "e1m4_q#12";
        private const string BridgeApproachCondition = "2e155b33";
        private const string BridgeEncounterCondition = "86ac289e";
        private const string BridgeEncounterTask = "afe72c83";
        private const string BridgeKilledCondition = "7528bd5f";
        private const ulong BridgeEncounterScript = 2100170005;
        private const int BridgeApproachSlot = 80001;
        private const int BridgeEncounterSlot = 80002;
        private const int BridgeEnemyGroup = 170002;
        private static readonly (int Slot, string Template, int Level)[] BridgeEnemies =
        [
            (30021, "eny_0018_lbtough", 14),
            (30028, "eny_0033_lbhunt", 12),
            (30029, "eny_0033_lbhunt", 12),
        ];

        internal static JObject ValleyBridgeEncounter(string jsonDir)
        {
            var result = new JObject { ["route"] = JValue.CreateNull() };
            var missionPath = Path.Combine(jsonDir, "MissionRuntimeAsset", BridgeMission + ".json");
            if (!File.Exists(missionPath)) return result;

            var mission = Data(missionPath);
            var quests = Pairs(mission["questDic"], missionPath).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var path = (mission["mainPathQuests"] as JArray)?.Values<string>().ToArray() ?? Array.Empty<string>();
            if (!quests.ContainsKey(BridgeApproachQuest) && !path.Contains(BridgeApproachQuest) &&
                !quests.ContainsKey(BridgeEncounterQuest) && !path.Contains(BridgeEncounterQuest)) return result;

            if ((string?)mission["missionId"] != BridgeMission || (string?)mission["levelId"] != BridgeLevel || (int?)mission["scope"] != 0 ||
                !path.Take(4).SequenceEqual(new[] { BridgeApproachQuest, BridgeEncounterQuest, BridgeAftermathQuest, BridgeWaveQuest }) ||
                !BridgeChainQuest(quests.GetValueOrDefault(BridgeApproachQuest), BridgeApproachQuest, null, 1) ||
                !BridgeChainQuest(quests.GetValueOrDefault(BridgeEncounterQuest), BridgeEncounterQuest, BridgeApproachQuest, 1) ||
                !BridgeChainQuest(quests.GetValueOrDefault(BridgeAftermathQuest), BridgeAftermathQuest, BridgeEncounterQuest, 0) ||
                !BridgeChainQuest(quests.GetValueOrDefault(BridgeWaveQuest), BridgeWaveQuest, BridgeAftermathQuest, 1) ||
                !Objective(BridgeApproachQuest, BridgeApproachCondition, 1) || !Objective(BridgeEncounterQuest, BridgeEncounterCondition, BridgeEnemies.Length))
                throw new InvalidDataException("The Valley bridge no longer starts with the authored MAIN approach, encounter and separate aftermath.");

            var script = LoadBridgeStoryScript(jsonDir, out var layer, out var brief);
            var active = Only(script["activeShapeList"]);
            if ((int?)active?["type"] != 2 ||
                (float?)active["radius"] is not float radius || !float.IsFinite(radius) || radius <= 0f)
                throw new InvalidDataException("The Valley bridge script no longer has its authored manual start and activation sphere.");

            ValidateBridgeHeaders(script);
            var approach = Trigger(BridgeApproachQuest, BridgeApproachCondition, BridgeApproachSlot);
            var encounter = Trigger(BridgeEncounterQuest, BridgeEncounterCondition, BridgeEncounterSlot);
            var registry = Data(Path.Combine(jsonDir, "GameplayConfig", "WorldEntityRegistry.json"));
            encounter["predecessor"] = BridgeApproachQuest;
            encounter["groupId"] = BridgeEnemyGroup;
            encounter["taskId"] = BridgeEncounterTask;
            encounter["killedConditionId"] = BridgeKilledCondition;
            encounter["killedPropertyId"] = BridgeKilledProperty(script, brief);
            encounter["enemies"] = BridgeEncounterActors(script, layer, registry);
            result["route"] = new JObject
            {
                ["missionId"] = BridgeMission, ["sceneId"] = BridgeScene, ["scriptId"] = BridgeEncounterScript,
                ["activationCenter"] = new JArray(CommVector(active["offset"])), ["activationRadius"] = radius,
                ["aftermathQuestId"] = BridgeAftermathQuest, ["approach"] = approach, ["encounter"] = encounter,
            };
            return result;

            bool Objective(string id, string conditionId, int value)
            {
                var objective = Only(quests[id]["objectiveList"]);
                var condition = objective?["condition"];
                var tracking = Only(objective?["trackingInfoList"]);
                return MainCondition(condition, conditionId, ServerPlaceholder) && (int?)condition?["_comparer"]?["constValue"] == 3 &&
                    (int?)condition?["_progressToCompare"]?["constValue"] == value &&
                    (string?)tracking?["$type"] == "Beyond.Gameplay.PosTrackingInfo, Gameplay.Beyond" &&
                    (string?)tracking?["sceneId"] == BridgeLevel && (bool?)tracking?["useFilterCondition"] == false;
            }

            JObject Trigger(string questId, string conditionId, int slot)
            {
                var (center, yaw, bounds) = BppcLeaderGeometry(script, slot, expectedShape: 1);
                return new JObject { ["questId"] = questId, ["conditionId"] = conditionId, ["slot"] = slot,
                    ["center"] = new JArray(center), ["yaw"] = yaw, ["half"] = bounds["box"]!.DeepClone() };
            }
        }

        private static JToken LoadBridgeStoryScript(string jsonDir, out JToken layer, out JToken brief)
        {
            var scene = Data(Path.Combine(jsonDir, "LevelConfig", BridgeLevel + ".json"));
            layer = Data(Path.Combine(jsonDir, "LevelData", BridgeLevel, BridgeLevel + "_lv_data_sub_e1m4.json"));
            var rowBrief = (layer["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(row =>
                row is JArray { Count: 2 } && (ulong?)row[0] == BridgeEncounterScript)?[1];
            if ((string?)scene["m_id"] != BridgeLevel || (int?)scene["m_scope"] != 1 || (int?)scene["m_idNum"] != BridgeScene ||
                (bool?)scene["m_isDimensionLevel"] != false || (string?)layer["sceneId"] != BridgeLevel || (int?)layer["levelIdNum"] != BridgeScene ||
                (ulong?)rowBrief?["scriptId"] != BridgeEncounterScript || (int?)rowBrief["levelScriptType"] != 1 ||
                (int?)rowBrief["maxStage"] != 4 || (long?)rowBrief["dataPath"]?["hash"] != 4289482415141405078L)
                throw new InvalidDataException("The Valley bridge script is no longer bound to the MAIN mission layer.");

            brief = rowBrief;
            var script = Data(Path.Combine(jsonDir, "LevelScriptData", BridgeLevel, FormattableString.Invariant($"{BridgeEncounterScript}.json")));
            if ((ulong?)script["scriptId"] != BridgeEncounterScript || (int?)script["startType"] != 1)
                throw new InvalidDataException("The Valley bridge is no longer bound to its authored manual script.");
            return script;
        }

        private static bool BridgeChainQuest(JToken? quest, string id, string? previous, int objectives) =>
            (string?)quest?["questId"] == id && (int?)quest["questType"] == 0 && (bool?)quest["overrideLevelId"] == false &&
            (string?)quest["rewardId"] == "" && (int?)quest["objectiveConditionNum"] == objectives &&
            quest["objectiveList"] is JArray entries && entries.Count == objectives &&
            quest["prevQuestIdList"] is JArray requires && (previous == null ? requires.Count == 0 : (string?)Only(requires) == previous);

        private static void ValidateBridgeHeaders(JToken script)
        {
            var map = script["actionMap"]?["dataMap"];
            var headers = (map?["headerList"] as JArray)?.ToDictionary(node => (int)node["_ID"]!);
            var actions = (map?["actionList"] as JArray)?.ToDictionary(node => (int)node["_ID"]!);
            var switchStage = actions?.GetValueOrDefault(19);
            bool Main(JToken? node, string name, bool current, int next) =>
                (string?)node?["$type"] == "Beyond_Gameplay_Actions_" + name && (int?)node["_nextID"] == next &&
                (int?)node["scopeMask"] == 1 && (bool?)node["useCurrentScope"] == current && (bool?)node["useGraphScope"] == true;
            bool Header(int id, int slot, string uid, int next)
            {
                var node = headers?.GetValueOrDefault(id);
                return Main(node, "ScriptEvent_OnLeaderEnterTriggerVolume", false, next) && (string?)node?["_uid"] == uid &&
                    (int?)node["_triggerActiveDuring"] == 0 && (int?)node["_triggerTarget"] == 0 && (bool?)node["_filterMode"] == true &&
                    (bool?)BppcScriptConstant(node, "_validate") == true && (int?)BppcScriptConstant(node, "_triggerSlotIdFilter") == slot;
            }
            if (!Header(18, BridgeApproachSlot, "d404c74e", 19) || !Main(switchStage, "SwitchInt", false, -1) ||
                switchStage?["_caseValueList"] is not JArray stages || !stages.Values<int>().SequenceEqual(new[] { 2, 3 }) ||
                !Header(51, BridgeEncounterSlot, "0079aae0", 52) ||
                !Main(actions?.GetValueOrDefault(52), "CheckBoolIfFalse", true, 53) ||
                !Main(actions?.GetValueOrDefault(53), "CheckBoolIfFalse", true, 54) ||
                !Main(actions?.GetValueOrDefault(54), "Play3DRadio", true, 55) ||
                !Main(actions?.GetValueOrDefault(55), "SetBool", true, 56))
                throw new InvalidDataException("The Valley bridge no longer binds the approach and fixed battle to the two authored leader headers.");
            for (var i = 0; i < BridgeEnemies.Length; i++)
            {
                var action = actions?.GetValueOrDefault(56 + i);
                if (!Main(action, "SetEnemyAIMode", true, i == BridgeEnemies.Length - 1 ? -1 : 57 + i) ||
                    (int?)BppcScriptConstant(action, "_mode") != 4 ||
                    !BridgePointer(BppcScriptConstant(action, "_target"), 0, BridgeEnemies[i].Slot))
                    throw new InvalidDataException("The Valley bridge fixed battle action no longer arms the three authored enemies.");
            }
        }

        private static int BridgeKilledProperty(JToken script, JToken brief)
        {
            var task = (script["taskMap"] as JArray)?.SingleOrDefault(row => (string?)row[0] == BridgeEncounterTask)?[1];
            var conditions = Pairs(task?["conditionDict"], BridgeEncounterTask).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var row = conditions.GetValueOrDefault(BridgeKilledCondition);
            var killed = row?["condition"];
            var pointers = BppcScriptConstant(killed, "_enemyIds") as JArray;
            var property = "lt:p:" + BridgeEncounterTask + ":" + BridgeKilledCondition;
            var maxProperty = "lt:mp:" + BridgeEncounterTask + ":" + BridgeKilledCondition;
            var ids = (brief["propertyIdToKeyMap"] as JArray)?.ToDictionary(pair => (string)pair[1]!, pair => (int)pair[0]!, StringComparer.Ordinal);
            // Only the fixed-enemy leaf belongs here. The parent task also checks a separate spawner.
            if ((int?)task?["taskType"] != 0 || (bool?)task["needManualCheck"] != false || (bool?)row?["isMainObjective"] != false ||
                !MainCondition(killed, BridgeKilledCondition, "Beyond_Gameplay_CheckMonsterKilled") ||
                (int?)killed?["_sceneId"]?["paramSource"] != 1000 || (bool?)killed?["needKillAll"] != true ||
                (int?)BppcScriptConstant(killed, "_comparer") != 0 || (int?)BppcScriptConstant(killed, "_targetValue") != 4 ||
                pointers?.Count != BridgeEnemies.Length || !BridgeEnemies.Select((enemy, i) => BridgePointer(pointers[i], 0, enemy.Slot)).All(match => match) ||
                ids?.GetValueOrDefault(property) != 9 || ids.GetValueOrDefault(maxProperty) != 1034 ||
                !BitProperty(brief["properties"], property, 3, 0) || !BitProperty(brief["properties"], maxProperty, 3, BridgeEnemies.Length))
                throw new InvalidDataException("The Valley bridge fixed-enemy task leaf or the three-kill progress property changed.");
            return ids[property];
        }

        internal static JArray BridgeEncounterActors(JToken script, JToken layer, JToken registry)
        {
            var group = (layer["enemyGroup"] as JArray)?.SingleOrDefault(row => (int?)row["groupId"] == BridgeEnemyGroup);
            var slots = group?["slot"] as JArray;
            if (slots?.Count != BridgeEnemies.Length || !BridgeEnemies.Select((enemy, i) => BridgePointer(slots[i]["entityPtr"], BridgeEncounterScript, enemy.Slot)).All(match => match) ||
                script["enemies"] is not JArray enemies || registry["m_scriptEntityIdList"] is not JArray keys ||
                registry["m_scriptEntityBriefInfo"] is not JArray briefs || keys.Count != briefs.Count)
                throw new InvalidDataException("The Valley bridge fixed enemies are no longer in the authored level group and aligned world registry.");

            var registryBySlot = keys.Select((key, i) => (Key: key, Brief: briefs[i]))
                .Where(row => (ulong?)row.Key["scriptIdGlobal"] == BridgeEncounterScript)
                .ToDictionary(row => (int)row.Key["slotId"]!, row => row.Brief);
            var result = new JArray();
            foreach (var (slot, template, level) in BridgeEnemies)
            {
                var enemy = enemies.SingleOrDefault(pair => pair is JArray { Count: 2 } && (int?)pair[0] == slot)?[1];
                if ((ulong?)enemy?["belongLevelScriptId"] != BridgeEncounterScript || (ulong?)enemy["levelLogicId"] != 0 ||
                    (int?)enemy["enemyGroupId"] != BridgeEnemyGroup || (int?)enemy["entityType"] != 16 || (int?)enemy["createState"] != 1 ||
                    (int?)enemy["level"] != level || (bool?)enemy["respawnable"] != false || (string?)enemy["entityDataIdKey"] != template ||
                    !registryBySlot.TryGetValue(slot, out var brief) || (int?)brief["entityType"] != 16 || (string?)brief["detailId"] != template)
                    throw new InvalidDataException($"Valley bridge enemy {slot} no longer matches its authored script and registry.");
                var position = CommVector(enemy["position"]);
                var rotation = CommVector(enemy["rotation"]);
                if (!CommVectorMatches(position, CommVector(brief["position"])) || !CommVectorMatches(rotation, CommVector(brief["rotation"])))
                    throw new InvalidDataException($"Valley bridge enemy {slot} has different transforms in the script and registry.");
                result.Add(new JObject { ["slotId"] = slot, ["templateId"] = template, ["entityType"] = 16, ["createState"] = 1,
                    ["level"] = level, ["position"] = new JArray(position), ["rotation"] = new JArray(rotation) });
            }
            return result;
        }

        private static bool BridgePointer(JToken? pointer, ulong scriptId, int slot) =>
            (bool?)pointer?["useSlotId"] == true && (ulong?)pointer?["logicId"] == scriptId && (int?)pointer?["slotId"] == slot;
    }
}

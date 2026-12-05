#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject ValleyCombo(string json)
        {
            const string level = "map01_lv001", quest = "e1m1_q#61", previous = "e1m1_q#31", goal = "4c45c893";
            const string enemy = "eny_0064_agrange2_001", task = "6794e12b", taskGoal = "c7ffdefc";
            const string entryEvent = "#6706d62d", comboEvent = "#66934737", cameraReset = "#318b0421";
            const ulong scriptId = 2100020058, actorId = 2100021215, entrySlot = 80001;
            const int scene = 21;
            var story = Data(Path.Combine(json, "MissionRuntimeAsset", "e1m1.json"));
            var row = story["questDic"]?[quest];
            var objective = Only(row?["objectiveList"]);
            var condition = objective?["condition"];
            if ((string?)story["levelId"] != level || (int?)story["scope"] != 0 ||
                (string?)row?["rewardId"] != "" || (string?)Only(row?["prevQuestIdList"]) != previous ||
                (int?)row?["objectiveConditionNum"] != 1 || !MainCondition(condition, goal, ServerPlaceholder) ||
                (int?)condition?["_comparer"]?["constValue"] != 0 || (int?)condition?["_progressToCompare"]?["constValue"] != 1)
                throw Changed("quest owner and arrival prerequisite");

            var layer = Data(Path.Combine(json, "LevelData", level, level + "_lv_data_sub_02.json"));
            var brief = (layer["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(pair => (ulong?)pair[0] == scriptId)?[1];
            var actor = (layer["enemies"] as JArray)?.SingleOrDefault(entry => (ulong?)entry["levelLogicId"] == actorId);
            var walls = (layer["airWalls"] as JArray)?.Where(entry => (ulong?)entry["scriptId"] == scriptId).ToArray();
            var script = Data(Path.Combine(json, "LevelScriptData", level, scriptId + ".json"));
            var enter = Only(script["triggerVolumes"]);
            var volume = enter?[1];
            var shape = Only(volume?["shapeList"]);
            var active = Only(script["activeShapeList"]);
            if ((int?)layer["levelIdNum"] != scene || (int?)brief?["levelScriptType"] != 1 || (int?)brief?["maxStage"] != 4 ||
                (ulong?)Only(brief?["refWorldEntityIdList"]) != actorId || (string?)actor?["entityDataIdKey"] != enemy ||
                (int?)actor?["entityType"] != 16 || (int?)actor?["level"] != 1 || (int?)actor?["createState"] != 1 ||
                (ulong?)actor?["belongLevelScriptId"] != 0 || (bool?)actor?["respawnable"] != false ||
                walls is not { Length: 2 } || !walls.Select(w => (int?)w["slotId"]).OrderBy(x => x).SequenceEqual(new int?[] { 80002, 80003 }) ||
                walls.Any(w => (bool?)w["defaultOn"] != false) || (ulong?)script["scriptId"] != scriptId ||
                (int?)script["startType"] != 1 || (int?)active?["type"] != 2 || (ulong?)enter?[0] != entrySlot ||
                (int?)volume?["triggerCountLimit"] != 1 || (bool?)volume?["waitSrvRes"] != false ||
                (bool?)volume?["triggerOnPole"] != false || (int?)shape?["shapeType"] != 2)
                throw Changed("mounted actor, startup volume or walls");

            var taskRow = Only(script["taskMap"]);
            var taskObjective = Only(taskRow?[1]?["conditionDict"]);
            var kill = taskObjective?[1]?["condition"];
            var target = Only(BppcScriptConstant(kill, "_enemyIds"));
            if ((string?)taskRow?[0] != task || (bool?)taskRow?[1]?["needManualCheck"] != false ||
                (string?)taskObjective?[0] != taskGoal || (bool?)taskObjective?[1]?["isMainObjective"] != true ||
                (string?)kill?["$type"] != "Beyond_Gameplay_CheckMonsterKilled" || (bool?)kill?["needKillAll"] != true ||
                !IsActor(target) || (ulong?)BppcScriptConstant(Node("headerList", 0, "ScriptEvent_OnLeaderEnterTriggerVolume", 1), "_triggerSlotIdFilter") != entrySlot ||
                (string?)BppcScriptConstant(Node("headerList", 12, "LevelEvent_OnGuideGroupComplete", 13), "_guideIdFilter") != "guide_battle_team_combo" ||
                !Call(5, entryEvent) || !Call(17, comboEvent) || !Call(114, cameraReset))
                throw Changed("entry, combo callback or exact task enemy");

            CheckStage(123, 124, 2);
            CheckStage(86, 40, 3);
            CheckStage(120, 36, 4);
            if ((string?)BppcScriptConstant(Node("actionList", 125, "FinishBuffUsingId", 126), "_buffId") != "buff_prolog_enemy_high_dmg_reduction" ||
                !IsActor(BppcScriptConstant(Node("actionList", 126, "FinishBuffUsingId", -1), "_targetEntity")) ||
                (string?)BppcScriptConstant(Node("actionList", 126, "FinishBuffUsingId", -1), "_buffId") != "buff_common_undeadable" ||
                (int?)BppcScriptConstant(Node("actionList", 40, "SetCharSkillButtonActive", 41), "_disabledSkills") != 0 ||
                (bool?)BppcScriptConstant(Node("actionList", 36, "AirWallEnable", 37), "_enable") != false ||
                (bool?)BppcScriptConstant(Node("actionList", 37, "AirWallEnable", 38), "_enable") != false)
                throw Changed("combo protection release and final wall teardown");

            var radius = (float?)shape?["radius"] ?? 0;
            var activeRadius = (float?)active?["radius"] ?? 0;
            if (!(radius > 0 && float.IsFinite(radius) && activeRadius > radius && float.IsFinite(activeRadius)))
                throw Changed("activation and entry radii");
            return new JObject
            {
                ["sceneId"] = scene, ["scriptId"] = scriptId, ["slot"] = entrySlot, ["actorId"] = actorId, ["enemy"] = enemy,
                ["questId"] = quest, ["previousQuestId"] = previous, ["conditionId"] = goal,
                ["taskId"] = task, ["taskCondition"] = taskGoal, ["progressProperty"] = Property($"lt:p:{task}:{taskGoal}"),
                ["spawnedProperty"] = Property("enemyspawned"), ["releasedProperty"] = Property("SkillReleased"),
                ["entryEvent"] = entryEvent, ["comboEvent"] = comboEvent,
                ["center"] = new JArray(CommVector(shape?["position"])), ["radius"] = radius,
                ["activeCenter"] = new JArray(CommVector(active?["offset"])), ["activeRadius"] = activeRadius,
            };

            bool IsActor(JToken? ptr) => (ulong?)ptr?["logicId"] == actorId && (bool?)ptr?["useSlotId"] == false;
            Exception Changed(string what) => new InvalidDataException($"The Valley combo contract changed: {what}.");
            int Property(string name)
            {
                var value = (brief?["propertyIdToKeyMap"] as JArray)?.SingleOrDefault(item => (string?)item[1] == name);
                if ((int?)value?[0] is not (> 0))
                    throw Changed(name);
                return (int)value![0]!;
            }

            JToken Node(string list, int id, string type, int next)
            {
                var node = (script["actionMap"]?["dataMap"]?[list] as JArray)?.SingleOrDefault(item => (int?)item["_ID"] == id);
                if ((string?)node?["$type"] != "Beyond_Gameplay_Actions_" + type || (int?)node?["_nextID"] != next)
                    throw Changed(type);
                return node!;
            }

            void CheckStage(int id, int next, int stage)
            {
                if ((int?)BppcScriptConstant(Node("headerList", id, "ScriptEvent_OnScriptStageChanged", next), "_newStageFilter") != stage)
                    throw Changed($"stage {stage}");
            }

            bool Call(int id, string name)
            {
                var node = Node("actionList", id, "CallServer", -1);
                return (string?)BppcScriptConstant(node, "_eventName") == name &&
                    (bool?)node["_waitForCallback"] == true &&
                    (bool?)node["_withEventArgs"] == false;
            }
        }
    }
}

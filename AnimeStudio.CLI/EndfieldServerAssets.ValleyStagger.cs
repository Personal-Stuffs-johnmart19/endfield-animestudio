#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject ValleyStagger(string json)
        {
            const string level = "map01_lv001", questId = "e1m1_q#24", previous = "e1m1_q#58", conditionId = "3ef15b10";
            const string enemy = "eny_0063_agmelee2_001", taskId = "954565dc", taskCondition = "d75aa2b7";
            const string intro = "#18230692", poise = "#7d3987fe", reset = "#5c10b908";
            const ulong scriptId = 2100020057, actorId = 2100021214, slot = 80001;
            const int scene = 21;
            var story = Data(Path.Combine(json, "MissionRuntimeAsset", "e1m1.json"));
            var quests = story["questDic"];
            var quest = quests?[questId];
            var condition = Only(quest?["objectiveList"])?["condition"];
            if ((string?)story["levelId"] != level || (int?)story["scope"] != 0 || (string?)quest?["rewardId"] != "" ||
                (int?)quest?["objectiveConditionNum"] != 1 || (string?)Only(quest?["prevQuestIdList"]) != previous ||
                (int?)quests?[previous]?["objectiveConditionNum"] != 0 || (string?)Only(quests?[previous]?["prevQuestIdList"]) != "e1m1_q#02" ||
                !MainCondition(condition, conditionId, ServerPlaceholder) || (int?)condition?["_comparer"]?["constValue"] != 0 ||
                (int?)condition?["_progressToCompare"]?["constValue"] != 1)
                throw Changed("quest prerequisites and objective");

            var layer = Data(Path.Combine(json, "LevelData", level, level + "_lv_data_sub_02.json"));
            var brief = (layer["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(pair => (ulong?)pair[0] == scriptId)?[1];
            var actor = (layer["enemies"] as JArray)?.SingleOrDefault(row => (ulong?)row["levelLogicId"] == actorId);
            var property = (brief?["propertyIdToKeyMap"] as JArray)?.SingleOrDefault(row => (string?)row[1] == $"lt:p:{taskId}:{taskCondition}");
            var script = Data(Path.Combine(json, "LevelScriptData", level, scriptId + ".json"));
            var activation = Only(script["activeShapeList"]);
            var volume = (script["triggerVolumes"] as JArray)?.SingleOrDefault(pair => (ulong?)pair[0] == slot)?[1];
            var shape = Only(volume?["shapeList"]);
            if ((int?)layer["levelIdNum"] != scene || (int?)brief?["levelScriptType"] != 1 || (int?)brief?["maxStage"] != 4 ||
                (ulong?)Only(brief?["refWorldEntityIdList"]) != actorId || (int?)property?[0] is not (> 0) ||
                (string?)actor?["entityDataIdKey"] != enemy || (int?)actor?["level"] != 1 || (int?)actor?["createState"] != 1 ||
                (int?)actor?["entityType"] != 16 || (ulong?)actor?["belongLevelScriptId"] != 0 ||
                (ulong?)script["scriptId"] != scriptId || (int?)script["startType"] != 1 || (int?)activation?["type"] != 2 ||
                (int?)volume?["triggerCountLimit"] != 1 || (bool?)volume?["waitSrvRes"] != false ||
                (bool?)volume?["triggerOnPole"] != false || (int?)shape?["shapeType"] != 1)
                throw Changed("scene actor, task property or active-stage volume");

            var taskRow = Only(script["taskMap"]);
            var checkRow = Only(taskRow?[1]?["conditionDict"]);
            var killed = checkRow?[1]?["condition"];
            var entry = Node("headerList", 0, "ScriptEvent_OnLeaderEnterTriggerVolume", 1);
            var poiseHeader = Node("headerList", 99, "LevelEvent_OnAnyEnemyPoiseZero", 100);
            var poiseCheck = Node("actionList", 100, "CheckBoolIfTrue", 101);
            var entityComparison = Node("getterList", 105, "EntityCompare", -1);
            if ((string?)taskRow?[0] != taskId || (bool?)taskRow?[1]?["needManualCheck"] != false ||
                (string?)checkRow?[0] != taskCondition || (bool?)checkRow?[1]?["isMainObjective"] != true ||
                (string?)killed?["$type"] != "Beyond_Gameplay_CheckMonsterKilled" || (bool?)killed?["needKillAll"] != true ||
                !Actor(Only(BppcScriptConstant(killed, "_enemyIds"))) ||
                (ulong?)BppcScriptConstant(entry, "_triggerSlotIdFilter") != slot || (int?)entry["_triggerActiveDuring"] != 0 ||
                !((JArray?)Node("actionList", 1, "Split", -1)["_idList"])!.Values<int>().SequenceEqual(new[] { 2, 7 }) ||
                (string?)BppcScriptConstant(Node("actionList", 3, "RaiseCustomScriptEvent", 4), "_eventKey") != "fx_show_formal" ||
                !Call(4, intro) || !Call(102, poise) || !Call(114, reset) ||
                (int?)poiseHeader["_triggerActiveDuring"] != 0 || (int?)poiseCheck["_value"]?["idRef"] != 105 ||
                (string?)entityComparison["_valueA"]?["path"] != "$99@_entity" ||
                !Actor(BppcScriptConstant(entityComparison, "_valueB")) ||
                (string?)BppcScriptConstant(Node("actionList", 101, "ManuallyStartGuideGroup", 102), "_groupId") != "guide_battle_enemy_poise_zero")
                throw Changed("one-shot introduction and exact poise and death owners");

            var setCamera = Node("actionList", 52, "SetBool", 53);
            var resetBranch = Node("actionList", 111, "IfElseAction", -1);
            var cameraEnd = Node("actionList", 57, "IfElseAction", -1);
            var breakStage = Node("headerList", 133, "ScriptEvent_OnScriptStageChanged", 134);
            var clearStage = Node("headerList", 98, "ScriptEvent_OnScriptStageChanged", 30);
            if ((string?)setCamera["_key"]?["path"] != "cameraon" || (bool?)BppcScriptConstant(setCamera, "_value") != true ||
                (string?)BppcScriptConstant(Node("actionList", 55, "RaiseCustomScriptEvent", 56), "_eventKey") != "ResetPosition" ||
                (int?)resetBranch["_onTrueID"] != 116 || (int?)resetBranch["_onFalseID"] != 112 ||
                (int?)cameraEnd["_onTrueID"] != 58 || (int?)cameraEnd["_onFalseID"] != 65 ||
                (string?)BppcScriptConstant(Node("actionList", 60, "RaiseCustomScriptEvent", 61), "_eventKey") != "UnLockInput" ||
                (int?)BppcScriptConstant(breakStage, "_newStageFilter") != 2 ||
                (string?)BppcScriptConstant(Node("actionList", 137, "FinishBuffUsingId", 138), "_buffId") != "buff_common_undeadable" ||
                (int?)BppcScriptConstant(clearStage, "_newStageFilter") != 4 ||
                (int?)BppcScriptConstant(Node("actionList", 30, "SetCharSkillButtonActive", 31), "_disabledSkills") != 0 ||
                (bool?)BppcScriptConstant(Node("actionList", 31, "AirWallEnable", 32), "_enable") != false ||
                (bool?)BppcScriptConstant(Node("actionList", 32, "AirWallEnable", 33), "_enable") != false)
                throw Changed("camera input release, undeadable removal or final wall chains");

            var half = CommVector(shape?["size"]).Select(n => n * 0.5f).ToArray();
            var radius = (float?)activation?["radius"] ?? 0;
            if (half.Any(n => n <= 0) || CommVector(shape?["rotation"]).Any(n => n != 0) || !(radius > 0 && float.IsFinite(radius)))
                throw Changed("enter and activation bounds");
            return new JObject
            {
                ["sceneId"] = scene, ["scriptId"] = scriptId, ["slot"] = slot, ["actorId"] = actorId, ["enemy"] = enemy,
                ["questId"] = questId, ["previousQuestId"] = previous, ["conditionId"] = conditionId,
                ["taskId"] = taskId, ["taskCondition"] = taskCondition, ["progressProperty"] = (int)property![0]!,
                ["introEvent"] = intro, ["poiseEvent"] = poise, ["resetEvent"] = reset,
                ["center"] = new JArray(CommVector(shape?["position"])), ["half"] = new JArray(half),
                ["activeCenter"] = new JArray(CommVector(activation?["offset"])), ["activeRadius"] = radius,
            };

            bool Call(int id, string name)
            {
                var node = Node("actionList", id, "CallServer", -1);
                return (string?)BppcScriptConstant(node, "_eventName") == name &&
                    (bool?)node["_waitForCallback"] == true && (bool?)node["_withEventArgs"] == false;
            }
            JToken Node(string list, int id, string kind, int next)
            {
                var node = (script["actionMap"]?["dataMap"]?[list] as JArray)?.SingleOrDefault(x => (int?)x["_ID"] == id);
                return (string?)node?["$type"] == "Beyond_Gameplay_Actions_" + kind && ((int?)node?["_nextID"] ?? -1) == next
                    ? node! : throw Changed($"graph node {id}");
            }
            static bool Actor(JToken? token) => (ulong?)token?["logicId"] == actorId && (bool?)token?["useSlotId"] == false;
            static InvalidDataException Changed(string part) => new($"The authored Valley stagger {part} changed.");
        }
    }
}

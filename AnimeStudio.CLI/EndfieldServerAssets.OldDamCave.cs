#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject OldDamCave(string jsonDir, string levelId, int scene, JToken quest)
        {
            const ulong scriptId = 42200090003;
            const uint slot = 80002;
            const string conditionId = "9afa9bbe";
            const string teleportId = "TpForLs_42200090003_52b9ff17";
            var condition = Only(quest["objectiveList"])?["condition"];
            if ((string?)quest["questId"] != "c40m1_q#4" || (string?)Only(quest["prevQuestIdList"]) != "c40m1_q#3" ||
                !MainCondition(condition, conditionId, ServerPlaceholder) ||
                (int?)condition?["_comparer"]?["constValue"] != 0 || (int?)condition?["_progressToCompare"]?["constValue"] != 1)
                throw new InvalidDataException("The authored Old Dam cave objective changed.");

            var layer = Data(Path.Combine(jsonDir, "LevelData", levelId, levelId + "_lv_data_sub_c40m1.json"));
            var brief = (layer["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(row => (ulong?)row[0] == scriptId)?[1];
            var script = Data(Path.Combine(jsonDir, "LevelScriptData", levelId, $"{scriptId}.json"));
            var activation = Only(script["activeShapeList"]);
            var pair = Only(script["triggerVolumes"]);
            var volume = pair?[1];
            var shape = Only(volume?["shapeList"]);
            var graph = script["actionMap"]?["dataMap"];
            var header = Only(graph?["headerList"]);
            var action = Only(graph?["actionList"]);
            var stage = (graph?["getterList"] as JArray)?.SingleOrDefault(node => (int?)node["_ID"] == 5);
            var table = Data(Path.Combine(jsonDir, "GameplayConfig", "LevelScriptTeleportValidationDataTable.json"));
            var landing = Pairs(table["teleportValidationDatas"], teleportId).SingleOrDefault(row => row.Key == teleportId).Value;
            if ((int?)layer["levelIdNum"] != scene || (string?)layer["sceneId"] != levelId || (int?)brief?["levelScriptType"] != 1 ||
                (int?)brief?["maxStage"] != 1 || (ulong?)script["scriptId"] != scriptId || (int?)script["startType"] != 1 ||
                (int?)activation?["type"] != 2 || (float?)activation?["radius"] is not (> 0))
                throw new InvalidDataException("The authored Old Dam cave script or activation changed.");

            if ((uint?)pair?[0] != slot || (uint?)volume?["slotId"] != slot ||
                (string?)volume?["$type"] != "Beyond_Gameplay_LevelScriptTriggerVolumeDataForLeader" ||
                (int?)volume?["triggerCountLimit"] != 1 || (bool?)volume?["triggerOnPole"] != false ||
                (bool?)volume?["waitSrvRes"] != false || (int?)shape?["shapeType"] != 2 || (float?)shape?["radius"] is not (> 0))
                throw new InvalidDataException("The authored Old Dam cave leader volume changed.");

            if ((string?)header?["$type"] != "Beyond_Gameplay_Actions_ScriptEvent_OnLeaderEnterTriggerVolume" ||
                (int?)header?["_triggerTarget"] != 0 || (uint?)header?["_triggerSlotIdFilter"]?["constValue"] != slot ||
                (int?)header?["_validate"]?["idRef"] != 5 || (int?)header?["_nextID"] != (int?)action?["_ID"] ||
                (string?)stage?["$type"] != "Beyond_Gameplay_Actions_IntEqual" || (int?)stage?["_valueB"]?["constValue"] != 0)
                throw new InvalidDataException("The Old Dam cave no longer starts its dialogue at stage zero.");

            if ((string?)action?["$type"] != "Beyond_Gameplay_Actions_StartDialogAndTeleportAction" ||
                (string?)action?["_uid"] != "52b9ff17" || (int?)action?["_nextID"] != -1 ||
                (string?)action?["_dialogId"]?["constValue"] != "dlg_c40m1_7" || (string?)action?["teleportId"]?["constValue"] != teleportId ||
                (int?)landing?["teleportReason"] != 1002 || (string?)landing?["sceneId"] != levelId ||
                (ulong?)landing?["subDataParentId"] != 42200090000)
                throw new InvalidDataException("The authored Old Dam cave trigger no longer leads to its dialogue landing.");

            return new JObject
            {
                ["questId"] = (string?)quest["questId"],
                ["conditionId"] = conditionId,
                ["scriptId"] = scriptId,
                ["slot"] = slot,
                ["center"] = new JArray(MaymayVector(shape?["position"], "Old Dam cave trigger")),
                ["radius"] = (float)shape!["radius"]!,
                ["activationCenter"] = new JArray(MaymayVector(activation?["offset"], "Old Dam cave activation")),
                ["activationRadius"] = (float)activation!["radius"]!,
                ["teleportId"] = teleportId,
            };
        }
    }
}

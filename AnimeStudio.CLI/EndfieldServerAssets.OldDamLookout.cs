#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject OldDamLookout(string jsonDir, string levelId, int scene, JToken quest, JToken following)
        {
            const string Prefix = "Beyond_Gameplay_Actions_";
            const ulong scriptId = 42200090006;
            const string questId = "c40m1_q#8";
            const string areaId = "c40m1_003";
            const string teleportId = "TpForLs_42200090006_6118f00e";
            const string callback = "#72582848";
            const string conditionId = "faca5de6";
            const string cinematic = "cutscene_c40m1_lookdam";
            var objective = Only(quest["objectiveList"]);
            var condition = objective?["condition"];
            var tracking = Only(objective?["trackingInfoList"]);
            var areas = Data(Path.Combine(jsonDir, "GameplayConfig", "MissionAreaTable.json"));
            var area = areas["m_areas"]?[scene.ToString(System.Globalization.CultureInfo.InvariantCulture)]?[areaId];
            if ((string?)quest["questId"] != questId || (string?)Only(quest["prevQuestIdList"]) != "c40m1_q#7" ||
                (string?)following["questId"] != "c40m1_q#12" || (string?)Only(following["prevQuestIdList"]) != questId ||
                !MainCondition(condition, conditionId, ServerPlaceholder) || (int?)condition?["_comparer"]?["constValue"] != 0 ||
                (int?)condition?["_progressToCompare"]?["constValue"] != 1 || !string.IsNullOrEmpty((string?)quest["rewardId"]) ||
                (string?)tracking?["missionAreaId"] != areaId || (string?)tracking?["sceneId"] != levelId ||
                (ulong?)area?["subDataParentId"] != 42200090000 || (int?)area?["shape"]?["type"] != 2)
                throw new InvalidDataException("The authored Old Dam approach quest, map area, or successor changed.");

            var layer = Data(Path.Combine(jsonDir, "LevelData", levelId, levelId + "_lv_data_sub_c40m1.json"));
            var brief = (layer["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(entry => (ulong?)entry[0] == scriptId)?[1];
            var script = Data(Path.Combine(jsonDir, "LevelScriptData", levelId, $"{scriptId}.json"));
            var activation = Only(script["activeShapeList"]);
            if ((int?)layer["levelIdNum"] != scene || (string?)layer["sceneId"] != levelId || (int?)brief?["levelScriptType"] != 1 ||
                (int?)brief?["maxStage"] != 3 || (int?)script["startType"] != 1 || (int?)script["endType"] != 1 ||
                (ulong?)script["scriptId"] != scriptId || (int?)activation?["type"] != 2 || (float?)activation?["radius"] is not (> 0))
                throw new InvalidDataException("The authored Old Dam lookout script registration changed.");

            var graph = script["actionMap"]?["dataMap"];
            var call = Node("actionList", 27);
            if (!Leader(6, 80001, 7) || !Action(7, "PlayRadio", -1) ||
                (string?)Node("actionList", 7)?["_radioId"]?["constValue"] != "radio_c40m1_3" ||
                !Leader(29, 80002, 30) || !Action(30, "PlayRadio", -1) ||
                (string?)Node("actionList", 30)?["_radioId"]?["constValue"] != "radio_c40m1_27" ||
                !Leader(8, 80003, 9) || !Action(9, "PreloadCutsceneAction", 10) ||
                (string?)Node("actionList", 9)?["_cutsceneId"]?["constValue"] != cinematic ||
                !Action(10, "SetPlayerGait", 11) || !Split(11, 12, 13) ||
                !Action(13, "WaitForSeconds", 14) || !Split(14, 22, 15, 20) ||
                !Action(22, "PlayCutsceneAction", 23) || (bool?)Node("actionList", 22)?["_shouldWaitForFinish"]?["constValue"] != true ||
                (string?)Node("actionList", 22)?["_cutsceneId"]?["constValue"] != cinematic ||
                !Action(23, "RemoveCameraControlState", 24) || !Action(24, "SetEnablePlayerAction", 25) ||
                !Action(25, "SetEnablePlayerMove", 26) || !Action(26, "RestorePlayerGait", 27) ||
                !Action(27, "CallServer", -1) || (string?)call?["_eventName"]?["constValue"] != callback ||
                (bool?)call?["_withEventArgs"] != false || (bool?)call?["_waitForCallback"] != true ||
                !Action(15, "WaitForSeconds", 16) || (float?)Node("actionList", 15)?["_seconds"]?["constValue"] != 20 ||
                !Action(16, "UnnoticeableTeleportAbsolute", 17) || (string?)Node("actionList", 16)?["teleportId"]?["constValue"] != teleportId)
                throw new InvalidDataException("The authored Old Dam lookout cutscene, scoped callback, or parallel teleport changed.");

            var validations = Data(Path.Combine(jsonDir, "GameplayConfig", "LevelScriptTeleportValidationDataTable.json"));
            var warp = Pairs(validations["teleportValidationDatas"], teleportId).SingleOrDefault(row => row.Key == teleportId).Value;
            if ((int?)warp?["teleportReason"] != 1001 || (string?)warp?["sceneId"] != levelId || (ulong?)warp?["subDataParentId"] != 42200090000 ||
                !MaymayVector(warp?["position"], "Old Dam lookout landing").SequenceEqual(MaymayVector(Node("actionList", 16)?["_position"]?["constValue"], "Old Dam lookout action")))
                throw new InvalidDataException("The authored Old Dam lookout teleport validation changed.");

            return new JObject
            {
                ["scriptId"] = scriptId, ["questId"] = questId, ["conditionId"] = conditionId,
                ["activationCenter"] = new JArray(MaymayVector(activation?["offset"], "Old Dam lookout activation")),
                ["activationRadius"] = (float)activation!["radius"]!,
                ["approach"] = OldDamEncounterSphere(OldDamLeaderShape(script, 80001, 1, 2), 80001),
                ["radio"] = Box(80002), ["cinematic"] = Box(80003),
                ["callback"] = callback, ["teleportId"] = teleportId,
            };

            JToken? Node(string list, int id) => (graph?[list] as JArray)?.SingleOrDefault(node => (int?)node["_ID"] == id);
            bool Is(JToken? node, string type, int next) => (string?)node?["$type"] == Prefix + type && (int?)node?["_nextID"] == next;
            bool Action(int id, string type, int next) => Is(Node("actionList", id), type, next);
            bool Split(int id, params int[] children) => Action(id, "Split", -1) &&
                (Node("actionList", id)?["_idList"] as JArray)?.Values<int>().SequenceEqual(children) == true;
            bool Leader(int id, uint slot, int next) => Is(Node("headerList", id), "ScriptEvent_OnLeaderEnterTriggerVolume", next) &&
                (uint?)Node("headerList", id)?["_triggerSlotIdFilter"]?["constValue"] == slot;

            JObject Box(uint slot)
            {
                var shape = OldDamLeaderShape(script, slot, 1, 1);
                return new JObject
                {
                    ["slot"] = slot,
                    ["center"] = new JArray(MaymayVector(shape["position"], "Old Dam lookout volume")),
                    ["half"] = new JArray(MaymayVector(shape["size"], "Old Dam lookout size").Select(value => value * 0.5f)),
                    ["rotation"] = new JArray(MaymayVector(shape["rotation"], "Old Dam lookout rotation")),
                };
            }
        }
    }
}

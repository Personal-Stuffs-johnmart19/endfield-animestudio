#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject WulingBambooRotation(string json, JToken mission)
        {
            const string map = "map02_lv001", quest = "e5m1_q#51", condition = "c82ad3ed", callback = "#61fd4b08";
            const ulong scriptId = 10100020023, nextScript = 10100020039;
            const int slot = 80001, finalStage = 3;
            var objective = Condition(mission, "e5m1", 51, 50, "CheckLevelScriptPropertyBool");
            var next = Condition(mission, "e5m1", 52, 51, "CheckLevelScriptPropertyBool");
            var tracking = Only(mission["questDic"]![quest]!["objectiveList"]![0]!["trackingInfoList"]);
            if ((string?)objective["uniqueId"] != condition || (string?)Value(objective, "_mapId") != map ||
                (ulong?)Value(objective, "_scriptId")?["scriptId"] != scriptId || (string?)Value(objective, "_key") != "rotateover" ||
                (bool?)Value(objective, "_value") != true || (int?)Value(objective, "_comparer") != 0 ||
                (string?)next["uniqueId"] != "255a7536" || (ulong?)Value(next, "_scriptId")?["scriptId"] != nextScript ||
                (string?)tracking?["sceneId"] != map || (string?)tracking?["missionAreaId"] != "e5m1_005")
                throw new InvalidDataException("The Bamboo Grove exit no longer follows the authored rotation objective.");

            var layer = Data(Path.Combine(json, "LevelData", map, map + "_lv_data_sub_01.json"));
            var brief = ((JArray)layer["levelScriptBriefDataDict"]!).OfType<JArray>().Single(pair => (ulong?)pair[0] == scriptId)[1];
            var property = ((JArray)brief["properties"]!).Single(row => (string?)row["key"] == "rotateover")["value"]!;
            var propertyId = (int)((JArray)brief["propertyIdToKeyMap"]!).OfType<JArray>()
                .Single(pair => (string?)pair[1] == "rotateover")[0]!;
            if ((int?)brief["levelScriptType"] != 1 || (int?)brief["maxStage"] != 4 || (int?)property["type"] != 1 ||
                (int?)Only(property["valueArray"])?["valueBit64"] != 0 || propertyId != 6)
                throw new InvalidDataException("The Bamboo Grove rotation script no longer starts with its authored stage and boolean.");

            var script = Data(Path.Combine(json, "LevelScriptData", map, scriptId + ".json"));
            var volume = ((JArray)script["triggerVolumes"]!).OfType<JArray>().Single(pair => (int?)pair[0] == slot)[1];
            var shape = Only(volume["shapeList"])!;
            var center = CommVector(shape["position"]);
            var radius = (float)shape["radius"]!;
            var trackingShape = Data(Path.Combine(json, "GameplayConfig", "MissionAreaTable.json"))
                ["m_areas"]!["101"]!["e5m1_005"]!["shape"]!;
            var trackingCenter = CommVector(trackingShape["position"]);
            var range = (float)trackingShape["radius"]!;
            if ((string?)volume["$type"] != "Beyond_Gameplay_LevelScriptTriggerVolumeDataForLeader" ||
                (int?)volume["slotId"] != slot || (int?)volume["triggerCountLimit"] != 1 ||
                (bool?)volume["waitSrvRes"] != false || (bool?)volume["enterCheckOnGround"] != false ||
                (bool?)volume["usePointCheck"] != false || (int?)shape["shapeType"] != 2 || (int?)trackingShape["type"] != 2 ||
                !float.IsFinite(radius) || radius <= 0 || !float.IsFinite(range) || range <= radius ||
                center.Zip(trackingCenter, (a, b) => (a - b) * (a - b)).Sum() > (range - radius) * (range - radius))
                throw new InvalidDataException("The Bamboo Grove rotation no longer ends in the authored leader volume inside its tracker.");

            var nodes = script["actionMap"]!["dataMap"]!;
            var enter = Node("headerList", 29, "ScriptEvent_OnLeaderEnterTriggerVolume");
            var path = Node("actionList", 30, "Split");
            var first = Node("actionList", 31, "MoveBambooNext");
            var second = Node("actionList", 33, "MoveBambooNext");
            var report = Node("actionList", 38, "CallServer");
            var end = Node("actionList", 37, "RaiseCustomScriptEvent");
            var activation = Node("headerList", 18, "ScriptEvent_OnScriptActive");
            var dispatch = Node("actionList", 19, "SwitchInt");
            var resume = Node("actionList", 27, "SetBambooPosIndex");
            var moved = new[] { (int?)Value(first, "entity")?["slotId"], (int?)Value(second, "entity")?["slotId"] };
            var resumed = ((JArray)Value(resume, "entityList")!).OfType<JObject>().Select(row => (int?)row["slotId"]);
            if ((int?)Value(enter, "_triggerSlotIdFilter") != slot || !Links(enter, path) ||
                !((JArray)path["_idList"]!).Values<int>().SequenceEqual(new[] { 31, 38 }) ||
                (int?)first["_nextID"] != 32 || (int?)Node("actionList", 32, "WaitForOneFrame")["_nextID"] != 33 ||
                (int?)second["_nextID"] != 34 || (int?)Node("actionList", 34, "MoveBambooLast")["_nextID"] != 35 ||
                (int?)Node("actionList", 35, "MoveBambooLast")["_nextID"] != 36 ||
                !Links(Node("actionList", 36, "ShowUIToast_DevOnly"), end) ||
                (string?)Value(report, "_eventName") != callback || (bool?)report["_withEventArgs"] != false ||
                (bool?)report["_useCustomEvent"] != false || (bool?)report["_waitForCallback"] != true ||
                (string?)Value(end, "_eventKey") != "END" || (ulong?)Value(end, "_receiver")?["scriptId"] != nextScript ||
                !Links(activation, dispatch) || (int?)dispatch["_caseValueList"]![finalStage] != finalStage ||
                (int?)dispatch["_caseIDList"]![finalStage] != 27 || !moved.SequenceEqual(new int?[] { 40003, 40004 }) ||
                !resumed.SequenceEqual(moved) || (int?)Value(resume, "index") != -1)
                throw new InvalidDataException("The authored exit no longer reports the rotation, restores its platforms and hands off END.");

            return new JObject
            {
                ["questId"] = quest, ["conditionId"] = condition, ["scriptId"] = scriptId, ["propertyId"] = propertyId,
                ["slot"] = slot, ["center"] = new JArray(center), ["radius"] = radius,
                ["callback"] = callback, ["finalStage"] = finalStage,
            };

            JObject Node(string list, int id, string kind) =>
                ((JArray)nodes[list]!).OfType<JObject>().Single(row => (int?)row["_ID"] == id &&
                    (string?)row["$type"] == "Beyond_Gameplay_Actions_" + kind);

            static bool Links(JToken from, JToken to) => (int?)from["_nextID"] == (int?)to["_ID"];
        }
    }
}
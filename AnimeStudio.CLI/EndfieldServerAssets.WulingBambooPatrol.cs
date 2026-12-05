#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject WulingBambooPatrol(string json, JToken mission, JArray variants)
        {
            const string map = "map02_lv001", quest = "e5m1_q#13", condition = "368701f0";
            const string actor = "adaxier_map02_e5m1zhulin", enterEvent = "#4c97e2c3", finishEvent = "#da16871f";
            const ulong scriptId = 10100060003;
            const int slot = 80006, stage = 2, finishedStage = 3, environmentSlot = 2;
            var progress = Condition(mission, "e5m1", 13, 44, "GameConditionServerPlaceHolder");
            var next = Condition(mission, "e5m1", 46, 13, "GameConditionServerPlaceHolder");
            var tracking = Only(mission["questDic"]![quest]!["objectiveList"]![0]!["trackingInfoList"]);
            if ((string?)progress["uniqueId"] != condition || (int?)Value(progress, "_comparer") != 3 ||
                (int?)Value(progress, "_progressToCompare") != finishedStage || (string?)tracking?["npcProxyId"] != actor ||
                (string?)tracking?["sceneId"] != map || (string?)next["uniqueId"] != "bc11c74c" ||
                (string?)variants[environmentSlot - 1]["dialogId"] != "" ||
                (string?)variants[environmentSlot - 1]["missionId"] != "e5m1")
                throw new InvalidDataException("Adaxier's Bamboo Grove patrol no longer follows the authored dialogue.");

            var layer = Data(Path.Combine(json, "LevelData", map, map + "_lv_data_sub_e5m1.json"));
            var brief = ((JArray)layer["levelScriptBriefDataDict"]!).OfType<JArray>().Single(pair => (ulong?)pair[0] == scriptId)[1];
            var script = Data(Path.Combine(json, "LevelScriptData", map, scriptId + ".json"));
            if ((int?)brief["levelScriptType"] != 1 || (int?)brief["maxStage"] != 4 || (int?)script["startType"] != 1)
                throw new InvalidDataException("The Bamboo Grove patrol's level script changed.");

            var nodes = script["actionMap"]!["dataMap"]!;
            var enter = Node("headerList", 22, "ScriptEvent_OnCustomEvent");
            var start = Node("actionList", 23, "NpcProxyPatrolStart");
            var resume = Node("actionList", 119, "NpcProxyPatrolStart");
            var asides = Node("actionList", 69, "CallServer");
            var midPoint = Node("actionList", 57, "CallServer");
            var endPoint = Node("actionList", 38, "CallServer");
            var onTrigger = Node("headerList", 90, "ScriptEvent_OnLeaderEnterTriggerVolume");
            var stageGate = Node("getterList", 89, "IntEqual");
            var sceneStage = Node("getterList", 88, "GetLevelScriptStage");
            var radio = Node("actionList", 107, "PlayRadio");
            var camera = Node("actionList", 98, "Split");
            var delay = Node("actionList", 106, "WaitForSeconds");
            var finish = Node("actionList", 108, "CallServer");
            var act = Node("headerList", 71, "ScriptEvent_OnScriptActive");
            var visibility = Node("actionList", 72, "SwitchInt");
            var hide = Node("actionList", 73, "SetNpcProxyVisible");
            if ((string?)Value(enter, "_eventKey") != enterEvent || !Chain(enter, start, Node("actionList", 24, "CallServer")) ||
                !AuthoredPatrol(start) || !AuthoredPatrol(resume) ||
                (int?)Value(onTrigger, "_triggerSlotIdFilter") != slot || (int?)onTrigger["_validate"]?["idRef"] != (int?)stageGate["_ID"] ||
                (int?)stageGate["_valueA"]?["idRef"] != (int?)sceneStage["_ID"] || (int?)Value(stageGate, "_valueB") != stage ||
                (int?)sceneStage["_scriptPtr"]?["paramSource"] != 1002 ||
                !Chain(onTrigger, Node("actionList", 91, "ToggleClearScreenButRadio"), Node("actionList", 92, "StartLevelCustomPerformance"),
                    Node("actionList", 93, "Split")) ||
                !((JArray)camera["_idList"]!).Any(id => (int?)id == (int?)delay["_ID"]) || !Chain(delay, radio, finish) ||
                (string?)Value(radio, "_radioId") != "radio_e5m1_18" || (string?)Value(finish, "_eventName") != finishEvent ||
                !Chain(act, visibility) || !((JArray)visibility["_caseValueList"]!).Any(item => (int?)item == finishedStage) ||
                (int?)visibility["_caseIDList"]![finishedStage] != (int?)hide["_ID"] ||
                (string?)Value(hide, "_npcProxyId") != actor || (bool?)Value(hide, "_visible") != false)
                throw new InvalidDataException("The authored Bamboo Grove patrol start, chamber cue or final stage changed.");

            var cues = new[] { Node("actionList", 24, "CallServer"), asides, midPoint, endPoint };
            var allCallbacks = cues.Append(finish);
            if (allCallbacks.Any(node => (bool?)node["_waitForCallback"] != true || (bool?)node["_withEventArgs"] != false ||
                    (bool?)node["_useCustomEvent"] != false || (string?)Value(node, "_eventName") != "#" + (string?)node["_uid"]))
                throw new InvalidDataException("The Bamboo Grove patrol callbacks no longer use ordinary scoped CallServer events.");

            var patrol = ((JArray)layer["npcPatrol"]!).Single(row => (int?)row["patrolId"] == 60000);
            var points = (JArray)patrol["points"]!;
            var active = Only(script["activeShapeList"])!;
            var trigger = ((JArray)script["triggerVolumes"]!).OfType<JArray>().Single(row => (int?)row[0] == slot)[1];
            var box = Only(trigger["shapeList"])!;
            var activeCenter = CommVector(active["offset"]);
            var center = CommVector(box["position"]);
            var rotation = CommVector(box["rotation"]);
            var half = CommVector(box["size"]).Select(value => value / 2).ToArray();
            if ((int?)patrol["loop"] != 0 || points.Count != 7 || (int?)active["type"] != 2 ||
                (float?)active["radius"] is not float radius || !float.IsFinite(radius) || radius <= 0 ||
                (int?)box["shapeType"] != 1 || rotation[0] != 0 || rotation[2] != 0 ||
                half.Any(value => !float.IsFinite(value) || value <= 0) ||
                (int?)trigger["triggerCountLimit"] != 1 || (bool?)trigger["waitSrvRes"] != false ||
                !InsideBox(CommVector(points.Last!["position"]!)))
                throw new InvalidDataException("The Bamboo Grove patrol no longer ends inside the authored leader volume.");

            return new JObject
            {
                ["questId"] = quest, ["conditionId"] = condition, ["scriptId"] = scriptId, ["slot"] = slot,
                ["stage"] = stage, ["finishedStage"] = finishedStage, ["activeCenter"] = new JArray(activeCenter), ["activeRadius"] = radius,
                ["center"] = new JArray(center), ["rotation"] = new JArray(rotation), ["half"] = new JArray(half),
                ["enterEvent"] = enterEvent, ["environmentSlot"] = environmentSlot, ["cues"] = new JArray(cues.Select(node => Value(node, "_eventName"))), ["finishEvent"] = finishEvent,
            };

            JObject Node(string list, int id, string kind) =>
                ((JArray)nodes[list]!).OfType<JObject>().Single(row => (int?)row["_ID"] == id &&
                    (string?)row["$type"] == "Beyond_Gameplay_Actions_" + kind);

            bool AuthoredPatrol(JObject node) => (string?)Value(node, "_targetProxy") == actor &&
                (int?)Value(node, "_patrolId") == 60000 && (bool?)Value(node, "_startFromBeginning") == true;

            bool InsideBox(float[] position)
            {
                var yaw = rotation[1] * Math.PI / 180.0;
                var x = position[0] - center[0];
                var z = position[2] - center[2];
                return Math.Abs(x * Math.Cos(yaw) - z * Math.Sin(yaw)) <= half[0] &&
                    Math.Abs(position[1] - center[1]) <= half[1] &&
                    Math.Abs(x * Math.Sin(yaw) + z * Math.Cos(yaw)) <= half[2];
            }

            static bool Chain(params JObject[] chain) =>
                chain.Zip(chain.Skip(1)).All(pair => (int?)pair.First["_nextID"] == (int?)pair.Second["_ID"]);
        }
    }
}
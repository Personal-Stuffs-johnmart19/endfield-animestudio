#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject WulingLightMarkerTrail(string json, JToken mission, JToken script)
        {
            const string map = "map02_lv001", quest = "e5m1_q#54", condition = "0f914e40";
            var objective = Condition(mission, "e5m1", 54, 53, "GameConditionServerPlaceHolder");
            var next = Condition(mission, "e5m1", 18, 54, "GameConditionServerPlaceHolder");
            var tracking = Only(mission["questDic"]![quest]!["objectiveList"]![0]!["trackingInfoList"]);
            if ((string?)objective["uniqueId"] != condition || (int?)Value(objective, "_comparer") != 0 ||
                (int?)Value(objective, "_progressToCompare") != 1 || (string?)next["uniqueId"] != "1e81a405" ||
                (string?)tracking?["sceneId"] != map || (string?)tracking?["missionAreaId"] != "e5m1_006")
                throw new InvalidDataException("The Light Marker trail no longer follows the lesson with its authored terminal objective.");

            var nodes = script["actionMap"]!["dataMap"]!;
            var steps = new JArray
            {
                Step(2, 80003, 22, 21, 20, 24, "#b7489f40"),
                Step(3, 80004, 30, 29, 28, 34, "#f0b10fbf"),
                Step(4, 80005, 58, 57, 56, 59, "#e0cff4ff"),
                Step(5, 80006, 65, 64, 63, 77, "#ac38a9a2"),
            };

            var firstRadio = Node("actionList", 23, "PlayRadio");
            var fork = Node("actionList", 31, "Split");
            var cameraFork = Node("actionList", 67, "Split");
            var first = Node("actionList", 69, "SetEnablePlayerMove");
            var release = Node("actionList", 73, "SetEnablePlayerMove");
            var radio = Node("actionList", 79, "PlayRadio");
            if (!Chain(Node("headerList", 22, "ScriptEvent_OnLeaderEnterTriggerVolume"), firstRadio, Node("actionList", 24, "CallServer")) ||
                (string?)Value(firstRadio, "_radioId") != "radio_e5m1_21" ||
                !Chain(Node("headerList", 30, "ScriptEvent_OnLeaderEnterTriggerVolume"), fork) ||
                !Includes(fork, Node("actionList", 34, "CallServer")) ||
                !Chain(Node("headerList", 58, "ScriptEvent_OnLeaderEnterTriggerVolume"), Node("actionList", 59, "CallServer")) ||
                !Chain(Node("headerList", 65, "ScriptEvent_OnLeaderEnterTriggerVolume"),
                    Node("actionList", 66, "StartLevelCustomPerformance"), cameraFork) ||
                !Includes(cameraFork, Node("actionList", 68, "WaitForSeconds")) || !Includes(cameraFork, radio) ||
                (string?)Value(radio, "_radioId") != "radio_e5m1_36" ||
                (bool?)Value(first, "_enable") != false || (bool?)Value(release, "_enable") != true ||
                !Chain(Node("actionList", 68, "WaitForSeconds"), first, Node("actionList", 70, "LevelCameraLookAt"),
                    Node("actionList", 71, "AddCameraControlState"), Node("actionList", 72, "WaitForSeconds"), release,
                    Node("actionList", 74, "RemoveCameraControlState"), Node("actionList", 75, "RemoveCameraControlState"),
                    Node("actionList", 76, "ExitLevelCustomPerformance"), Node("actionList", 77, "CallServer")))
                throw new InvalidDataException("The Light Marker trail no longer restores camera and input before its terminal callback.");

            var area = Data(Path.Combine(json, "GameplayConfig", "MissionAreaTable.json"))["m_areas"]!["101"]!["e5m1_006"]!;
            var shape = area["shape"]!;
            var center = CommVector(shape["position"]);
            var terminal = steps.Last!;
            var cue = ((JArray)terminal["center"]!).Values<float>().ToArray();
            if ((ulong?)area["subDataParentId"] != 10100060000 || (int?)shape["type"] != 2 ||
                (float?)shape["radius"] is not float areaRadius || !float.IsFinite(areaRadius) || areaRadius <= 0 ||
                cue.Zip(center, (a, b) => (a - b) * (a - b)).Sum() > areaRadius * areaRadius)
                throw new InvalidDataException("The final trail cue no longer lies within the tracked Light Marker destination.");

            return new JObject
            {
                ["questId"] = quest, ["conditionId"] = condition, ["steps"] = steps,
            };

            JObject Step(int stage, int slot, int head, int gate, int getter, int action, string callback)
            {
                var start = Node("headerList", head, "ScriptEvent_OnLeaderEnterTriggerVolume");
                var stageGate = Node("getterList", gate, "IntEqual");
                var read = Node("getterList", getter, "GetLevelScriptStage");
                var report = Node("actionList", action, "CallServer");
                if ((int?)Value(start, "_triggerSlotIdFilter") != slot || (int?)start["_validate"]?["idRef"] != gate ||
                    (int?)stageGate["_valueA"]?["idRef"] != getter || (int?)Value(stageGate, "_valueB") != stage ||
                    (int?)read["_scriptPtr"]?["paramSource"] != 1002 || (string?)Value(report, "_eventName") != callback ||
                    (bool?)report["_useCustomEvent"] != false || (bool?)report["_withEventArgs"] != false ||
                    (bool?)report["_waitForCallback"] != true)
                    throw new InvalidDataException("A Light Marker trail trigger no longer reports its authored stage.");

                var volume = ((JArray)script["triggerVolumes"]!).OfType<JArray>().Single(pair => (int?)pair[0] == slot)[1];
                var body = Only(volume["shapeList"])!;
                if ((int?)body["shapeType"] != 2 || (float?)body["radius"] is not float radius ||
                    !float.IsFinite(radius) || radius <= 0 || (int?)volume["triggerCountLimit"] != 1 ||
                    (bool?)volume["waitSrvRes"] != false)
                    throw new InvalidDataException("A Light Marker trail trigger is no longer the authored client-evaluated sphere.");

                return new JObject
                {
                    ["stage"] = stage, ["slot"] = slot, ["callback"] = callback,
                    ["center"] = new JArray(CommVector(body["position"])), ["radius"] = radius,
                };
            }

            JObject Node(string list, int id, string kind) =>
                ((JArray)nodes[list]!).OfType<JObject>().Single(row => (int?)row["_ID"] == id &&
                    (string?)row["$type"] == "Beyond_Gameplay_Actions_" + kind);

            static bool Chain(params JObject[] chain) =>
                chain.Zip(chain.Skip(1)).All(pair => (int?)pair.First["_nextID"] == (int?)pair.Second["_ID"]);

            static bool Includes(JObject split, JObject action) =>
                ((JArray)split["_idList"]!).Any(id => (int?)id == (int?)action["_ID"]);
        }
    }
}
#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject WulingLightMarkerIntro(string json, JToken mission)
        {
            const string map = "map02_lv001", quest = "e5m1_q#46", condition = "bc11c74c";
            const ulong scriptId = 10100060012;
            var objective = Condition(mission, "e5m1", 46, 13, "GameConditionServerPlaceHolder");
            var next = Condition(mission, "e5m1", 53, 46, "CheckLevelScriptPropertyBool");
            var tracking = Only(mission["questDic"]![quest]!["objectiveList"]![0]!["trackingInfoList"]);
            if ((string?)objective["uniqueId"] != condition || (int?)Value(objective, "_comparer") != 3 ||
                (int?)Value(objective, "_progressToCompare") != 2 || (string?)tracking?["sceneId"] != map ||
                (string?)tracking?["missionAreaId"] != "e5m1_003" || (string?)next["uniqueId"] != "1086bf9e" ||
                (ulong?)Value(next, "_scriptId")?["scriptId"] != 10100020022 || (string?)Value(next, "_key") != "lightmarker_teach")
                throw new InvalidDataException("The Light Marker walkthrough is no longer between Adaxier's patrol and the authored lesson.");

            var layer = Data(Path.Combine(json, "LevelData", map, map + "_lv_data_sub_e5m1.json"));
            var brief = ((JArray)layer["levelScriptBriefDataDict"]!).OfType<JArray>().Single(pair => (ulong?)pair[0] == scriptId)[1];
            var script = Data(Path.Combine(json, "LevelScriptData", map, scriptId + ".json"));
            var nodes = script["actionMap"]!["dataMap"]!;
            var active = Only(script["activeShapeList"])!;
            if ((int?)brief["levelScriptType"] != 1 || (int?)brief["maxStage"] != 6 || (int?)script["startType"] != 1 ||
                (int?)active["type"] != 2 || (float?)active["radius"] is not float radius || !float.IsFinite(radius) || radius <= 0)
                throw new InvalidDataException("The Light Marker walkthrough is no longer mounted as an ordinary level script.");

            var approach = Trigger(80001, 0, 15, 14, 13, 16, "#14bc92c1");
            var presentation = Trigger(80002, 1, 51, 50, 49, 46, "#800fad5e");
            var head = Node("headerList", 51, "ScriptEvent_OnLeaderEnterTriggerVolume");
            var begin = Node("actionList", 52, "StartLevelCustomPerformance");
            var split = Node("actionList", 53, "Split");
            var wait = Node("actionList", 54, "WaitForSeconds");
            var radio = Node("actionList", 55, "PlayRadio");
            var look = Node("actionList", 39, "LevelCameraLookAt");
            if (!Chain(head, begin, split) || !Includes(split, wait) || !Includes(split, radio) ||
                (string?)Value(radio, "_radioId") != "radio_e5m1_20" ||
                (ulong?)Value(look, "lookAt1")?["logicId"] != 10100060062 || (string?)look["position1"]?["path"] != "yinludeng" ||
                !Chain(wait, Node("actionList", 38, "SetCharacterGait"), look, Node("actionList", 40, "AddCameraControlState"),
                    Node("actionList", 41, "WaitForSeconds"), Node("actionList", 42, "RestoreCharacterGait"),
                    Node("actionList", 43, "RemoveCameraControlState"), Node("actionList", 44, "RemoveCameraControlState"),
                    Node("actionList", 45, "ExitLevelCustomPerformance"), Node("actionList", 46, "CallServer")))
                throw new InvalidDataException("The Light Marker presentation no longer restores control before reporting its successful walk.");

            var area = Data(Path.Combine(json, "GameplayConfig", "MissionAreaTable.json"))["m_areas"]!["101"]!["e5m1_003"]!["shape"]!;
            var areaCenter = CommVector(area["position"]);
            var areaSize = CommVector(area["size"]);
            var destination = ((JArray)presentation["center"]!).Values<float>().ToArray();
            if ((int?)area["type"] != 1 || destination.Where((value, dimension) =>
                    Math.Abs(value - areaCenter[dimension]) > areaSize[dimension] / 2).Any())
                throw new InvalidDataException("The Light Marker cue moved away from its quest tracking area.");

            return new JObject
            {
                ["questId"] = quest, ["conditionId"] = condition, ["scriptId"] = scriptId,
                ["activeCenter"] = new JArray(CommVector(active["offset"])), ["activeRadius"] = radius,
                ["approach"] = approach, ["presentation"] = presentation,
                ["trail"] = WulingLightMarkerTrail(json, mission, script),
            };

            JObject Trigger(int slot, int stage, int head, int gate, int stageGetter, int callbackId, string callback)
            {
                var start = Node("headerList", head, "ScriptEvent_OnLeaderEnterTriggerVolume");
                var checkStage = Node("getterList", gate, "IntEqual");
                var getStage = Node("getterList", stageGetter, "GetLevelScriptStage");
                var report = Node("actionList", callbackId, "CallServer");
                if ((int?)Value(start, "_triggerSlotIdFilter") != slot || (int?)start["_validate"]?["idRef"] != gate ||
                    (int?)checkStage["_valueA"]?["idRef"] != stageGetter || (int?)getStage["_scriptPtr"]?["paramSource"] != 1002 ||
                    (int?)Value(checkStage, "_valueB") != stage || (string?)Value(report, "_eventName") != callback ||
                    (bool?)report["_useCustomEvent"] != false || (bool?)report["_withEventArgs"] != false ||
                    (bool?)report["_waitForCallback"] != true || (stage == 0 && !Chain(start, report)))
                    throw new InvalidDataException("The Light Marker trigger no longer reports for its authored stage.");

                var volume = ((JArray)script["triggerVolumes"]!).OfType<JArray>().Single(pair => (int?)pair[0] == slot)[1];
                var shape = Only(volume["shapeList"])!;
                var half = CommVector(shape["size"]).Select(value => value / 2).ToArray();
                if ((int?)shape["shapeType"] != 1 || half.Any(value => !float.IsFinite(value) || value <= 0) ||
                    (int?)volume["triggerCountLimit"] != 1 || (bool?)volume["waitSrvRes"] != false)
                    throw new InvalidDataException("The Light Marker trigger is no longer the authored client-evaluated leader box.");

                return new JObject
                {
                    ["slot"] = slot, ["callback"] = callback, ["stage"] = stage, ["center"] = new JArray(CommVector(shape["position"])),
                    ["rotation"] = new JArray(CommVector(shape["rotation"])), ["half"] = new JArray(half),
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
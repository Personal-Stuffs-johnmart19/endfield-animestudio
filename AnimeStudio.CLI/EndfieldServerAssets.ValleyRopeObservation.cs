#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject ValleyRopeObservation(string json)
        {
            const string level = "map01_lv001", questId = "e1m1_q#03", predecessor = "e1m1_q#24", conditionId = "f9830750";
            const ulong scriptId = 2100050052;
            const int scene = 21;
            var story = Data(Path.Combine(json, "MissionRuntimeAsset", "e1m1.json"));
            var quests = story["questDic"];
            var quest = quests?[questId];
            var objective = Only(quest?["objectiveList"]);
            var condition = objective?["condition"];
            var tracking = Only(objective?["trackingInfoList"]);
            if ((string?)story["levelId"] != level || (int?)story["scope"] != 0 || (string?)quest?["rewardId"] != "" ||
                (int?)quest?["objectiveConditionNum"] != 1 || (string?)Only(quest?["prevQuestIdList"]) != predecessor ||
                !MainCondition(condition, conditionId, ServerPlaceholder) || (int?)condition?["_comparer"]?["constValue"] != 0 ||
                (int?)condition?["_progressToCompare"]?["constValue"] != 1 ||
                (string?)tracking?["sceneId"] != level || (string?)tracking?["missionAreaId"] != "e1m1_rope" ||
                (string?)Only(quests?["e1m1_q#34"]?["prevQuestIdList"]) != questId)
                throw Changed("quest objective and tracked approach");

            var layer = Data(Path.Combine(json, "LevelData", level, level + "_lv_data_sub_e1m1.json"));
            var brief = (layer["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(pair => (ulong?)pair[0] == scriptId)?[1];
            var script = Data(Path.Combine(json, "LevelScriptData", level, scriptId + ".json"));
            var activate = Only(script["activeShapeList"]);
            var radius = (float?)activate?["radius"] ?? 0;
            if ((int?)layer["levelIdNum"] != scene || (int?)brief?["levelScriptType"] != 1 || (int?)brief?["maxStage"] != 1 ||
                (ulong?)script["scriptId"] != scriptId || (int?)script["startType"] != 1 ||
                (int?)activate?["type"] != 2 || !(float.IsFinite(radius) && radius > 0))
                throw Changed("manual script and activation sphere");

            var graph = script["actionMap"]?["dataMap"];
            var gate = Node("getterList", 17, "BoolGetterAnd");
            var triggered = Node("getterList", 41, "BooleanCompare");
            var stage = Node("getterList", 16, "IntCompare");
            if ((int?)gate["_valueA"]?["idRef"] != 41 || (int?)gate["_valueB"]?["idRef"] != 16 ||
                (int?)triggered["_valueA"]?["idRef"] != 40 || (bool?)BppcScriptConstant(triggered, "_valueB") != false ||
                (int?)BppcScriptConstant(triggered, "_comparer") != 0 ||
                (string?)Node("getterList", 40, "GetterBool")["_value"]?["path"] != "hasTrigger" ||
                (int?)stage["_valueA"]?["idRef"] != 15 || (int?)BppcScriptConstant(stage, "_valueB") != 0 ||
                (int?)BppcScriptConstant(stage, "_comparer") != 0)
                throw Changed("shared stage-zero one-shot condition");
            _ = Node("getterList", 15, "GetLevelScriptStage");

            return new JObject
            {
                ["sceneId"] = scene, ["scriptId"] = scriptId, ["questId"] = questId, ["conditionId"] = conditionId,
                ["previousQuestId"] = predecessor, ["activeCenter"] = new JArray(CommVector(activate?["offset"])), ["activeRadius"] = radius,
                ["approaches"] = new JArray(
                    Take(80002, "#8b277995", 18, 19, 20, 21, 22, 23, 24, 25, 26),
                    Take(80003, "#036f3bd4", 29, 30, 31, 32, 33, 34, 35, 36, 37)),
            };

            JObject Take(ulong slot, string callback, int header, int fork, int camera, int panorama, int radio, int zoom, int release, int mark, int call)
            {
                var enter = Node("headerList", header, "ScriptEvent_OnLeaderEnterTriggerVolume", fork);
                var turn = Node("actionList", fork, "Split", -1);
                var flag = Node("actionList", mark, "SetBool", call);
                var terminal = Node("actionList", call, "CallServer", -1);
                var cameraFork = Node("actionList", panorama, "Split", -1);
                if ((ulong?)BppcScriptConstant(enter, "_triggerSlotIdFilter") != slot ||
                    (int?)enter["_validate"]?["idRef"] != 17 || (int?)enter["_triggerActiveDuring"] != 0 ||
                    !(((JArray?)turn["_idList"])?.Values<int>().SequenceEqual(new[] { camera, mark }) ?? false) ||
                    (string?)flag["_key"]?["path"] != "hasTrigger" || (int?)flag["_key"]?["paramSource"] != 100 ||
                    (bool?)BppcScriptConstant(flag, "_value") != true || (string?)BppcScriptConstant(terminal, "_eventName") != callback ||
                    (bool?)terminal["_waitForCallback"] != true || (bool?)terminal["_withEventArgs"] != false ||
                    !(((JArray?)cameraFork["_idList"])?.Values<int>().SequenceEqual(new[] { zoom, radio }) ?? false) ||
                    (string?)BppcScriptConstant(Node("actionList", radio, "PlayRadio", -1), "_radioId") != "radio_e1m1_2d5")
                    throw Changed($"approach {slot}");
                _ = Node("actionList", camera, "BlendToCameraTransformWithoutBack", panorama);
                _ = Node("actionList", zoom, "BlendToCameraTransformWithoutBack", release);
                _ = Node("actionList", release, "BlendOutFromCamera", -1);

                var volume = (script["triggerVolumes"] as JArray)?.SingleOrDefault(pair => (ulong?)pair[0] == slot)?[1];
                if ((ulong?)volume?["slotId"] != slot || (int?)volume?["triggerCountLimit"] != 1 ||
                    (bool?)volume?["waitSrvRes"] != false || (bool?)volume?["triggerOnPole"] != false ||
                    volume?["shapeList"] is not JArray { Count: 2 } boxes)
                    throw Changed($"approach trigger {slot}");
                return new JObject { ["slot"] = slot, ["callback"] = callback, ["boxes"] = new JArray(boxes.Select(Box)) };
            }

            static JObject Box(JToken shape)
            {
                var half = CommVector(shape["size"]).Select(n => n * 0.5f).ToArray();
                if ((int?)shape["shapeType"] != 1 || half.Any(n => n <= 0)) throw Changed("trigger box");
                return new JObject
                {
                    ["center"] = new JArray(CommVector(shape["position"])), ["half"] = new JArray(half),
                    ["rotation"] = new JArray(CommVector(shape["rotation"])),
                };
            }

            JToken Node(string list, int id, string kind, int? next = null)
            {
                var node = (graph?[list] as JArray)?.SingleOrDefault(n => (int?)n["_ID"] == id);
                return (string?)node?["$type"] == "Beyond_Gameplay_Actions_" + kind && (next == null || (int?)node?["_nextID"] == next)
                    ? node! : throw Changed($"node {id}");
            }
            static InvalidDataException Changed(string part) => new($"The authored Valley rope observation {part} changed.");
        }
    }
}

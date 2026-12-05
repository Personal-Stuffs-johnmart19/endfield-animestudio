#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject WulingStatueMarker(string json, JToken mission)
        {
            const string map = "map02_lv001", quest = "e5m1_q#18", condition = "1e81a405";
            const string templateId = "int_mazemarker", placementQuest = "e5m1_q#4";
            const ulong actorId = 10100020665;
            const int scene = 101;
            var objective = Condition(mission, "e5m1", 18, 54, "GameConditionServerPlaceHolder");
            var after = Condition(mission, "e5m1", 50, 49, "CombineCondition");
            var tracking = Only(mission["questDic"]![quest]!["objectiveList"]![0]!["trackingInfoList"]);
            if ((string?)objective["uniqueId"] != condition || (int?)Value(objective, "_comparer") != 0 ||
                (int?)Value(objective, "_progressToCompare") != 1 || (string?)tracking?["sceneId"] != map ||
                (string?)after["uniqueId"] != "06b9ce5b")
                throw new InvalidDataException("The Wuling statue mechanism's quest ownership has changed.");

            var layer = Data(Path.Combine(json, "LevelData", map, map + "_lv_data_sub_01.json"));
            var actor = ((JArray)layer["interactives"]!).Single(row => (ulong?)row["levelLogicId"] == actorId);
            var gate = actor["progressLockCondition"]!;
            var position = CommVector(actor["position"]);
            var rotation = CommVector(actor["rotation"]);
            var hint = CommVector(tracking?["trackingPos"]);
            if ((int?)layer["levelIdNum"] != scene || (string?)layer["sceneId"] != map ||
                (string?)actor["entityDataIdKey"] != templateId || (int?)actor["entityType"] != 32 ||
                (bool?)actor["isClientOnly"] != false || (int?)actor["createState"] != 0 || (bool?)actor["isLocked"] != false ||
                (string?)gate["$type"] != "Beyond_Gameplay_SimpleConditionCheckQuestState" ||
                (string?)gate["questId"] != placementQuest || (int?)gate["compareOperator"] != 0 || (int?)gate["compareTarget"] != 3 ||
                Math.Abs(position[0] - hint[0]) > 0.02 || Math.Abs(position[2] - hint[2]) > 0.02)
                throw new InvalidDataException("The statue tracker no longer points at the placed Light Marker.");

            var template = Data(Path.Combine(json, "Interactive", "InteractiveData", "data_" + templateId + ".json"));
            var components = (JArray)template["componentList"]!;
            var observer = components.Single(row => (string?)row["$type"] == "Beyond_Gameplay_Core_TriggerObserverComponentData");
            var simple = components.Single(row => (string?)row["$type"] == "Beyond_Gameplay_Core_InteractSimpleTwoStateComponentData");
            var saved = ((JArray)template["saveProperties"]!).Single(row => (string?)row["key"] == "state")["value"]!;
            var statePropertyId = (int)((JArray)template["propertyIdToKeyMap"]!).OfType<JArray>()
                .Single(pair => (string?)pair[1] == "state")[0]!;
            var observerOverrides = ((JArray)actor["componentProperties"]!).OfType<JArray>()
                .Where(pair => (int?)pair[0] == 0).SelectMany(pair => (JArray)pair[1]!);
            var geometry = new[] { "shape", "size", "center", "interactive_direction_check", "player_direction_check" };
            var offset = FloatVector(observer, "center");
            var half = FloatVector(observer, "size").Select(value => value / 2).ToArray();
            if (Bits(observer, "shape").Single() != 1 || Bits(observer, "interactive_direction_check").Single() != 0 ||
                Bits(observer, "player_direction_check").Single() != 0 || observerOverrides.Any(row => geometry.Contains((string?)row["key"])) ||
                Bits(simple, "destroy_self").Single() != 0 || (int?)saved["type"] != 3 ||
                (int?)Only(saved["valueArray"])?["valueBit64"] != 0 || rotation[0] != 0 || rotation[2] != 0 ||
                offset[0] != 0 || offset[2] != 0 || half.Any(value => !float.IsFinite(value) || value <= 0))
                throw new InvalidDataException("The Light Marker no longer uses the authored interaction box and two-state save property.");

            var nodes = template["dataMap"]!;
            var use = Node("headerList", 13, "EntityEvent_OnUIInteract");
            var request = Node("actionList", 14, "CallServerViaTemplate");
            var changed = Node("headerList", 18, "EntityEvent_OnSavePropertyChanged");
            var switchState = Node("actionList", 19, "SwitchInt");
            var unoffer = ((JArray)nodes["actionList"]!).OfType<JObject>().Single(row => (int?)row["_ID"] == 24);
            var light = Node("actionList", 25, "RaiseCustomEntityEvent");
            if ((int?)Value(use, "_optionIndexFilter") != 1 || !Links(use, request) ||
                (int?)Value(request, "interactiveOpType") != 0 || (int?)request["targetEntity"]?["paramSource"] != 1001 ||
                request["targetState"]?.Type != JTokenType.Null || request["finishIdParam"]?.Type != JTokenType.Null ||
                (string?)Value(changed, "_propertyKey") != "state" || !Links(changed, switchState) ||
                (int?)switchState["_caseValueList"]![1] != 1 || (int?)switchState["_caseIDList"]![1] != 24 ||
                (string?)unoffer["$type"] != "Beyond_Gameplay_UnregisterInteractOption" ||
                (int?)Value(unoffer, "_optionIndex") != 1 || !Links(unoffer, light) || (string?)Value(light, "_eventKey") != "Light")
                throw new InvalidDataException("The Light Marker no longer uses the exact DefaultInteract and lit-state presentation.");

            return new JObject
            {
                ["questId"] = quest, ["conditionId"] = condition, ["placementQuestId"] = placementQuest,
                ["actorId"] = actorId, ["statePropertyId"] = statePropertyId,
                ["center"] = new JArray(position.Zip(offset, (a, b) => a + b)), ["rotation"] = new JArray(rotation),
                ["half"] = new JArray(half),
                ["firstWalk"] = Arrival(19, 18, "e1c28869", "e5m1_007", type: 2),
                ["secondWalk"] = Arrival(49, 19, "ac048513", "e5m1_004", type: 1),
            };

            JObject Arrival(int number, int predecessor, string conditionId, string areaId, int type)
            {
                var entry = Condition(mission, "e5m1", number, predecessor, "ReachDestination");
                var area = Data(Path.Combine(json, "GameplayConfig", "MissionAreaTable.json"))["m_areas"]!["101"]![areaId]!;
                var shape = area["shape"]!;
                if ((string?)entry["uniqueId"] != conditionId || (string?)Value(entry, "_areaId") != areaId ||
                    (string?)Value(entry, "_mapId") != map || (ulong?)area["subDataParentId"] != 10100060000 ||
                    (bool?)area["activeOnTravelLine"] != false || (int?)shape["type"] != type)
                    throw new InvalidDataException("A path out of the Bamboo Grove no longer uses the authored mission volume.");

                var bounds = new JObject();
                if (type == 2)
                {
                    if ((float?)shape["radius"] is not float radius || !float.IsFinite(radius) || radius <= 0)
                        throw new InvalidDataException("The Bamboo Grove route sphere is invalid.");
                    bounds["sphere"] = radius;
                }
                else
                {
                    var euler = CommVector(shape["eulerAngles"]);
                    var extents = CommVector(shape["size"]).Select(value => value / 2).ToArray();
                    if (euler.Any(value => value != 0) || extents.Any(value => !float.IsFinite(value) || value <= 0))
                        throw new InvalidDataException("The Bamboo Grove route box is invalid.");
                    bounds["box"] = new JArray(extents);
                }

                return new JObject
                {
                    ["questId"] = "e5m1_q#" + number, ["conditionId"] = conditionId,
                    ["sceneId"] = scene, ["center"] = new JArray(CommVector(shape["position"])), ["bounds"] = bounds,
                };
            }

            JObject Node(string list, int id, string kind) =>
                ((JArray)nodes[list]!).OfType<JObject>().Single(row => (int?)row["_ID"] == id &&
                    (string?)row["$type"] == "Beyond_Gameplay_Actions_" + kind);

            static bool Links(JToken from, JToken to) => (int?)from["_nextID"] == (int?)to["_ID"];

            static long[] Bits(JToken component, string key) => ((JArray)((JArray)component["propertyList"]!)
                .Single(row => (string?)row["key"] == key)["value"]!["valueArray"]!)
                .Select(value => (long)value["valueBit64"]!).ToArray();

            static float[] FloatVector(JToken component, string key) =>
                Bits(component, key).Select(value => BitConverter.Int32BitsToSingle(unchecked((int)value))).ToArray();
        }
    }
}
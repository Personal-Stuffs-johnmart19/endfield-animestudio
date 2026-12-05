#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject WulingMarkerPuzzle(string json, JToken mission, JObject statue)
        {
            const string map = "map02_lv001", quest = "e5m1_q#50", condition = "06b9ce5b";
            const string stateCondition = "4f27f3f5", puzzleCondition = "eb07846d", callback = "#60f296eb";
            const ulong actorId = 10100020511, scriptId = 10100020022;
            var objective = Condition(mission, "e5m1", 50, 49, "CombineCondition");
            var next = Condition(mission, "e5m1", 51, 50, "CheckLevelScriptPropertyBool");
            var subs = ((JArray)objective["subConditions"]!).OfType<JObject>().ToArray();
            if ((string?)objective["uniqueId"] != condition || (string?)objective["conditionEvalString"] != "{0}and{1}" ||
                subs.Length != 2 || (string?)subs[0]["uniqueId"] != stateCondition || (string?)subs[1]["uniqueId"] != puzzleCondition ||
                ConditionType(subs[0]) != "InteractiveCheckInt" || ConditionType(subs[1]) != "CheckLevelScriptPropertyBool" ||
                (ulong?)Value(subs[0], "_entityId")?["logicId"] != actorId || (bool?)Value(subs[0], "_entityId")?["useSlotId"] != false ||
                (string?)Value(subs[0], "_levelId") != map || (string?)Value(subs[1], "_mapId") != map ||
                (string?)Value(subs[0], "_key") != "state" || (int?)Value(subs[0], "_compareValue") != 1 ||
                (ulong?)Value(subs[1], "_scriptId")?["scriptId"] != scriptId || (string?)Value(subs[1], "_key") != "puzzle" ||
                (bool?)Value(subs[1], "_value") != true || subs.Any(row => (int?)Value(row, "_comparer") != 0) ||
                (string?)next["uniqueId"] != "c82ad3ed" || (ulong?)Value(next, "_scriptId")?["scriptId"] != 10100020023)
                throw new InvalidDataException("The Bamboo Grove puzzle no longer combines its placed marker and the shared script boolean.");

            var layer = Data(Path.Combine(json, "LevelData", map, map + "_lv_data_sub_01.json"));
            var brief = ((JArray)layer["levelScriptBriefDataDict"]!).OfType<JArray>().Single(pair => (ulong?)pair[0] == scriptId)[1];
            var puzzle = ((JArray)brief["properties"]!).Single(row => (string?)row["key"] == "puzzle")["value"]!;
            var propertyId = (int)((JArray)brief["propertyIdToKeyMap"]!).OfType<JArray>()
                .Single(pair => (string?)pair[1] == "puzzle")[0]!;
            var markerOrder = ((JArray)brief["properties"]!).Single(row => (string?)row["key"] == "puzzle_markers")["value"]!;
            var actor = ((JArray)layer["interactives"]!).Single(row => (ulong?)row["levelLogicId"] == actorId);
            var gate = actor["progressLockCondition"]!;
            var rotation = CommVector(actor["rotation"]);
            var center = CommVector(actor["position"]);
            var statueActor = ((JArray)layer["interactives"]!).Single(row => (ulong?)row["levelLogicId"] == (ulong?)statue["actorId"]);
            var statuePosition = CommVector(statueActor["position"]);
            var offset = ((JArray)statue["center"]!).Values<float>().Zip(statuePosition, (a, b) => a - b).ToArray();
            var geometry = new[] { "shape", "size", "center", "interactive_direction_check", "player_direction_check" };
            var untouched = ((JArray)actor["componentProperties"]!).OfType<JArray>()
                .Where(pair => (int?)pair[0] == 0).SelectMany(pair => (JArray)pair[1]!);
            if ((int?)puzzle["type"] != 1 || (int?)Only(puzzle["valueArray"])?["valueBit64"] != 0 || propertyId != 7 ||
                (ulong?)markerOrder["valueArray"]?[0]?["valueBit64"] != actorId || (int?)brief["levelScriptType"] != 1 ||
                (string?)actor["entityDataIdKey"] != (string?)statueActor["entityDataIdKey"] ||
                (int?)actor["entityType"] != 32 || (int?)actor["createState"] != 0 || (bool?)actor["isClientOnly"] != false ||
                (bool?)actor["isLocked"] != false || (string?)gate["$type"] != "Beyond_Gameplay_SimpleConditionCheckQuestState" ||
                (int?)gate["compareOperator"] != 0 || (int?)gate["compareTarget"] != 3 || (string?)gate["questId"] != (string?)statue["placementQuestId"] ||
                untouched.Any(row => geometry.Contains((string?)row["key"])) || rotation[0] != 0 || rotation[2] != 0)
                throw new InvalidDataException("The Bamboo Grove puzzle actor no longer uses the mounted two-state marker.");

            var script = Data(Path.Combine(json, "LevelScriptData", map, scriptId + ".json"));
            var nodes = script["actionMap"]!["dataMap"]!;
            var branch = Node("headerList", 142, "EntityEvent_OnUIInteract");
            var split = Node("actionList", 143, "Split");
            var moveFirst = Node("actionList", 144, "MoveBambooNext");
            var wait = Node("actionList", 145, "WaitForSeconds");
            var moveSecond = Node("actionList", 146, "MoveBambooNext");
            var report = Node("actionList", 147, "CallServer");
            var camera = Node("actionList", 150, "LevelCameraLookAt");
            var cameraWait = Node("actionList", 151, "WaitForSeconds");
            var cameraEnd = Node("actionList", 152, "RemoveCameraControlState");
            if ((ulong?)Value(branch, "_targetEntity")?["logicId"] != actorId ||
                (bool?)Value(branch, "_targetEntity")?["useSlotId"] != false || (int?)branch["_triggerTarget"] != 1 ||
                (int?)Value(branch, "_optionIndexFilter") != 1 || !Links(branch, split) ||
                !((JArray)split["_idList"]!).Values<int>().SequenceEqual(new[] { 144, 150 }) ||
                !Links(moveFirst, wait) || !Links(wait, moveSecond) || !Links(moveSecond, report) ||
                !Links(camera, cameraWait) || !Links(cameraWait, cameraEnd) ||
                !Platform(moveFirst, 40071) || !Platform(moveSecond, 40072) || (float?)Value(wait, "_seconds") != 1 ||
                (string?)Value(report, "_eventName") != callback || (bool?)report["_useCustomEvent"] != false ||
                (bool?)report["_withEventArgs"] != false || (bool?)report["_waitForCallback"] != true)
                throw new InvalidDataException("The Bamboo Grove option no longer moves both bamboo platforms before its exact callback.");

            return new JObject
            {
                ["questId"] = quest, ["conditionId"] = condition,
                ["stateConditionId"] = stateCondition, ["puzzleConditionId"] = puzzleCondition,
                ["actorId"] = actorId, ["statePropertyId"] = statue["statePropertyId"]!.DeepClone(),
                ["scriptId"] = scriptId, ["propertyId"] = propertyId, ["callback"] = callback,
                ["center"] = new JArray(center.Zip(offset, (a, b) => a + b)), ["rotation"] = new JArray(rotation),
                ["half"] = statue["half"]!.DeepClone(),
            };

            JObject Node(string list, int id, string kind) =>
                ((JArray)nodes[list]!).OfType<JObject>().Single(row => (int?)row["_ID"] == id &&
                    (string?)row["$type"] == "Beyond_Gameplay_Actions_" + kind);

            static bool Links(JToken from, JToken to) => (int?)from["_nextID"] == (int?)to["_ID"];

            static string ConditionType(JToken value) =>
                ((string)value["$type"]!).Split(',')[0].Split('.').Last();

            bool Platform(JObject move, int slot)
            {
                var target = Value(move, "entity");
                var placement = ((JArray)script["interactives"]!).OfType<JArray>().Single(pair => (int?)pair[0] == slot)[1];
                return (int?)target?["slotId"] == slot && (bool?)target?["useSlotId"] == true &&
                    (ulong?)placement["belongLevelScriptId"] == scriptId && (string?)placement["entityDataIdKey"] == "int_move_bamboo" &&
                    (int?)placement["createState"] == 0;
            }
        }
    }
}
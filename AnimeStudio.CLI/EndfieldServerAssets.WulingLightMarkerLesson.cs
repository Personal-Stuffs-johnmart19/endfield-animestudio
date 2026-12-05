#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject WulingLightMarkerLesson(string json, JToken mission)
        {
            const string map = "map02_lv001", previous = "e5m1_q#46", quest = "e5m1_q#53", condition = "1086bf9e";
            const string callback = "#3a318bde", propertyName = "lightmarker_teach";
            const ulong actorId = 10100020618, scriptId = 10100020022;
            var objective = Condition(mission, "e5m1", 53, 46, "CheckLevelScriptPropertyBool");
            var next = Condition(mission, "e5m1", 54, 53, "GameConditionServerPlaceHolder");
            var tracking = Only(mission["questDic"]![quest]!["objectiveList"]![0]!["trackingInfoList"]);
            if ((string?)objective["uniqueId"] != condition || (string?)Value(objective, "_mapId") != map ||
                (ulong?)Value(objective, "_scriptId")?["scriptId"] != scriptId || (string?)Value(objective, "_key") != propertyName ||
                (bool?)Value(objective, "_value") != true || (int?)Value(objective, "_comparer") != 0 ||
                (string?)next["uniqueId"] != "0f914e40" || (string?)tracking?["sceneId"] != map)
                throw new InvalidDataException("The Light Marker lesson no longer watches the authored puzzle boolean.");

            var layer = Data(Path.Combine(json, "LevelData", map, map + "_lv_data_sub_01.json"));
            var brief = ((JArray)layer["levelScriptBriefDataDict"]!).OfType<JArray>().Single(pair => (ulong?)pair[0] == scriptId)[1];
            var property = ((JArray)brief["properties"]!).Single(row => (string?)row["key"] == propertyName)["value"]!;
            var propertyId = (int)((JArray)brief["propertyIdToKeyMap"]!).OfType<JArray>()
                .Single(pair => (string?)pair[1] == propertyName)[0]!;
            if ((int?)property["type"] != 1 || (long?)Only(property["valueArray"])?["valueBit64"] != 0 ||
                (int?)layer["levelIdNum"] != 101 || (string?)layer["sceneId"] != map || (int?)brief["levelScriptType"] != 1)
                throw new InvalidDataException("The Light Marker lesson no longer initializes a mounted boolean property.");

            var actor = ((JArray)layer["interactives"]!).Single(row => (ulong?)row["levelLogicId"] == actorId);
            var gate = actor["progressLockCondition"]!;
            var position = CommVector(actor["position"]);
            var indicator = CommVector(tracking?["trackingPos"]);
            if ((string?)actor["entityDataIdKey"] != "int_mazemarker" || (int?)actor["entityType"] != 32 ||
                (bool?)actor["isClientOnly"] != false || (int?)actor["createState"] != 0 ||
                (string?)gate["$type"] != "Beyond_Gameplay_SimpleConditionCheckQuestState" ||
                (string?)gate["questId"] != previous || (int?)gate["compareOperator"] != 0 || (int?)gate["compareTarget"] != 3 ||
                Math.Abs(position[0] - indicator[0]) > 0.01 || Math.Abs(position[2] - indicator[2]) > 0.01)
                throw new InvalidDataException("The quest tracker no longer points at the Light Marker locked by the completed walkthrough.");

            var script = Data(Path.Combine(json, "LevelScriptData", map, scriptId + ".json"));
            var nodes = script["actionMap"]!["dataMap"]!;
            var interact = Node("headerList", 183, "EntityEvent_OnUIInteract");
            var split = Node("actionList", 184, "Split");
            var moveFirst = Node("actionList", 185, "MoveBambooNext");
            var wait = Node("actionList", 186, "WaitForSeconds");
            var moveSecond = Node("actionList", 187, "MoveBambooNext");
            var report = Node("actionList", 188, "CallServer");
            if ((ulong?)Value(interact, "_targetEntity")?["logicId"] != actorId ||
                (bool?)Value(interact, "_targetEntity")?["useSlotId"] != false || (int?)interact["_triggerTarget"] != 1 ||
                (int?)Value(interact, "_optionIndexFilter") != 1 || !Links(interact, split) ||
                !Includes(split, moveFirst) || !Includes(split, report) || !Links(moveFirst, wait) || !Links(wait, moveSecond) ||
                (bool?)Value(moveFirst, "entity")?["useSlotId"] != true || (int?)Value(moveFirst, "entity")?["slotId"] != 40026 ||
                (bool?)Value(moveSecond, "entity")?["useSlotId"] != true || (int?)Value(moveSecond, "entity")?["slotId"] != 40033 ||
                (string?)Value(report, "_eventName") != callback || (bool?)report["_withEventArgs"] != false ||
                (bool?)report["_useCustomEvent"] != false || (bool?)report["_waitForCallback"] != true)
                throw new InvalidDataException("The native Light Marker option no longer moves its two bamboo groups and reports its exact interaction.");

            return new JObject
            {
                ["questId"] = quest, ["conditionId"] = condition, ["actorId"] = actorId, ["scriptId"] = scriptId,
                ["propertyId"] = propertyId, ["position"] = new JArray(position), ["callback"] = callback,
            };

            JObject Node(string list, int id, string kind) =>
                ((JArray)nodes[list]!).OfType<JObject>().Single(row => (int?)row["_ID"] == id &&
                    (string?)row["$type"] == "Beyond_Gameplay_Actions_" + kind);

            static bool Links(JObject from, JObject to) => (int?)from["_nextID"] == (int?)to["_ID"];

            static bool Includes(JObject split, JObject action) =>
                ((JArray)split["_idList"]!).Any(id => (int?)id == (int?)action["_ID"]);
        }
    }
}
#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject ValleyBaseTerminal(string json, string level, JToken story, JToken layer)
        {
            const ulong switchId = 2100020291, gateId = 2100020290, scriptId = 2100050075;
            const string switchTemplate = "int_switch_common", gateTemplate = "int_telescopic";
            const string questId = "e1m1_q#26", conditionId = "bd63f63a", predecessor = "e1m1_q#25";
            const string placementQuest = "e1m1_q#46", watchTask = "3db7be30", watchCondition = "9a8e84ed";
            var quests = story["questDic"];
            var quest = quests?[questId];
            var objective = Only(quest?["objectiveList"]);
            var condition = objective?["condition"];
            var tracker = Only(objective?["trackingInfoList"]);
            var next = quests?["e1m1_q#05"];
            var placement = quests?[placementQuest];
            if ((string?)Only(quest?["prevQuestIdList"]) != predecessor || (string?)quest?["rewardId"] != "" ||
                (int?)quest?["objectiveConditionNum"] != 1 || !MainCondition(condition, conditionId, ServerPlaceholder) ||
                (int?)condition?["_comparer"]?["constValue"] != 0 || (int?)condition?["_progressToCompare"]?["constValue"] != 1 ||
                (string?)tracker?["sceneId"] != level || (int?)tracker?["entityLogicId"] != 20291 ||
                (bool?)tracker?["trackScriptEntity"] != false || (bool?)tracker?["useFilterCondition"] != false ||
                (string?)Only(next?["prevQuestIdList"]) != questId || (int?)placement?["objectiveConditionNum"] != 0 ||
                (string?)Only(placement?["prevQuestIdList"]) != "e1m1_q#55")
                throw Changed("quest ownership");

            var registry = Data(Path.Combine(json, "GameplayConfig", "WorldEntityRegistry.json"))["worldEntityBriefInfos"];
            var (switchRow, sourceKey, sourceData) = Actor(switchId, switchTemplate);
            var (_, targetKey, _) = Actor(gateId, gateTemplate);
            var trigger = Component(sourceData, "TriggerObserverComponentData")?["propertyList"];
            var reach = Float(Property(trigger, "radius"), 5, 1, 0);
            var center = Property(trigger, "center");
            var yOffset = Float(center, 11, 3, 1);
            var overrides = Pair(switchRow["componentProperties"], 156);
            if (!BitsMatch(Property(trigger, "shape"), 3, 2) || !(reach > 0 && float.IsFinite(reach)) ||
                !float.IsFinite(yOffset) || Float(center, 11, 3, 0) != 0 || Float(center, 11, 3, 2) != 0 ||
                Component(sourceData, "InteractiveSwitchCommonNoElectricComponentData") == null ||
                !BitsMatch(Property(overrides, "is_do_once"), 1, 1) ||
                !BitsMatch(Property(overrides, "target_list"), 14, (long)gateId))
                throw Changed("one-shot linked switch or interaction sphere");

            var script = Data(Path.Combine(json, "LevelScriptData", level, scriptId + ".json"));
            var refs = Data(Path.Combine(json, "LevelData", level, level + "_lv_data_sub_e1m1.json"));
            var scriptPlacement = Pair(refs["levelScriptBriefDataDict"], (long)scriptId);
            var watch = Pair(Pair(script["taskMap"], watchTask)?["conditionDict"], watchCondition)?["condition"];
            if ((ulong?)script["scriptId"] != scriptId ||
                !(scriptPlacement?["interactiveActiveRiskEntityIdList"]?.Values<ulong>().Contains(switchId) ?? false) ||
                (string?)watch?["$type"] != "Beyond_Gameplay_InteractiveCheckInt" ||
                (ulong?)watch?["_entityId"]?["constValue"]?["logicId"] != switchId ||
                (bool?)watch?["_entityId"]?["constValue"]?["useSlotId"] != false ||
                (string?)watch?["_key"]?["constValue"] != "state" ||
                (int?)watch?["_comparer"]?["constValue"] != 0 || (int?)watch?["_compareValue"]?["constValue"] != 1)
                throw Changed("world script switch condition");

            return new JObject
            {
                ["placementQuest"] = placementQuest, ["switchId"] = switchId, ["gateId"] = gateId,
                ["switchStateKey"] = sourceKey, ["gateStateKey"] = targetKey,
                ["radius"] = reach, ["yOffset"] = yOffset,
            };

            (JToken Row, int StateKey, JToken Template) Actor(ulong id, string templateId)
            {
                var row = (layer["interactives"] as JArray)?.SingleOrDefault(entry => (ulong?)entry["levelLogicId"] == id);
                var registered = registry?[id.ToString(System.Globalization.CultureInfo.InvariantCulture)];
                var gate = row?["progressLockCondition"];
                var template = Data(Path.Combine(json, "Interactive", "InteractiveData", "data_" + templateId + ".json"));
                var key = (template["propertyIdToKeyMap"] as JArray)?.SingleOrDefault(pair => (string?)pair[1] == "state")?[0];
                if (row == null || (string?)row["entityDataIdKey"] != templateId || (string?)registered?["detailId"] != templateId ||
                    (int?)row["entityType"] != 32 || (int?)registered?["entityType"] != 32 ||
                    (int?)row["createState"] != 0 || (bool?)row["isClientOnly"] != false ||
                    (ulong?)row["dependencyGroupId"] != gateId || !SameVector(row["position"], registered?["position"]))
                    throw Changed($"placement of {id}");
                if ((bool?)row["isLocked"] != false ||
                    ((layer["interactiveLockData"] as JArray)?.Any(lockRow => (ulong?)lockRow["logicIdGlobal"] == id) ?? true) ||
                    (string?)gate?["$type"] != "Beyond_Gameplay_SimpleConditionCheckQuestState" ||
                    (string?)gate?["questId"] != placementQuest || (int?)gate?["compareOperator"] != 0 || (int?)gate?["compareTarget"] != 3)
                    throw Changed($"quest lock of {id}");
                if ((string?)template["id"] != templateId || (int?)key is not > 0 ||
                    !BitsMatch(Property(row["properties"], "state"), 3, 0) ||
                    !BitsMatch(Property(template["saveProperties"], "state"), 3, 0))
                    throw Changed($"default property of {id}");
                return (row, (int)key!, template);
            }

            static JToken? Pair(JToken? entries, JToken key) => (entries as JArray)?.SingleOrDefault(pair =>
                pair is JArray { Count: 2 } && JToken.DeepEquals(pair[0], key))?[1];
            static JToken? Component(JToken template, string name) => (template["componentList"] as JArray)?
                .SingleOrDefault(component => (string?)component["$type"] == "Beyond_Gameplay_Core_" + name);
            static JToken? Property(JToken? entries, string key) => (entries as JArray)?
                .SingleOrDefault(entry => (string?)entry["key"] == key)?["value"];
            static bool BitsMatch(JToken? row, int type, long value) => (int?)row?["type"] == type &&
                (long?)Only(row?["valueArray"])?["valueBit64"] == value;
            static float Float(JToken? row, int type, int count, int index) =>
                (int?)row?["type"] == type && row?["valueArray"] is JArray array && array.Count == count &&
                (int?)array[index]["valueBit64"] is int bits ? BitConverter.Int32BitsToSingle(bits) : float.NaN;
            static bool SameVector(JToken? left, JToken? right) => new[] { "x", "y", "z" }.All(axis =>
                (double?)left?[axis] is double a && (double?)right?[axis] is double b && Math.Abs(a - b) <= 0.001);
            static InvalidDataException Changed(string field) => new($"The Valley base terminal {field} changed.");
        }
    }
}

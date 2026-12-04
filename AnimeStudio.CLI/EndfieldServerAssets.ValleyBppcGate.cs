#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject ValleyBppcGate(string tableDir, string jsonDir)
        {
            const string missionId = "e1m3";
            const string levelId = "map01_lv001";
            const int sceneId = 21;
            const string accessQuest = "e1m3_q#10";
            const string repairQuest = "e1m3_q#11";
            const string openQuest = "e1m3_q#55";
            const ulong doorId = 2100021157;
            const ulong switchId = 2100021158;
            const string doorTemplate = "int_fix_map01_lv001_destroyed_door";
            const string switchTemplate = "int_switch_lock";
            const string submitId = "submit_e1m3_crystalshell";
            const string itemId = "item_crystal_shell";
            var missionFile = Path.Combine(jsonDir, "MissionRuntimeAsset", missionId + ".json");
            if (!File.Exists(missionFile))
                return new JObject { ["gate"] = JValue.CreateNull() };

            var mission = Data(missionFile);
            var mainPath = mission["mainPathQuests"] as JArray;
            var accessIndex = Array.IndexOf(mainPath?.Values<string>().ToArray() ?? Array.Empty<string>(), accessQuest);
            if ((string?)mission["missionId"] != missionId || (string?)mission["levelId"] != levelId ||
                (int?)mission["scope"] != 0 || accessIndex < 0 ||
                !mainPath!.Values<string>().Skip(accessIndex + 1).Take(2).SequenceEqual(new[] { repairQuest, openQuest }))
                throw new InvalidDataException("The Valley BPPC gate main quest sequence changed.");
            var quests = Pairs(mission["questDic"], missionFile).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var repair = Quest(repairQuest, accessQuest, "b8941d73", 21157);
            var open = Quest(openQuest, repairQuest, "2a415da4", 21158);

            var scene = Data(Path.Combine(jsonDir, "LevelConfig", levelId + ".json"));
            var layer = Data(Path.Combine(jsonDir, "LevelData", levelId, levelId + "_lv_data_sub_02.json"));
            if ((string?)scene["m_id"] != levelId || (int?)scene["m_idNum"] != sceneId || (int?)scene["m_scope"] != 1 ||
                (bool?)scene["m_isDimensionLevel"] != false || (string?)layer["sceneId"] != levelId || (int?)layer["levelIdNum"] != sceneId)
                throw new InvalidDataException("The Valley BPPC gate is no longer in the MAIN Valley scene.");
            var registryPath = Path.Combine(jsonDir, "GameplayConfig", "WorldEntityRegistry.json");
            var registry = Data(registryPath)["worldEntityBriefInfos"];
            var door = Actor(doorId, doorTemplate, 3, 5f, 0f);
            var switchActor = Actor(switchId, switchTemplate, 1, 1.2f, 0.2f);

            var switchOverrides = FindPlaced(switchId)["componentProperties"] as JArray;
            var bound = switchOverrides?.SingleOrDefault(pair => pair is JArray { Count: 2 } && (int?)pair[0] == 162)?[1];
            if (!BitsMatch(Property(bound, "is_do_once"), 1, 1L) ||
                !BitsMatch(Property(bound, "target_list"), 14, (long)doorId))
                throw new InvalidDataException("The Valley BPPC switch is no longer one-shot with the repaired door as its only target.");

            var submit = Data(Path.Combine(tableDir, "SubmitItem.json"))[submitId];
            var term = Only(submit?["paramData"]);
            var item = Data(Path.Combine(tableDir, "ItemTable.json"))[itemId];
            var itemType = Data(Path.Combine(tableDir, "ItemTypeTable.json"))["8"];
            if ((string?)submit?["submitId"] != submitId || (int?)term?["type"] != 1 ||
                term?["paramList"] is not JArray { Count: 2 } parameters ||
                (string?)Only(parameters[0]["valueStringList"]) != itemId || (int?)Only(parameters[1]["valueIntList"]) != 5 ||
                (int?)parameters[0]["valueType"] != 0 || (int?)parameters[1]["valueType"] != 0 ||
                (int?)parameters[0]["realType"] != 0 || (int?)parameters[1]["realType"] != 0 ||
                (string?)item?["id"] != itemId || (int?)item["type"] != 8 || (int?)item["maxBackpackStackCount"] is not >= 5 ||
                (int?)itemType?["itemType"] != 8 || (int?)itemType["storageSpace"] != 3)
                throw new InvalidDataException("The Valley BPPC gate no longer takes exactly five stackable Origocrust.");

            return new JObject
            {
                ["gate"] = new JObject
                {
                    ["missionId"] = missionId, ["sceneId"] = sceneId, ["repair"] = repair, ["open"] = open,
                    ["door"] = door, ["switchActor"] = switchActor, ["submitId"] = submitId, ["itemId"] = itemId,
                    ["count"] = (int)parameters[1]["valueIntList"]![0]!,
                },
            };

            JObject Quest(string id, string predecessor, string conditionId, int trackedActor)
            {
                var quest = quests.GetValueOrDefault(id);
                var objective = Only(quest?["objectiveList"]);
                var condition = objective?["condition"];
                var tracking = Only(objective?["trackingInfoList"]);
                if ((string?)quest?["questId"] != id || (bool?)quest["overrideLevelId"] != false ||
                    (string?)quest["rewardId"] != "" || (int?)quest["objectiveConditionNum"] != 1 ||
                    (string?)Only(quest["prevQuestIdList"]) != predecessor ||
                    (string?)condition?["$type"] != ServerPlaceholder || (string?)condition["uniqueId"] != conditionId ||
                    (int?)condition["scopeMask"] != 1 || (bool?)condition["useCurrentScope"] != false ||
                    (bool?)condition["useGraphScope"] != true || (int?)condition["_comparer"]?["constValue"] != 0 ||
                    (int?)condition["_progressToCompare"]?["constValue"] != 1 ||
                    (string?)tracking?["$type"] != "Beyond.Gameplay.EntityTrackingInfo, Gameplay.Beyond" ||
                    (string?)tracking["sceneId"] != levelId || (bool?)tracking["useFilterCondition"] != false ||
                    (bool?)tracking["trackScriptEntity"] != false || (int?)tracking["entityLogicId"] != trackedActor)
                    throw new InvalidDataException($"The Valley BPPC gate quest {id} no longer matches its objective and tracked actor.");
                return new JObject { ["questId"] = id, ["conditionId"] = conditionId, ["predecessor"] = predecessor };
            }

            JToken FindPlaced(ulong actorId) => (layer["interactives"] as JArray)?.SingleOrDefault(row => (ulong?)row["levelLogicId"] == actorId)
                ?? throw new InvalidDataException($"The Valley BPPC interactive {actorId} is missing.");

            JObject Actor(ulong actorId, string templateId, int unlockType, float expectedRadius, float expectedYOffset)
            {
                var placed = FindPlaced(actorId);
                var gate = placed["progressLockCondition"];
                var row = registry?[actorId.ToString(CultureInfo.InvariantCulture)];
                var locks = (layer["interactiveLockData"] as JArray)?.SingleOrDefault(entry => (ulong?)entry["logicIdGlobal"] == actorId);
                var gameplayLock = Only(locks?["locks"]);
                var template = Data(Path.Combine(jsonDir, "Interactive", "InteractiveData", "data_" + templateId + ".json"));
                var keyId = Pairs(template["propertyKeyToIdMap"], templateId).SingleOrDefault(pair => pair.Key == "state").Value;
                var placedState = Property(placed["properties"], "state");
                var observer = (template["componentList"] as JArray)?.SingleOrDefault(component =>
                    (string?)component["$type"] == "Beyond_Gameplay_Core_TriggerObserverComponentData")?["propertyList"];
                var radius = Float(Bits(Property(observer, "radius"), 5, 1), 0);
                var center = Bits(Property(observer, "center"), 11, 3);
                var yOffset = Float(center, 1);
                if ((string?)placed["entityDataIdKey"] != templateId || (int?)placed["entityType"] != 32 ||
                    (int?)placed["createState"] != 0 || (bool?)placed["isClientOnly"] != false || (bool?)placed["isLocked"] != false ||
                    (ulong?)placed["dependencyGroupId"] != doorId || (string?)gate?["$type"] != "Beyond_Gameplay_SimpleConditionCheckQuestState" ||
                    (string?)gate["questId"] != accessQuest || (int?)gate["compareOperator"] != 0 || (int?)gate["compareTarget"] != 3 ||
                    (string?)row?["detailId"] != templateId || (int?)row["entityType"] != 32 ||
                    !SameVector(placed["position"], row["position"]) || !SameVector(placed["rotation"], row["rotation"]) ||
                    (int?)gameplayLock?["unlockType"] != unlockType || (string?)gameplayLock["submitId"] != (unlockType == 3 ? submitId : null) ||
                    (bool?)gameplayLock["skipSubmitBoard"] != false || (string?)template["id"] != templateId || (int?)keyId != 2 ||
                    !BitsMatch(Property(template["saveProperties"], "state"), 3, 0L) ||
                    (placedState != null && !BitsMatch(placedState, 3, 0L)) ||
                    !BitsMatch(Property(observer, "shape"), 3, 2L) || radius != expectedRadius || yOffset != expectedYOffset ||
                    Float(center, 0) != 0f || Float(center, 2) != 0f)
                    throw new InvalidDataException($"The Valley BPPC interactive {actorId} no longer matches its placement, lock, state or observer.");
                if (actorId == switchId && (template["componentList"] as JArray)?.Count(component =>
                    (string?)component["$type"] == "Beyond_Gameplay_Core_InteractiveSwitchLockComponentData") != 1)
                    throw new InvalidDataException("The Valley BPPC switch template no longer has its SwitchLock component.");
                return new JObject
                {
                    ["actorId"] = actorId, ["templateId"] = templateId, ["stateKey"] = (int)keyId!,
                    ["radius"] = radius, ["yOffset"] = yOffset,
                };
            }

            static JToken? Only(JToken? value) => value is JArray { Count: 1 } array ? array[0] : null;
            static JToken? Property(JToken? properties, string name) => (properties as JArray)?.SingleOrDefault(entry =>
                (string?)entry["key"] == name)?["value"];
            static JArray? Bits(JToken? property, int type, int count) =>
                (int?)property?["type"] == type && property["valueArray"] is JArray values && values.Count == count ? values : null;
            static bool BitsMatch(JToken? property, int type, long bits) =>
                (long?)Bits(property, type, 1)?[0]?["valueBit64"] == bits;
            static float Float(JArray? values, int index) => (int?)values?[index]?["valueBit64"] is int bits
                ? BitConverter.Int32BitsToSingle(bits) : float.NaN;
            static bool SameVector(JToken? left, JToken? right) => new[] { "x", "y", "z" }.All(axis =>
                (double?)left?[axis] is double a && (double?)right?[axis] is double b && Math.Abs(a - b) <= 0.001);
        }
    }
}

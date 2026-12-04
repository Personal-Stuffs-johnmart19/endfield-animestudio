#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private const string BridgeInspectionQuest = BridgeReturnSuccessor;
        private const string BridgeInspectionCondition = "2d879c53";
        private const string BridgeInspectionEvent = "#d41cca92";
        private const ulong BridgeInspectionScript = 2100170003;
        private const ulong BridgeSwitchActor = 2100021144;
        private const string BridgeSwitchTemplate = "int_switch_electric";
        private const int BridgeInspectionProperty = 7;
        private const int BridgeSwitchPowerProperty = 6;
        private const string BridgeRepairQuest = "e1m4_q#16";
        private const string BridgeRepairCondition = "b53c8baf";
        private const string BridgeRepairFollowUp = "e1m4_q#17";

        internal static JObject ValleyBridgeInspection(string tableDir, string jsonDir, string storyDir)
        {
            var result = new JObject { ["route"] = JValue.CreateNull() };
            var missionPath = Path.Combine(jsonDir, "MissionRuntimeAsset", BridgeMission + ".json");
            if (!File.Exists(missionPath)) return result;

            var mission = Data(missionPath);
            var quests = Pairs(mission["questDic"], missionPath).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var path = (mission["mainPathQuests"] as JArray)?.Values<string>().ToArray() ?? Array.Empty<string>();
            var quest = quests.GetValueOrDefault(BridgeInspectionQuest);
            if (quest == null && !path.Contains(BridgeInspectionQuest)) return result;
            var objective = Only(quest?["objectiveList"]);
            var track = Only(objective?["trackingInfoList"]);
            if ((string?)mission["missionId"] != BridgeMission || (string?)mission["levelId"] != BridgeLevel || (int?)mission["scope"] != 0 ||
                !path.Skip(4).Take(4).SequenceEqual(new[] { BridgeWaveFollowUpQuest, BridgeInspectionQuest, BridgeRepairQuest, BridgeRepairFollowUp }) ||
                !BridgeChainQuest(quests.GetValueOrDefault(BridgeWaveFollowUpQuest), BridgeWaveFollowUpQuest, BridgeWaveQuest, 0) ||
                !BridgeChainQuest(quest, BridgeInspectionQuest, BridgeWaveFollowUpQuest, 1) ||
                !BridgeSwitchBool(objective?["condition"], BridgeInspectionCondition, "InteractByMission") ||
                (string?)track?["$type"] != "Beyond.Gameplay.EntityTrackingInfo, Gameplay.Beyond" ||
                (string?)track["sceneId"] != BridgeLevel || (int?)track["entityLogicId"] != 21144 ||
                (bool?)track["trackScriptEntity"] != false || (bool?)track["useFilterCondition"] != false)
                throw new InvalidDataException("The Valley bridge inspection no longer tracks the authored switch after the return dialogue.");

            var scene = Data(Path.Combine(jsonDir, "LevelConfig", BridgeLevel + ".json"));
            var layerPath = Path.Combine(jsonDir, "LevelData", BridgeLevel);
            var missionLayer = Data(Path.Combine(layerPath, BridgeLevel + "_lv_data_sub_e1m4.json"));
            var actorLayer = Data(Path.Combine(layerPath, BridgeLevel + "_lv_data_sub_02.json"));
            if ((string?)scene["m_id"] != BridgeLevel || (int?)scene["m_idNum"] != BridgeScene ||
                (int?)scene["m_scope"] != 1 || (bool?)scene["m_isDimensionLevel"] != false ||
                (string?)missionLayer["sceneId"] != BridgeLevel || (int?)missionLayer["levelIdNum"] != BridgeScene ||
                (string?)actorLayer["sceneId"] != BridgeLevel || (int?)actorLayer["levelIdNum"] != BridgeScene)
                throw new InvalidDataException("The Valley bridge switch is no longer in its authored MAIN scene.");

            var script = BridgeInspectionScriptData(jsonDir, missionLayer, BridgeInspectionScript, 0, 1063569635127375188L, out var brief);
            var keys = (brief["propertyIdToKeyMap"] as JArray)?.ToDictionary(pair => (int)pair[0]!, pair => (string)pair[1]!);
            if ((ulong?)Only(brief["interactiveActiveRiskEntityIdList"]) != BridgeSwitchActor ||
                keys?.GetValueOrDefault(BridgeInspectionProperty) != "InteractByMission" ||
                keys.GetValueOrDefault(BridgeSwitchPowerProperty) != "Check_HasPower" ||
                !BitProperty(brief["properties"], "InteractByMission", 1, 0) || !BitProperty(brief["properties"], "Check_HasPower", 1, 0))
                throw new InvalidDataException("The bridge switch script lost its actor dependency or separate inspection and power flags.");
            ValidateBridgeInspectionAction(script);
            var (startCenter, startRadius) = BridgeInspectionSphere(script["startShapeList"], 10f);
            var (activationCenter, activationRadius) = BridgeInspectionSphere(script["activeShapeList"], 125f);
            if (!startCenter.SequenceEqual(activationCenter))
                throw new InvalidDataException("The bridge switch's start and active spheres no longer share the authored center.");

            var actor = (actorLayer["interactives"] as JArray)?.SingleOrDefault(row => (ulong?)row["levelLogicId"] == BridgeSwitchActor);
            var briefActor = Data(Path.Combine(jsonDir, "GameplayConfig", "WorldEntityRegistry.json"))
                ["worldEntityBriefInfos"]?[FormattableString.Invariant($"{BridgeSwitchActor}")];
            var actorGate = actor?["progressLockCondition"];
            const string actorUnlockMission = "e1m3";
            if ((string?)actor?["entityDataIdKey"] != BridgeSwitchTemplate || (int?)actor["entityType"] != 32 ||
                (int?)actor["createState"] != 0 || (bool?)actor["isLocked"] != false || (ulong?)actor["belongLevelScriptId"] != 0 ||
                (bool?)actor["isClientOnly"] != false || (int?)briefActor?["entityType"] != 32 || (string?)briefActor["detailId"] != BridgeSwitchTemplate ||
                (string?)actorGate?["$type"] != "Beyond_Gameplay_SimpleConditionCheckMissionState" ||
                (string?)actorGate["missionId"] != actorUnlockMission || (int?)actorGate["compareOperator"] != 0 || (int?)actorGate["compareTarget"] != 3)
                throw new InvalidDataException("The bridge switch actor lost its authored placement, template or e1m3 gate.");
            var position = CommVector(actor["position"]);
            var rotation = CommVector(actor["rotation"]);
            if (!CommVectorMatches(position, CommVector(briefActor["position"])) || !CommVectorMatches(rotation, CommVector(briefActor["rotation"])))
                throw new InvalidDataException("The bridge switch actor pose does not match the world registry.");

            var template = Data(Path.Combine(jsonDir, "Interactive", "InteractiveData", "data_int_switch_electric.json"));
            var (actorRadius, actorOffset) = BridgeSwitchObserver(template, actor);
            var switchOverrides = (actor["componentProperties"] as JArray)?.SingleOrDefault(pair =>
                pair is JArray { Count: 2 } && (int?)pair[0] == 133)?[1];
            if (template["propertyIdToKeyMap"] is not JArray actorKeys ||
                !actorKeys.Any(pair => pair is JArray { Count: 2 } && (int?)pair[0] == 3 && (string?)pair[1] == "state") ||
                !BitProperty(template["saveProperties"], "state", 3, 0) || !BitProperty(actor["properties"], "state", 3, 0) ||
                !BitProperty(switchOverrides, "is_do_once", 1, 1))
                throw new InvalidDataException("The Valley bridge switch no longer has its authored one-shot integer state.");
            var inspection = new JObject
            {
                ["questId"] = BridgeInspectionQuest, ["conditionId"] = BridgeInspectionCondition, ["predecessor"] = BridgeWaveFollowUpQuest,
                ["scriptId"] = BridgeInspectionScript, ["activationCenter"] = new JArray(activationCenter), ["activationRadius"] = activationRadius,
                ["startCenter"] = new JArray(startCenter), ["startRadius"] = startRadius, ["actorId"] = BridgeSwitchActor,
                ["actorTemplate"] = BridgeSwitchTemplate, ["actorPosition"] = new JArray(position), ["actorRotation"] = new JArray(rotation),
                ["actorRadius"] = actorRadius, ["actorCenterOffset"] = new JArray(actorOffset),
                ["actorUnlockMissionId"] = actorUnlockMission, ["terminalEvent"] = BridgeInspectionEvent,
                ["inspectionPropertyId"] = BridgeInspectionProperty, ["powerPropertyId"] = BridgeSwitchPowerProperty,
                ["submission"] = BridgeSwitchSubmission(tableDir, actorLayer),
            };
            result["route"] = new JObject
            {
                ["missionId"] = BridgeMission, ["sceneId"] = BridgeScene, ["inspection"] = inspection,
                ["survey"] = ValleyBridgeSurvey(jsonDir, storyDir, missionLayer, quests),
                ["repair"] = BridgeSwitchRepair(quests.GetValueOrDefault(BridgeRepairQuest), quests.GetValueOrDefault(BridgeRepairFollowUp)),
                ["lowering"] = BridgeLowering(jsonDir, missionLayer, quests.GetValueOrDefault(BridgeRepairFollowUp)),
            };
            return result;
        }

        internal static JObject BridgeSwitchRepair(JToken? quest, JToken? followUp)
        {
            const int target = 2;
            var condition = Only(quest?["objectiveList"])?["condition"];
            if ((string?)quest?["questId"] != BridgeRepairQuest || (int?)quest["questType"] != 0 ||
                (bool?)quest["overrideLevelId"] != false || (string?)quest["rewardId"] != "" ||
                (int?)quest["objectiveConditionNum"] != 1 || quest["prevQuestIdList"] is not JArray predecessors ||
                !predecessors.Values<string>().SequenceEqual(new[] { BridgeSupplyQuest, BridgeInspectionQuest }) ||
                !MainCondition(condition, BridgeRepairCondition, ServerPlaceholder) ||
                (int?)condition?["_comparer"]?["constValue"] != 3 ||
                (int?)condition?["_progressToCompare"]?["constValue"] != target ||
                !BridgeChainQuest(followUp, BridgeRepairFollowUp, BridgeRepairQuest, 1))
                throw new InvalidDataException("The Valley bridge repair no longer has its authored two-step objective and successor.");

            return new JObject { ["questId"] = BridgeRepairQuest, ["conditionId"] = BridgeRepairCondition, ["target"] = target };
        }

        private static (float Radius, float[] Offset) BridgeSwitchObserver(JToken template, JToken actor)
        {
            var observer = (template["componentList"] as JArray)?.SingleOrDefault(row =>
                (string?)row["$type"] == "Beyond_Gameplay_Core_TriggerObserverComponentData");
            var props = observer?["propertyList"] as JArray;
            var overrides = (actor["componentProperties"] as JArray)?.SingleOrDefault(pair =>
                pair is JArray { Count: 2 } && (int?)pair[0] == 0)?[1] as JArray;
            var center = props?.SingleOrDefault(row => (string?)row["key"] == "center")?["value"];
            var radius = props?.SingleOrDefault(row => (string?)row["key"] == "radius")?["value"];
            string[] shared = ["shape", "radius", "center", "interactive_direction_check", "player_direction_check"];
            if ((string?)template["id"] != BridgeSwitchTemplate ||
                !BitProperty(props, "shape", 3, 2) || !BitProperty(props, "interactive_direction_check", 1, 0) ||
                !BitProperty(props, "player_direction_check", 1, 0) || overrides == null ||
                overrides.Any(row => shared.Contains((string?)row["key"])) ||
                (int?)center?["type"] != 11 || center["valueArray"] is not JArray { Count: 3 } bits ||
                (int?)radius?["type"] != 5 || (int?)Only(radius["valueArray"])?["valueBit64"] is not int radiusBits)
                throw new InvalidDataException("The bridge switch lost its authored interaction sphere.");
            var offset = bits.Select(part => BitConverter.Int32BitsToSingle((int)part["valueBit64"]!)).ToArray();
            var distance = BitConverter.Int32BitsToSingle(radiusBits);
            if (distance != 1.2f || !offset.SequenceEqual(new[] { 0f, 0.2f, 0f }))
                throw new InvalidDataException("The bridge switch interaction sphere differs from the authored radius and offset.");
            return (distance, offset);
        }

        private static JObject BridgeSwitchSubmission(string tableDir, JToken actorLayer)
        {
            const string submitId = "submit_e1m4_fixtool";
            const string itemId = "item_mission_e1m4_fixtool";
            const int itemNumId = 2240;
            var lockRow = (actorLayer["interactiveLockData"] as JArray)?.SingleOrDefault(row => (ulong?)row["logicIdGlobal"] == BridgeSwitchActor);
            var repairLock = Only(lockRow?["locks"]);
            var bill = Data(Path.Combine(tableDir, "SubmitItem.json"))[submitId];
            var term = Only(bill?["paramData"]);
            var item = Data(Path.Combine(tableDir, "ItemTable.json"))[itemId];
            var itemType = Data(Path.Combine(tableDir, "ItemTypeTable.json"))["13"];
            var number = Data(Path.Combine(tableDir, "StrIdNumTable.json"))["item_id"]?["dic"]?[itemId];
            if ((int?)repairLock?["unlockType"] != 3 || (string?)repairLock["submitId"] != submitId ||
                repairLock["questId"] is not { Type: JTokenType.Null } || (bool?)repairLock["skipSubmitBoard"] != false ||
                (string?)bill?["submitId"] != submitId || (int?)term?["type"] != 1 || term?["paramList"] is not JArray { Count: 2 } args ||
                (string?)Only(args[0]["valueStringList"]) != itemId || (int?)Only(args[1]["valueIntList"]) != 1 ||
                args.Any(arg => (int?)arg["realType"] != 0 || (int?)arg["valueType"] != 0) ||
                (string?)item?["id"] != itemId || (int?)item["type"] != 13 || (int?)item["maxStackCount"] != 1 ||
                (int?)itemType?["itemType"] != 13 || (int?)itemType["storageSpace"] != 2 || (int?)itemType["valuableTabType"] != 5 ||
                (int?)number != itemNumId || (string?)Data(Path.Combine(tableDir, "NumIdStrTable.json"))["item_id"]?["dic"]?["2240"] != itemId)
                throw new InvalidDataException("The bridge switch no longer has its separate one-part valuables-depot repair bill.");
            return new JObject { ["submitId"] = submitId, ["itemId"] = itemId, ["itemNumId"] = itemNumId, ["count"] = 1 };
        }

        private static void ValidateBridgeInspectionAction(JToken script)
        {
            var graph = script["actionMap"]?["dataMap"];
            var header = Only(graph?["headerList"]);
            var callback = Only(graph?["actionList"]);
            var compare = (graph?["getterList"] as JArray)?.SingleOrDefault(row => (int?)row["_ID"] == 2);
            var quest = (graph?["getterList"] as JArray)?.SingleOrDefault(row => (int?)row["_ID"] == 1);
            if (!BridgeInspectionNode(header, "EntityEvent_OnUIInteract", 3, false) || (string?)header?["_uid"] != "9d6e7db5" ||
                (int?)header["_triggerTarget"] != 1 || (int?)header["_triggerActiveDuring"] != 0 || (bool?)header["_filterMode"] != false ||
                !BridgePointerMode(BppcScriptConstant(header, "_targetEntity")) || (int?)BppcScriptConstant(header, "_optionIndexFilter") != 1 ||
                (int?)header["_validate"]?["paramSource"] != -1 || (int?)header["_validate"]?["idRef"] != 2 || (int?)header["_nextID"] != 4 ||
                !BridgeInspectionNode(compare, "CompareQuestState", 2, false) || (int?)BppcScriptConstant(compare, "_comparer") != 0 ||
                (int?)BppcScriptConstant(compare, "_valueB") != 2 || (int?)compare?["_valueA"]?["paramSource"] != -1 ||
                (int?)compare?["_valueA"]?["idRef"] != 1 || !BridgeInspectionNode(quest, "GetQuestState", 1, false) ||
                (string?)BppcScriptConstant(quest, "_questId") != BridgeInspectionQuest || !BridgeInspectionCallback(callback, 4, BridgeInspectionEvent))
                throw new InvalidDataException("The bridge switch no longer uses its authored actor, processing quest guard, and empty inspection callback.");

            static bool BridgePointerMode(JToken? pointer) => (bool?)pointer?["useSlotId"] == false &&
                (ulong?)pointer["logicId"] == BridgeSwitchActor && (ulong?)pointer["slotId"] == 0;
        }

        private static bool BridgeSwitchBool(JToken? condition, string id, string key) =>
            MainCondition(condition, id, "Beyond.Gameplay.CheckLevelScriptPropertyBool, Gameplay.Beyond") &&
            (string?)condition?["_mapId"]?["constValue"] == BridgeLevel &&
            (ulong?)condition?["_scriptId"]?["constValue"]?["scriptId"] == BridgeInspectionScript &&
            (string?)condition?["_key"]?["constValue"] == key && (bool?)condition?["_value"]?["constValue"] == true &&
            (int?)condition?["_comparer"]?["constValue"] == 0;

        private static JToken BridgeInspectionScriptData(string jsonDir, JToken layer, ulong scriptId, int type, long hash, out JToken brief, int maxStage = 1)
        {
            var row = (layer["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(pair =>
                pair is JArray { Count: 2 } && (ulong?)pair[0] == scriptId)?[1];
            var script = Data(Path.Combine(jsonDir, "LevelScriptData", BridgeLevel, FormattableString.Invariant($"{scriptId}.json")));
            if ((ulong?)row?["scriptId"] != scriptId || (int?)row["levelScriptType"] != type ||
                (int?)row["maxStage"] != maxStage || (long?)row["dataPath"]?["hash"] != hash ||
                (ulong?)script["scriptId"] != scriptId || (int?)script["startType"] != type)
                throw new InvalidDataException($"Valley bridge script {scriptId} no longer matches the authored mission layer.");
            brief = row;
            return script;
        }

        private static (float[] Center, float Radius) BridgeInspectionSphere(JToken? shapes, float requiredRadius)
        {
            var shape = Only(shapes);
            if ((int?)shape?["type"] != 2 || (float?)shape["radius"] != requiredRadius)
                throw new InvalidDataException("The bridge inspection or survey sphere changed.");
            return (CommVector(shape["offset"]), (float)shape["radius"]!);
        }

        private static bool BridgeInspectionNode(JToken? node, string type, int id, bool current) =>
            (string?)node?["$type"] == "Beyond_Gameplay_Actions_" + type && (int?)node["_ID"] == id &&
            (int?)node["scopeMask"] == 1 && (bool?)node["useCurrentScope"] == current && (bool?)node["useGraphScope"] == true;

        private static bool BridgeInspectionCallback(JToken? node, int id, string name) =>
            BridgeInspectionNode(node, "CallServer", id, true) && (int?)node?["_nextID"] == -1 &&
            (string?)node["_uid"] == name[1..] && (string?)BppcScriptConstant(node, "_eventName") == name &&
            (bool?)node["_useCustomEvent"] == false && (bool?)node["_waitForCallback"] == true && (bool?)node["_withEventArgs"] == false;
    }
}

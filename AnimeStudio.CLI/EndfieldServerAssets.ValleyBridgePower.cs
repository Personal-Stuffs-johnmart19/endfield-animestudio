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
        private const string BridgePowerIntroQuest = "e1m4_q#11";
        private const string BridgeRadioQuest = "e1m4_q#9";
        private const string BridgeRadioCondition = "c94d8d9d";
        private const string BridgeRadioArea = "Power_pole_2_radio";
        private const string BridgeRadioPole = "power_pole_2";
        private const string BridgePortQuest = "e1m4_q#6";
        private const string BridgePortCondition = "5ff6cd33";
        private const string BridgePortBuildingCondition = "6b8862c4";
        private const string BridgePortPowerCondition = "37b1fab1";
        private const string BridgeSupplyQuest = "e1m4_q#7";
        private const string BridgeSupplyCondition = "4e3e1d62";
        private const int BridgeFacilityIdleState = 1;

        internal static JObject ValleyBridgePower(string tableDir, string jsonDir)
        {
            var result = new JObject { ["route"] = JValue.CreateNull() };
            var missionPath = Path.Combine(jsonDir, "MissionRuntimeAsset", BridgeMission + ".json");
            if (!File.Exists(missionPath)) return result;

            var mission = Data(missionPath);
            var quests = Pairs(mission["questDic"], missionPath).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var radio = quests.GetValueOrDefault(BridgeRadioQuest);
            var port = quests.GetValueOrDefault(BridgePortQuest);
            var supply = quests.GetValueOrDefault(BridgeSupplyQuest);
            if (radio == null && port == null && supply == null) return result;
            var radioCondition = Only(radio?["objectiveList"])?["condition"];
            if ((string?)mission["missionId"] != BridgeMission || (string?)mission["levelId"] != BridgeLevel || (int?)mission["scope"] != 0 ||
                !BridgeChainQuest(quests.GetValueOrDefault(BridgeArrivalQuest), BridgeArrivalQuest, BridgeSurveyQuest, 1) ||
                !BridgeChainQuest(quests.GetValueOrDefault(BridgePowerIntroQuest), BridgePowerIntroQuest, BridgeArrivalQuest, 0) ||
                !BridgeChainQuest(radio, BridgeRadioQuest, BridgePowerIntroQuest, 1) ||
                !BridgePowerBuildingCondition(radioCondition, BridgeRadioCondition, BridgeRadioPole, BridgeRadioArea, scriptTask: false))
                throw new InvalidDataException("The bridge radio facility no longer follows the authored objective-free introduction and relay condition.");

            if (!BridgeChainQuest(port, BridgePortQuest, BridgePowerIntroQuest, 1) ||
                !BridgeOr(Only(port?["objectiveList"])?["condition"], BridgePortCondition, out var alternatives) ||
                !BridgePowerBuildingCondition(alternatives[0], BridgePortBuildingCondition, BridgeNexusFacility, BridgeNexusArea, scriptTask: false) ||
                !BridgeSwitchBool(alternatives[1], BridgePortPowerCondition, "Check_HasPower") ||
                !BridgeChainQuest(supply, BridgeSupplyQuest, BridgePortQuest, 1) ||
                !BridgeSwitchBool(Only(supply?["objectiveList"])?["condition"], BridgeSupplyCondition, "Check_HasPower"))
                throw new InvalidDataException("The held bridge port and power objectives no longer match their authored conditions.");

            var scene = Data(Path.Combine(jsonDir, "LevelConfig", BridgeLevel + ".json"));
            var layer = Data(Path.Combine(jsonDir, "LevelData", BridgeLevel, BridgeLevel + "_lv_data_sub_e1m4.json"));
            var buildings = Data(Path.Combine(tableDir, "FactoryBuildingTable.json"));
            if ((string?)scene["m_id"] != BridgeLevel || (int?)scene["m_idNum"] != BridgeScene || (int?)scene["m_scope"] != 1 ||
                (bool?)scene["m_isDimensionLevel"] != false || (string?)layer["sceneId"] != BridgeLevel || (int?)layer["levelIdNum"] != BridgeScene ||
                (string?)buildings[BridgeRadioPole]?["id"] != BridgeRadioPole || (int?)buildings[BridgeRadioPole]?["type"] != 2 ||
                (string?)buildings[BridgeNexusFacility]?["id"] != BridgeNexusFacility || (int?)buildings[BridgeNexusFacility]?["type"] != 18)
                throw new InvalidDataException("The bridge power objectives are no longer bound to the authored MAIN scene and facility types.");

            var radioScript = BridgeRadioScript(jsonDir, layer);
            var switchLayer = Data(Path.Combine(jsonDir, "LevelData", BridgeLevel, BridgeLevel + "_lv_data_sub_02.json"));
            var switchTemplate = Data(Path.Combine(jsonDir, "Interactive", "InteractiveData", "data_int_switch_electric.json"));
            var switchActor = (switchLayer["interactives"] as JArray)?.SingleOrDefault(row => (ulong?)row["levelLogicId"] == BridgeSwitchActor);
            var switchPower = BridgeSwitchPower(switchTemplate, switchActor);
            var areas = Data(Path.Combine(jsonDir, "GameplayConfig", "MissionAreaTable.json"))
                ["m_areas"]?[BridgeScene.ToString(CultureInfo.InvariantCulture)];
            var (center, half, yaw) = BridgePowerArea(areas?[BridgeRadioArea], BridgeRadioArea);
            var portArea = BridgePowerArea(areas?[BridgeNexusArea], BridgeNexusArea);
            result["route"] = new JObject
            {
                ["missionId"] = BridgeMission, ["sceneId"] = BridgeScene,
                ["radio"] = new JObject
                {
                    ["questId"] = BridgeRadioQuest, ["conditionId"] = BridgeRadioCondition, ["predecessor"] = BridgePowerIntroQuest,
                    ["facilityId"] = BridgeRadioPole, ["areaId"] = BridgeRadioArea, ["center"] = new JArray(center), ["half"] = new JArray(half),
                    ["yaw"] = yaw, ["facilityStateType"] = BridgeFacilityIdleState, ["script"] = radioScript,
                },
                ["port"] = ValleyBridgePort(tableDir, jsonDir, portArea, buildings[BridgeNexusFacility]!),
                ["switchPower"] = switchPower,
                ["pending"] = new JArray(
                    new JObject { ["questId"] = BridgePortQuest, ["conditionIds"] = new JArray(BridgePortCondition, BridgePortBuildingCondition, BridgePortPowerCondition) },
                    new JObject { ["questId"] = BridgeSupplyQuest, ["conditionIds"] = new JArray(BridgeSupplyCondition) }),
            };
            return result;
        }

        internal static JObject BridgeSwitchPower(JToken template, JToken? actor)
        {
            const string key = "has_power";
            const int propertyId = 16;
            var propertyKeys = template["propertyIdToKeyMap"] as JArray;
            var propertyIds = template["propertyKeyToIdMap"] as JArray;
            var node = (template["componentList"] as JArray)?.SingleOrDefault(row =>
                (string?)row["$type"] == "Beyond_Gameplay_Core_GameplayElectricityNodeComponentData");
            var nodeProperties = node?["propertyList"];
            var connected = (nodeProperties as JArray)?.SingleOrDefault(row => (string?)row["key"] == "connected_node_list")?["value"];
            var overrides = actor?["componentProperties"] as JArray;

            // The template save property and placed actor both start off. The NormalSwitch graph does not declare an edge.
            if ((string?)template["id"] != BridgeSwitchTemplate || (ulong?)actor?["levelLogicId"] != BridgeSwitchActor ||
                (string?)actor["entityDataIdKey"] != BridgeSwitchTemplate ||
                (string?)propertyKeys?.SingleOrDefault(row => row is JArray { Count: 2 } && (int?)row[0] == propertyId)?[1] != key ||
                (int?)propertyIds?.SingleOrDefault(row => row is JArray { Count: 2 } && (string?)row[0] == key)?[1] != propertyId ||
                !BitProperty(template["saveProperties"], key, 1, 0) || !BitProperty(actor["properties"], key, 1, 0) ||
                !BitProperty(nodeProperties, "type", 3, 2) || !BitProperty(nodeProperties, "power_generated", 1, 0) ||
                (int?)connected?["type"] != 14 || connected["valueArray"] is not JArray { Count: 0 } ||
                overrides == null || overrides.Any(pair => pair is not JArray { Count: 2 } || pair[1] is not JArray props ||
                    props.Any(row => (string?)row["key"] is key or "connected_node_list" or "power_generated")))
                throw new InvalidDataException("The bridge switch no longer has the authored unpowered NormalSwitch property.");

            return new JObject
            {
                ["questId"] = BridgeSupplyQuest, ["conditionId"] = BridgeSupplyCondition,
                ["predecessor"] = BridgePortQuest, ["actorPowerPropertyId"] = propertyId,
            };
        }

        private static JObject BridgeRadioScript(string jsonDir, JToken layer)
        {
            const ulong scriptId = 2100170012;
            var script = BridgeInspectionScriptData(jsonDir, layer, scriptId, 1, -4576240912932259643L, out var brief);
            return BridgeRadioScript(script, brief);
        }

        internal static JObject BridgeRadioScript(JToken script, JToken brief)
        {
            const ulong scriptId = 2100170012;
            const string taskId = "1de33fa7";
            const string conditionId = "45e28015";
            const string clientEvent = "#7439d82b";
            const int progressPropertyId = 1;
            const int maxPropertyId = 1026;
            var shapes = script["activeShapeList"];
            var (center, radius) = BridgeInspectionSphere(shapes, 125f);
            var shape = Only(shapes)!;
            if ((ulong?)script["scriptId"] != scriptId || (int?)script["levelScriptType"] != 0 ||
                (int?)script["startType"] != 1 || (int?)script["endType"] != 1 ||
                script["startShapeList"]?.Type != JTokenType.Null || script["triggerVolumes"] is not JArray { Count: 0 } ||
                (bool?)script["allowStartOnTravelPole"] != false ||
                !center.SequenceEqual(new[] { -467.4f, 116.730743f, -178.3f }) ||
                CommVector(shape["eulerAngles"]).Any(value => value != 0f) ||
                CommVector(shape["size"]).Any(value => value != 0f))
                throw new InvalidDataException("The bridge radio script lifecycle or active sphere changed.");

            var actionMap = script["actionMap"];
            var graph = actionMap?["dataMap"];
            var header = Only(graph?["headerList"]);
            var action = Only(graph?["actionList"]);
            if (graph?["getterList"] is not JArray { Count: 0 } ||
                actionMap?["paramBlackboard"]?["value"] is not JArray { Count: 0 } ||
                !BridgeInspectionNode(header, "ScriptEvent_OnCustomEvent", 8, false) ||
                (string?)header!["_uid"] != clientEvent[1..] || (int?)header["_nextID"] != 9 ||
                (int?)header["_triggerActiveDuring"] != 0 || (int?)header["_triggerTarget"] != 0 ||
                header["_targetScript"]?.Type != JTokenType.Null || header["_eventArgsPtr"]?.Type != JTokenType.Null ||
                (int?)header["_filterLevel"] != 0 || (int?)header["_filterMask"] != 0 || (bool?)header["_filterMode"] != false ||
                (int?)header["_priority"] != 0 || (bool?)BridgeRadioConstant(header, "_validate") != true ||
                (string?)BridgeRadioConstant(header, "_eventKey") != clientEvent ||
                !BridgeInspectionNode(action, "PlayRadio", 9, true) ||
                (string?)action!["_uid"] != "49103c38" || (int?)action["_nextID"] != -1 ||
                (bool?)BridgeRadioConstant(action, "_fromBegin") != true ||
                (int?)BridgeRadioConstant(action, "_index") != -1 ||
                (bool?)BridgeRadioConstant(action, "_noFlushAfterLoading") != false ||
                (bool?)BridgeRadioConstant(action, "_onlyOnce") != false ||
                (string?)BridgeRadioConstant(action, "_radioId") != "radio_e1m4_2")
                throw new InvalidDataException("The bridge radio script no longer binds the authored custom event to PlayRadio.");

            var taskPair = Only(script["taskMap"]);
            var task = taskPair is JArray { Count: 2 } ? taskPair[1] : null;
            var objectivePair = Only(task?["conditionDict"]);
            var objective = objectivePair is JArray { Count: 2 } ? objectivePair[1] : null;
            var condition = objective?["condition"];
            var property = "lt:p:" + taskId + ":" + conditionId;
            var maxProperty = "lt:mp:" + taskId + ":" + conditionId;
            var ids = (brief["propertyIdToKeyMap"] as JArray)?.ToDictionary(row => (int)row[0]!, row => (string)row[1]!);
            if (task == null || (string?)taskPair?[0] != taskId || (int?)task["taskType"] != 0 ||
                (bool?)task["canBeTracked"] != false || (bool?)task["needManualCheck"] != false ||
                objective == null || (string?)objectivePair?[0] != conditionId || (int?)objective["objectiveEnum"] != 0 ||
                (bool?)objective["isMainObjective"] != true ||
                !BridgePowerBuildingCondition(condition, conditionId, BridgeRadioPole, BridgeRadioArea, scriptTask: true) ||
                new[] { "_facBuildingId", "_facStateType", "_targetCount", "_targetAreaId", "_targetMapId" }
                    .Any(field => BridgeRadioConstant(condition, field) == null) ||
                ids?.GetValueOrDefault(progressPropertyId) != property || ids.GetValueOrDefault(maxPropertyId) != maxProperty ||
                !BitProperty(brief["properties"], property, 3, 0) || !BitProperty(brief["properties"], maxProperty, 3, 1))
                throw new InvalidDataException("The bridge radio script task no longer corroborates the authored relay placement.");

            return new JObject
            {
                ["scriptId"] = scriptId, ["taskId"] = taskId, ["conditionId"] = conditionId,
                ["activeCenter"] = new JArray(center), ["activeRadius"] = radius, ["clientEvent"] = clientEvent,
                ["progressPropertyId"] = progressPropertyId, ["maxPropertyId"] = maxPropertyId,
            };
        }

        private static JToken? BridgeRadioConstant(JToken? node, string field) =>
            node?[field] is JObject parameter && (int?)parameter["idRef"] == -1 && parameter["path"]?.Type == JTokenType.Null ?
                BppcScriptConstant(node, field) : null;

        private static bool BridgePowerBuildingCondition(JToken? condition, string id, string facility, string area, bool scriptTask)
        {
            JToken? Field(string key) => scriptTask ? BppcScriptConstant(condition, key) : condition?[key]?["constValue"];
            return (string?)condition?["$type"] == (scriptTask ? "Beyond_Gameplay_CheckBuildingStateInArea" :
                    "Beyond.Gameplay.CheckBuildingStateInArea, Gameplay.Beyond") &&
                (string?)condition["uniqueId"] == id && (int?)condition["scopeMask"] == 1 &&
                (bool?)condition["useCurrentScope"] == scriptTask && (bool?)condition["useGraphScope"] == true &&
                (string?)Field("_facBuildingId") == facility && (int?)Field("_facStateType") == BridgeFacilityIdleState &&
                (int?)Field("_targetCount") == 1 && (string?)Field("_targetAreaId") == area && (string?)Field("_targetMapId") == BridgeLevel;
        }

        internal static (float[] Center, float[] Half, float Yaw) BridgePowerArea(JToken? area, string id)
        {
            var shape = area?["shape"];
            if ((string?)area?["missionAreaId"] != id || (ulong?)area["subDataParentId"] != 2100170000 ||
                (bool?)area["activeOnTravelLine"] != false || (int?)shape?["type"] != 1)
                throw new InvalidDataException($"The bridge power area {id} is no longer an authored box.");
            var center = CommVector(shape["position"]);
            var half = CommVector(shape["size"]).Select(size => size * 0.5f).ToArray();
            var angles = CommVector(shape["eulerAngles"]);
            if (half.Any(size => size <= 0f) || angles[0] != 0f || angles[2] != 0f)
                throw new InvalidDataException($"The bridge power area {id} has invalid bounds or tilt.");
            return (center, half, angles[1]);
        }
    }
}

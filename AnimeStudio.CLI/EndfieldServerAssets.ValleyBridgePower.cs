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

            ValidateBridgeRadioTask(jsonDir, layer);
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
                    ["yaw"] = yaw, ["facilityStateType"] = BridgeFacilityIdleState,
                },
                ["port"] = ValleyBridgePort(tableDir, jsonDir, portArea, buildings[BridgeNexusFacility]!),
                ["pending"] = new JArray(
                    new JObject { ["questId"] = BridgePortQuest, ["conditionIds"] = new JArray(BridgePortCondition, BridgePortBuildingCondition, BridgePortPowerCondition) },
                    new JObject { ["questId"] = BridgeSupplyQuest, ["conditionIds"] = new JArray(BridgeSupplyCondition) }),
            };
            return result;
        }

        private static void ValidateBridgeRadioTask(string jsonDir, JToken layer)
        {
            const ulong radioScript = 2100170012;
            const string taskId = "1de33fa7";
            const string conditionId = "45e28015";
            var script = BridgeInspectionScriptData(jsonDir, layer, radioScript, 1, -4576240912932259643L, out var brief);
            var taskPair = Only(script["taskMap"]);
            var task = taskPair is JArray { Count: 2 } ? taskPair[1] : null;
            var objectivePair = Only(task?["conditionDict"]);
            var objective = objectivePair is JArray { Count: 2 } ? objectivePair[1] : null;
            var property = "lt:p:" + taskId + ":" + conditionId;
            var maxProperty = "lt:mp:" + taskId + ":" + conditionId;
            var ids = (brief["propertyIdToKeyMap"] as JArray)?.ToDictionary(row => (int)row[0]!, row => (string)row[1]!);
            if (task == null || (string?)taskPair?[0] != taskId || (int?)task["taskType"] != 0 || (bool?)task["needManualCheck"] != false ||
                objective == null || (string?)objectivePair?[0] != conditionId || (bool?)objective["isMainObjective"] != true ||
                !BridgePowerBuildingCondition(objective["condition"], conditionId, BridgeRadioPole, BridgeRadioArea, scriptTask: true) ||
                ids?.GetValueOrDefault(1) != property || ids.GetValueOrDefault(1026) != maxProperty ||
                !BitProperty(brief["properties"], property, 3, 0) || !BitProperty(brief["properties"], maxProperty, 3, 1))
                throw new InvalidDataException("The bridge radio script task no longer corroborates the authored relay placement.");
        }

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

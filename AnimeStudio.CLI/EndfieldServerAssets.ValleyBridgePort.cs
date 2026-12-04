#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private const string BridgeNexusFacility = "power_port_1";
        private const string BridgeNexusArea = "Power_port_1";
        private const string BridgeNexusInstance = "map01_lv001_power_port_1_1";
        private const string BridgeNexusWrapper = "int_fac_power_port_1";
        private const string BridgeNexusTargetTemplate = "int_new_e_virtual_power_port";
        private const ulong BridgeNexusTarget = 2100391053;

        private static JToken ValleyBridgePort(string tableDir, string jsonDir, (float[] Center, float[] Half, float Yaw) area, JToken building)
        {
            var layerPath = Path.Combine(jsonDir, "LevelData", BridgeLevel, BridgeLevel + "_lv_data_sub_factory.json");
            if (!File.Exists(layerPath)) return JValue.CreateNull();

            var layer = Data(layerPath);
            var preset = (layer["predefinedParams"] as JArray)?.SingleOrDefault(row => (string?)row["instKey"] == BridgeNexusInstance);
            var parameters = preset?["param"];
            var common = parameters?["common"];
            var port = parameters?["powerPort"];
            var catalog = Data(Path.Combine(tableDir, "FactorySpecialPowerPoleTable.json"))[BridgeNexusInstance];
            if ((string?)layer["sceneId"] != BridgeLevel || (int?)layer["levelIdNum"] != BridgeScene ||
                (bool?)common?["disable"] != false || (bool?)common["initialDoNotPlace"] != false ||
                (bool?)common["initialHide"] != false || (bool?)common["needRepair"] != false || (bool?)common["isSocialBuilding"] != false ||
                common["repairNeedItem"] is not JArray { Count: 0 } || (ulong?)port?["target"] != BridgeNexusTarget ||
                (string?)catalog?["id"] != BridgeNexusInstance)
                throw new InvalidDataException("The Valley bridge Electric Nexus no longer matches its authored active preset and target.");

            var registry = Data(Path.Combine(jsonDir, "GameplayConfig", "WorldEntityRegistry.json"))["worldEntityBriefInfos"];
            var target = registry?[FormattableString.Invariant($"{BridgeNexusTarget}")];
            if ((int?)target?["entityType"] != 32 || (string?)target["detailId"] != BridgeNexusTargetTemplate)
                throw new InvalidDataException("The Valley bridge Electric Nexus target is no longer its authored virtual electrical actor.");
            var actorPosition = CommVector(target["position"]);
            var actorRotation = CommVector(target["rotation"]);
            var (center, half, yaw) = area;

            var range = building["range"];
            var width = (int?)range?["width"];
            var height = (int?)range?["height"];
            var depth = (int?)range?["depth"];
            var types = Data(Path.Combine(tableDir, "FactoryBuildingTypeToNodeType.json"));
            var poleTable = Data(Path.Combine(tableDir, "FactoryPowerPoleTable.json"));
            if ((string?)building["id"] != BridgeNexusFacility || (int?)building["type"] != 18 ||
                (string?)types["18"] != "PowerPort" || (bool?)building["needPower"] != true || (int?)building["powerConsume"] != 0 ||
                building["inputPorts"] is not JArray { Count: 0 } || building["outputPorts"] is not JArray { Count: 0 } ||
                poleTable[BridgeNexusFacility] != null || width != 2 || height != 4 || depth != 2 ||
                (int?)range?["x"] != 0 || (int?)range?["y"] != 0 || (int?)range?["z"] != 0)
                throw new InvalidDataException("The Valley bridge Electric Nexus no longer uses its authored 2×4×2 zero-cost PowerPort template.");
            int[] size = [width.Value, height.Value, depth.Value];
            var position = BridgePortOrigin(actorPosition, actorRotation, size, center, half, yaw);

            var wrappers = Data(Path.Combine(tableDir, "InteractiveFacWrapperTable.json"));
            var interactiveRoot = Path.Combine(jsonDir, "Interactive", "InteractiveData");
            var wrapper = Data(Path.Combine(interactiveRoot, "data_int_fac_power_port_1.json"));
            var targetTemplate = Data(Path.Combine(interactiveRoot, "data_int_new_e_virtual_power_port.json"));
            var props = wrapper["configProperties"];
            var targetComponent = (targetTemplate["componentList"] as JArray)?.SingleOrDefault(row =>
                (string?)row["$type"] == "Beyond_Gameplay_Core_GameplayElectricityNodeComponentData");
            var targetProps = targetComponent?["propertyList"];
            var targetType = (targetProps as JArray)?.SingleOrDefault(row => (string?)row["key"] == "type")?["value"];
            var connected = (targetProps as JArray)?.SingleOrDefault(row => (string?)row["key"] == "connected_node_list")?["value"];
            if ((string?)wrappers[BridgeNexusFacility]?["interactiveTemplateId"] != BridgeNexusWrapper ||
                (string?)wrapper["id"] != BridgeNexusWrapper || !BitProperty(props, "allow_output", 1, 0) || !BitProperty(props, "max_length", 5, 0) ||
                !HasComponent(wrapper, "Beyond_Gameplay_Core_ElectricNodeComponentData") ||
                (string?)targetTemplate["id"] != BridgeNexusTargetTemplate ||
                (int?)targetType?["type"] != 3 || (int?)Only(targetType["valueArray"])?["valueBit64"] != 3 ||
                !BitProperty(targetProps, "power_generated", 1, 0) || (int?)connected?["type"] != 14 ||
                connected["valueArray"] is not JArray { Count: 0 })
                throw new InvalidDataException("The Valley bridge Electric Nexus wrapper no longer matches its inbound-only electrical components.");

            return new JObject
            {
                ["questId"] = BridgePortQuest, ["conditionId"] = BridgePortCondition, ["facilityConditionId"] = BridgePortBuildingCondition,
                ["powerConditionId"] = BridgePortPowerCondition, ["predecessor"] = BridgePowerIntroQuest,
                ["facilityId"] = BridgeNexusFacility, ["areaId"] = BridgeNexusArea, ["center"] = new JArray(center), ["half"] = new JArray(half),
                ["yaw"] = yaw, ["facilityStateType"] = BridgeFacilityIdleState,
                ["instKey"] = BridgeNexusInstance, ["actorId"] = BridgeNexusTarget, ["actorTemplate"] = BridgeNexusTargetTemplate,
                ["actorPosition"] = new JArray(actorPosition), ["actorRotation"] = new JArray(actorRotation),
                ["targetNodeType"] = (int)Only(targetType["valueArray"])!["valueBit64"]!,
                ["position"] = new JArray(position), ["size"] = new JArray(size),
                ["rotation"] = new JArray(actorRotation.Select(angle => (int)angle)),
                // Native FCNodeType.PowerPort and FCComponentPos/Type.PowerPole, used by #25364.
                ["needPower"] = true, ["powerCost"] = 0, ["nodeType"] = 19, ["componentPosition"] = 22, ["componentType"] = 17,
                ["maxLength"] = 0f, ["allowOutput"] = false,
            };

            static bool HasComponent(JToken template, string type) =>
                template["componentList"] is JArray components && components.Count(row => (string?)row["$type"] == type) == 1;
        }

        internal static int[] BridgePortOrigin(float[] actor, float[] rotation, int[] size, float[] center, float[] half, float yaw)
        {
            var angle = yaw * (Math.PI / 180.0);
            var dx = (double)actor[0] - center[0];
            var dy = (double)actor[1] - center[1];
            var dz = (double)actor[2] - center[2];
            if (rotation.Any(value => value != 0f) || Math.Abs(Math.Cos(angle) * dx - Math.Sin(angle) * dz) > half[0] ||
                Math.Abs(dy) > half[1] || Math.Abs(Math.Sin(angle) * dx + Math.Cos(angle) * dz) > half[2])
                throw new InvalidDataException("The Electric Nexus actor no longer has the supported orientation inside the bridge port area.");

            // Use the mounted target as the ground-center anchor for local placement.
            // The factory grid uses the footprint corner and wiring keeps the original anchor.
            double[] corner = [(double)actor[0] - size[0] / 2.0, actor[1], (double)actor[2] - size[2] / 2.0];
            if (corner.Any(value => !double.IsFinite(value) || value != Math.Truncate(value) || value < int.MinValue || value > int.MaxValue))
                throw new InvalidDataException("The Electric Nexus target does not resolve to an exact integral factory footprint.");
            return corner.Select(value => (int)value).ToArray();
        }
    }
}

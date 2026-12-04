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
        internal static JObject RefiningPlacement(string tableDir, string jsonDir)
        {
            const string missionId = "e1m3";
            const string levelId = "map01_lv001";
            const string areaId = "e1m3_002";
            const string furnaceId = "furnance_1";
            const string pylonId = "power_diffuser_1";
            var missionPath = Path.Combine(jsonDir, "MissionRuntimeAsset", missionId + ".json");
            if (!File.Exists(missionPath)) return new JObject { ["placement"] = JValue.CreateNull() };

            var mission = Data(missionPath);
            Require((string?)mission["missionId"] == missionId && (string?)mission["levelId"] == levelId,
                "Valley story mission identity");
            var quests = Pairs(mission["questDic"], missionPath).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var place = Quest("e1m3_q#6", "e1m3_q#5", 10);
            var power = Quest("e1m3_q#7", "e1m3_q#6", 1);

            var level = Data(Path.Combine(jsonDir, "LevelConfig", levelId + ".json"));
            if ((string?)level["m_id"] != levelId || (int?)level["m_scope"] != 1 ||
                (bool?)level["m_isDimensionLevel"] != false || (int?)level["m_idNum"] is not int sceneId ||
                sceneId <= 0 || (string?)level["m_mapIdStr"] != "map01")
                throw new InvalidDataException("The Refining Unit placement mission is not in the Valley MAIN scene.");
            var areas = Data(Path.Combine(jsonDir, "GameplayConfig", "MissionAreaTable.json"))["m_areas"];
            var area = areas?[sceneId.ToString(CultureInfo.InvariantCulture)]?[areaId];
            var shape = area?["shape"];
            Require((string?)area?["missionAreaId"] == areaId && (bool?)area["activeOnTravelLine"] == false &&
                (ulong?)area["subDataParentId"] == 2100130000 && (int?)shape?["type"] == 1, "Valley placement mission box");
            var center = ReadVector(shape?["position"]);
            var size = ReadVector(shape?["size"]);
            var angles = ReadVector(shape?["eulerAngles"]);
            Require(size.All(value => value > 0) && angles[0] == 0 && angles[2] == 0, "box size and yaw-only orientation");

            var domain = Table("DomainDataTable")["domain_1"];
            if ((string?)domain?["domainId"] != "domain_1" || domain["levelGroup"] is not JArray levels ||
                !levels.Values<string>().Contains(levelId) || domain["domainDevelopmentLevel"] is not JArray development)
                throw new InvalidDataException("Refining Unit placement has no Valley development levels.");
            var first = development.Where(row => (int?)row["domainDevelopmentLevel"] == 1).Take(2).ToArray();
            var limits = first.Length == 1 ? first[0]["domainDevelopmentLevelEffect"]?[levelId] : null;
            if ((string?)limits?["levelId"] != levelId || (int?)limits["bandwidth"] is not int max || max <= 0 ||
                (int?)limits["travelPoleLimit"] is not int travelPoleMax || travelPoleMax < 0 ||
                (int?)limits["battleBuildingLimit"] is not int battleMax || battleMax < 0)
                throw new InvalidDataException("Refining Unit placement has no valid first-tier Valley bandwidth limits.");

            var buildings = Table("FactoryBuildingTable");
            var items = Table("FactoryBuildingItemTable");
            var reverse = Table("FactoryBuildingItemReverseTable");
            var crafts = Table("FactoryHubCraftTable");
            var machineTech = Table("MachineId2MachineTechIdTable");
            var techNodes = Table("FacSTTNodeTable");
            var nodeTypes = Table("FactoryBuildingTypeToNodeType");
            var furnace = Building(furnaceId, "item_port_furnance_1", 6, "ProducerWithEnv", "tech_tundra_1_furnance_1");
            var pylon = Building(pylonId, "item_port_power_diffuser_1", 23, "PowerDiffuser", "tech_tundra_1_diffuser_1");
            var relay = buildings["power_pole_2"];
            if ((string?)relay?["id"] != "power_pole_2" || (int?)relay["type"] != 2 ||
                (int?)relay["bandwidth"] is not int relayBandwidth || relayBandwidth <= 0)
                throw new InvalidDataException("Refining Unit placement has no valid Relay Tower bandwidth.");
            var pole = Table("FactoryPowerPoleTable")[pylonId];
            Require((string?)pole?["id"] == pylonId && (bool?)pole["defaultEnableDiffuser"] == true &&
                (bool?)pole["autoConnect"] == false && (bool?)pole["defaultCanBeWireStart"] == false,
                "default Electric Pylon power mode");
            var pylonRange = GridVector(pole?["rangeExtend"], "Electric Pylon range");
            Require(pylonRange.All(value => value > 0), "Electric Pylon positive range");
            const string normalMode = "normal";
            var crafters = Table("FactoryMachineCrafterTable");
            var normalGroup = RefiningNormalGroup(crafters[furnaceId], normalMode, furnaceId);

            var placement = new JObject
            {
                ["missionId"] = missionId, ["sceneId"] = sceneId, ["place"] = place, ["power"] = power,
                ["area"] = new JObject { ["center"] = new JArray(center), ["size"] = new JArray(size), ["yaw"] = angles[1] },
                ["furnace"] = furnace, ["pylon"] = pylon, ["pylonRange"] = new JArray(pylonRange),
                ["bandwidth"] = new JObject { ["max"] = max, ["travelPoleMax"] = travelPoleMax, ["battleMax"] = battleMax },
                ["relayBandwidth"] = relayBandwidth, ["normalMode"] = normalMode, ["normalGroup"] = normalGroup,
            };
            if (quests.ContainsKey(MiningPlacementQuest) || quests.ContainsKey(MiningGuideQuest) ||
                (mission["mainPathQuests"] as JArray)?.Values<string>().Contains(MiningPlacementQuest, StringComparer.Ordinal) == true)
            {
                var rig = Building("miner_1", "item_port_miner_1", 8, "WaterCollector", "tech_tundra_1_miner_1", false, 1, "item_crystal_shell");
                placement["mining"] = RefiningMining(tableDir, jsonDir, mission, quests, areas?[sceneId.ToString(CultureInfo.InvariantCulture)], rig);
            }
            if (quests.ContainsKey(GrinderGuideQuest) || quests.ContainsKey(GrinderPlaceQuest) ||
                (mission["mainPathQuests"] as JArray)?.Values<string>().Contains(GrinderGuideQuest, StringComparer.Ordinal) == true)
            {
                Require(sceneId == 21, "Valley grinder scene");
                const string grinderId = "grinder_1";
                var grinder = Building(grinderId, GrinderKit, 6, "ProducerWithEnv", "tech_tundra_1_grinder_1", craftIngredient: "item_crystal_shell");
                var binding = RefiningGrinder(mission, quests, areas?[sceneId.ToString(CultureInfo.InvariantCulture)], grinder);
                binding["normalMode"] = normalMode;
                binding["normalGroup"] = RefiningNormalGroup(crafters[grinderId], normalMode, grinderId);
                placement["grinder"] = binding;
            }
            return new JObject { ["placement"] = placement };

            JToken Table(string name) => Read(Path.Combine(tableDir, name + ".json"));

            JObject Quest(string id, string previous, int state)
            {
                var quest = quests.GetValueOrDefault(id);
                if ((string?)quest?["questId"] != id || (bool?)quest["overrideLevelId"] != false ||
                    !string.IsNullOrEmpty((string?)quest["rewardId"]) || (int?)quest["objectiveConditionNum"] != 1 ||
                    quest["prevQuestIdList"] is not JArray { Count: 1 } before || (string?)before[0] != previous ||
                    quest["objectiveList"] is not JArray { Count: 1 } objectives ||
                    objectives[0]["condition"] is not JObject condition ||
                    (string?)condition["uniqueId"] is not { Length: > 0 } conditionId ||
                    (string?)condition["$type"] != "Beyond.Gameplay.CheckBuildingStateInArea, Gameplay.Beyond" ||
                    (int?)condition["scopeMask"] != 1 || (bool?)condition["useGraphScope"] != true ||
                    (bool?)condition["useCurrentScope"] != false ||
                    (string?)condition["_facBuildingId"]?["constValue"] != furnaceId ||
                    (int?)condition["_facStateType"]?["constValue"] != state ||
                    (int?)condition["_targetCount"]?["constValue"] != 1 ||
                    (string?)condition["_targetAreaId"]?["constValue"] != areaId ||
                    (string?)condition["_targetMapId"]?["constValue"] != levelId)
                    throw new InvalidDataException($"Refining Unit {id} changed its placed building condition.");
                return new JObject { ["questId"] = id, ["conditionId"] = conditionId };
            }

            JObject Building(string id, string kit, int type, string nodeType, string techId,
                bool needsPower = true, int limitType = 0, string craftIngredient = "item_originium_ore")
            {
                var row = buildings[id];
                if ((string?)row?["id"] != id || (int?)row["type"] != type ||
                    (string?)nodeTypes[type.ToString(CultureInfo.InvariantCulture)] != nodeType ||
                    (bool?)row["needPower"] != needsPower || (int?)row["limitType"] != limitType ||
                    row["placeLevels"] is not JArray { Count: 0 } ||
                    row["placeDomains"] is not JArray domains || !domains.Values<string>().Contains("domain_1") ||
                    (long?)row["powerConsume"] is not long powerCost || (id == pylonId || !needsPower ? powerCost != 0 : powerCost <= 0) ||
                    (int?)row["bandwidth"] is not int bandwidth || bandwidth <= 0)
                    throw new InvalidDataException($"Refining Unit placement changed the supported building type or constraints for {id}.");
                var footprint = row["range"];
                var offset = GridVector(footprint, $"{id} footprint offset");
                var extent = new[] { "width", "height", "depth" }.Select(axis => (int?)footprint?[axis] ?? 0).ToArray();
                Require(offset.All(value => value == 0) && extent.All(value => value > 0), $"{id} origin-based grid footprint");
                Require((string?)items[kit]?["itemId"] == kit && (string?)items[kit]?["buildingId"] == id &&
                    (string?)reverse[id]?["itemId"] == kit && (string?)reverse[id]?["buildingId"] == id, $"{id} item mapping");
                var craft = crafts[id];
                Require((string?)craft?["id"] == id && (bool?)craft["defaultUnlock"] == true && (int?)craft["usableLevel"] == 1 &&
                    craft["ingredients"] is JArray { Count: 1 } ingredients &&
                    (string?)ingredients[0]["id"] == craftIngredient && (int?)ingredients[0]["count"] == 5 &&
                    craft["outcomes"] is JArray { Count: 1 } outcomes &&
                    (string?)outcomes[0]["id"] == kit && (int?)outcomes[0]["count"] == 1, $"{id} default starter craft");
                var tech = techNodes[techId];
                Require((string?)machineTech[kit]?["techId"] == techId && (string?)tech?["techId"] == techId &&
                    (bool?)tech["alreadyUnlock"] == true && tech["conditions"] is JArray { Count: 0 } &&
                    tech["preNode"] is JArray { Count: 0 }, $"{id} default technology");

                return new JObject
                {
                    ["templateId"] = id, ["itemId"] = kit, ["size"] = new JArray(extent),
                    ["powerCost"] = powerCost, ["bandwidth"] = bandwidth,
                    ["inputPorts"] = PortIndices(row["inputPorts"]), ["outputPorts"] = PortIndices(row["outputPorts"]),
                };
            }

            static JArray PortIndices(JToken? ports)
            {
                if (ports is not JArray list) throw new InvalidDataException("The Refining Unit building has no port list.");
                var ids = list.Select(port => (int?)port["index"] ?? -1).ToArray();
                Require(ids.SequenceEqual(Enumerable.Range(0, ids.Length)), "ordered factory port indices");
                return new JArray(ids);
            }

            static int[] GridVector(JToken? position, string detail)
            {
                var values = new[] { "x", "y", "z" }.Select(axis => position?[axis]).ToArray();
                Require(values.All(value => value?.Type == JTokenType.Integer), detail);
                return values.Select(value => (int)value!).ToArray();
            }

            static float[] ReadVector(JToken? vector)
            {
                var result = new[] { "x", "y", "z" }.Select(axis => (float?)vector?[axis] ?? float.NaN).ToArray();
                Require(result.All(float.IsFinite), "finite mission box vector");
                return result;
            }

            static void Require(bool valid, string detail)
            {
                if (!valid) throw new InvalidDataException($"Refining Unit placement changed its {detail}.");
            }
        }

        internal static string RefiningNormalGroup(JToken? crafter, string mode, string building)
        {
            if (crafter?["modeMap"] is not JArray modes || (bool?)crafter["modeUnlockDefaultMap"]?[mode] != true)
                throw new InvalidDataException($"The {building} production mode {mode} is unavailable by default.");
            var normal = modes.Where(row => (string?)row["modeName"] == mode).Take(2).ToArray();
            if (normal.Length != 1 || (bool?)normal[0]["isEnvMode"] != false ||
                (string?)normal[0]["groupName"] is not { Length: > 0 } group)
                throw new InvalidDataException($"The {building} production mode {mode} no longer has a unique normal recipe group.");
            return group;
        }
    }
}

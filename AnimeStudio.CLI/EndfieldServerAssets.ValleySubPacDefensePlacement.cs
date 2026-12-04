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
        private static JObject ExportSubPacDefense(string tables, string json, IReadOnlyDictionary<string, JToken> quests)
        {
            const string pylon = "power_diffuser_1";
            const string pylonKit = "item_port_power_diffuser_1";
            const string turretQuest = "e1m6_q#6d3";
            const string pylonQuest = "e1m6_q#6d5";
            const string poweredQuest = "e1m6_q#6d7";
            JToken? Row(string table, string id) => Data(Path.Combine(tables, table + ".json"))[id];

            JObject Objective(string questId, string conditionId, string predecessor, string building, int state, int count)
            {
                var quest = quests.GetValueOrDefault(questId);
                var condition = Only(quest?["objectiveList"])?["condition"];
                if (!BridgeChainQuest(quest, questId, predecessor, 1) ||
                    !MainCondition(condition, conditionId, "Beyond.Gameplay.CheckBuildingStateInArea, Gameplay.Beyond") ||
                    (string?)condition?["_facBuildingId"]?["constValue"] != building ||
                    (string?)condition["_targetAreaId"]?["constValue"] != "ma_e1m6_5" ||
                    (string?)condition["_targetMapId"]?["constValue"] != ValleyPassDestination ||
                    (int?)condition["_facStateType"]?["constValue"] != state ||
                    (int?)condition["_targetCount"]?["constValue"] != count)
                    throw new InvalidDataException($"The authored defense objective {questId} changed.");
                return new JObject
                {
                    ["questId"] = questId, ["conditionId"] = conditionId, ["predecessor"] = predecessor, ["count"] = count,
                };
            }

            JObject Building(string id, string kit, int type, int cost)
            {
                var row = Row("FactoryBuildingTable", id);
                var bounds = row?["range"];
                if ((string?)row?["id"] != id || (int?)row["type"] != type || (long?)row["powerConsume"] != cost ||
                    (bool?)row["needPower"] != true || (bool?)row["onlyShowOnMain"] != false || (bool?)row["canDelete"] != true ||
                    (string?)Row("FactoryBuildingItemTable", kit)?["buildingId"] != id ||
                    bounds == null || new[] { "x", "y", "z" }.Any(axis => (int?)bounds[axis] != 0))
                    throw new InvalidDataException($"The authored defense building {id} changed.");
                var size = new[] { (int)bounds["width"]!, (int)bounds["height"]!, (int)bounds["depth"]! };
                if (size.Any(axis => axis <= 0)) throw new InvalidDataException($"Invalid dimensions for {id}.");
                return new JObject
                {
                    ["templateId"] = id, ["itemId"] = kit, ["nodeType"] = type, ["powerCost"] = cost, ["size"] = new JArray(size),
                };
            }

            float WireLimit(string id, string templateName, int output)
            {
                if ((string?)Row("InteractiveFacWrapperTable", id)?["interactiveTemplateId"] != templateName)
                    throw new InvalidDataException($"The wire wrapper for {id} changed.");
                var data = Data(Path.Combine(json, "Interactive", "InteractiveData", $"data_{templateName}.json"));
                var properties = ((JArray)data["configProperties"]!).ToDictionary(p => (string)p["key"]!, p => p["value"]!);
                long Bits(string key, int type)
                {
                    var prop = properties.GetValueOrDefault(key);
                    if ((int?)prop?["type"] != type || (long?)Only(prop["valueArray"])?["valueBit64"] is not long raw)
                        throw new InvalidDataException($"The wire property {key} on {id} changed.");
                    return raw;
                }
                if ((string?)data["id"] != templateName || Bits("allow_output", 1) != output || Bits("ignore_in_power_net", 1) != 1)
                    throw new InvalidDataException($"The wire permissions for {id} changed.");
                return BitConverter.Int32BitsToSingle(checked((int)Bits("max_length", 5)));
            }

            var tower = Building(TurretRecipe, TurretKit, 21, 5);
            var diffuser = Building(pylon, pylonKit, 23, 0);
            var battle = Row("FactoryBattleTable", TurretRecipe);
            var pole = Row("FactoryPowerPoleTable", pylon);
            var length = WireLimit("sp_sub_hub_1", "int_fac_sp_sub_hub_1", 1);
            var sinkLength = WireLimit(pylon, "int_fac_power_diffuser_1", 0);
            if ((string?)battle?["id"] != TurretRecipe || (int?)battle["energyMax"] is not > 0 ||
                (bool?)pole?["defaultEnableDiffuser"] != true || (bool?)pole["autoConnect"] != false ||
                (bool?)pole["defaultCanBeWireStart"] != false || length != 80f || sinkLength != 30f)
                throw new InvalidDataException("The defense turret energy or Sub-PAC-to-Pylon wire contract changed.");
            var range = new[] { (int)pole["rangeExtend"]!["x"]!, (int)pole["rangeExtend"]!["y"]!, (int)pole["rangeExtend"]!["z"]! };
            if (range.Any(axis => axis <= 0)) throw new InvalidDataException("The Electric Pylon coverage is empty.");
            tower["energyMax"] = (int)battle["energyMax"]!;
            diffuser["range"] = new JArray(range);

            return new JObject
            {
                ["turrets"] = Objective(turretQuest, "ed48ad5f", SubPacDefenseArrival, TurretRecipe, 10, 3),
                ["diffuser"] = Objective(pylonQuest, "90fa8763", turretQuest, pylon, 10, 1),
                ["powered"] = Objective(poweredQuest, "80a5e0ca", pylonQuest, TurretRecipe, 1, 3),
                ["turret"] = tower, ["pylon"] = diffuser, ["wireLength"] = length,
                ["script"] = ExportSubPacDefenseScript(json, turretQuest, pylonQuest),
            };
        }
        private static JObject ExportSubPacDefenseScript(string json, string turretQuest, string pylonQuest)
        {
            const ulong id = 200020015;
            var level = Data(Path.Combine(json, "LevelData", ValleyPassDestination, "map01_lv002_lv_data_sub_e1m6.json"));
            var brief = ((JArray)level["levelScriptBriefDataDict"]!).SingleOrDefault(row => (ulong?)row[0] == id)?[1];
            var data = Data(Path.Combine(json, "LevelScriptData", ValleyPassDestination, $"{id}.json"));
            var (activationCenter, activationRadius) = BridgeInspectionSphere(data["activeShapeList"], 125f);
            if ((ulong?)brief?["scriptId"] != id || (int?)brief["levelScriptType"] != 1 || (int?)brief["maxStage"] != 2 ||
                (ulong?)data["scriptId"] != id || (ulong?)data["parentLevelScriptId"] != 0 ||
                data["actionMap"]?["dataMap"]?["actionList"] is not JArray actions ||
                !BridgeInspectionCallback(actions.SingleOrDefault(a => (int?)a["_ID"] == 12), 12, "#226f790c") ||
                data["triggerVolumes"] is not JArray { Count: 2 } ||
                brief["properties"] is not JArray { Count: 5 } briefProperties)
                throw new InvalidDataException("The Valley defense hint script changed.");
            int Property(string key, int type, int expected)
            {
                var property = briefProperties.SingleOrDefault(p => (string?)p["key"] == key)?["value"];
                var idRow = ((JArray)brief["propertyIdToKeyMap"]!).SingleOrDefault(row => (string?)row[1] == key);
                if ((int?)property?["type"] != type || (int?)Only(property["valueArray"])?["valueBit64"] != expected ||
                    (int?)idRow?[0] is not > 0)
                    throw new InvalidDataException($"The Valley defense property {key} changed.");
                return (int)idRow![0]!;
            }
            JObject Volume(int slot)
            {
                var (center, _, size) = BppcLeaderGeometry(data, slot, 2);
                if ((float?)size["sphere"] != 70f)
                    throw new InvalidDataException($"The Valley defense volume {slot} changed.");
                return new JObject { ["slot"] = slot, ["center"] = new JArray(center), ["radius"] = (float)size["sphere"]! };
            }
            JObject Task(string taskId, string conditionId, string questId)
            {
                var task = Pairs(data["taskMap"], "Defense tasks").SingleOrDefault(row => row.Key == taskId).Value;
                var entry = Only(task?["conditionDict"]) as JArray;
                var check = entry?.Count == 2 ? entry[1]["condition"] : null;
                if ((string?)entry?[0] != conditionId || (string?)check?["$type"] != "Beyond_Gameplay_CheckQuestState" ||
                    (string?)check["uniqueId"] != conditionId || (int?)check["scopeMask"] != 1 ||
                    (bool?)check["useGraphScope"] != true || (bool?)check["useCurrentScope"] != false ||
                    (string?)BppcScriptConstant(check, "_questId") != questId ||
                    (int?)BppcScriptConstant(check, "_comparer") != 0 || (int?)BppcScriptConstant(check, "_targetQuestState") != 3)
                    throw new InvalidDataException($"The Valley defense task {taskId} changed.");
                return new JObject
                {
                    ["taskId"] = taskId, ["conditionId"] = conditionId, ["questId"] = questId,
                    ["progressProperty"] = Property($"lt:p:{taskId}:{conditionId}", 3, 0),
                    ["targetProperty"] = Property($"lt:mp:{taskId}:{conditionId}", 3, 1),
                };
            }
            return new JObject
            {
                ["id"] = id, ["activationCenter"] = new JArray(activationCenter), ["activationRadius"] = activationRadius,
                ["first"] = Volume(80001), ["second"] = Volume(80002), ["doneProperty"] = Property("done", 1, 0),
                ["callback"] = "#226f790c", ["tasks"] = new JArray(Task("8aefc65e", "818c0252", turretQuest), Task("2e143eb5", "ff3ebda2", pylonQuest)),
            };
        }

    }
}

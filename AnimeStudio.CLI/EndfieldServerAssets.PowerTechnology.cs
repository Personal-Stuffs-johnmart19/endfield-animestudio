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
        internal static JObject FactoryPowerTechnology(string tables, string json)
        {
            if (!File.Exists(Path.Combine(tables, "FacSTTGroupTable.json")))
                return new JObject { ["valley"] = null, ["wuling"] = null };

            var groups = Table("FacSTTGroupTable");
            var layers = Table("FacSTTLayerTable");
            var nodes = Table("FacSTTNodeTable");
            var categories = Table("FacSTTCategoryTable");
            var conditions = Table("FacSTTPackConditionTable");
            var craft = Table("FactoryHubCraftTable");
            var machines = Table("MachineId2MachineTechIdTable");
            const string valley = "tech_group_tundra";
            const string first = "tech_group_tundra_originium";
            const string quartz = "tech_group_tundra_quartz";
            const string diffuser = "tech_tundra_1_diffuser_1";
            const string pole = "tech_tundra_1_pole_1";
            const string thermal = "tech_tundra_2_power_1";
            const string kit = "item_port_power_sta_1";
            var valleyPlan = new JObject { ["plan"] = Plan(valley) };
            var station = Node(thermal, valley, quartz, false);
            var stationRow = nodes[thermal]!;
            var inputs = (JArray)stationRow["costItems"]!;
            Check(inputs.Count == 0 && Strings(stationRow["preNode"]!).SequenceEqual(new[] { pole }), "Thermal Bank prerequisites");
            var row = Node(pole, valley, first, true);
            Check(Strings(nodes[pole]!["preNode"]!).SequenceEqual(new[] { diffuser }), "Relay Tower prerequisite");
            Check((string?)machines[kit]?["techId"] == thermal, "Thermal Bank kit technology");
            var recipe = craft["power_station_1"]!;
            var outcome = Only(recipe["outcomes"]);
            var positive = ((JArray)stationRow["unlockReward"]!).Where(x => (int?)x["count"] > 0).Single();
            Check((string?)positive["itemId"] == kit && (int?)positive["count"] == 1 &&
                (int?)stationRow["costPointCount"] > 0 &&
                (int?)stationRow["action"]?["actionType"] == 501 &&
                (string?)Only(Only(stationRow["action"]?["parameters"])?["valueStringList"]) == "item_bp_power_sta_1" &&
                (int?)recipe["usableLevel"] == 1 && (bool?)recipe["defaultUnlock"] == false &&
                (string?)outcome?["id"] == kit && (int?)outcome?["count"] == 1, "Thermal Bank reward and formula");
            station["pointCost"] = (int)stationRow["costPointCount"]!;
            station["kit"] = kit;
            station["kitCount"] = (int)positive["count"]!;
            station["recipe"] = (string)recipe["id"]!;
            valleyPlan["first"] = Layer(first, valley, "");
            valleyPlan["quartz"] = Layer(quartz, valley, first);
            valleyPlan["prerequisites"] = new JArray(Node(diffuser, valley, first, true), row);
            valleyPlan["station"] = station;
            const string fieldId = "tech_tundra_2_field_1";
            var fieldMissionFile = Path.Combine(json, "MissionRuntimeAsset", "f1m26.json");
            if (nodes[fieldId] is JToken fieldRow && File.Exists(fieldMissionFile))
            {
                var field = Node(fieldId, valley, quartz, false, hasCondition: true);
                var condition = Only(fieldRow["conditions"]);
                const string guideQuestId = "f1m26_q#3";
                const string licenceQuestId = "f1m26_q#4";
                const string licenceConditionId = "00314685";
                var mission = Data(fieldMissionFile);
                var quests = Pairs(mission["questDic"], fieldMissionFile).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
                var quest = quests.GetValueOrDefault(licenceQuestId);
                var requirement = Only(quest?["objectiveList"])?["condition"];
                var grant = fieldRow["unlockReward"] as JArray;
                Check((string?)mission["missionId"] == "f1m26" && (string?)mission["levelId"] == "map01_lv001" &&
                    (string?)Only(quest?["prevQuestIdList"]) == guideQuestId &&
                    (int?)quest?["objectiveConditionNum"] == 1 && (string?)quest?["rewardId"] == "" &&
                    MainCondition(requirement, licenceConditionId, "Beyond.Gameplay.CheckUnlockTech, Gameplay.Beyond") &&
                    (string?)requirement?["_facTechId"]?["constValue"] == fieldId &&
                    Strings(fieldRow["preNode"]!).SequenceEqual(new[] { thermal }) &&
                    (string?)condition?["techId"] == fieldId && (string?)condition?["conditionId"] == fieldId &&
                    (int?)condition?["conditionType"] == 18 &&
                    condition?["parameters"] is JArray { Count: 2 } parameters &&
                    (string?)Only(parameters[0]["valueStringList"]) == guideQuestId &&
                    (string?)Only(parameters[1]?["valueStringList"]) == "0" && (int?)Only(parameters[1]?["valueIntList"]) == 0 &&
                    fieldRow["costItems"] is JArray { Count: 0 } && (int?)fieldRow["costPointCount"] == 1 &&
                    (int?)fieldRow["action"]?["actionType"] == 501 &&
                    (string?)Only(Only(fieldRow["action"]?["parameters"])?["valueStringList"]) == "item_bp_loader_1" &&
                    grant is { Count: 2 } && grant.All(reward => (int?)reward["count"] == 0) &&
                    grant.Select(reward => (string?)reward["itemId"])
                        .OrderBy(id => id, StringComparer.Ordinal).SequenceEqual(new[] { "item_bp_loader_1", "item_bp_unloader_1" }),
                    "Valley Quartz Field licence and mission condition");
                field["pointCost"] = (int)fieldRow["costPointCount"]!;
                field["conditionId"] = (string)condition!["conditionId"]!;
                field["guideQuest"] = guideQuestId;
                field["mission"] = (string)mission["missionId"]!;
                field["licenceQuest"] = licenceQuestId;
                field["licenceCondition"] = licenceConditionId;
                field["recipes"] = new JArray(FieldRecipe("loader_1"), FieldRecipe("unloader_1"));
                valleyPlan["field"] = field;

                string FieldRecipe(string id)
                {
                    var formula = craft[id];
                    var item = "item_port_" + id;
                    var input = Only(formula?["ingredients"]);
                    var output = Only(formula?["outcomes"]);
                    Check((string?)formula?["id"] == id && (bool?)formula?["defaultUnlock"] == false &&
                        (int?)formula?["usableLevel"] == 1 && (string?)input?["id"] == "item_glass_cmpt" &&
                        (int?)input?["count"] == 20 && (string?)output?["id"] == item && (int?)output?["count"] == 1 &&
                        (string?)machines[item]?["techId"] == fieldId, $"Valley Field Workshop formula {id}");
                    return id;
                }
            }
            const string boxNodeId = "tech_tundra_2_conditioner_1";
            const string boxTemplate = "log_conditioner";
            const string boxItem = "item_log_conditioner";
            var boxNode = Node(boxNodeId, valley, first, true);
            var boxTech = nodes[boxNodeId]!;
            var boxReward = Only(boxTech["unlockReward"]);
            var boxValve = Table("FactoryBoxValveTable")[boxTemplate];
            Check(!boxTech["preNode"]!.Any() && !boxTech["costItems"]!.Any() &&
                (int?)boxTech["action"]?["actionType"] == 2004 &&
                (string?)Only(Only(boxTech["action"]?["parameters"])?["valueStringList"]) == "FacValve" &&
                (string?)boxReward?["itemId"] == boxItem && (int?)boxReward?["count"] == 0 &&
                (string?)machines[boxItem]?["techId"] == boxNodeId &&
                (string?)Table("FactoryItem2LogisticIdTable")[boxItem]?["logisticId"] == boxTemplate &&
                (int?)Table("ItemTable")[boxItem]?["maxBackpackStackCount"] == -1 &&
                (string?)boxValve?["id"] == boxTemplate && (string?)boxValve?["gridUnitData"]?["itemId"] == boxItem &&
                (int?)boxValve?["gridUnitData"]?["msPerRound"] > 0 &&
                Only(boxValve?["inputPorts"]) != null && Only(boxValve?["outputPorts"]) != null,
                "Valley Item Control Port");
            valleyPlan["boxControl"] = boxNode;

            JObject? wulingPlan = null;
            const string wuling = "tech_group_jinlong";
            if (groups[wuling] != null)
            {
                const string liquid = "tech_group_jinlong_liquid";
                const string automatic = "tech_jinlong_1_power_pole_3_diffuser_2";
                wulingPlan = new JObject { ["plan"] = Plan(wuling) };
                wulingPlan["liquid"] = Layer(liquid, wuling, "");
                wulingPlan["automaticPower"] = Node(automatic, wuling, liquid, true);
                var liquidDefaults = Strings(layers[liquid]!["techIds"]!)
                    .Where(id => (bool?)nodes[id]?["alreadyUnlock"] == true)
                    .Select(id => (string)Node(id, wuling, liquid, true)["id"]!)
                    .ToArray();
                Check(liquidDefaults.Contains(automatic) &&
                    liquidDefaults.Distinct(StringComparer.Ordinal).Count() == liquidDefaults.Length,
                    "Wuling liquid layer default technologies");
                wulingPlan["liquidDefaults"] = new JArray(liquidDefaults);
                Check((string?)machines["item_port_power_pole_3"]?["techId"] == automatic &&
                    (string?)machines["item_port_power_diffuser_2"]?["techId"] == automatic, "Wuling automatic power technology");

                var pump = FluidRecipe("pump_1", "tech_jinlong_1_pump_1", true);
                var dumper = FluidRecipe("dumper_1", "tech_jinlong_1_dumper_1", true);
                const string tankId = "tech_jinlong_1_liquid_storager_1";
                const string pipeId = "tech_jinlong_1_pipe_1";
                var tank = FluidRecipe("liquid_storager_1", tankId, false);
                var tankRow = nodes[tankId]!;
                var tankKit = ((JArray)tankRow["unlockReward"]!).Where(row => (int?)row["count"] > 0).Single();
                Check(liquidDefaults.Contains(pipeId) && Strings(tankRow["preNode"]!).SequenceEqual(new[] { pipeId }) &&
                    (int?)tankRow["costPointCount"] > 0 && (string?)tankKit["itemId"] == (string?)tank["kit"],
                    "fluid Tank prerequisites and grant");
                tank["id"] = tankId;
                tank["pointCost"] = (int)tankRow["costPointCount"]!;
                tank["kitCount"] = (int)tankKit["count"]!;
                const string junctionId = "tech_jinlong_1_splitter_connector_converger_1";
                const string conditionerId = "tech_jinlong_1_conditioner_1";
                var junction = Node(junctionId, wuling, liquid, false);
                var unlock = nodes[junctionId]!;
                var rewardRows = (JArray)unlock["unlockReward"]!;
                var logistics = Table("FactoryItem2LogisticIdTable");
                var itemTable = Table("ItemTable");
                Check(liquidDefaults.Contains(conditionerId) &&
                    Strings(unlock["preNode"]!).SequenceEqual(new[] { conditionerId }) &&
                    !unlock["costItems"]!.Any() && (int?)unlock["costPointCount"] > 0 &&
                    (int?)unlock["action"]?["actionType"] == 2004 &&
                    (string?)Only(Only(unlock["action"]?["parameters"])?["valueStringList"]) == "FacPipeSplitter" &&
                    rewardRows.Count == 3 && rewardRows.All(row => (int?)row["count"] == 0),
                    "Wuling pipe junction research");
                var routers = Table("FactoryLiquidRouterTable");
                var connectors = Table("FactoryLiquidConnectorTable");
                var valve = Node(conditionerId, wuling, liquid, true);
                var valveNode = nodes[conditionerId]!;
                const string valveTemplate = "log_pipe_conditioner";
                const string valveItem = "item_log_pipe_conditioner";
                var valveDef = Table("FactoryFluidValveTable")[valveTemplate]!;
                var valveGrant = Only(valveNode["unlockReward"]);
                var factoryConst = Table("FactoryConst");
                Check(Strings(valveNode["preNode"]!).SequenceEqual(new[] { pipeId }) &&
                    (int?)valveNode["action"]?["actionType"] == 0 &&
                    (string?)valveGrant?["itemId"] == valveItem && (int?)valveGrant?["count"] == 0 &&
                    (string?)machines[valveItem]?["techId"] == conditionerId &&
                    (string?)logistics[valveItem]?["logisticId"] == valveTemplate &&
                    (int?)itemTable[valveItem]?["maxBackpackStackCount"] == -1 && craft[valveTemplate] == null &&
                    (string?)valveDef["id"] == valveTemplate &&
                    (string?)valveDef["liquidUnitData"]?["itemId"] == valveItem &&
                    (int?)valveDef["liquidUnitData"]?["msPerRound"] > 0 &&
                    (int?)valveDef["liquidUnitData"]?["volume"] > 0 &&
                    Only(valveDef["inputPorts"]) != null && Only(valveDef["outputPorts"]) != null &&
                    (int?)factoryConst["facValveCountSliderStep"] > 0 &&
                    (int?)factoryConst["facValveCountSliderMin"] > 0 &&
                    (int?)factoryConst["facValveCountSliderMax"] >= (int?)factoryConst["facValveCountSliderMin"],
                    "Wuling Pipe Control Port and quantity setting");
                CheckJunction("log_pipe_splitter", routers, 1, 3, 6);
                CheckJunction("log_pipe_converger", routers, 3, 1, 6);
                CheckJunction("log_pipe_connector", connectors, 4, 4, 4);
                const string copper = "tech_group_jinlong_copper";
                const string acid = "tech_group_jinlong_acid";
                const string sprinklerId = "tech_jinlong_2_squirter_1";
                const string gasTankId = "tech_jinlong_4_gas_storager_1";
                const string flowRateId = "tech_jinlong_4_conditioner_maxflow";
                var sprinkler = ResearchMachine(sprinklerId, liquid, tankId, "squirter_1", false);
                var gasTank = ResearchMachine(gasTankId, copper, sprinklerId, "gas_storager_1", true);
                var gasPump = ResearchMachine("tech_jinlong_4_gas_pump_1", copper, "tech_jinlong_1_pump_1", "gas_pump_1", true);
                const string dismantlerId = "tech_jinlong_1_dismantler_1";
                const string cleanerId = "tech_jinlong_2_liquid_cleaner_1";
                var dismantler = ProcessingMachine(dismantlerId, liquid, "tech_jinlong_1_dumper_1", "dismantler_1", "item_bp_liquid_dismantler_1");
                var liquidRecipes = DismantlerProduction((string)dismantler["recipe"]!);
                dismantler["production"] = liquidRecipes.Single(row => (string?)row["formulaId"] == "dismantler_copper_sewage_1").DeepClone();
                dismantler["liquidRecipes"] = liquidRecipes;
                var cleaner = ProcessingMachine(cleanerId, copper, dismantlerId, "liquid_cleaner_1", "item_bp_liquid_cleaner_1");
                var flowRate = Node(flowRateId, wuling, acid, false, true);
                var flowRateRow = nodes[flowRateId]!;
                var rateRewards = ((JArray)flowRateRow["unlockReward"]!).ToDictionary(
                    reward => (string)reward["itemId"]!, reward => (int)reward["count"]!);
                Check(Strings(flowRateRow["preNode"]!).SequenceEqual(new[] { gasTankId }) &&
                    !flowRateRow["costItems"]!.Any() && (int?)flowRateRow["costPointCount"] > 0 &&
                    (int?)flowRateRow["action"]?["actionType"] == 2004 &&
                    (string?)Only(Only(flowRateRow["action"]?["parameters"])?["valueStringList"]) == "FacPipeValveSpeedLimit" &&
                    rateRewards.Count == 2 &&
                    rateRewards.TryGetValue("item_factech_conditioner_maxflow", out int flowRateReward) && flowRateReward == 0 &&
                    rateRewards.TryGetValue("item_factech_pipe_conditioner_maxflow", out int pipeReward) && pipeReward == 0,
                    "Wuling Flow Rate Adjustment prerequisites and system unlock");
                wulingPlan["fluids"] = new JObject
                {
                    ["pump"] = pump, ["dumper"] = dumper, ["tank"] = tank, ["conditioner"] = valve,
                    ["sprinkler"] = sprinkler, ["gasTank"] = gasTank, ["gasPump"] = gasPump,
                    ["dismantler"] = dismantler, ["cleaner"] = cleaner,
                    ["copper"] = Layer(copper, wuling, liquid), ["acid"] = Layer(acid, wuling, copper),
                    ["flowRate"] = new JObject { ["id"] = flowRate["id"], ["pointCost"] = (int)flowRateRow["costPointCount"]! },
                    ["junctions"] = new JObject { ["id"] = junction["id"], ["pointCost"] = (int)unlock["costPointCount"]! },
                };

                void CheckJunction(string template, JToken definitions, int inputs, int outputs, int type)
                {
                    string item = "item_" + template;
                    var def = definitions[template]!;
                    Check(rewardRows.Count(row => (string?)row["itemId"] == item) == 1 &&
                        (string?)machines[item]?["techId"] == junctionId &&
                        (string?)logistics[item]?["logisticId"] == template && (int?)logistics[item]?["type"] == type &&
                        (int?)itemTable[item]?["maxBackpackStackCount"] == -1 && craft[template] == null &&
                        (string?)def["id"] == template && (string?)def["liquidUnitData"]?["itemId"] == item &&
                        (int?)def["liquidUnitData"]?["msPerRound"] > 0 && (int?)def["liquidUnitData"]?["volume"] > 0 &&
                        ((JArray)def["inputPorts"]!).Count == inputs && ((JArray)def["outputPorts"]!).Count == outputs,
                        $"Wuling junction {template}");
                }

                JObject ProcessingMachine(string nodeId, string layer, string previous, string recipeId, string blueprint)
                {
                    var result = ResearchMachine(nodeId, layer, previous, recipeId, false, blueprint);
                    result["layer"] = layer;
                    result["prerequisite"] = previous;
                    result["blueprint"] = blueprint;
                    return result;
                }

                JArray DismantlerProduction(string template)
                {
                    const string mode = "liquid";
                    var craftModes = Table("FactoryMachineCrafterTable")[template]!;
                    var defaultMode = ((JArray)craftModes["modeMap"]!).Single(value => (string?)value["modeName"] == mode);
                    var groupId = (string)defaultMode["groupName"]!;
                    var group = Table("FactoryMachineCraftGroupTable")[groupId]!;
                    var formulas = Table("FactoryMachineCraftTable");
                    var items = Table("FactoryItemTable");
                    var bottles = Table("FullBottleTable");
                    var limitedReverse = Table("LimitedFormulaCraftIdReverseTable");
                    var limitedActivities = Table("ActivityLimitedFormulaTable");
                    var period = (int)group["msPerRound"]!;
                    var formulaIds = Strings(group["craftList"]!);
                    Check((bool?)craftModes["modeUnlockDefaultMap"]?[mode] == true && (bool?)defaultMode["isEnvMode"] == false &&
                        period > 0 && formulaIds.Length > 0 && formulaIds.Distinct(StringComparer.Ordinal).Count() == formulaIds.Length &&
                        ((JArray)group["pipeIngredientBufferBinding"]!).Count == 0 &&
                        (int?)Only(Only(group["pipeOutcomeBufferBinding"])?["bindingPortIndices"]) == 6 &&
                        (int?)Only(Only(group["pipeOutcomeBufferBinding"])?["pipePortPhaseType"]) == 2,
                        "Wuling Dismantler liquid mode and pipe binding");
                    var result = new JArray(formulaIds.Select(Project));
                    Check(result.Select(row => (string)row["input"]!).Distinct(StringComparer.Ordinal).Count() == result.Count,
                        "Wuling Dismantler liquid mode selects a unique recipe per input");
                    return result;

                    JObject Project(string formulaId)
                    {
                        var formula = formulas[formulaId]!;
                        var ingredient = Only(Only(formula["ingredients"])?["group"])!;
                        var products = (JArray)Only(formula["outcomes"])?["group"]!;
                        var input = (string)ingredient["id"]!;
                        var solid = products.Single(value => (int?)items[(string)value["id"]!]?["phaseType"] == 1);
                        var liquid = products.Single(value => (int?)items[(string)value["id"]!]?["phaseType"] == 2);
                        var liquidId = (string)liquid["id"]!;
                        var bottle = bottles[input]!;
                        var inputCount = (int)ingredient["count"]!;
                        var outputCount = (int)solid["count"]!;
                        var liquidCount = (int)liquid["count"]!;
                        var rounds = (int)formula["progressRound"]!;
                        var activity = (string?)limitedReverse[formulaId];
                        if (activity != null)
                            Check(Strings(limitedActivities[activity]!["timeLimitFormula"]!).Contains(formulaId),
                                $"Wuling Dismantler activity owner {activity} for {formulaId}");
                        Check((string?)formula["id"] == formulaId && (string?)formula["machineId"] == template &&
                            (string?)formula["formulaGroupId"] == groupId && (int?)formula["gasEnv"] == 0 &&
                            (int?)formula["byproduct"]?["count"] == 0 && (int?)formula["totalProgress"] > 0 &&
                            (int?)items[input]?["phaseType"] == 1 && products.Count == 2 &&
                            (string?)bottle["emptyBottleId"] == (string?)solid["id"] && (string?)bottle["liquidId"] == liquidId &&
                            inputCount > 0 && outputCount == inputCount && liquidCount == checked(inputCount * (int)bottle["liquidCapacity"]!) &&
                            rounds > 0,
                            $"Wuling Dismantler liquid recipe {formulaId}");
                        return new JObject
                        {
                            ["mode"] = mode, ["group"] = groupId, ["formulaId"] = formulaId,
                            ["input"] = input, ["inputCount"] = inputCount,
                            ["output"] = solid["id"], ["outputCount"] = outputCount,
                            ["liquid"] = liquidId, ["liquidCount"] = liquidCount,
                            ["durationMs"] = checked(period * rounds), ["totalProgress"] = formula["totalProgress"],
                            ["limitedActivity"] = activity,
                        };
                    }
                }

                JObject ResearchMachine(string nodeId, string layer, string previous, string recipeId, bool hidden, string? blueprintId = null)
                {
                    blueprintId ??= "item_bp_" + recipeId;
                    var result = FluidRecipe(recipeId, nodeId, false, layer, hidden, blueprintId);
                    var node = nodes[nodeId]!;
                    var rewards = (JArray)node["unlockReward"]!;
                    var positive = rewards.Where(reward => (int?)reward["count"] > 0).Single();
                    var blueprint = rewards.Single(reward => (string?)reward["itemId"] == blueprintId);
                    var kit = (string)result["kit"]!;
                    Check(Strings(node["preNode"]!).SequenceEqual(new[] { previous }) &&
                        (int?)node["costPointCount"] > 0 && rewards.Count == 2 &&
                        (string?)positive["itemId"] == kit && (int?)blueprint["count"] == 0 &&
                        (string?)Table("FactoryBuildingItemTable")[kit]?["buildingId"] == recipeId,
                        $"Wuling {recipeId} prerequisites and kit grant");
                    result["id"] = nodeId;
                    result["pointCost"] = (int)node["costPointCount"]!;
                    result["kitCount"] = (int)positive["count"]!;
                    return result;
                }

                JObject FluidRecipe(string recipeId, string nodeId, bool defaultNode, string layer = liquid, bool hidden = false, string? blueprintId = null)
                {
                    blueprintId ??= "item_bp_" + recipeId;
                    _ = Node(nodeId, wuling, layer, defaultNode, hidden);
                    var node = nodes[nodeId]!;
                    var recipe = craft[recipeId]!;
                    string item = "item_port_" + recipeId;
                    var output = Only(recipe["outcomes"]);
                    Check((string?)machines[item]?["techId"] == nodeId &&
                        (string?)recipe["id"] == recipeId && (bool?)recipe["defaultUnlock"] == false &&
                        (int?)recipe["usableLevel"] == 1 && (string?)output?["id"] == item && (int?)output?["count"] == 1 &&
                        !node["costItems"]!.Any() && (int?)node["action"]?["actionType"] == 501 &&
                        (string?)Only(Only(node["action"]?["parameters"])?["valueStringList"]) == blueprintId,
                        $"fluid Workshop recipe {recipeId}");
                    return new JObject { ["recipe"] = recipeId, ["kit"] = item };
                }
            }
            return new JObject { ["valley"] = valleyPlan, ["wuling"] = wulingPlan };

            JToken Table(string name) => Read(Path.Combine(tables, name + ".json"));
            static string[] Strings(JToken token) => token.Values<string>().Select(value => value!).ToArray();
            static void Check(bool match, string name)
            {
                if (!match) throw new InvalidDataException($"Factory power technology changed: {name}.");
            }
            JObject Plan(string groupId)
            {
                var group = groups[groupId]!;
                var condition = Only(group["conditions"])!;
                var id = (string)condition["conditionId"]!;
                var args = (JArray)condition["parameters"]!;
                Check((string?)group["groupId"] == groupId && (bool?)group["unlockSpCond"] == false &&
                    (string?)condition["groupId"] == groupId && (int?)condition["conditionType"] == 511 &&
                    JToken.DeepEquals(condition, conditions[id]) && args.Count == 2, $"power condition for {groupId}");
                var levelName = (string)Only(args[0]["valueStringList"])!;
                var target = (int)Only(args[1]["valueIntList"])!;
                Check(target > 0 && (float?)Only(args[1]["valueFloatList"]) == target &&
                    int.TryParse((string?)Only(args[1]["valueStringList"]), out int parsed) && parsed == target, $"power threshold for {groupId}");
                var level = Data(Path.Combine(json, "LevelConfig", levelName + ".json"));
                var map = Data(Path.Combine(json, "MapConfig", (string?)level["m_mapIdStr"] + ".json"));
                var scene = (int)level["m_idNum"]!;
                Check((string?)level["m_id"] == levelName && scene > 0 && (int?)level["m_scope"] == 1 &&
                    (string?)group["domainId"] == (string?)map["domainName"] && map["levelIds"]!.Values<int>().Contains(scene),
                    $"power source level for {groupId}");
                return new JObject
                {
                    ["group"] = groupId, ["chapter"] = (string)group["domainId"]!, ["condition"] = id,
                    ["level"] = levelName, ["scene"] = scene, ["map"] = (int)map["mapId"]!,
                    ["power"] = target, ["point"] = (string)group["costPointType"]!,
                };
            }
            JObject Layer(string id, string group, string previous)
            {
                var layer = layers[id]!;
                var cost = Only(layer["costItems"])!;
                Check((string?)layer["layerId"] == id && (string?)layer["groupId"] == group &&
                    Strings(groups[group]!["layerIds"]!).Contains(id) && (string?)layer["preLayer"] == previous &&
                    (bool?)layer["isTBD"] == false && (int?)cost["costItemCount"] > 0, $"layer cost for {id}");
                return new JObject { ["id"] = id, ["key"] = (string)cost["costItemId"]!, ["cost"] = (int)cost["costItemCount"]! };
            }
            JObject Node(string id, string group, string layer, bool automatic, bool hidden = false, bool hasCondition = false)
            {
                var node = nodes[id]!;
                var category = (string)node["category"]!;
                Check((string?)node["techId"] == id && (string?)node["groupId"] == group &&
                    (string?)node["layer"] == layer && (bool?)node["alreadyUnlock"] == automatic &&
                    (bool?)node["defaultHidden"] == hidden && node["conditions"]!.Any() == hasCondition &&
                    Strings(groups[group]!["techIds"]!).Contains(id) && Strings(layers[layer]!["techIds"]!).Contains(id) &&
                    Strings(categories[category]!["techIds"]!).Contains(id), $"node ownership for {id}");
                return new JObject { ["id"] = id, ["category"] = category };
            }
        }
    }
}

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
        private const string PipeLessonScene = "blackbox_pipe_1";
        private const string PipeLessonId = "dung_" + PipeLessonScene;

        internal static JObject PipesAndFluids(string tables, string json)
        {
            var folder = Path.Combine(json, "LevelData", PipeLessonScene);
            var factoryPath = Path.Combine(folder, PipeLessonScene + "_lv_data_sub_factory.json");
            if (!File.Exists(factoryPath)) return new JObject { ["lesson"] = null };

            var factory = Data(factoryPath);
            var world = Data(Path.Combine(folder, PipeLessonScene + "_lv_data.json"));
            var level = Data(Path.Combine(json, "LevelConfig", PipeLessonScene + ".json"));
            var blackbox = factory["blackbox"];
            var inventory = blackbox?["inventory"];
            var basic = blackbox?["basic"];
            var dungeon = Read(Path.Combine(tables, "DungeonTable.json"))[PipeLessonId];
            var mechanics = Read(Path.Combine(tables, "GameMechanicTable.json"))[PipeLessonId];
            var seriesId = "entrance_" + PipeLessonId;
            var series = Read(Path.Combine(tables, "DungeonSeriesTable.json"))[seriesId];
            var conditionId = (string?)Only(mechanics?["conditionIds"]);
            if (conditionId is null ||
                (string?)dungeon?["sceneId"] != PipeLessonScene ||
                (string?)mechanics?["gameCategory"] != "dungeon_factory" ||
                (string?)dungeon?["dungeonCategory"] != "dungeon_factory" ||
                (int?)dungeon?["costStamina"] != 0 ||
                (int?)mechanics?["costStamina"] != 0 ||
                (string?)Only(series?["includeDungeonIds"]) != PipeLessonId ||
                (string?)dungeon?["firstPassRewardId"] != (string?)mechanics?["firstPassRewardId"] ||
                (string?)dungeon?["extraRewardId"] != (string?)mechanics?["extraRewardId"] ||
                (string?)dungeon?["firstPassRewardId"] is not { Length: > 0 } firstReward ||
                (string?)dungeon?["extraRewardId"] is not { Length: > 0 } extraReward)
                throw new InvalidDataException("The Pipes and Fluids dungeon identity or reward route changed.");

            var condition = Read(Path.Combine(tables, "GameMechanicConditionTable.json"))[conditionId];
            var parameters = condition?["parameter"] as JArray;
            var mission = (string?)Only(parameters?.FirstOrDefault()?["valueStringList"]);
            if ((int?)condition?["conditionType"] != 19 || (int?)condition?["compareOperator"] != 3 ||
                (int?)condition?["progressToCompare"] != 1 || mission is not { Length: > 0 } ||
                (string?)condition?["gameMechanicsId"] != PipeLessonId)
                throw new InvalidDataException("The Pipes and Fluids mission-based unlock changed.");

            var sceneId = (int?)level["m_idNum"];
            if ((int?)level["m_scope"] != 2 || (string?)level["m_id"] != PipeLessonScene ||
                (int?)world["levelIdNum"] != sceneId || (int?)factory["levelIdNum"] != sceneId ||
                sceneId is not > 0)
                throw new InvalidDataException("The Pipes and Fluids Blackbox scope changed.");
            var main = Only(blackbox?["mainTask"]);
            var extra = Only(blackbox?["extraTask"]);
            var scriptId = (long?)main?["levelScriptId"];
            if (scriptId is not > 0 || (long?)extra?["levelScriptId"] != scriptId ||
                (string?)main?["taskId"] is not { Length: > 0 } mainId ||
                (string?)extra?["taskId"] is not { Length: > 0 } extraId)
                throw new InvalidDataException("The Pipes and Fluids task owners changed.");
            var scriptPath = Path.Combine(json, "LevelScriptData", PipeLessonScene, scriptId.Value + ".json");
            var script = Data(scriptPath);
            var objectives = Pairs(script["taskMap"], scriptPath).ToDictionary(row => row.Key, row => row.Value);
            if ((long?)script["scriptId"] != scriptId || inventory?["bagContent"] is not JArray stock ||
                (int?)inventory["bagSlotCount"] is not > 0 ||
                (bool?)inventory["depotManualInOutLocked"] != true ||
                inventory["depotContent"] is not JArray { Count: 0 } ||
                (bool?)basic?["enterFactoryModeOnSceneLoaded"] != true ||
                (bool?)basic?["lockLogisticPipe"] != false ||
                (bool?)basic?["lockLogisticPipeConnector"] != true ||
                (bool?)basic?["lockLogisticPipeConverger"] != true ||
                (bool?)basic?["lockLogisticPipeSplitter"] != true ||
                blackbox?["completeCondition"] is not JObject clearCondition ||
                clearCondition.Values().Any(value => (bool?)value != false))
                throw new InvalidDataException("The Pipes and Fluids authored stock or factory rules changed.");

            var interactiveRoot = Path.Combine(json, "Interactive");
            var interactiveIndex = Path.Combine(interactiveRoot, "InteractiveTable.json");
            var interactiveTable = Data(interactiveIndex);
            var variants = Pairs(interactiveTable["interactiveDataDict"], interactiveIndex).ToDictionary(row => row.Key, row => row.Value);
            var dropTemplate = Data(Path.Combine(interactiveRoot, "InteractiveData", "data_int_drop_common.json"));
            var map = Read(Path.Combine(json, "MapConfig", PipeLessonScene + ".json"));
            var mapId = (int?)map["mapId"];
            var hub = factory["predefinedParams"]?.SingleOrDefault(row => (string?)row["instKey"] == "hub")?["param"]?["hub"];
            var area = Only(Only(factory["factoryRegions"])?["areas"]);
            var areaLevel = Only(area?["levelData"]);
            var bounds = Only(areaLevel?["levelBounds"]);
            var hint = Only(factory["guideHints"]);
            var segment = Only(hint?["segments"]);
            var drain = objectives.Values.SelectMany(value => Pairs(value["conditionDict"], scriptPath))
                .Select(pair => pair.Value["condition"])
                .SingleOrDefault(cond => (string?)cond?["$type"] == "Beyond_Gameplay_CheckFluidVolume");
            if (mapId is not > 0 || (string?)map["mapIdStr"] != PipeLessonScene ||
                (int?)area?["index"] is not >= 0 || (int?)areaLevel?["level"] is not > 0 ||
                (long?)hub?["powerGenerate"] is not > 0 || (long?)hub?["powerSaveAmount"] is not > 0 ||
                (string?)hint?["hintId"] != "pipe_hint_01" || (int?)hint?["startFace"] != 3 ||
                (int?)segment?["x"] != 3 || (int?)segment?["y"] is not > 0 ||
                (int?)drain?["_comparer"]?["constValue"] != 5 || (int?)drain?["_targetVolume"]?["constValue"] is not >= 0 ||
                (long?)drain?["volumeId"]?["constValue"]?["id"] is not > 0)
                throw new InvalidDataException("The Pipes and Fluids factory bounds, power, guide, or drain objective changed.");

            var placementHints = (script["actionMap"]?["dataMap"]?["actionList"] as JArray)?
                .Where(action => (string?)action["$type"] == "Beyond_Gameplay_Actions_BuildingPosHintShow")
                .Select(action => new JObject
                {
                    ["template"] = action["_buildingId"]?["constValue"],
                    ["position"] = new JArray(CommVector(action["_worldPos"]?["constValue"])),
                    ["face"] = action["_worldDir"]?["constValue"],
                }).ToArray() ?? [];
            if (!placementHints.Select(row => (string?)row["template"]).SequenceEqual(new[] { "pump_1", "dumper_1" }))
                throw new InvalidDataException("The Pipes and Fluids placement hints changed.");

            var floating = new Dictionary<ulong, ulong>();
            foreach (var actor in world["interactives"]!.Where(row => (string?)row["entityDataIdKey"] == "int_water_volume_floater"))
            {
                var properties = actor["componentProperties"] as JArray;
                var water = (ulong)ResourceAtom(properties?.SingleOrDefault(row => (int?)row[0] == 35)?[1], "water_volume")["valueBit64"]!;
                var targets = properties?.SingleOrDefault(row => (int?)row[0] == 108)?[1];
                var ids = targets?.SingleOrDefault(row => (string?)row["key"] == "entity_list")?["value"]?["valueArray"];
                if (ids == null) continue;
                foreach (var id in ids) floating.Add((ulong)id["valueBit64"]!, water);
            }

            var mainGoal = Goal(mainId, firstReward);
            var extraGoal = Goal(extraId, extraReward);
            var required = mainGoal["required"]!.Concat(extraGoal["required"]!)
                .ToDictionary(row => (string)row["item"]!, row => (int)row["count"]!);
            var drops = world["interactives"]?.Where(actor =>
                    ((string?)actor["entityDataIdKey"])?.StartsWith("int_drop_", StringComparison.Ordinal) == true)
                .Select(actor =>
                {
                    var count = (int?)ResourceAtom(actor["properties"], "count")["valueBit64"];
                    var item = (string?)ResourceAtom(actor["properties"], "item_id")["valueString"];
                    var variant = variants.GetValueOrDefault((string)actor["entityDataIdKey"]!);
                    if ((string?)variant?["templateId"] != "int_drop_common" ||
                        (bool?)actor["isClientOnly"] != false || (int?)actor["entityType"] != 32 ||
                        (int?)actor["createState"] != 0 || (ulong?)actor["levelLogicId"] is not > 0 ||
                        item is null || !required.ContainsKey(item) || count is not > 0)
                        throw new InvalidDataException("A Pipes and Fluids material drop changed ownership or count.");
                    return new JObject
                    {
                        ["id"] = actor["levelLogicId"], ["item"] = item, ["count"] = count,
                        ["position"] = new JArray(CommVector(actor["position"])),
                        ["radius"] = InteractionSphere(actor, dropTemplate),
                        ["floaterVolume"] = floating.GetValueOrDefault((ulong)actor["levelLogicId"]!),
                    };
                }).OrderBy(drop => (ulong)drop["id"]!).ToArray() ?? [];
            if (drops.Select(drop => (ulong)drop["id"]!).Distinct().Count() != drops.Length ||
                required.Any(pair => drops.Where(drop => (string?)drop["item"] == pair.Key)
                    .Sum(drop => (int)drop["count"]!) != pair.Value))
                throw new InvalidDataException("The Pipes and Fluids material drops cannot satisfy the task rows.");

            return new JObject
            {
                ["lesson"] = new JObject
                {
                    ["id"] = PipeLessonId, ["seriesId"] = seriesId, ["unlockConditionId"] = conditionId, ["unlockMission"] = mission,
                    ["chapter"] = PipeLessonScene, ["sceneId"] = sceneId, ["scriptId"] = scriptId,
                    ["spawnPosition"] = new JArray(CommVector(level["m_playerInitPos"])),
                    ["spawnRotation"] = new JArray(CommVector(level["m_playerInitRot"])),
                    ["bagSlots"] = inventory["bagSlotCount"], ["stock"] = stock.DeepClone(),
                    ["factory"] = new JObject
                    {
                        ["mapId"] = mapId,
                        ["generation"] = hub!["powerGenerate"],
                        ["storage"] = hub["powerSaveAmount"],
                        ["panelIndex"] = area!["index"], ["panelLevel"] = areaLevel!["level"],
                        ["panelStart"] = GridVector(bounds?["start"]), ["panelSize"] = GridVector(bounds?["size"]),
                        ["guideStart"] = GridVector(hint!["startPoint"]), ["guideLength"] = segment!["y"],
                        ["drainVolume"] = drain!["volumeId"]!["constValue"]!["id"],
                        ["drainAtMost"] = drain["_targetVolume"]!["constValue"],
                        ["placementHints"] = new JArray(placementHints),
                    },
                    ["main"] = mainGoal,
                    ["extra"] = extraGoal,
                    ["drops"] = new JArray(drops),
                },
            };

            static JArray GridVector(JToken? position)
            {
                if (position is not JObject || new[] { "x", "y", "z" }.Any(key => position[key]?.Type != JTokenType.Integer))
                    throw new InvalidDataException("The Pipes and Fluids grid coordinate changed.");
                return new JArray((int)position["x"]!, (int)position["y"]!, (int)position["z"]!);
            }

            JObject Goal(string id, string rewardId)
            {
                if (!objectives.TryGetValue(id, out var task) || (bool?)task["needManualCheck"] != true ||
                    (bool?)task["canBeTracked"] != true)
                    throw new InvalidDataException($"The Blackbox task {id} no longer requires manual completion.");
                var nodes = Pairs(task["conditionDict"], scriptPath).ToArray();
                var rootRow = nodes.SingleOrDefault(node => (bool?)node.Value["isMainObjective"] == true);
                var root = rootRow.Value?["condition"];
                if ((string?)root?["$type"] != "Beyond_Gameplay_CombineCondition" ||
                    (string?)root["uniqueId"] != rootRow.Key ||
                    (int?)rootRow.Value?["objectiveEnum"] != 0 ||
                    (string?)root["conditionEvalString"] != "{0}and{1}" ||
                    root["subConditions"] is not JArray { Count: 0 } || nodes.Length != 3)
                    throw new InvalidDataException($"The Blackbox task {id} changed its conjunction or leaf graph.");
                var requirements = nodes.Where(node => (bool?)node.Value["isMainObjective"] == false).Select(node =>
                {
                    var leaf = node.Value["condition"];
                    if ((string?)leaf?["$type"] != "Beyond_Gameplay_HasItemCount" ||
                        (string?)leaf["uniqueId"] != node.Key ||
                        (bool?)leaf["useCurrentScope"] != true ||
                        (int?)leaf["_compareOperator"]?["constValue"] != 3 ||
                        (int?)leaf["_progressToCompare"]?["constValue"] is not > 0 ||
                        (string?)leaf["_itemId"]?["constValue"] is not { Length: > 0 } item)
                        throw new InvalidDataException($"The Blackbox task {id} changed a scoped material requirement.");
                    return new JObject
                    {
                        ["item"] = item, ["count"] = leaf["_progressToCompare"]!["constValue"],
                        ["conditionId"] = node.Key,
                    };
                }).ToArray();
                if (requirements.Length != 2)
                    throw new InvalidDataException($"The Blackbox task {id} has an ambiguous main objective.");
                return new JObject
                {
                    ["taskId"] = id, ["rewardId"] = rewardId, ["objectiveConditionId"] = rootRow.Key,
                    ["required"] = new JArray(requirements),
                };
            }
        }
    }
}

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
        private const string ValleyResourceArena = "dung01_sdg001";
        private const string ValleyResourceSeries = "dung01_group_exp01";
        private const string ValleyResourceArenaTemplate = "LST_Sdg_Exp_Graph";
        private const string ResourceStartTask = "43d9061d";
        private const string ResourceStartCondition = "ab5c3617";
        private const string ResourceClearTask = "280405e5";
        private const string ResourceClearCondition = "529f04ab";
        private const ulong ResourceEntrance = 200001663;
        private const ulong ResourceStartActor = 12900010002;
        private const ulong ResourceExitActor = 12900010001;

        internal static JObject ValleyResourceDungeon(string tables, string json)
        {
            var missionPath = Path.Combine(json, "MissionRuntimeAsset", ValleyCampMission + ".json");
            if (!File.Exists(missionPath)) return new JObject { ["route"] = null };
            var mission = Data(missionPath);
            var quests = Pairs(mission["questDic"], missionPath).ToDictionary(row => row.Key, row => row.Value);
            var main = (mission["mainPathQuests"] as JArray)?.Values<string>().ToArray();
            const string departure = "e1m6_q#10d5";
            const string enter = "e1m6_q#11";
            const string pass = "e1m6_q#12";
            const string exit = "e1m6_q#13";
            const string enterCondition = "5fb8688d";
            const string passCondition = "a55ab22b";
            const string exitCondition = "02521912";
            string[] gameIds = ["dung01_exp01", "dung01_exp02"];
            string[] passIds = ["c02a352b", "b323d17e"];
            if (!quests.ContainsKey(enter) && main?.Contains(enter) != true) return new JObject { ["route"] = null };

            var combine = Objective(pass, enter, passCondition, "CombineCondition");
            var leaves = combine["subConditions"] as JArray;
            if ((string?)mission["missionId"] != ValleyCampMission || (string?)mission["levelId"] != ValleyPassDestination ||
                main?.SkipWhile(id => id != departure).SequenceEqual(new[] { departure, enter, pass, exit }) != true ||
                (string?)Objective(enter, departure, enterCondition, "CheckPlayerInMap")["_mapId"]?["constValue"] != ValleyResourceArena ||
                (string?)Objective(exit, pass, exitCondition, "CheckPlayerInMap")["_mapId"]?["constValue"] != ValleyPassDestination ||
                (string?)combine["conditionEvalString"] != "{0} or {1}" || leaves?.Count != 2 ||
                !gameIds.Select((id, index) => MainCondition(leaves[index], passIds[index], "Beyond.Gameplay.CheckPassGameMechanicsId, Gameplay.Beyond") &&
                    (string?)leaves[index]["gameMechanicsId"]?["constValue"] == id).All(match => match))
                throw new InvalidDataException("The Valley resource dungeon no longer matches the authored enter, alternate clear and return quests.");

            var origin = Data(Path.Combine(json, "LevelData", ValleyPassDestination, ValleyPassDestination + "_lv_data.json"));
            var entrance = ResourceActor(origin, ResourceEntrance, "int_system_dungeon_entry_yellow01", 1);
            var component = (entrance["componentProperties"] as JArray)?.SingleOrDefault(row => (int?)row[0] == 243)?[1];
            if ((int?)origin["levelIdNum"] != ValleyPassDestinationScene ||
                (string?)ResourceAtom(component, "system_inst_key")["valueString"] != ValleyResourceSeries)
                throw new InvalidDataException("The resource dungeon entrance no longer points to the authored series.");

            var unlockCondition = entrance["progressLockCondition"];
            if ((string?)unlockCondition?["$type"] != "Beyond_Gameplay_SimpleConditionCheckMissionState" ||
                (int?)unlockCondition["compareOperator"] != 0 || (int?)unlockCondition["compareTarget"] != 3 ||
                (string?)unlockCondition["missionId"] is not { Length: > 0 } entranceMission)
                throw new InvalidDataException("The resource dungeon entrance changed its mission lock.");
            var interactiveData = Path.Combine(json, "Interactive", "InteractiveData");
            var entranceTemplate = Data(Path.Combine(interactiveData, "data_int_system_dungeon_entry.json"));
            var startTemplate = Data(Path.Combine(interactiveData, "data_int_dungeon_spot.json"));
            var entranceRadius = InteractionSphere(entrance, entranceTemplate);

            var arena = Data(Path.Combine(json, "LevelConfig", ValleyResourceArena + ".json"));
            var arenaSceneId = (int?)arena["m_idNum"];
            if ((string?)arena["m_id"] != ValleyResourceArena || (string?)arena["m_mapIdStr"] != ValleyResourceArena ||
                arenaSceneId != 129 || (int?)arena["m_scope"] != 1 || (bool?)arena["m_isDimensionLevel"] != false)
                throw new InvalidDataException("The resource dungeon arena changed.");
            var battle = Data(Path.Combine(json, "LevelData", ValleyResourceArena, ValleyResourceArena + "_lv_data_sub_battle.json"));
            var start = ResourceActor(battle, ResourceStartActor, "int_dungeon_spot", 0);
            var exitActor = ResourceActor(battle, ResourceExitActor, "int_dungeon_exit_resource", 1);
            var startTemplatePath = Path.Combine(json, "Interactive", "InteractiveData", "data_int_dungeon_spot.json");
            var startRadius = InteractionSphere(start, startTemplate);
            var state = Pairs(startTemplate["propertyKeyToIdMap"], startTemplatePath).SingleOrDefault(row => row.Key == "state").Value;
            if ((int?)battle["levelIdNum"] != arenaSceneId || (string?)startTemplate["id"] != "int_dungeon_spot" ||
                (int?)state != 7 || !BitProperty(startTemplate["saveProperties"], "state", 3, 0))
                throw new InvalidDataException("The resource dungeon start actor no longer has its authored state field.");

            var template = Data(Path.Combine(json, "LevelScriptTemplateData", ValleyResourceArenaTemplate + ".json"));
            var begin = ResourceTask(template, ResourceStartTask, ResourceStartCondition, "InteractiveCheckInt");
            var finish = ResourceTask(template, ResourceClearTask, ResourceClearCondition, "CheckMonsterSpawnerComplete");
            if ((int?)begin["_entityId"]?["paramSource"] != 19 || (string?)begin["_entityId"]?["path"] != "startEntity" ||
                (string?)BppcScriptConstant(begin, "_key") != "state" || (int?)BppcScriptConstant(begin, "_compareValue") != 1 ||
                (int?)BppcScriptConstant(begin, "_comparer") != 0 || (int?)finish["spawnerId"]?["paramSource"] != 19 ||
                (string?)finish["spawnerId"]?["path"] != "Spawner")
                throw new InvalidDataException("The EXP dungeon template changed its start or completion witness.");

            var series = Read(Path.Combine(tables, "DungeonSeriesTable.json"))[ValleyResourceSeries];
            var stages = Read(Path.Combine(tables, "DungeonTable.json"));
            var mechanics = Read(Path.Combine(tables, "GameMechanicTable.json"));
            var unlocks = Read(Path.Combine(tables, "GameMechanicConditionTable.json"));
            var constants = Read(Path.Combine(tables, "DungeonConst.json"));
            var rewards = Read(Path.Combine(tables, "RewardTable.json"));
            var enemies = Read(Path.Combine(tables, "EnemyTable.json"));
            var attributes = Read(Path.Combine(tables, "EnemyAttributeTemplateTable.json"));
            if ((string?)series?["id"] != ValleyResourceSeries ||
                (string?)series["gameCategory"] != "dungeon_resource" ||
                series["includeDungeonIds"] is not JArray { Count: 5 } listed || !listed.Take(2).Values<string>().SequenceEqual(gameIds) ||
                listed.Values<string>().Distinct(StringComparer.Ordinal).Count() != listed.Count ||
                (int?)constants["initStaminaLimit"] is not > 0 || (int?)constants["staminaRecoverDuration"] is not > 0 ||
                (int?)constants["staminaRecoverValue"] is not > 0 || (string?)constants["staminaItemId"] != "item_ap")
                throw new InvalidDataException("The resource dungeon stages or their clear and Sanity rules changed.");

            var seriesIds = listed.Select(row => (string?)row is { Length: > 0 } id ? id :
                throw new InvalidDataException("The resource dungeon series contains an empty stage id.")).ToArray();
            return new JObject
            {
                ["route"] = new JObject
                {
                    ["missionId"] = ValleyCampMission, ["seriesId"] = ValleyResourceSeries,
                    ["originSceneId"] = ValleyPassDestinationScene, ["arenaSceneId"] = arenaSceneId,
                    ["arenaKey"] = ValleyResourceArena, ["departureQuest"] = departure,
                    ["enter"] = Quest(enter, enterCondition), ["pass"] = Quest(pass, passCondition), ["exit"] = Quest(exit, exitCondition),
                    ["entrance"] = Actor(entrance), ["start"] = Actor(start), ["exitActor"] = Actor(exitActor),
                    ["entranceMission"] = entranceMission,
                    ["entranceRadius"] = entranceRadius, ["startRadius"] = startRadius,
                    ["spawnPosition"] = new JArray(CommVector(arena["m_playerInitPos"])),
                    ["spawnRotation"] = new JArray(CommVector(arena["m_playerInitRot"])),
                    ["startStatePropertyId"] = (int)state!,
                    ["startTask"] = Quest(ResourceStartTask, ResourceStartCondition),
                    ["clearTask"] = Quest(ResourceClearTask, ResourceClearCondition),
                    ["stamina"] = new JObject
                    {
                        ["initialLimit"] = (int)constants["initStaminaLimit"]!,
                        ["recoverSeconds"] = (int)constants["staminaRecoverDuration"]!,
                        ["recoverValue"] = (int)constants["staminaRecoverValue"]!,
                    },
                    ["stages"] = new JArray(seriesIds.Select((id, index) => Stage(id, index))),
                },
            };

            JToken Objective(string id, string previous, string condition, string type)
            {
                var quest = quests.GetValueOrDefault(id);
                var objective = Only(quest?["objectiveList"])?["condition"];
                if (!BridgeChainQuest(quest, id, previous, 1) ||
                    !MainCondition(objective, condition, "Beyond.Gameplay." + type + ", Gameplay.Beyond"))
                    throw new InvalidDataException($"The resource dungeon quest {id} changed its condition or predecessor.");
                return objective!;
            }

            JObject Stage(string id, int index)
            {
                var dungeon = stages[id];
                var game = mechanics[id];
                var reward = (string?)dungeon?["rewardId"];
                if ((string?)dungeon?["dungeonId"] != id || (string?)dungeon["dungeonSeriesId"] != ValleyResourceSeries ||
                    (string?)dungeon["levelId"] != ValleyPassDestination || (string?)dungeon["sceneId"] != ValleyResourceArena ||
                    (bool?)dungeon["canDirectlyGetReward"] != false || (string?)game?["gameMechanicsId"] != id ||
                    (int?)game["difficulty"] != index + 1 || (int?)dungeon["costStamina"] is not > 0 ||
                    (int?)game["costStamina"] != (int?)dungeon["costStamina"] || (string?)game["rewardId"] != reward ||
                    reward == null || (string?)rewards[reward]?["rewardId"] != reward ||
                    game["conditionIds"] is not JArray conditions || conditions.Count != Math.Min(index, 2))
                    throw new InvalidDataException($"The dungeon table, mechanics and reward disagree for {id}.");

                var requiresClear = index == 0 ? null : seriesIds[index - 1];
                if (requiresClear != null)
                {
                    var clear = Condition(conditions[0], id, 5031); // CheckPassGameMechanicsId
                    if ((int?)clear["progressToCompare"] != 1 ||
                        (string?)Only(Only(clear["parameter"])?["valueStringList"]) != requiresClear)
                        throw new InvalidDataException($"The resource dungeon stage {id} changed its prior clear requirement.");
                }
                int? minimumWorldLevel = null;
                if (conditions.Count == 2)
                {
                    var worldLevel = Condition(conditions[1], id, 5270); // CheckWorldLevel
                    minimumWorldLevel = (int?)worldLevel["progressToCompare"];
                    if (minimumWorldLevel is not > 0 || worldLevel["parameter"] is not JArray { Count: 0 })
                        throw new InvalidDataException($"The resource dungeon stage {id} changed its world level requirement.");
                }

                var brief = (battle["levelScriptBriefDataDict"] as JArray)?.Select(row => row[1]!).SingleOrDefault(
                    row => (string?)ResourceAtom(row["properties"], "StartSubGame")["valueString"] == id);
                var scriptId = (ulong?)brief?["scriptId"] ?? 0;
                var encounterId = (ulong?)ResourceAtom(brief?["properties"], "encounter")["valueBit64"] ?? 0;
                var spawnerId = (ulong?)ResourceAtom(brief?["properties"], "Spawner")["valueBit64"] ?? 0;
                var script = Data(Path.Combine(json, "LevelScriptData", ValleyResourceArena, FormattableString.Invariant($"{scriptId}.json")));
                var module = (script["modules"] as JArray)?.SingleOrDefault(row => (ulong?)row[0] == encounterId)?[1];
                var spawner = (battle["spawners"] as JArray)?.SingleOrDefault(row => (ulong?)row["spawnerId"] == spawnerId);
                if ((int?)brief?["maxStage"] != 1 || encounterId == 0 ||
                    (ulong?)ResourceAtom(brief["properties"], "startEntity")["valueBit64"] != ResourceStartActor ||
                    (ulong?)ResourceAtom(brief["properties"], "exitEntity")["valueBit64"] != ResourceExitActor ||
                    (string?)script["lstTemplatePath"] != "Data/Json/LevelScriptTemplateData/" + ValleyResourceArenaTemplate + ".json" ||
                    (ulong?)script["scriptId"] != scriptId || (string?)module?["$type"] != "Beyond_Gameplay_EncounterData" ||
                    (ulong?)module["id"] != encounterId || (ulong?)module["spawnerId"] != spawnerId || (int?)module["activateMode"] != 2 ||
                    (ulong?)spawner?["belongLevelScriptId"] != scriptId ||
                    (string?)spawner["configId"] is not { Length: > 0 } configId)
                    throw new InvalidDataException($"The resource dungeon stage {id} has no coherent authored encounter.");

                var config = Data(Path.Combine(json, "SpawnerConfig", ValleyResourceArena, configId + ".json"));
                if ((string?)config["configId"] != configId) throw new InvalidDataException($"The resource dungeon spawner {configId} changed.");
                return new JObject
                {
                    ["id"] = id, ["passConditionId"] = index < passIds.Length ? passIds[index] : null, ["difficulty"] = index + 1,
                    ["staminaCost"] = (int)dungeon["costStamina"]!, ["rewardId"] = reward,
                    ["requiresClear"] = requiresClear, ["minimumWorldLevel"] = minimumWorldLevel,
                    ["scriptId"] = scriptId, ["encounterId"] = encounterId, ["spawnerId"] = spawnerId,
                    ["waves"] = ResourceDungeonWaves(config, enemies, attributes),
                };
            }

            JToken Condition(JToken condition, string stage, int type)
            {
                var id = (string?)condition;
                var row = id == null ? null : unlocks[id];
                if (row == null || (string?)row["conditionId"] != id || (string?)row["gameMechanicsId"] != stage ||
                    (int?)row["conditionType"] != type || (int?)row["compareOperator"] != 3)
                    throw new InvalidDataException($"The resource dungeon stage {stage} changed condition {id}.");
                return row;
            }

            static JObject Actor(JToken row) => new()
            {
                ["id"] = (ulong)row["levelLogicId"]!, ["position"] = new JArray(CombatVector(row, "position")),
                ["rotation"] = new JArray(CombatVector(row, "rotation")),
            };

            static JObject Quest(string id, string condition) => new() { ["id"] = id, ["conditionId"] = condition };
        }

        private static JToken ResourceActor(JToken layer, ulong id, string template, int createState)
        {
            var actor = (layer["interactives"] as JArray)?.SingleOrDefault(row => (ulong?)row["levelLogicId"] == id);
            if ((string?)actor?["entityDataIdKey"] != template || (int?)actor["createState"] != createState)
                throw new InvalidDataException($"The resource dungeon actor {id} has changed its template or creation state.");
            return actor;
        }

        private static float InteractionSphere(JToken actor, JToken template)
        {
            var observer = (template["componentList"] as JArray)?.SingleOrDefault(row =>
                (string?)row["$type"] == "Beyond_Gameplay_Core_TriggerObserverComponentData");
            var properties = observer?["propertyList"];
            var overrides = (actor["componentProperties"] as JArray)?.SingleOrDefault(row => (int?)row[0] == 0)?[1];
            JToken Property(string key) => (overrides as JArray)?.Any(row => (string?)row["key"] == key) == true
                ? ResourceAtom(overrides, key) : ResourceAtom(properties, key);
            var radius = BitConverter.Int32BitsToSingle((int)Property("radius")["valueBit64"]!);
            var center = (properties as JArray)?.SingleOrDefault(row => (string?)row["key"] == "center")?["value"]?["valueArray"];
            if ((int?)Property("shape")["valueBit64"] != 2 || !float.IsFinite(radius) || radius <= 0 ||
                (int?)Property("interactive_direction_check")["valueBit64"] != 0 ||
                (overrides as JArray)?.Any(row => (string?)row["key"] == "center") == true ||
                center is not JArray { Count: 3 } || center.Any(axis => (long?)axis["valueBit64"] != 0))
                throw new InvalidDataException("The resource dungeon interactive changed its centered trigger sphere.");
            return radius;
        }

        private static JToken ResourceAtom(JToken? properties, string key) =>
            Only((properties as JArray)?.SingleOrDefault(row => (string?)row["key"] == key)?["value"]?["valueArray"])
                ?? throw new InvalidDataException($"The resource dungeon is missing property {key}.");

        private static JToken ResourceTask(JToken template, string task, string id, string type)
        {
            var node = (template["taskMap"] as JArray)?.SingleOrDefault(row => (string?)row[0] == task)?[1];
            var condition = Only(node?["conditionDict"]);
            var body = condition?[1]?["condition"];
            if ((bool?)node?["needManualCheck"] != false || (string?)condition?[0] != id ||
                (bool?)condition[1]?["isMainObjective"] != true || (string?)body?["$type"] != "Beyond_Gameplay_" + type ||
                (string?)body["uniqueId"] != id)
                throw new InvalidDataException($"The resource dungeon task {task} is missing its authored condition.");
            return body;
        }

        private static JArray ResourceDungeonWaves(JToken config, JToken enemiesById, JToken attributes)
        {
            var settings = config["settings"];
            if ((bool?)settings?["autoComplete"] != true || (bool?)settings["forbidDrop"] != true ||
                (bool?)settings["enemyLevelUseLevelGrade"] != false || config["enemyLibrary"] is not JArray library ||
                config["waveMap"] is not JArray { Count: > 0 } waves)
                throw new InvalidDataException("The resource dungeon spawner settings changed.");
            var templates = library.ToDictionary(row => (string)row["key"]!);
            var result = new JArray();
            foreach (var row in waves)
            {
                var wave = row[1]!;
                if ((int?)wave["waveMode"] is not (0 or 2) || (bool?)wave["defaultDisable"] != false ||
                    (bool?)wave["repeatable"] != false || (bool?)wave["hasDeadlineBegin"] != false ||
                    wave["groupMap"] is not JArray { Count: > 0 } groups)
                    throw new InvalidDataException("The resource dungeon uses an unsupported wave rule.");
                var groupsOut = new JArray();
                foreach (var pair in groups)
                {
                    var group = pair[1]!;
                    if ((int?)group["groupMode"] is not (0 or 1 or 2) || (bool?)group["defaultDisable"] != false ||
                        (bool?)group["hasDeadlineBegin"] != false || (bool?)group["limitGroupMaxCount"] != false ||
                        group["actionMap"] is not JArray { Count: > 0 } actions)
                        throw new InvalidDataException("The resource dungeon uses an unsupported spawn group rule.");
                    var enemies = new JArray();
                    foreach (var actionPair in actions)
                    {
                        var action = actionPair[1]!;
                        var key = (string)action["libraryKey"]!;
                        var enemy = templates.GetValueOrDefault(key);
                        var count = (int)action["spawnCount"]!;
                        if ((string?)action["$type"] != "Beyond_Gameplay_SpawnerActions_SpawnMonsterFromTemplateV2" ||
                            (bool?)action["defaultDisable"] != false || (bool?)action["startPointInvalid"] != false ||
                            (int?)action["actionId"] is not > 0 || count is < 1 or > 10 ||
                            (string?)enemy?["enemyId"] is not { Length: > 0 } template || (int?)enemy["enemyLevel"] is not > 0)
                            throw new InvalidDataException("The resource dungeon spawn action no longer resolves to an enabled enemy.");
                        var enemyRow = enemiesById[template];
                        var level = (int)enemy["enemyLevel"]!;
                        if (enemyRow == null || (string?)enemyRow["enemyId"] != template || enemyRow["attrModifiers"] is not JArray { Count: 0 } ||
                            (string?)enemyRow["attrTemplateId"] is not { Length: > 0 } attributeTemplate ||
                            attributes[attributeTemplate]?["levelDependentAttributes"] is not JArray levels || levels.Count < level)
                            throw new InvalidDataException($"The resource dungeon enemy {template} is missing unmodified attributes for level {level}.");
                        // The native wave warm-up uses the entity's registered pose as its base
                        // before applying client-side NavMesh placement and facing.
                        var position = CombatVector(action, "position");
                        var rotation = CombatVector(action, "rotation");
                        for (var spawn = 0; spawn < count; spawn++)
                        {
                            var entry = new JObject
                            {
                                ["actionId"] = (int)action["actionId"]!, ["spawnIndex"] = spawn, ["libraryKey"] = key,
                                ["templateId"] = template, ["level"] = level,
                                ["position"] = new JArray(position), ["rotation"] = new JArray(rotation),
                            };
                            if (attributeTemplate != template) entry["attributeTemplateId"] = attributeTemplate;
                            enemies.Add(entry);
                        }
                    }
                    groupsOut.Add(new JObject
                    {
                        ["id"] = (int)group["groupId"]!, ["key"] = (string?)group["groupKey"],
                        ["mode"] = (int)group["groupMode"]!, ["priorKills"] = (int)group["groupModeKillCount"]!,
                        ["targetKey"] = (string?)group["groupModeTargetKey"], ["delay"] = (float)group["timestamp"]!,
                        ["enemies"] = enemies,
                    });
                }
                result.Add(new JObject
                {
                    ["id"] = (int)wave["waveId"]!, ["key"] = (string?)wave["waveKey"],
                    ["hidden"] = (bool)wave["isHidden"]!, ["mode"] = (int)wave["waveMode"]!,
                    ["priorKills"] = (int)wave["waveModeKillCount"]!, ["targetKey"] = (string?)wave["waveModeTargetKey"],
                    ["groups"] = groupsOut,
                });
            }
            return result;
        }
    }
}

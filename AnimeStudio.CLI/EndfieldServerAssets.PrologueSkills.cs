#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject PrologueSkills(string tables, string json)
        {
            const string levelName = "indie_dg002", missionId = "e0m0", questId = "e0m0_q#5", conditionId = "b2d90818";
            const ulong scriptId = 8700030000;
            var mission = Data(Path.Combine(json, "MissionRuntimeAsset", missionId + ".json"));
            var quest = mission["questDic"]?[questId];
            var objective = Only(quest?["objectiveList"]);
            var condition = objective?["condition"];
            if ((string?)mission["levelId"] != levelName || (string?)Only(quest?["prevQuestIdList"]) != "e0m0_q#4" ||
                (int?)quest?["objectiveConditionNum"] != 1 || (string?)quest["rewardId"] != "" ||
                (string?)condition?["uniqueId"] != conditionId || (int?)condition["_progressToCompare"]?["constValue"] != 1 ||
                (int?)condition["_comparer"]?["constValue"] != 0 ||
                (string?)condition["$type"] != "Beyond.Gameplay.GameConditionServerPlaceHolder, Gameplay.Beyond" ||
                (int?)mission["propertyKeyToIdMap"]?["beforetowerTracker"] != 3 ||
                objective?["trackingInfoList"] is not JArray { Count: 2 } tracking ||
                !tracking.Select((row, i) => (string?)row["sceneId"] == levelName &&
                    (string?)row["filterCondition"]?["missionId"] == missionId &&
                    (string?)row["filterCondition"]?["missionVarName"] == "beforetowerTracker" &&
                    (int?)row["filterCondition"]?["compareTarget"] == i).All(x => x))
                throw new InvalidDataException("Cold Start skill lesson changed its authored objective or tracker.");

            var level = Data(Path.Combine(json, "LevelData", levelName, levelName + "_lv_data_sub_01.json"));
            var brief = (level["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(row => (ulong?)row[0] == scriptId)?[1];
            var script = Data(Path.Combine(json, "LevelScriptData", levelName, scriptId + ".json"));
            if ((int?)level["levelIdNum"] != 87 || (ulong?)brief?["scriptId"] != scriptId || (int?)brief["levelScriptType"] != 1 ||
                (ulong?)script["scriptId"] != scriptId || (int?)script["startType"] != 1)
                throw new InvalidDataException("Cold Start skill lesson changed its sublevel or startup owner.");
            var propertyIds = (brief["propertyIdToKeyMap"] as JArray)!.ToDictionary(row => (string)row[1]!, row => (int)row[0]!);
            var properties = (brief["properties"] as JArray)!.ToDictionary(row => (string)row["key"]!, row => row["value"]!);
            if (ReadProperty("privateStage", 12, 3) != 0 || ReadProperty("isSkillFinished", 1, 1) != 0 ||
                ReadProperty("isUSkillFinished", 2, 1) != 0)
                throw new InvalidDataException("Cold Start skill lesson changed the authored default properties.");

            var battleSpawner = ReadProperty("skillEnemy", 1037, 50);
            var ultimateSpawner = ReadProperty("ultimateEnemy", 1038, 50);
            if (battleSpawner != 8700030002 || ultimateSpawner != 8700030001)
                throw new InvalidDataException("Cold Start skill lesson changed its native spawner binding.");
            CheckGuide(93, 94, 98, 95, 1, "guide_battle_player_skill");
            CheckGuide(99, 100, 101, 2, 2, "guide_battle_player_skillS");
            CheckGuideComplete(64, "guide_battle_player_skill", 67, "#8658c978");
            CheckGuideComplete(70, "guide_battle_player_skillS", 72, "#0568b0ac");
            CheckCast(76, 4, 48, 49);
            CheckCast(51, 128, 52, 53);
            CheckSpawnerCompletion(110, "skillEnemy", first: 111, firstWall: 80005, secondWall: null);
            CheckSpawnerCompletion(115, "ultimateEnemy", first: 117, firstWall: 80003, secondWall: 80005);
            RequireCallback(script, 111, 114, "finishSkill");

            const string enemyId = "eny_0021_agmelee_prolog";
            var enemy = Data(Path.Combine(tables, "EnemyTable.json"))[enemyId];
            var attributes = (string?)enemy?["attrTemplateId"];
            if (attributes == null || Data(Path.Combine(tables, "EnemyAttributeTemplateTable.json"))[attributes]?["levelDependentAttributes"] is not JArray { Count: >= 50 } ||
                enemy?["attrModifiers"] is not JArray { Count: 2 } modifiers)
                throw new InvalidDataException("Cold Start skill lesson enemy attributes are missing.");

            return new JObject
            {
                ["sceneId"] = 87, ["scriptId"] = scriptId, ["missionId"] = missionId, ["questId"] = questId,
                ["conditionId"] = conditionId, ["trackerProperty"] = 3, ["privateStageProperty"] = 12,
                ["battleDoneProperty"] = 1, ["ultimateDoneProperty"] = 2, ["finishBattleEvent"] = "finishSkill",
                ["battle"] = Phase(80001, 7, 2, "#caa46450", 20, "#cecf7dc1", 12, "#8658c978", battleSpawner,
                    new[] { 17, 18 }, new[] { 80004, 80005 }, new[] { (2, (string?)"101", 1, "F412C69A", 3, 3, true), (9, (string?)"102", 2, "F8752394", 6, 3, false) }),
                ["ultimate"] = Phase(80002, 23, 1, "#9e9e4f51", 27, "#d5b8bc10", 36, "#0568b0ac", ultimateSpawner,
                    new[] { 31, 32 }, new[] { 80003, 80005 }, new[] { (2, (string?)null, 1, "12FB0481", 3, 5, true) }),
            };

            ulong ReadProperty(string key, int id, int type)
            {
                if (!propertyIds.TryGetValue(key, out var actualId) || actualId != id || !properties.TryGetValue(key, out var value) ||
                    (int?)value["type"] != type || (ulong?)Only(value["valueArray"])?["valueBit64"] is not ulong result)
                    throw new InvalidDataException($"Cold Start skill lesson changed its {key} property.");
                return result;
            }

            void CheckGuide(int header, int branch, int predicate, int guide, int stage, string group)
            {
                var changed = Node(script, "headerList", header);
                var conditionNode = Node(script, "getterList", predicate);
                var select = Node(script, "actionList", branch);
                var begin = Node(script, "actionList", guide);
                if (!Action(changed, "ScriptEvent_OnPropertyChanged") || Next(changed) != branch ||
                    (string?)BppcScriptConstant(changed, "_propertyKey") != "privateStage" ||
                    !Action(select, "IfElseAction") || (int?)select["_condition"]?["idRef"] != predicate ||
                    !Action(conditionNode, "IntCompare") || (int?)BppcScriptConstant(conditionNode, "_comparer") != 0 ||
                    (int?)BppcScriptConstant(conditionNode, "_valueB") != stage ||
                    !Action(begin, "ManuallyStartGuideGroup") || (string?)BppcScriptConstant(begin, "_groupId") != group ||
                    (header == 93 ? (int?)select["_onTrueID"] != guide : Next(Node(script, "actionList", (int)select["_onTrueID"]!)) != guide))
                    throw new InvalidDataException($"Cold Start skill lesson changed its authored stage {stage} guide.");
            }

            void CheckGuideComplete(int id, string group, int call, string callback)
            {
                var guide = Node(script, "headerList", id);
                if (!Action(guide, "LevelEvent_OnGuideGroupComplete") ||
                    (string?)BppcScriptConstant(guide, "_guideIdFilter") != group)
                    throw new InvalidDataException($"Cold Start skill lesson changed its guide receipt for {group}.");
                RequireCallback(script, Next(guide), call, callback);
            }

            void CheckCast(int id, int skillType, int entities, int remove)
            {
                var cast = Node(script, "headerList", id);
                // The exporter retains identical copies reached by both the cast and guide branches.
                var lists = (script["actionMap"]?["dataMap"]?["actionList"] as JArray)?
                    .Where(node => (int?)node["_ID"] == entities).ToArray() ?? Array.Empty<JToken>();
                var list = lists.FirstOrDefault();
                var finishBuff = Node(script, "actionList", remove);
                if (!Action(cast, "LevelEvent_OnEntityCastSkill") || Next(cast) != entities ||
                    (int?)BppcScriptConstant(cast, "_skillTypeFilter") != skillType ||
                    (bool?)BppcScriptConstant(cast, "_isCharacter") != true ||
                    list == null || lists.Any(other => !JToken.DeepEquals(other, list)) ||
                    !Action(list, "RepeatEntityPtrListAction") || (int?)list["_doID"] != remove ||
                    !Action(finishBuff, "FinishBuffUsingId") ||
                    (string?)BppcScriptConstant(finishBuff, "_buffId") != "buff_prolog_enemy_high_dmg_reduction")
                    throw new InvalidDataException($"Cold Start skill lesson changed its authored cast filter {skillType}.");
            }

            void CheckSpawnerCompletion(int id, string property, int first, int firstWall, int? secondWall)
            {
                var header = Node(script, "headerList", id);
                var disable = Node(script, "actionList", first);
                if (!Action(header, "LevelEvent_OnSpawnerComplete") || (int?)header["_spawnerFilter"]?["paramSource"] != 200 ||
                    (string?)header["_spawnerFilter"]?["path"] != property || !WallAction(disable, firstWall, false) ||
                    (secondWall is int other && !WallAction(Node(script, "actionList", Next(disable)), other, false)))
                    throw new InvalidDataException($"Cold Start skill lesson changed the clear path for {property}.");
            }

            JObject Phase(int slot, int header, int shape, string start, int startCall, string present, int presentCall, string guide,
                ulong spawner, int[] wallActions, int[] wallSlots,
                (int Id, string? Key, int Mode, string Library, int First, int Count, bool Reduced)[] expected)
            {
                var entry = Node(script, "headerList", header);
                if (!Action(entry, "ScriptEvent_OnLeaderEnterTriggerVolume") || (int?)BppcScriptConstant(entry, "_triggerSlotIdFilter") != slot)
                    throw new InvalidDataException($"Cold Start skill lesson changed its authored entry {slot}.");
                RequireCallback(script, Next(entry), startCall, start);
                RequireCallback(script, Next(entry), presentCall, present);
                var (center, yaw, bounds) = BppcLeaderGeometry(script, slot, expectedShape: shape, allowSphereYaw: shape == 2);
                var walls = new JArray();
                foreach (var (action, wallSlot) in wallActions.Zip(wallSlots))
                {
                    var wall = (level["airWalls"] as JArray)?.SingleOrDefault(row => (ulong?)row["scriptId"] == scriptId && (int?)row["slotId"] == wallSlot);
                    var geometry = Only(wall?["polyLineWalls"]);
                    if (!WallAction(Node(script, "actionList", action), wallSlot, true) || (bool?)wall?["defaultOn"] != false ||
                        (bool?)geometry?["enableNavObstacle"] != true || geometry["posList"] is not JArray { Count: >= 2 } points)
                        throw new InvalidDataException($"Cold Start skill lesson changed its authored wall {wallSlot}.");
                    walls.Add(new JObject { ["height"] = Coordinates2(geometry["heightRange"]), ["points"] = new JArray(points.Select(Coordinates2)) });
                }

                var anchor = (level["spawners"] as JArray)?.SingleOrDefault(row => (ulong?)row["spawnerId"] == spawner);
                var name = $"sc_{levelName}_{spawner}";
                if ((ulong?)anchor?["belongLevelScriptId"] != scriptId || (string?)anchor["configId"] != name ||
                    (bool?)anchor["enableWaveDieEvent"] != false || Vector(anchor["rotation"]).Any(a => (float)a != 0))
                    throw new InvalidDataException("Cold Start skill lesson changed a spawner anchor.");
                var origin = Vector(anchor["position"]);
                var config = Data(Path.Combine(json, "SpawnerConfig", levelName, name + ".json"));
                var settings = config["settings"];
                var pair = Only(config["waveMap"]);
                var wave = pair is JArray { Count: 2 } ? pair[1] : null;
                if ((string?)config["configId"] != name || (bool?)settings?["autoComplete"] != true ||
                    (bool?)settings["forbidDrop"] != true || (bool?)settings["enemyLevelUseLevelGrade"] != false ||
                    (int?)pair?[0] != 1 || (int?)wave?["waveId"] != 1 || (int?)wave["waveMode"] != 0 ||
                    (bool?)wave["hasDeadlineBegin"] != false || (bool?)wave["repeatable"] != false ||
                    (bool?)wave["defaultDisable"] != false || wave["groupMap"] is not JArray groups || groups.Count != expected.Length)
                    throw new InvalidDataException("Cold Start skill lesson changed its authored no-drop wave.");
                var library = (config["enemyLibrary"] as JArray)!.ToDictionary(row => (string)row["key"]!);
                var exported = new JArray();
                foreach (var (id, key, mode, enemyKey, first, count, reduced) in expected)
                {
                    var group = groups.Single(row => (int?)row[1]?["groupId"] == id)[1]!;
                    var template = library[enemyKey];
                    var buff = Only(template["bornBuffList"]);
                    if ((string?)group["groupKey"] != key || (int?)group["groupMode"] != mode || (bool?)group["hasDeadlineBegin"] != false ||
                        (bool?)group["defaultDisable"] != false || group["actionMap"] is not JArray actions || actions.Count != count ||
                        (string?)template["enemyId"] != enemyId || (int?)template["enemyLevel"] != 50 ||
                        (reduced ? (string?)buff?["buffId"] != "buff_prolog_enemy_high_dmg_reduction" :
                            template["bornBuffList"] is not JArray { Count: 0 }))
                        throw new InvalidDataException($"Cold Start skill lesson changed group {id} or its born buff.");
                    var enemies = new JArray();
                    for (var actionId = first; actionId < first + count; actionId++)
                    {
                        var entryAction = actions.Single(row => (int?)row[1]?["actionId"] == actionId)[1]!;
                        if ((string?)entryAction["$type"] != "Beyond_Gameplay_SpawnerActions_SpawnMonsterFromTemplateV2" ||
                            (string?)entryAction["libraryKey"] != enemyKey || (int?)entryAction["spawnCount"] != 1 ||
                            (bool?)entryAction["startPointInvalid"] != false || (bool?)entryAction["defaultDisable"] != false)
                            throw new InvalidDataException($"Cold Start skill lesson changed spawn action {actionId}.");
                        var position = Vector(entryAction["position"]);
                        enemies.Add(new JObject { ["actionId"] = actionId, ["spawnIndex"] = 0,
                            ["libraryKey"] = enemyKey, ["templateId"] = enemyId, ["attributeTemplateId"] = attributes, ["level"] = 50,
                            ["position"] = new JArray(position.Zip(origin, (a, b) => (float)a + (float)b)),
                            ["rotation"] = Vector(entryAction["rotation"]),
                            ["attributeScale"] = new JObject { ["hpFinalMultiplier"] = Modifier(modifiers, 1, 4),
                                ["attackMultiplier"] = Modifier(modifiers, 2, 1) },
                        });
                    }
                    exported.Add(new JObject { ["id"] = id, ["enemies"] = enemies });
                }

                return new JObject { ["slot"] = slot, ["center"] = new JArray(center), ["yaw"] = yaw, ["bounds"] = bounds,
                    ["startEvent"] = start, ["presentEvent"] = present, ["guideEvent"] = guide,
                    ["spawnerId"] = spawner, ["waveId"] = 1, ["groups"] = exported, ["walls"] = walls };
            }
        }
    }
}

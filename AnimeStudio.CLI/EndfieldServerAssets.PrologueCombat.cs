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
        internal static JObject PrologueCombat(string tables, string json)
        {
            const string levelName = "indie_dg002";
            const string missionId = "e0m0", questId = "e0m0_q#3", conditionId = "e68bf6d8";
            const ulong fightId = 8700000004, spawnerId = 8700000002, aftermathId = 8700020004;
            const string spawnerConfig = "sc_indie_dg002_8700000002";
            var mission = Data(Path.Combine(json, "MissionRuntimeAsset", missionId + ".json"));
            var quest = mission["questDic"]?[questId];
            var goal = Only(quest?["objectiveList"])?["condition"];
            if ((string?)mission["missionId"] != missionId || (string?)mission["levelId"] != levelName ||
                (int?)mission["propertyKeyToIdMap"]?["CombatTutorDone"] != 2 ||
                (string?)Only(quest?["prevQuestIdList"]) != "e0m0_q#2" || (int?)quest?["objectiveConditionNum"] != 1 ||
                (string?)quest["rewardId"] != "" || (string?)goal?["uniqueId"] != conditionId ||
                (string?)goal["$type"] != "Beyond.Gameplay.GameConditionServerPlaceHolder, Gameplay.Beyond" ||
                (int?)goal["_comparer"]?["constValue"] != 0 || (int?)goal["_progressToCompare"]?["constValue"] != 1)
                throw new InvalidDataException("Cold Start first combat no longer has its authored objective.");

            var level = Data(Path.Combine(json, "LevelData", levelName, levelName + "_lv_data.json"));
            var anchor = (level["spawners"] as JArray)?.SingleOrDefault(row => (ulong?)row["spawnerId"] == spawnerId);
            if ((int?)level["levelIdNum"] != 87 || (ulong?)anchor?["belongLevelScriptId"] != fightId ||
                (string?)anchor["configId"] != spawnerConfig || (bool?)anchor["enableWaveDieEvent"] != false)
                throw new InvalidDataException("Cold Start first combat spawner has changed its scene owner.");
            var fight = Script(fightId, 2);
            var aftermath = Script(aftermathId, 0);
            var entry = Node(fight, "headerList", 11);
            var finish = Node(fight, "headerList", 60);
            var wallFirst = Node(fight, "actionList", Next(entry));
            var wallSecond = Node(fight, "actionList", Next(wallFirst));
            var lockInput = Node(fight, "actionList", Next(wallSecond));
            var releaseFirst = Node(fight, "actionList", Next(finish));
            var releaseSecond = Node(fight, "actionList", Next(releaseFirst));
            if (!Action(entry, "ScriptEvent_OnLeaderEnterTriggerVolume") || (int?)BppcScriptConstant(entry, "_triggerSlotIdFilter") != 80002 ||
                !WallAction(wallFirst, 80004, true) || !WallAction(wallSecond, 80003, true) ||
                !Action(lockInput, "RaiseCustomScriptEvent") || (string?)BppcScriptConstant(lockInput, "_eventKey") != "LockInput" ||
                !Action(finish, "LevelEvent_OnSpawnerComplete") || (ulong?)BppcScriptConstant(finish, "_spawnerFilter")?["id"] != spawnerId ||
                !WallAction(releaseFirst, 80004, false) || !WallAction(releaseSecond, 80003, false))
                throw new InvalidDataException("Cold Start first combat no longer brackets its authored air walls.");
            RequireCallback(fight, Next(lockInput), 17, "#fe97f6fe");
            RequireCallback(fight, Next(lockInput), 28, "#c5aaa576");
            RequireCallback(fight, Next(releaseSecond), 63, "#251df3ad");

            var guide = Node(fight, "actionList", 26);
            var setInput = Node(fight, "actionList", 39);
            if (!Action(guide, "ManuallyStartGuideGroup") || (string?)BppcScriptConstant(guide, "_groupId") != "guide_battle_enemy_intro" ||
                !Action(setInput, "SetEnablePlayerAction") || (int?)BppcScriptConstant(setInput, "_actionMask") != -1 ||
                (bool?)BppcScriptConstant(setInput, "_enablePlayerInput") != true)
                throw new InvalidDataException("Cold Start first combat no longer restores input for its attack guide.");

            var lookAt = BppcScriptConstant(Node(fight, "actionList", 21), "lookAt1");
            var point = (fight["interactives"] as JArray)?.SingleOrDefault(row => row is JArray { Count: 2 } && (int?)row[0] == 40001)?[1];
            if ((int?)lookAt?["slotId"] != 40001 || (bool?)lookAt["useSlotId"] != true ||
                (ulong?)point?["belongLevelScriptId"] != fightId || (bool?)point["isClientOnly"] != false ||
                (string?)point["entityDataIdKey"] != "int_empty" || (int?)point["createState"] != 0)
                throw new InvalidDataException("Cold Start first combat changed its authored camera marker.");

            var enemyTable = Data(Path.Combine(tables, "EnemyTable.json"));
            var attrTable = Data(Path.Combine(tables, "EnemyAttributeTemplateTable.json"));
            var config = Data(Path.Combine(json, "SpawnerConfig", levelName, spawnerConfig + ".json"));
            var settings = config["settings"];
            var wavePair = Only(config["waveMap"]);
            var wave = wavePair is JArray { Count: 2 } ? wavePair[1] : null;
            if ((string?)config["configId"] != spawnerConfig || (bool?)settings?["autoComplete"] != true ||
                (bool?)settings["enemyLevelUseLevelGrade"] != false || (bool?)settings["forbidDrop"] != true ||
                (int?)wavePair?[0] != 1 || (int?)wave?["waveId"] != 1 || (int?)wave["waveMode"] != 0 ||
                (bool?)wave["repeatable"] != false || (bool?)wave["defaultDisable"] != false ||
                (bool?)wave["hasDeadlineBegin"] != false || wave["groupMap"] is not JArray { Count: 3 } groups ||
                config["enemyLibrary"] is not JArray { Count: 2 } library)
                throw new InvalidDataException("Cold Start first combat no longer uses one authored no-drop wave.");
            var templates = library.ToDictionary(row => (string)row["key"]!);
            var exportedGroups = new JArray();
            foreach (var (slot, groupId, key, mode, actionIds) in new[]
            {
                (1, 2, "101", 1, new[] { 3 }), (2, 4, "102", 2, new[] { 5 }), (3, 6, "103", 2, new[] { 7, 8 }),
            })
            {
                var group = groups.Single(row => (int?)row[0] == slot)[1]!;
                if ((int?)group["groupId"] != groupId || (string?)group["groupKey"] != key || (int?)group["groupMode"] != mode ||
                    (bool?)group["hasDeadlineBegin"] != false || (bool?)group["limitGroupMaxCount"] != false ||
                    (bool?)group["defaultDisable"] != false || (int?)group["groupModeKillCount"] != 0 ||
                    group["actionMap"] is not JArray actions || actions.Count != actionIds.Length)
                    throw new InvalidDataException($"Cold Start first combat changed spawn group {key}.");
                var enemies = new JArray();
                foreach (var actionId in actionIds)
                {
                    var action = actions.Single(row => (int?)row[1]?["actionId"] == actionId)[1]!;
                    var lib = (string)action["libraryKey"]!;
                    var enemy = templates.GetValueOrDefault(lib);
                    var template = (string?)enemy?["enemyId"];
                    var expected = slot < 3 ? "eny_0021_agmelee_prolog" : "eny_0021_agmelee_prolog2";
                    var row = enemyTable[expected];
                    var attr = (string?)row?["attrTemplateId"];
                    if ((string?)action["$type"] != "Beyond_Gameplay_SpawnerActions_SpawnMonsterFromTemplateV2" ||
                        (bool?)action["defaultDisable"] != false || (bool?)action["startPointInvalid"] != false ||
                        (int?)action["spawnCount"] != 1 || (int?)enemy?["enemyLevel"] != 50 || template != expected ||
                        (string?)row?["enemyId"] != expected || attr == null ||
                        attrTable[attr]?["levelDependentAttributes"] is not JArray { Count: >= 50 } ||
                        row["attrModifiers"] is not JArray { Count: 2 } modifiers)
                        throw new InvalidDataException($"Cold Start first combat changed authored spawn action {actionId}.");
                    // The client applies this action's own offset, timing, AI and facing to the
                    // spawner anchor it preloads for the registered entity.
                    _ = Vector(action["position"]);
                    _ = Vector(action["rotation"]);
                    enemies.Add(new JObject
                    {
                        ["actionId"] = actionId, ["spawnIndex"] = 0, ["libraryKey"] = lib, ["templateId"] = template,
                        ["attributeTemplateId"] = attr, ["level"] = 50,
                        ["position"] = Vector(anchor["position"]), ["rotation"] = Vector(anchor["rotation"]),
                        ["attributeScale"] = new JObject
                        {
                            ["hpFinalMultiplier"] = Modifier(modifiers, 1, 4),
                            ["attackMultiplier"] = Modifier(modifiers, 2, 1),
                        },
                    });
                }
                exportedGroups.Add(new JObject { ["id"] = groupId, ["enemies"] = enemies });
            }

            return new JObject
            {
                ["sceneId"] = 87, ["missionId"] = missionId, ["questId"] = questId, ["conditionId"] = conditionId,
                ["clearProperty"] = 2, ["scriptId"] = fightId, ["spawnerId"] = spawnerId, ["waveId"] = 1,
                ["unlockEvent"] = "#fe97f6fe", ["startEvent"] = "#c5aaa576", ["clearEvent"] = "#251df3ad",
                ["entry"] = EntryBox(fight, 80002),
                ["walls"] = new JArray(Wall(80003), Wall(80004)),
                ["camera"] = new JObject { ["slot"] = 40001, ["template"] = "int_empty",
                    ["position"] = Vector(point["position"]), ["rotation"] = Vector(point["rotation"]) },
                ["groups"] = exportedGroups, ["afterScriptId"] = aftermathId,
                ["after"] = Volume(aftermath, 80001, 6, 8, "#6e48a952", "StopLevelSeqLoopSegment", "levelseq_e0m0_004"),
            };

            JToken Script(ulong id, int mode)
            {
                var data = Data(Path.Combine(json, "LevelScriptData", levelName, FormattableString.Invariant($"{id}.json")));
                if ((ulong?)data["scriptId"] != id || (int?)data["startType"] != mode)
                    throw new InvalidDataException($"Cold Start combat script {id} changed its startup mode.");
                return data;
            }

            JObject Wall(int slot)
            {
                var row = (level["airWalls"] as JArray)?.SingleOrDefault(item =>
                    (ulong?)item["scriptId"] == fightId && (int?)item["slotId"] == slot);
                var wall = Only(row?["polyLineWalls"]);
                if ((bool?)row?["defaultOn"] != false || (bool?)wall?["enableNavObstacle"] != true ||
                    wall["posList"] is not JArray { Count: >= 2 } points)
                    throw new InvalidDataException($"Cold Start combat air wall {slot} changed shape or defaults.");
                return new JObject { ["height"] = Coordinates2(wall["heightRange"]),
                    ["points"] = new JArray(points.Select(Coordinates2)) };
            }
        }

        private static bool WallAction(JToken action, int slot, bool enabled)
        {
            var wall = BppcScriptConstant(action, "_airWallPtr");
            return Action(action, "AirWallEnable") && (int?)wall?["slotId"] == slot && (bool?)wall["useSlotId"] == true &&
                (bool?)BppcScriptConstant(action, "_enable") == enabled;
        }

        private static double Modifier(JArray modifiers, int type, int formula)
        {
            var row = modifiers.SingleOrDefault(row => (int?)row["attrType"] == type);
            var value = (double?)row?["attrValue"];
            if ((int?)row?["modifierType"] != formula || (int?)row["modifyAttributeType"] != 0 ||
                value is not double scalar || !double.IsFinite(scalar))
                throw new InvalidDataException("Cold Start combat modifier no longer uses its authored attribute formula.");
            return scalar;
        }

        private static JObject EntryBox(JToken script, int slot)
        {
            var volume = (script["triggerVolumes"] as JArray)?.SingleOrDefault(pair => (int?)pair[0] == slot)?[1];
            var shape = Only(volume?["shapeList"]);
            if ((int?)volume?["slotId"] != slot || (int?)volume["triggerCountLimit"] != 1 ||
                (bool?)volume["waitSrvRes"] != false || (bool?)volume["triggerOnPole"] != false ||
                (bool?)volume["enterCheckOnGround"] != false || (int?)shape?["shapeType"] != 1)
                throw new InvalidDataException("Cold Start combat entry no longer has its one-shot leader box.");
            var half = Vector(shape["size"]).Select(axis => (float)axis * 0.5f).ToArray();
            if (half.Any(axis => axis <= 0f)) throw new InvalidDataException("Cold Start combat entry box is empty.");
            return new JObject { ["slot"] = slot, ["center"] = Vector(shape["position"]),
                ["rotation"] = Vector(shape["rotation"]), ["half"] = new JArray(half) };
        }

        private static JArray Coordinates2(JToken? vector)
        {
            var x = (float?)vector?["x"];
            var y = (float?)vector?["y"];
            if (x is not float a || y is not float b || !float.IsFinite(a) || !float.IsFinite(b))
                throw new InvalidDataException("Cold Start combat air wall has an invalid coordinate.");
            return new JArray(a, b);
        }
    }
}

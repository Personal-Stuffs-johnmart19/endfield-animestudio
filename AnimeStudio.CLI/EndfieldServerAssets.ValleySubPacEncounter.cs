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
        private const string DefenseCinematicQuest = "e1m6_q#8";
        private const string DefenseCombatQuest = "e1m6_q#9";
        private const string DefenseCinematicCondition = "459ed9ec";
        private const string DefenseCombatCondition = "f1661a35";
        private const ulong DefenseEncounterScript = 200000065;
        private const ulong DefenseSpawner = 200000003;
        private const int DefenseEntrySlot = 80001;
        private const string DefenseStartEvent = "#429f07c9";
        private const string DefenseClientEvent = "#a0e25c45";

        private static JObject ExportDefenseEncounter(string jsonDir, IReadOnlyDictionary<string, JToken> quests)
        {
            var cinematic = quests.GetValueOrDefault(DefenseCinematicQuest);
            var fight = quests.GetValueOrDefault(DefenseCombatQuest);
            var flag = Only(cinematic?["objectiveList"])?["condition"];
            var clear = Only(fight?["objectiveList"])?["condition"];
            if (!BridgeChainQuest(cinematic, DefenseCinematicQuest, SubPacDefenseReportQuest, 1) ||
                !BridgeChainQuest(fight, DefenseCombatQuest, DefenseCinematicQuest, 1) ||
                !MainCondition(flag, DefenseCinematicCondition, "Beyond.Gameplay.CheckLevelScriptPropertyBool, Gameplay.Beyond") ||
                (string?)flag?["_mapId"]?["constValue"] != ValleyPassDestination ||
                (ulong?)flag["_scriptId"]?["constValue"]?["scriptId"] != DefenseEncounterScript ||
                (string?)flag["_key"]?["constValue"] != "done" || (bool?)flag["_value"]?["constValue"] != true ||
                (int?)flag["_comparer"]?["constValue"] != 0 || !MainCondition(clear, DefenseCombatCondition, ServerPlaceholder) ||
                (int?)clear?["_comparer"]?["constValue"] != 0 || (int?)clear["_progressToCompare"]?["constValue"] != 1)
                throw new InvalidDataException("The Valley defense cinematic and encounter quest conditions changed.");

            var scene = Data(Path.Combine(jsonDir, "LevelData", ValleyPassDestination, ValleyPassDestination + "_lv_data.json"));
            var brief = (scene["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(row =>
                row is JArray { Count: 2 } && (ulong?)row[0] == DefenseEncounterScript)?[1];
            var property = Only(brief?["propertyIdToKeyMap"]);
            var script = Data(Path.Combine(jsonDir, "LevelScriptData", ValleyPassDestination, "200000065.json"));
            if ((string?)scene["sceneId"] != ValleyPassDestination || (int?)scene["levelIdNum"] != ValleyPassDestinationScene ||
                (long?)brief?["dataPath"]?["hash"] != -1551285782467812333L || (ulong?)brief["scriptId"] != DefenseEncounterScript ||
                (int?)brief["levelScriptType"] != 0 || (int?)brief["maxStage"] != 1 || property is not JArray { Count: 2 } ||
                (int?)property[0] != 1 || (string?)property[1] != "done" || !BitProperty(brief["properties"], "done", 1, 0) ||
                (ulong?)script["scriptId"] != DefenseEncounterScript || (ulong?)script["parentLevelScriptId"] != 0 ||
                (int?)script["startType"] != 0 || (int?)script["endType"] != 0 || (int?)script["levelScriptType"] != 0)
                throw new InvalidDataException("The Valley defense encounter script or its done property changed.");

            var (activationCenter, activationRadius) = BridgeInspectionSphere(script["activeShapeList"], 125f);
            var (startCenter, startRadius) = BridgeInspectionSphere(script["startShapeList"], 16f);
            var (entryCenter, _, entryBounds) = BppcLeaderGeometry(script, DefenseEntrySlot, 2);
            var volume = Only(script["triggerVolumes"])?[1];
            if (!CommVectorMatches(activationCenter, entryCenter) || !CommVectorMatches(startCenter, entryCenter) ||
                (float?)entryBounds["sphere"] != startRadius || (int?)volume?["triggerCountLimit"] != 1 ||
                (bool?)volume["waitSrvRes"] != false)
                throw new InvalidDataException("The Valley defense encounter entry volume changed.");

            var graph = script["actionMap"]?["dataMap"];
            var actions = ((JArray)graph!["actionList"]!).ToDictionary(a => (int)a["_ID"]!);
            var headers = ((JArray)graph["headerList"]!).ToDictionary(a => (int)a["_ID"]!);
            if (!SubPacNode(headers.GetValueOrDefault(5), "ScriptEvent_OnLeaderEnterTriggerVolume", 5, "40100f54", 6, current: false) ||
                (int?)BppcScriptConstant(headers[5], "_triggerSlotIdFilter") != DefenseEntrySlot ||
                !BridgeInspectionCallback(actions.GetValueOrDefault(9), 9, DefenseStartEvent) ||
                (string?)Only(actions[9]["_callClientOutputUIDs"]) != DefenseClientEvent[1..] ||
                (string?)BppcScriptConstant(headers[11], "_eventKey") != DefenseClientEvent ||
                (string?)headers[26]["$type"] != "Beyond_Gameplay_Actions_LevelEvent_OnSpawnerComplete" ||
                (int?)headers[26]["_nextID"] != 27)
                throw new InvalidDataException("The Valley defense encounter callbacks or spawner completion listener changed.");

            const string spawnerConfig = "sc_map01_lv002_200000003";
            var placement = (scene["spawners"] as JArray)?.SingleOrDefault(row => (ulong?)row["spawnerId"] == DefenseSpawner);
            if ((ulong?)placement?["belongLevelScriptId"] != DefenseEncounterScript ||
                (string?)placement["configId"] != spawnerConfig || (bool?)placement["enableWaveDieEvent"] != false)
                throw new InvalidDataException("The Valley defense spawner no longer belongs to the cinematic script.");
            var config = Data(Path.Combine(jsonDir, "SpawnerConfig", ValleyPassDestination, spawnerConfig + ".json"));
            if ((string?)config["configId"] != spawnerConfig)
                throw new InvalidDataException("The Valley defense spawner config ID changed.");
            return new JObject
            {
                ["cinematicQuestId"] = DefenseCinematicQuest, ["cinematicConditionId"] = DefenseCinematicCondition,
                ["questId"] = DefenseCombatQuest, ["conditionId"] = DefenseCombatCondition,
                ["scriptId"] = DefenseEncounterScript, ["doneProperty"] = 1, ["spawnerId"] = DefenseSpawner,
                ["entry"] = new JObject { ["slot"] = DefenseEntrySlot, ["center"] = new JArray(entryCenter), ["radius"] = startRadius },
                ["activationRadius"] = activationRadius, ["callback"] = DefenseStartEvent, ["clientEvent"] = DefenseClientEvent,
                ["waves"] = DefenseEncounterWaves(config, CombatVector(placement, "position"), CombatVector(placement, "rotation")),
            };
        }

        internal static JArray DefenseEncounterWaves(JToken config, float[] position, float[] rotation)
        {
            var settings = config["settings"];
            var library = (config["enemyLibrary"] as JArray)?.ToDictionary(row => (string)row["key"]!);
            if ((bool?)settings?["autoComplete"] != true || (bool?)settings["enemyLevelUseLevelGrade"] != false ||
                (bool?)settings["forbidDrop"] != true || (bool?)settings["noNavmeshMove"] != false ||
                (bool?)settings["stopExploreMusic"] != true || library?.Count != 2 ||
                config["waveMap"] is not JArray { Count: 2 } waves || config["routeMap"] is not JArray { Count: 8 } routes)
                throw new InvalidDataException("The Valley defense wave, library or no-drop settings changed.");
            var result = new JArray();
            foreach (var pair in waves)
            {
                var wave = pair[1]!;
                var group = Only(wave["groupMap"])?[1];
                var index = result.Count;
                var id = index == 0 ? 1 : 11;
                var mode = index == 0 ? 0 : 2;
                var threshold = index == 0 ? 0 : 10;
                var groupId = index == 0 ? 2 : 12;
                var groupDelay = index == 0 ? 0f : 3.4f;
                if ((int?)pair[0] != index + 1 || (int?)wave["waveId"] != id || (int?)wave["waveMode"] != mode ||
                    (int?)wave["waveModeKillCount"] != threshold || (bool?)wave["isHidden"] != (index == 1) ||
                    wave["waveKey"]?.Type != JTokenType.Null || (bool?)wave["defaultDisable"] != false ||
                    (bool?)wave["repeatable"] != false || (bool?)wave["hasDeadlineBegin"] != false || (float?)wave["timestamp"] != 0f ||
                    (int?)group?["groupId"] != groupId || (int?)group["groupMode"] != 0 || (float?)group["timestamp"] != groupDelay ||
                    (bool?)group["defaultDisable"] != false || (bool?)group["limitGroupMaxCount"] != false ||
                    (bool?)group["hasDeadlineBegin"] != false ||
                    group["actionMap"] is not JArray actions || actions.Count != (index == 0 ? 5 : 3))
                    throw new InvalidDataException($"The Valley defense wave {id} changed its authored timeline.");

                var enemies = new JArray();
                var usedRoutes = new HashSet<int>();
                foreach (var actionPair in actions)
                {
                    var action = actionPair[1]!;
                    var actionId = (int)action["actionId"]!;
                    var key = (string)action["libraryKey"]!;
                    var enemy = library.GetValueOrDefault(key);
                    var template = key == "D487BF6C" ? "eny_0033_lbhunt" : "eny_0029_lbmob";
                    var patrol = routes.SingleOrDefault(row => (int?)row[0] == actionId)?[1];
                    var count = (int)action["spawnCount"]!;
                    if ((string?)action["$type"] != "Beyond_Gameplay_SpawnerActions_SpawnMonsterFromTemplateV2" ||
                        (bool?)action["defaultDisable"] != false || (bool?)action["startPointInvalid"] != false ||
                        (int?)action["routeId"] != actionId || (int?)patrol?["routeId"] != actionId || !usedRoutes.Add(actionId) ||
                        patrol["patrolData"]?["actions"] is not JArray { Count: > 0 } ||
                        key is not ("D487BF6C" or "256F5FA7") || (int?)enemy?["enemyLevel"] != 4 ||
                        (string?)enemy["enemyId"] != template || (bool?)enemy["forceToBattle"] != false ||
                        (float?)action["timestamp"] is not >= 0f || (float?)action["spawnInterval"] is not > 0f ||
                        count is < 1 or > 10)
                        throw new InvalidDataException($"Valley defense action {actionId} changed its enemy, spawn or route.");
                    // Native object data associates the anchor with an action and a zero-based spawn index.
                    // The client applies the action's own offset, cadence and patrol from SpawnerConfig.
                    for (var spawn = 0; spawn < count; spawn++)
                        enemies.Add(new JObject
                        {
                            ["actionId"] = actionId, ["spawnIndex"] = spawn, ["libraryKey"] = key, ["templateId"] = template,
                            ["level"] = 4, ["position"] = new JArray(position), ["rotation"] = new JArray(rotation),
                        });
                }
                if (enemies.Count != (index == 0 ? 22 : 12))
                    throw new InvalidDataException($"The Valley defense wave {id} changed its spawn count.");
                // TimelineWaveBlock uses the decimal wave ID as the key if waveKey is empty.
                result.Add(new JObject { ["waveId"] = id, ["groupId"] = groupId, ["priorKills"] = threshold,
                    ["hiddenKey"] = index == 0 ? null : "11", ["enemies"] = enemies });
            }
            return result;
        }
    }
}

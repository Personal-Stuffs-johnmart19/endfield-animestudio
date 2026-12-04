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
        private const string BridgeWaveCondition = "16f3c24e";
        private const string BridgeWaveFollowUpQuest = "e1m4_q#22";
        private const string BridgeSpawnerCondition = "8f4ca96b";
        private const string BridgeSpawnerConfig = "sc_map01_lv001_2100170000";
        private const ulong BridgeSpawner = 2100170000;
        private const int BridgeSpawnerWave = 1;
        private const int BridgeSpawnerGroup = 2;
        private static readonly (int Id, float Delay)[] BridgeWaveActions = [(7, 0f), (11, 0.2f), (6, 0.1f), (12, 0.2f)];

        internal static JObject ValleyBridgeWave(string jsonDir)
        {
            var result = new JObject { ["route"] = JValue.CreateNull() };
            var missionPath = Path.Combine(jsonDir, "MissionRuntimeAsset", BridgeMission + ".json");
            if (!File.Exists(missionPath)) return result;

            var mission = Data(missionPath);
            var quests = Pairs(mission["questDic"], missionPath).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var path = (mission["mainPathQuests"] as JArray)?.Values<string>().ToArray() ?? Array.Empty<string>();
            var quest = quests.GetValueOrDefault(BridgeWaveQuest);
            if (quest == null && !path.Contains(BridgeWaveQuest)) return result;
            var condition = Only(quest?["objectiveList"])?["condition"];
            if ((string?)mission["missionId"] != BridgeMission || (string?)mission["levelId"] != BridgeLevel || (int?)mission["scope"] != 0 ||
                !path.Skip(2).Take(4).SequenceEqual(new[] { BridgeAftermathQuest, BridgeWaveQuest, BridgeWaveFollowUpQuest, "e1m4_q#2" }) ||
                !BridgeChainQuest(quests.GetValueOrDefault(BridgeAftermathQuest), BridgeAftermathQuest, BridgeEncounterQuest, 0) ||
                !BridgeChainQuest(quest, BridgeWaveQuest, BridgeAftermathQuest, 1) ||
                !BridgeChainQuest(quests.GetValueOrDefault(BridgeWaveFollowUpQuest), BridgeWaveFollowUpQuest, BridgeWaveQuest, 0) ||
                !BridgeChainQuest(quests.GetValueOrDefault("e1m4_q#2"), "e1m4_q#2", BridgeWaveFollowUpQuest, 1) ||
                !MainCondition(condition, BridgeWaveCondition, ServerPlaceholder) || (int?)condition?["_comparer"]?["constValue"] != 3 ||
                (int?)condition?["_progressToCompare"]?["constValue"] != BridgeWaveActions.Length)
                throw new InvalidDataException("The Valley bridge wave no longer follows the aftermath or guards the separate bridge dialogue.");

            var script = LoadBridgeStoryScript(jsonDir, out var layer, out var brief);
            var placement = (layer["spawners"] as JArray)?.SingleOrDefault(row => (ulong?)row["spawnerId"] == BridgeSpawner);
            if ((ulong?)placement?["belongLevelScriptId"] != BridgeEncounterScript || (string?)placement["configId"] != BridgeSpawnerConfig ||
                (bool?)placement["enableWaveDieEvent"] != false)
                throw new InvalidDataException("The Valley bridge wave spawner no longer belongs to the authored bridge scene script.");
            var position = CombatVector(placement, "position");
            var rotation = CombatVector(placement, "rotation");
            var active = Only(script["activeShapeList"]);
            if ((int?)active?["type"] != 2 || !CommVectorMatches(position, CommVector(active["offset"])) || rotation.Any(angle => angle != 0f))
                throw new InvalidDataException("The Valley bridge wave spawner no longer starts at the authored activation anchor.");

            var config = Data(Path.Combine(jsonDir, "SpawnerConfig", BridgeLevel, BridgeSpawnerConfig + ".json"));
            var enemies = BridgeWaveEnemies(config, position, rotation);
            result["route"] = new JObject
            {
                ["missionId"] = BridgeMission, ["sceneId"] = BridgeScene, ["scriptId"] = BridgeEncounterScript,
                ["questId"] = BridgeWaveQuest, ["conditionId"] = BridgeWaveCondition, ["predecessor"] = BridgeAftermathQuest,
                ["followUpQuestId"] = BridgeWaveFollowUpQuest, ["spawnerId"] = BridgeSpawner, ["waveId"] = BridgeSpawnerWave,
                ["groupId"] = BridgeSpawnerGroup, ["taskId"] = BridgeEncounterTask, ["spawnerConditionId"] = BridgeSpawnerCondition,
                ["spawnerPropertyId"] = BridgeSpawnerProperty(script, brief), ["enemies"] = enemies,
            };
            return result;
        }

        private static int BridgeSpawnerProperty(JToken script, JToken brief)
        {
            var task = (script["taskMap"] as JArray)?.SingleOrDefault(row => (string?)row[0] == BridgeEncounterTask)?[1];
            var conditions = Pairs(task?["conditionDict"], BridgeEncounterTask).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var leaf = conditions.GetValueOrDefault(BridgeSpawnerCondition);
            var spawner = leaf?["condition"];
            var root = conditions.GetValueOrDefault("4f780004");
            var property = "lt:p:" + BridgeEncounterTask + ":" + BridgeSpawnerCondition;
            var maxProperty = "lt:mp:" + BridgeEncounterTask + ":" + BridgeSpawnerCondition;
            var ids = (brief["propertyIdToKeyMap"] as JArray)?.ToDictionary(pair => (string)pair[1]!, pair => (int)pair[0]!, StringComparer.Ordinal);
            if ((int?)task?["taskType"] != 0 || (bool?)task["needManualCheck"] != false || conditions.Count != 3 ||
                (bool?)root?["isMainObjective"] != true || !MainCondition(root["condition"], "4f780004", "Beyond_Gameplay_CombineCondition") ||
                (string?)root["condition"]?["conditionEvalString"] != "{0} and {1}" || !conditions.ContainsKey(BridgeKilledCondition) ||
                (bool?)leaf?["isMainObjective"] != false || !MainCondition(spawner, BridgeSpawnerCondition, "Beyond_Gameplay_CheckMonsterSpawnerComplete") ||
                (int?)spawner?["levelId"]?["paramSource"] != 1000 || (ulong?)BppcScriptConstant(spawner, "spawnerId")?["id"] != BridgeSpawner ||
                ids?.GetValueOrDefault(property) != 11 || ids.GetValueOrDefault(maxProperty) != 1036 ||
                !BitProperty(brief["properties"], property, 3, 0) || !BitProperty(brief["properties"], maxProperty, 3, 1))
                throw new InvalidDataException("The Valley bridge wave no longer controls its own spawner-complete task leaf.");
            return ids[property];
        }

        internal static JArray BridgeWaveEnemies(JToken config, float[] position, float[] rotation)
        {
            const string libraryKey = "E10A6545";
            const string template = "eny_0029_lbmob";
            const int level = 12;
            var settings = config["settings"];
            var library = Only(config["enemyLibrary"]);
            if ((string?)config["configId"] != BridgeSpawnerConfig || (bool?)settings?["autoComplete"] != true ||
                (bool?)settings["enemyLevelUseLevelGrade"] != false || (bool?)settings["forbidDrop"] != true ||
                (bool?)settings["noNavmeshMove"] != false || (bool?)settings["stopExploreMusic"] != true ||
                (string?)library?["key"] != libraryKey || (string?)library["enemyId"] != template ||
                (int?)library["enemyLevel"] != level || (bool?)library["forceToBattle"] != true)
                throw new InvalidDataException("The Valley bridge wave no longer has its authored single library enemy or no-drop settings.");

            var wavePair = Only(config["waveMap"]);
            var wave = wavePair is JArray { Count: 2 } ? wavePair[1] : null;
            var groupPair = Only(wave?["groupMap"]);
            var group = groupPair is JArray { Count: 2 } ? groupPair[1] : null;
            if (wave == null || (int?)wavePair?[0] != BridgeSpawnerWave || (int?)wave["waveId"] != BridgeSpawnerWave ||
                (bool?)wave["defaultDisable"] != false || (bool?)wave["isHidden"] != false ||
                (bool?)wave["repeatable"] != false || (bool?)wave["hasDeadlineBegin"] != false ||
                (float?)wave["timestamp"] != 0f || (int?)wave["waveMode"] != 0 ||
                group == null || (int?)groupPair?[0] != 1 || (int?)group["groupId"] != BridgeSpawnerGroup ||
                (bool?)group["defaultDisable"] != false || (bool?)group["limitGroupMaxCount"] != false ||
                (bool?)group["hasDeadlineBegin"] != false || (int?)group["groupMode"] != 1 || (float?)group["timestamp"] != 0f ||
                group["actionMap"] is not JArray actions || actions.Count != BridgeWaveActions.Length ||
                config["routeMap"] is not JArray routes || routes.Count != BridgeWaveActions.Length)
                throw new InvalidDataException("The Valley bridge wave no longer has its single timeline group and four authored patrol actions.");

            var enemies = new JArray();
            foreach (var (id, delay) in BridgeWaveActions)
            {
                var indexed = actions.SingleOrDefault(row => row is JArray { Count: 2 } && (int?)row[0] == enemies.Count + 1);
                var action = indexed?[1];
                var route = routes.SingleOrDefault(row => row is JArray { Count: 2 } && (int?)row[0] == id)?[1];
                var routeStep = Only(route?["patrolData"]?["actions"]);
                if ((string?)action?["$type"] != "Beyond_Gameplay_SpawnerActions_SpawnMonsterFromTemplateV2" ||
                    (int?)action["actionId"] != id || (string?)action["libraryKey"] != libraryKey ||
                    (bool?)action["defaultDisable"] != false || (int?)action["spawnCount"] != 1 || (bool?)action["startPointInvalid"] != false ||
                    (float?)action["timestamp"] != delay || (float?)action["spawnInterval"] != 0f || (bool?)action["faceMainCharacter"] != true ||
                    (float?)action["randomizeRadius"] != 0f || (float?)action["randomizeEndPointRadius"] != 0f ||
                    (int?)action["routeId"] != id || (int?)route?["routeId"] != id || (int?)routeStep?["actionType"] != 1)
                    throw new InvalidDataException($"Valley bridge wave action {id} no longer resolves to its authored enemy and patrol route.");

                var spawn = CombatVector(action, "position");
                var facing = CombatVector(action, "rotation");
                var end = CombatVector(routeStep, "position");
                if (spawn.SequenceEqual(end) || facing[0] != 0f || facing[2] != 0f)
                    throw new InvalidDataException($"Valley bridge wave action {id} no longer has valid authored movement and facing.");

                // OBJECT_ENTER_VIEW carries the anchor. The client applies each checked action's
                // local transform, timing and patrol using its mounted SpawnerConfig.
                enemies.Add(new JObject
                {
                    ["actionId"] = id, ["spawnIndex"] = 0, ["libraryKey"] = libraryKey, ["templateId"] = template,
                    ["level"] = level, ["position"] = new JArray(position), ["rotation"] = new JArray(rotation),
                });
            }
            return enemies;
        }
    }
}

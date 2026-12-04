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
        private const int BppcAmbushRearTrigger = 80002;
        private const int BppcAmbushRearEnemy = 30008;
        private const string BppcAmbushQuest = "e1m3_q#69";
        private const string BppcAmbushFollowUp = "e1m3_q#15";

        internal static JObject BppcAmbushEvidence(string jsonDir, string level, int scene,
            IReadOnlyDictionary<string, JToken> quests, string?[] path)
        {
            var index = Array.IndexOf(path, "e1m3_q#50");
            if (index < 0 || !path.Skip(index + 1).Take(2).SequenceEqual(new[] { BppcAmbushQuest, BppcAmbushFollowUp }))
                throw new InvalidDataException("The BPPC ambush objectives no longer follow the exit in the MAIN path.");

            var script = LoadValleyStoryScript(jsonDir, level, scene, BppcExitScript, out var brief);
            var registry = Data(Path.Combine(jsonDir, "GameplayConfig", "WorldEntityRegistry.json"));
            return new JObject
            {
                ["sceneId"] = scene,
                ["scriptId"] = BppcExitScript,
                ["objectives"] = new JArray(
                    AmbushObjective(quests, BppcAmbushQuest, "e1m3_q#50", "2533377e", comparer: 3, value: 2),
                    AmbushObjective(quests, BppcAmbushFollowUp, BppcAmbushQuest, "b9aa240e", comparer: 0, value: 1)),
                ["tasks"] = new JArray(
                    AmbushTask(script, brief, "afa600a5", "49c8c44a", 3, 1028, [30001, 30002, 30003, 30005, 30006]),
                    AmbushTask(script, brief, "bdfc667d", "944a69b1", 1, 1026, [BppcAmbushRearEnemy])),
                ["rearTrigger"] = AmbushRearTrigger(script),
                ["enemies"] = AmbushEnemies(script, registry),
            };
        }

        private static JObject AmbushObjective(IReadOnlyDictionary<string, JToken> quests, string questId, string predecessor,
            string conditionId, int comparer, int value)
        {
            if (!quests.TryGetValue(questId, out var quest) || (string?)quest["questId"] != questId ||
                (bool?)quest["overrideLevelId"] != false || (int?)quest["objectiveConditionNum"] != 1 ||
                quest["prevQuestIdList"] is not JArray { Count: 1 } previous || (string?)previous[0] != predecessor ||
                quest["objectiveList"] is not JArray { Count: 1 } objectives ||
                (string?)objectives[0]["description"]?["key"] != "objective_e1m3_12d8_001" ||
                objectives[0]["condition"] is not JObject condition || (string?)condition["$type"] != ServerPlaceholder ||
                (string?)condition["uniqueId"] != conditionId || (int?)condition["scopeMask"] != 1 ||
                (bool?)condition["useCurrentScope"] != false || (bool?)condition["useGraphScope"] != true ||
                (int?)condition["_comparer"]?["constValue"] != comparer || (int?)condition["_progressToCompare"]?["constValue"] != value)
                throw new InvalidDataException($"BPPC ambush quest {questId} no longer has its authored objective and predecessor.");
            return new JObject
            {
                ["questId"] = questId, ["conditionId"] = conditionId, ["predecessor"] = predecessor,
                ["comparer"] = comparer, ["value"] = value,
            };
        }

        private static JObject AmbushTask(JToken script, JToken brief, string taskId, string conditionId,
            int currentPropertyId, int maxPropertyId, int[] expectedSlots)
        {
            var task = Pairs(script["taskMap"], "BPPC ambush tasks").SingleOrDefault(row => row.Key == taskId).Value;
            if ((int?)task?["taskType"] != 0 || (bool?)task["canBeTracked"] != false)
                throw new InvalidDataException($"BPPC ambush task {taskId} is no longer its authored non-tracked task.");
            var row = Pairs(task["conditionDict"], $"BPPC ambush task {taskId}").Single();
            var condition = row.Value["condition"];
            var slots = BppcScriptConstant(condition, "_enemyIds") as JArray;
            if (row.Key != conditionId || (bool?)row.Value["isMainObjective"] != true ||
                (string?)condition?["$type"] != "Beyond_Gameplay_CheckMonsterKilled" ||
                (string?)condition["uniqueId"] != conditionId || (bool?)condition["needKillAll"] != true ||
                (int?)condition["scopeMask"] != 1 || (bool?)condition["useCurrentScope"] != false ||
                (bool?)condition["useGraphScope"] != true || (int?)condition["_sceneId"]?["paramSource"] != 1000 ||
                slots == null || slots.Any(slot => slot is not JObject || (bool?)slot["useSlotId"] != true ||
                    (ulong?)slot["logicId"] != 0 || slot["slotId"]?.Type != JTokenType.Integer) ||
                !slots.Select(slot => (int)slot["slotId"]!).Order().SequenceEqual(expectedSlots))
                throw new InvalidDataException($"BPPC ambush task {taskId} no longer requires its exact authored actor set.");

            // CheckMonsterKilled's common target fallback is six. The level script advertises the actual
            // per-task limit independently, with separate runtime progress properties for both actor sets.
            CheckProperty(currentPropertyId, $"lt:p:{taskId}:{conditionId}", 0);
            CheckProperty(maxPropertyId, $"lt:mp:{taskId}:{conditionId}", expectedSlots.Length);
            return new JObject
            {
                ["taskId"] = taskId, ["conditionId"] = conditionId, ["currentPropertyId"] = currentPropertyId,
                ["maxPropertyId"] = maxPropertyId, ["maxProgress"] = expectedSlots.Length, ["slots"] = new JArray(expectedSlots),
            };

            void CheckProperty(int id, string key, int expected)
            {
                var binding = (brief["propertyIdToKeyMap"] as JArray)?.SingleOrDefault(pair =>
                    pair is JArray { Count: 2 } && (int?)pair[0] == id);
                var property = (brief["properties"] as JArray)?.SingleOrDefault(candidate =>
                    candidate is JObject && (string?)candidate["key"] == key);
                if ((string?)binding?[1] != key || (int?)property?["value"]?["type"] != 3 ||
                    property["value"]?["valueArray"] is not JArray { Count: 1 } values ||
                    (long?)values[0]["valueBit64"] != expected)
                    throw new InvalidDataException($"BPPC ambush property {key} no longer advertises {expected} at id {id}.");
            }
        }

        private static JObject AmbushRearTrigger(JToken script)
        {
            const int patrolId = 2100130020;
            const float delay = 0.5f;
            const string prefix = "Beyond_Gameplay_Actions_";
            var map = script["actionMap"]?["dataMap"];
            if (map?["headerList"] is not JArray headers || map["actionList"] is not JArray actions)
                throw new InvalidDataException("The BPPC ambush no longer has an authored action graph.");
            var entry = headers.SingleOrDefault(node => (string?)node["$type"] == prefix + "ScriptEvent_OnLeaderEnterTriggerVolume" &&
                (int?)BppcScriptConstant(node, "_triggerSlotIdFilter") == BppcAmbushRearTrigger);
            var death = headers.SingleOrDefault(node => (string?)node["$type"] == prefix + "EntityEvent_OnEntityDie" &&
                IsRearActor(BppcScriptConstant(node, "_targetEntity")));
            if ((bool?)entry?["_filterMode"] != true || (bool?)BppcScriptConstant(entry, "_validate") != true ||
                (int?)entry["_triggerActiveDuring"] != 0 || death == null)
                throw new InvalidDataException("The BPPC ambush no longer listens for the rear patrol trigger and actor death.");

            var firstMode = Next(entry, "SetEnemyAIMode");
            var patrol = Next(firstMode, "EnemyPatrolStart");
            var wait = Next(patrol, "WaitForSeconds");
            var lastMode = Next(wait, "SetEnemyAIMode");
            if (!new[] { firstMode, patrol, lastMode }.All(node => IsRearActor(BppcScriptConstant(node, "_target"))) ||
                (int?)BppcScriptConstant(firstMode, "_mode") != 2 || (int?)BppcScriptConstant(lastMode, "_mode") != 4 ||
                (int?)BppcScriptConstant(patrol, "_patrolId") != patrolId || (float?)BppcScriptConstant(wait, "_seconds") != delay ||
                (int?)lastMode["_nextID"] != -1)
                throw new InvalidDataException("The BPPC ambush rear trigger no longer enables its authored patrol and AI.");

            var volume = (script["triggerVolumes"] as JArray)?.SingleOrDefault(pair =>
                pair is JArray { Count: 2 } && (int?)pair[0] == BppcAmbushRearTrigger)?[1];
            if ((string?)volume?["$type"] != "Beyond_Gameplay_LevelScriptTriggerVolumeDataForLeader" ||
                (int?)volume["slotId"] != BppcAmbushRearTrigger || (int?)volume["triggerCountLimit"] != 1 ||
                (bool?)volume["waitSrvRes"] != false || (bool?)volume["triggerOnPole"] != false ||
                (bool?)volume["enterCheckOnGround"] != false || (bool?)volume["usePointCheck"] != false ||
                (int?)volume["exitShapeStartIndex"] != -1 || volume["shapeList"] is not JArray { Count: 1 } shapes ||
                (int?)shapes[0]["shapeType"] != 2 || (float?)shapes[0]["radius"] != 5f)
                throw new InvalidDataException("The BPPC ambush rear patrol no longer has its one-shot five-meter leader sphere.");
            var angles = CombatVector(shapes[0], "rotation");
            return new JObject
            {
                ["triggerSlot"] = BppcAmbushRearTrigger, ["center"] = new JArray(CombatVector(shapes[0], "position")), ["yaw"] = angles[1],
                ["bounds"] = new JObject { ["sphere"] = 5f }, ["patrolId"] = patrolId, ["engageDelaySeconds"] = delay,
            };

            JToken Next(JToken node, string type)
            {
                var next = actions.SingleOrDefault(candidate => (int?)candidate["_ID"] == (int?)node["_nextID"]);
                if ((string?)next?["$type"] != prefix + type || next["_idList"] is JArray { Count: > 0 })
                    throw new InvalidDataException($"The BPPC ambush rear trigger no longer reaches {type} in order.");
                return next;
            }

            static bool IsRearActor(JToken? pointer) =>
                pointer is JObject && (bool?)pointer["useSlotId"] == true && (ulong?)pointer["logicId"] == 0 &&
                (int?)pointer["slotId"] == BppcAmbushRearEnemy;
        }

        internal static JArray AmbushEnemies(JToken script, JToken registry)
        {
            if (script["enemies"] is not JArray enemies || registry["m_scriptEntityIdList"] is not JArray identities ||
                registry["m_scriptEntityBriefInfo"] is not JArray snapshots || identities.Count != snapshots.Count)
                throw new InvalidDataException("The BPPC ambush no longer has aligned authored enemy and world registry records.");
            (int Slot, string Template)[] expected =
            [
                (30001, "eny_0029_lbmob"), (30002, "eny_0029_lbmob"), (30003, "eny_0033_lbhunt"),
                (30005, "eny_0029_lbmob"), (30006, "eny_0050_hound"), (30007, "eny_0029_lbmob"), (30008, "eny_0029_lbmob"),
            ];
            if (enemies.Count != expected.Length)
                throw new InvalidDataException("The BPPC ambush no longer has its seven authored enemy slots.");

            var briefBySlot = identities.Select((key, index) => (Key: key, Brief: snapshots[index]))
                .Where(row => row.Key is JObject && (ulong?)row.Key["scriptIdGlobal"] == BppcExitScript)
                .ToDictionary(row => (int)row.Key["slotId"]!, row => row.Brief);
            var result = new JArray();
            foreach (var (slot, template) in expected)
            {
                var enemy = enemies.SingleOrDefault(pair => pair is JArray { Count: 2 } && (int?)pair[0] == slot)?[1];
                if (enemy is not JObject || (ulong?)enemy["belongLevelScriptId"] != BppcExitScript ||
                    (ulong?)enemy["levelLogicId"] != 0 || (int?)enemy["entityType"] != 16 || (int?)enemy["createState"] != 1 ||
                    (int?)enemy["level"] != 10 || (string?)enemy["entityDataIdKey"] != template ||
                    !briefBySlot.TryGetValue(slot, out var brief) || (int?)brief["entityType"] != 16 || (string?)brief["detailId"] != template)
                    throw new InvalidDataException($"BPPC ambush enemy slot {slot} no longer matches its authored script and registry entry.");

                var position = Pose(enemy, brief, "position");
                var rotation = Pose(enemy, brief, "rotation");
                result.Add(new JObject
                {
                    ["slotId"] = slot, ["templateId"] = template, ["entityType"] = 16, ["createState"] = 1, ["level"] = 10,
                    ["position"] = new JArray(position), ["rotation"] = new JArray(rotation),
                });
            }
            return result;

            static float[] Pose(JToken enemy, JToken brief, string field)
            {
                // The registry snapshot rounds the script's placement slightly.
                const float tolerance = 0.002f;
                var axes = new[] { "x", "y", "z" };
                var position = axes.Select(axis => (float?)enemy[field]?[axis] ?? float.NaN).ToArray();
                var snapshot = axes.Select(axis => (float?)brief[field]?[axis] ?? float.NaN);
                if (!position.Zip(snapshot).All(pair => MathF.Abs(pair.First - pair.Second) <= tolerance))
                    throw new InvalidDataException($"A BPPC ambush enemy has mismatched {field} in the script and registry.");
                return position;
            }
        }
    }
}

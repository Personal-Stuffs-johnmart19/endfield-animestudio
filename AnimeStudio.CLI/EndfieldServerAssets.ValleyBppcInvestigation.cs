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
        private const ulong BppcCheckpointScript = 2100130056;
        private const ulong BppcCorridorScript = 2100130034;

        internal static JObject ValleyBppcInvestigation(string jsonDir)
        {
            const string missionId = "e1m3";
            const string levelId = "map01_lv001";
            const int sceneId = 21;
            const string arrivalQuest = "e1m3_q#70";
            const string entryQuest = "e1m3_q#59";
            const string firstCorridorQuest = "e1m3_q#13";
            const string secondCorridorQuest = "e1m3_q#14";
            const string combatQuest = "e1m3_q#12";
            const string survivorQuest = "e1m3_q#57";
            const string checkpointDescription = "objective_e1m3_10d7_001";
            var missionPath = Path.Combine(jsonDir, "MissionRuntimeAsset", missionId + ".json");
            if (!File.Exists(missionPath))
                return new JObject { ["investigation"] = JValue.CreateNull() };

            var mission = Data(missionPath);
            var path = (mission["mainPathQuests"] as JArray)?.Values<string>().ToArray() ?? Array.Empty<string>();
            var start = Array.IndexOf(path, arrivalQuest);
            // The quest placeholders expose no writer. The local survivor checkpoint binding uses the
            // corridor script's radio sequence and its separate task for the completed Landbreaker quest.
            var definitions = new (string Quest, string Condition, string Predecessor, int Value, int Comparer, ulong Script, int Slot, string Callback)[]
            {
                (entryQuest, "e7a10dbb", arrivalQuest, 1, 3, BppcCheckpointScript, 80001, "#912d59ff"),
                (firstCorridorQuest, "74f57da8", entryQuest, 1, 3, BppcCorridorScript, 80001, "#87208f14"),
                (secondCorridorQuest, "4cf3bdeb", firstCorridorQuest, 2, 3, BppcCorridorScript, 80002, "#1fab098b"),
                (survivorQuest, "3d3f7924", combatQuest, 4, 0, BppcCorridorScript, 80003, "#231a3f5b"),
            };
            string[] sequence = [entryQuest, firstCorridorQuest, secondCorridorQuest, combatQuest, survivorQuest];
            if ((string?)mission["missionId"] != missionId || (string?)mission["levelId"] != levelId ||
                (int?)mission["scope"] != 0 || start < 0 ||
                !path.Skip(start + 1).Take(sequence.Length).SequenceEqual(sequence))
                throw new InvalidDataException("The BPPC investigation main quest sequence changed.");
            var level = Data(Path.Combine(jsonDir, "LevelConfig", levelId + ".json"));
            if ((string?)level["m_id"] != levelId || (int?)level["m_idNum"] != sceneId || (int?)level["m_scope"] != 1 ||
                (bool?)level["m_isDimensionLevel"] != false)
                throw new InvalidDataException("The BPPC investigation no longer takes place in the MAIN Valley scene.");
            var quests = Pairs(mission["questDic"], missionPath).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var scripts = definitions.Select(step => step.Script).Distinct().ToDictionary(id => id,
                id => LoadValleyStoryScript(jsonDir, levelId, sceneId, id));
            ValidateBppcCorridorCombatTask(scripts[BppcCorridorScript], combatQuest);
            var combat = Objective(combatQuest, "d3478cb3", secondCorridorQuest, 3, 0, "objective_e1m3_11_001");
            var steps = new JArray();
            foreach (var step in definitions)
            {
                var objective = Objective(step.Quest, step.Condition, step.Predecessor, step.Value, step.Comparer, checkpointDescription);
                var (center, yaw, bounds) = BppcInvestigationTrigger(scripts[step.Script], step.Script, step.Slot, step.Callback);
                objective["scriptId"] = step.Script;
                objective["triggerSlot"] = step.Slot;
                objective["callbackEvent"] = step.Callback;
                objective["center"] = new JArray(center);
                objective["yaw"] = yaw;
                objective["bounds"] = bounds;
                steps.Add(objective);
            }
            return new JObject
            {
                ["investigation"] = new JObject { ["missionId"] = missionId, ["sceneId"] = sceneId, ["combat"] = combat, ["steps"] = steps },
            };

            JObject Objective(string questId, string conditionId, string predecessor, int value, int comparer, string descriptionKey)
            {
                var quest = quests.GetValueOrDefault(questId);
                if (quest is null || (string?)quest["questId"] != questId || (bool?)quest["overrideLevelId"] != false ||
                    (string?)quest["rewardId"] != "" || (int?)quest["objectiveConditionNum"] != 1 ||
                    quest["prevQuestIdList"] is not JArray { Count: 1 } prev || (string?)prev[0] != predecessor ||
                    quest["objectiveList"] is not JArray { Count: 1 } objectives ||
                    (string?)objectives[0]["description"]?["key"] != descriptionKey || objectives[0]["condition"] is not JObject condition ||
                    (string?)condition["$type"] != ServerPlaceholder || (string?)condition["uniqueId"] != conditionId ||
                    (int?)condition["scopeMask"] != 1 || (bool?)condition["useCurrentScope"] != false ||
                    (bool?)condition["useGraphScope"] != true || (int?)condition["_comparer"]?["constValue"] != comparer ||
                    (int?)condition["_progressToCompare"]?["constValue"] != value)
                    throw new InvalidDataException($"BPPC investigation quest {questId} changed its MAIN objective or predecessor.");
                return new JObject
                {
                    ["questId"] = questId, ["conditionId"] = conditionId, ["predecessor"] = predecessor, ["value"] = value,
                };
            }
        }

        private static void ValidateBppcCorridorCombatTask(JToken script, string combatQuest)
        {
            const string taskId = "8c86c8a6";
            const string conditionId = "d9e58d69";
            var task = Pairs(script["taskMap"], "BPPC corridor tasks").SingleOrDefault(pair => pair.Key == taskId).Value as JObject;
            if ((int?)script["endType"] != 1 || task is null || (int?)task["taskType"] != 0 ||
                (bool?)task["canBeTracked"] != false || (bool?)task["needManualCheck"] != false)
                throw new InvalidDataException("The BPPC corridor no longer declares its automatic, non-trackable combat task.");

            var row = Pairs(task["conditionDict"], "BPPC corridor combat task conditions").SingleOrDefault(pair => pair.Key == conditionId).Value as JObject;
            var condition = row?["condition"] as JObject;
            if ((bool?)row?["isMainObjective"] != true || condition is null || (string?)condition["$type"] != "Beyond_Gameplay_CheckQuestState" ||
                (string?)condition["uniqueId"] != conditionId || (int?)condition["scopeMask"] != 1 ||
                (bool?)condition["useCurrentScope"] != false || (bool?)condition["useGraphScope"] != true ||
                (string?)BppcScriptConstant(condition, "_questId") != combatQuest ||
                (int?)BppcScriptConstant(condition, "_comparer") != 0 ||
                (int?)BppcScriptConstant(condition, "_targetQuestState") != 3)
                throw new InvalidDataException("The BPPC corridor combat task no longer checks for completion of the Landbreaker quest.");
        }

        internal static (float[] Center, float Yaw, JObject Bounds) BppcInvestigationTrigger(JToken script, ulong scriptId, int slot, string callback)
        {
            var map = script["actionMap"]?["dataMap"];
            if ((ulong?)script["scriptId"] != scriptId || (int?)script["startType"] != 1 ||
                map?["headerList"] is not JArray headers || map["actionList"] is not JArray actions)
                throw new InvalidDataException($"The BPPC investigation script {scriptId} is no longer a manual Valley script.");
            var header = headers.SingleOrDefault(node => Is(node, "ScriptEvent_OnLeaderEnterTriggerVolume", false) &&
                (int?)BppcScriptConstant(node, "_triggerSlotIdFilter") == slot);
            if ((bool?)header?["_filterMode"] != true || (bool?)BppcScriptConstant(header, "_validate") != true)
                throw new InvalidDataException($"The BPPC investigation script {scriptId} is missing its leader entry for slot {slot}.");
            var byId = actions.ToDictionary(node => (int)node["_ID"]!);
            var call = (scriptId, slot) switch
            {
                (BppcCheckpointScript, 80001) => Next(header!, "CallServer"),
                (BppcCorridorScript, 80001) => PerformanceBranch(header!),
                (BppcCorridorScript, 80002) => SplitBranch(header!, 1)[0],
                (BppcCorridorScript, 80003) => RadioBranch(header!),
                _ => throw new InvalidDataException($"Unrecognized BPPC investigation script {scriptId} trigger slot {slot}."),
            };
            if (!Is(call, "CallServer", true) || (int?)call["_nextID"] != -1 || call["_idList"] is JArray { Count: > 0 } ||
                (string?)call["_uid"] != callback[1..] || (string?)BppcScriptConstant(call, "_eventName") != callback ||
                (bool?)call["_useCustomEvent"] != false || (bool?)call["_withEventArgs"] != false || (bool?)call["_waitForCallback"] != true)
                throw new InvalidDataException($"BPPC trigger slot {slot} no longer reaches its waiting callback {callback}.");
            return BppcLeaderGeometry(script, slot, scriptId == BppcCheckpointScript ? 2 : 1);

            JToken PerformanceBranch(JToken start)
            {
                var node = Next(start, "StartLevelCustomPerformance");
                node = Next(node, "SetCharacterGait");
                node = Next(node, "LevelCameraLookAt");
                node = Next(node, "PlayRadio");
                node = Next(node, "WaitForSeconds");
                if ((float?)BppcScriptConstant(node, "_seconds") != 3.5f)
                    throw new InvalidDataException("The first BPPC corridor checkpoint no longer waits for its authored camera sequence.");
                node = Next(node, "RestoreCharacterGait");
                node = Next(node, "RemoveCameraControlState");
                node = Next(node, "ExitLevelCustomPerformance");
                return Next(node, "CallServer");
            }

            JToken RadioBranch(JToken start)
            {
                var wait = Next(start, "WaitForSeconds");
                var branches = SplitBranch(wait, 2);
                if ((float?)BppcScriptConstant(wait, "_seconds") != 2f || !Is(branches[0], "Play3DRadioAndWait", true) ||
                    (string?)BppcScriptConstant(branches[0], "_radioId") != "radio_e1m3_14d7")
                    throw new InvalidDataException("The last BPPC corridor callback no longer runs alongside the delayed survivor radio.");
                var followup = Next(branches[0], "PlayRadio");
                if ((int?)followup["_nextID"] != -1 || (string?)BppcScriptConstant(followup, "_radioId") != "radio_e1m3_15")
                    throw new InvalidDataException("The last BPPC corridor callback no longer runs alongside the upper-platform cue.");
                return branches[1];
            }

            JToken[] SplitBranch(JToken node, int count)
            {
                var split = Next(node, "Split", false);
                if ((int?)split["_nextID"] != -1 || split["_idList"] is not JArray branches || branches.Count != count)
                    throw new InvalidDataException($"The BPPC corridor split for slot {slot} no longer has {count} branches.");
                return branches.Values<int>().Select(id => byId[id]).ToArray();
            }

            JToken Next(JToken node, string type, bool current = true)
            {
                if ((int?)node["_nextID"] is not int id || !byId.TryGetValue(id, out var next) || !Is(next, type, current) ||
                    (current && next["_idList"] is JArray { Count: > 0 }))
                    throw new InvalidDataException($"The BPPC investigation slot {slot} no longer reaches {type} in order.");
                return next;
            }

            static bool Is(JToken? node, string type, bool current) =>
                (string?)node?["$type"] == "Beyond_Gameplay_Actions_" + type && (int?)node["scopeMask"] == 1 &&
                (bool?)node["useCurrentScope"] == current && (bool?)node["useGraphScope"] == true;
        }

        private static (float[] Center, float Yaw, JObject Bounds) BppcLeaderGeometry(JToken script, int slot, int expectedShape, bool allowSphereYaw = false)
        {
            var volume = (script["triggerVolumes"] as JArray)?.SingleOrDefault(pair => pair is JArray { Count: 2 } && (int?)pair[0] == slot)?[1];
            if ((string?)volume?["$type"] != "Beyond_Gameplay_LevelScriptTriggerVolumeDataForLeader" ||
                (int?)volume["slotId"] != slot || (int?)volume["triggerCountLimit"] != 1 || (bool?)volume["waitSrvRes"] != false ||
                (bool?)volume["triggerOnPole"] != false || (bool?)volume["enterCheckOnGround"] != false ||
                (bool?)volume["usePointCheck"] != false || (int?)volume["exitShapeStartIndex"] != -1 ||
                volume["shapeList"] is not JArray { Count: 1 } shapes || (int?)shapes[0]["shapeType"] != expectedShape)
                throw new InvalidDataException($"BPPC trigger slot {slot} no longer has its one-shot leader volume.");
            var shape = shapes[0];
            var center = Vector(shape, "position");
            var angles = Vector(shape, "rotation");
            if (angles[0] != 0f || angles[2] != 0f)
                throw new InvalidDataException($"BPPC trigger slot {slot} has a rotation other than yaw.");
            if (expectedShape == 2)
            {
                if ((float?)shape["radius"] is not float radius || !float.IsFinite(radius) || radius <= 0f || (!allowSphereYaw && angles[1] != 0f))
                    throw new InvalidDataException("The BPPC arrival checkpoint has an invalid sphere.");
                return (center, 0f, new JObject { ["sphere"] = radius });
            }
            var size = Vector(shape, "size");
            if (size.Any(value => value <= 0f))
                throw new InvalidDataException($"BPPC trigger slot {slot} has an empty box.");
            // The client's OverlapUnit.Init converts the authored box size to half extents.
            return (center, angles[1], new JObject { ["box"] = new JArray(size.Select(value => value * 0.5f)) });

            static float[] Vector(JToken node, string key)
            {
                var values = new[] { "x", "y", "z" }.Select(axis => (float?)node[key]?[axis] ?? float.NaN).ToArray();
                if (!values.All(float.IsFinite))
                    throw new InvalidDataException($"The BPPC investigation volume has an invalid {key}.");
                return values;
            }
        }

        private static JToken? BppcScriptConstant(JToken? node, string field) =>
            node?[field] is JObject parameter && (int?)parameter["paramSource"] == 0 ? parameter["constValue"] : null;
    }
}

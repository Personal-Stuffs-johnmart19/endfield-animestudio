#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private const ulong BppcCombatScript = 2100130035;
        private const ulong BppcCombatSpawner = 2100130000;
        private const int BppcCombatSlot = 80001;
        private const string BppcCombatStart = "#c5117579";
        private const string BppcCombatFinish = "#4f04ec4c";

        internal static JObject ValleyBppcCombat(string jsonDir)
        {
            const string levelId = "map01_lv001";
            const int sceneId = 21;
            const string missionId = "e1m3";
            const string questId = "e1m3_q#12";
            var missionPath = Path.Combine(jsonDir, "MissionRuntimeAsset", missionId + ".json");
            if (!File.Exists(missionPath))
                return new JObject { ["combat"] = JValue.CreateNull() };

            var quest = Pairs(Data(missionPath)["questDic"], missionPath).SingleOrDefault(row => row.Key == questId).Value;
            if ((string?)quest?["questId"] != questId || (bool?)quest["overrideLevelId"] != false ||
                quest["objectiveList"] is not JArray { Count: 1 } objectives ||
                (string?)objectives[0]["description"]?["key"] != "objective_e1m3_11_001" ||
                (string?)objectives[0]["condition"]?["uniqueId"] != "d3478cb3")
                throw new InvalidDataException("The BPPC Landbreaker objective changed.");

            var script = LoadValleyStoryScript(jsonDir, levelId, sceneId, BppcCombatScript);
            var (center, yaw, radius) = BppcCombatTrigger(script);
            var layer = Data(Path.Combine(jsonDir, "LevelData", levelId, levelId + "_lv_data_sub_e1m3.json"));
            var placement = (layer["spawners"] as JArray)?.SingleOrDefault(row => (ulong?)row["spawnerId"] == BppcCombatSpawner);
            const string configId = "sc_map01_lv001_2100130000";
            if ((ulong?)placement?["belongLevelScriptId"] != BppcCombatScript || (string?)placement["configId"] != configId ||
                (bool?)placement["enableWaveDieEvent"] != false)
                throw new InvalidDataException("The BPPC Landbreaker spawner no longer belongs to its authored Valley script.");
            var config = Data(Path.Combine(jsonDir, "SpawnerConfig", levelId, configId + ".json"));
            if ((string?)config["configId"] != configId)
                throw new InvalidDataException("The BPPC Landbreaker placement no longer resolves to its authored spawner config.");
            return new JObject
            {
                ["combat"] = new JObject
                {
                    ["sceneId"] = sceneId, ["scriptId"] = BppcCombatScript, ["triggerSlot"] = BppcCombatSlot,
                    ["center"] = new JArray(center), ["yaw"] = yaw, ["bounds"] = new JObject { ["sphere"] = radius },
                    ["startEvent"] = BppcCombatStart, ["finishEvent"] = BppcCombatFinish,
                    ["spawnerId"] = BppcCombatSpawner, ["waveId"] = 1, ["groupId"] = 2,
                    ["enemies"] = BppcCombatEnemies(config, CombatVector(placement, "position"), CombatVector(placement, "rotation")),
                },
            };
        }

        private static (float[] Center, float Yaw, float Radius) BppcCombatTrigger(JToken script)
        {
            var map = script["actionMap"]?["dataMap"];
            if ((ulong?)script["scriptId"] != BppcCombatScript || (int?)script["startType"] != 1 ||
                map?["headerList"] is not JArray headers || map["actionList"] is not JArray actions)
                throw new InvalidDataException("The BPPC Landbreaker script is no longer a manual Valley script.");

            var entry = Header("ScriptEvent_OnLeaderEnterTriggerVolume");
            var finish = Header("LevelEvent_OnSpawnerComplete");
            if ((int?)Constant(entry, "_triggerSlotIdFilter") != BppcCombatSlot ||
                (ulong?)Constant(finish, "_spawnerFilter")?["id"] != BppcCombatSpawner)
                throw new InvalidDataException("The BPPC Landbreaker script no longer listens for its entry or spawner completion.");

            var byId = actions.ToDictionary(node => (int)node["_ID"]!);
            var split = Split(entry, "BlackScreenFadeOut", "StartLevelCustomPerformance");
            var camera = Follow(split[1], "BlendToCameraTransformWithoutBack", "WaitForSeconds",
                "BlendToCameraTransformWithoutBack", "UnnoticeableTeleportAbsolute");
            var performance = Split(camera, "WaitForSeconds", "WaitForSeconds");
            var startCall = Follow(performance[0], "PlayRadio", "ResetCameraPosition", "WaitForSeconds", "BlendOutFromCamera", "CallServer");
            _ = Follow(performance[1], "MainCharMoveTo", "ExitLevelCustomPerformance");
            var finishCall = Follow(finish, "WaitForSeconds", "BlackScreenFadeIn", "CallServer");
            CheckCallback(startCall, BppcCombatStart);
            CheckCallback(finishCall, BppcCombatFinish);

            var volume = (script["triggerVolumes"] as JArray)?.SingleOrDefault(row => row is JArray { Count: 2 } && (int?)row[0] == BppcCombatSlot)?[1];
            if ((string?)volume?["$type"] != "Beyond_Gameplay_LevelScriptTriggerVolumeDataForLeader" ||
                (int?)volume["slotId"] != BppcCombatSlot || (int?)volume["triggerCountLimit"] != 1 ||
                (bool?)volume["waitSrvRes"] != false || (bool?)volume["triggerOnPole"] != false ||
                (bool?)volume["enterCheckOnGround"] != false || (bool?)volume["usePointCheck"] != false ||
                (int?)volume["exitShapeStartIndex"] != -1 || volume["shapeList"] is not JArray { Count: 1 } shapes ||
                (int?)shapes[0]["shapeType"] != 2 || (float?)shapes[0]["radius"] is not float radius || !float.IsFinite(radius) || radius <= 0f)
                throw new InvalidDataException("The BPPC Landbreaker entry no longer has a one-shot leader sphere.");
            var angles = CombatVector(shapes[0], "rotation");
            return (CombatVector(shapes[0], "position"), angles[1], radius);

            JToken Header(string type)
            {
                var header = headers.SingleOrDefault(node => Is(node, type, false));
                if ((bool?)header?["_filterMode"] != true || (bool?)Constant(header, "_validate") != true)
                    throw new InvalidDataException($"The BPPC Landbreaker script no longer has an enabled {type}.");
                return header!;
            }

            JToken Action(JToken? id, string type, bool current = true)
            {
                if ((int?)id is not int value || !byId.TryGetValue(value, out var node) || !Is(node, type, current) ||
                    (current && node["_idList"] is JArray { Count: > 0 }))
                    throw new InvalidDataException($"The BPPC Landbreaker script no longer reaches {type} in the authored order.");
                return node;
            }

            JToken Follow(JToken start, params string[] types)
            {
                foreach (var type in types)
                    start = Action(start["_nextID"], type);
                return start;
            }

            JToken[] Split(JToken start, string first, string second)
            {
                var node = Action(start["_nextID"], "Split", false);
                if ((int?)node["_nextID"] != -1 || node["_idList"] is not JArray { Count: 2 } branches)
                    throw new InvalidDataException("The BPPC Landbreaker performance split changed.");
                return new[] { Action(branches[0], first), Action(branches[1], second) };
            }

            static JToken? Constant(JToken? node, string field) =>
                (int?)node?[field]?["paramSource"] == 0 ? node[field]?["constValue"] : null;
            static bool Is(JToken? node, string type, bool current) =>
                (string?)node?["$type"] == "Beyond_Gameplay_Actions_" + type && (int?)node["scopeMask"] == 1 &&
                (bool?)node["useCurrentScope"] == current && (bool?)node["useGraphScope"] == true;
            static void CheckCallback(JToken call, string name)
            {
                if ((int?)call["_nextID"] != -1 || (string?)call["_uid"] != name[1..] || (string?)Constant(call, "_eventName") != name ||
                    (bool?)call["_useCustomEvent"] != false || (bool?)call["_withEventArgs"] != false || (bool?)call["_waitForCallback"] != true)
                    throw new InvalidDataException($"The BPPC Landbreaker script no longer waits for {name}.");
            }
        }

        internal static JArray BppcCombatEnemies(JToken config, float[] position, float[] rotation)
        {
            if (config["settings"] is not JObject settings || (bool?)settings["autoComplete"] != true ||
                (bool?)settings["enemyLevelUseLevelGrade"] != false ||
                (bool?)settings["forbidDrop"] != true || (bool?)settings["noNavmeshMove"] != false ||
                config["enemyLibrary"] is not JArray { Count: 4 } library || library.Any(row => row is not JObject))
                throw new InvalidDataException("The BPPC Landbreaker spawner changed its settings or enemy library.");
            if (config["waveMap"] is not JArray { Count: 1 } waves || waves[0] is not JArray { Count: 2 } wavePair ||
                (int?)wavePair[0] != 1 || wavePair[1] is not JObject wave || (int?)wave["waveId"] != 1 ||
                (bool?)wave["defaultDisable"] != false || (bool?)wave["isHidden"] != false ||
                (bool?)wave["repeatable"] != false || (int?)wave["waveMode"] != 0)
                throw new InvalidDataException("The BPPC Landbreaker spawner no longer has its single fixed wave.");
            if (wave["groupMap"] is not JArray { Count: 1 } groups || groups[0] is not JArray { Count: 2 } groupPair ||
                (int?)groupPair[0] != 1 || groupPair[1] is not JObject group || (int?)group["groupId"] != 2 ||
                (bool?)group["defaultDisable"] != false || (int?)group["groupMode"] != 1 ||
                (bool?)group["limitGroupMaxCount"] != false || group["actionMap"] is not JArray { Count: 4 } actions ||
                actions.Any(row => row is not JArray { Count: 2 } || row[0]?.Type != JTokenType.Integer || row[1] is not JObject))
                throw new InvalidDataException("The BPPC Landbreaker wave no longer has its four-action group.");

            var enemies = new JArray();
            foreach (var pair in actions.OrderBy(row => (int)row[0]!))
            {
                var action = pair[1]!;
                var id = enemies.Count + 3;
                var libraryKey = (string?)action["libraryKey"];
                var enemy = library.SingleOrDefault(row => (string?)row["key"] == libraryKey);
                if ((int?)pair[0] != id - 2 || (int?)action["actionId"] != id ||
                    (string?)action["$type"] != "Beyond_Gameplay_SpawnerActions_SpawnMonsterFromTemplateV2" ||
                    (bool?)action["defaultDisable"] != false || (int?)action["spawnCount"] != 1 ||
                    (bool?)action["startPointInvalid"] != false || string.IsNullOrEmpty(libraryKey) ||
                    enemies.Any(row => (string?)row["libraryKey"] == libraryKey) ||
                    (int?)enemy?["enemyLevel"] is not int level || level <= 0 ||
                    (string?)enemy["enemyId"] is not { Length: > 0 } template)
                    throw new InvalidDataException($"The BPPC Landbreaker wave action {id} no longer resolves to its one authored enemy.");

                // OBJECT_ENTER_VIEW publishes the spawner pose. TimelineActionSpawnEnemy applies the
                // action offset, facing, timing and patrol from the native SpawnerConfig after preloading.
                enemies.Add(new JObject
                {
                    ["actionId"] = id, ["spawnIndex"] = 0, ["libraryKey"] = libraryKey, ["templateId"] = template,
                    ["level"] = level, ["position"] = new JArray(position), ["rotation"] = new JArray(rotation),
                });
            }
            return enemies;
        }

        private static float[] CombatVector(JToken node, string name)
        {
            var values = new[] { "x", "y", "z" }.Select(axis => (float?)node[name]?[axis] ?? float.NaN).ToArray();
            if (!values.All(float.IsFinite))
                throw new InvalidDataException($"The BPPC Landbreaker binding has an invalid {name}.");
            return values;
        }
    }
}

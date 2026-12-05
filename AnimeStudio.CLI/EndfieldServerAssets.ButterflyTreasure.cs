#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private readonly record struct ButterflyBinding(ulong Owner, ulong Module, ulong Spawn, ulong Leader,
            ulong Chest, int Spline, int WaveIndex = -1, int WaveSize = 0, ulong LeaderPropertyOwner = 0,
            int CurveTarget = 5);

        private static JObject ButterflyTreasure(string tableDir, string jsonDir) =>
            ReadButterflyTreasure(tableDir, jsonDir, new(37900010027, 37900010001, 37900010028, 37900010460, 37900010461, 10036), out _);

        private static JObject WulingButterflyWaves(string tableDir, string jsonDir)
        {
            ButterflyBinding[] bindings =
            {
                new(37900010002, 37900010004, 37900010003, 37900010014, 37900010013, 10002, 4, 10, 37900010031),
                new(37900010031, 37900010002, 37900010030, 37900010517, 37900010516, 10045, 2, 5),
                new(37900010048, 37900010007, 37900010057, 37900010197, 37900010194, 10008, 2, 10, CurveTarget: 6),
            };
            return new JObject { ["routes"] = new JArray(bindings.Select(binding =>
            {
                var route = ReadButterflyTreasure(tableDir, jsonDir, binding, out var wave);
                return new JObject { ["route"] = route, ["wave"] = wave! };
            })) };
        }

        private static JObject ReadButterflyTreasure(string tableDir, string jsonDir, ButterflyBinding binding, out JObject? wave)
        {
            const string map = "map02_lv010";
            const int scene = 379;
            var (ownerId, moduleId, spawnId, leaderId, chestId, authoredSpline, waveIndex, waveSize, leaderPropertyOwner, curveTarget) = binding;
            const string ownerTemplate = "LST_GuideButterfly_Graph", spawnTemplate = "LST_SpawnTreasureChest_Graph";
            JToken Source(string path) => Data(Path.Combine(jsonDir, path + ".json"));
            JToken Script(ulong id) => Source($"LevelScriptData/{map}/{id}");
            void Require(bool valid, string source) => RequireButterfly(valid, ownerId, source);
            long Property(JToken? root, string name) =>
                (long)Only(root!.Single(p => (string?)p["key"] == name)["value"]!["valueArray"])!["valueBit64"]!;
            int PropertyId(JToken? root, string name) =>
                (int)root!.Single(pair => (string?)pair[1] == name)[0]!;

            var config = Source($"LevelConfig/{map}");
            Require((int?)config["m_idNum"] == scene && (int?)config["m_scope"] == 1 &&
                (bool?)config["m_isSeamless"] == true && (bool?)config["m_isDimensionLevel"] == false, map);
            var file = $"LevelData/{map}/{map}_lv_data_sub_1";
            var layer = Source(file);
            var records = layer["levelScriptBriefDataDict"]!;
            JToken Brief(ulong id) => records.Single(pair => (ulong?)pair[0] == id)[1]!;
            var owner = Script(ownerId);
            var spawn = Script(spawnId);
            var ownerBrief = Brief(ownerId);
            var spawnBrief = Brief(spawnId);
            Require((ulong?)owner["scriptId"] == ownerId && (int?)owner["startType"] == 1 &&
                (string?)owner["lstTemplatePath"] == $"Data/Json/LevelScriptTemplateData/{ownerTemplate}.json" &&
                Property(ownerBrief["properties"], "leaderbutterfly") == (long)leaderId &&
                Property(ownerBrief["properties"], "guideButterflyLsm") == (long)moduleId &&
                Property(ownerBrief["properties"], "spawnChestScript") == (long)spawnId &&
                Property(ownerBrief["properties"], "canSpawnChest") == 1, file);
            Require((ulong?)spawn["scriptId"] == spawnId && (int?)spawn["startType"] == 1 &&
                (string?)spawn["lstTemplatePath"] == $"Data/Json/LevelScriptTemplateData/{spawnTemplate}.json" &&
                Property(spawnBrief["properties"], "Chest") == (long)chestId &&
                Property(spawnBrief["properties"], "Spawn") == 0 &&
                (ulong?)Only(spawnBrief["refWorldEntityIdList"]) == chestId, file);
            var module = Only(owner["modules"])![1]!;
            Require((string?)module["$type"] == "Beyond_Gameplay_GuideButterflyModuleData" &&
                (ulong?)module["id"] == moduleId &&
                (ulong?)module["leaderButterflyEntityPtr"]?["logicId"] == leaderId &&
                (bool?)module["leaderButterflyEntityPtr"]?["useSlotId"] == false &&
                (bool?)module["disableWhenCompleted"] == true, "GuideButterflyModuleData");
            var waves = module["smallButterflyScatterInfoList"];
            Require(waves is JArray && waves.Count() == (waveIndex < 0 ? 0 : 1), "butterfly wave count");
            wave = waveIndex < 0 ? null : ReadButterflyWave(owner, Only(waves)!, ownerId, waveIndex, waveSize);
            var leader = layer["interactives"]!.Single(row => (ulong?)row["levelLogicId"] == leaderId);
            var chest = layer["interactives"]!.Single(row => (ulong?)row["levelLogicId"] == chestId);
            Require((string?)leader["entityDataIdKey"] == "int_leader_butterfly" && (int?)leader["createState"] == 0 &&
                Property(leader["properties"], "levelscriptId") == (long)(leaderPropertyOwner == 0 ? ownerId : leaderPropertyOwner) &&
                (string?)chest["entityDataIdKey"] == "int_trchest_common_normal" && (int?)chest["createState"] == 1 &&
                leader["progressLockCondition"]?.Type == JTokenType.Null && chest["progressLockCondition"]?.Type == JTokenType.Null,
                "butterfly and chest placements");
            var curve = leader["componentProperties"]!.Single(pair => (int?)pair[0] == 89)[1]!;
            var target = checked((int)Property(curve, "curve_target_index"));
            var splineId = Property(curve, "spline_id");
            var nodes = curve.Single(p => (string?)p["key"] == "curve_node_index_list")["value"]!["valueArray"]!;
            var nearby = curve.Single(p => (string?)p["key"] == "wait_for_nearby_list")["value"]!["valueArray"]!;
            const int checkpointCount = 6;
            Require(splineId == authoredSpline && target == curveTarget &&
                nodes.Select(p => (int)p["valueBit64"]!).SequenceEqual(Enumerable.Range(0, checkpointCount)) &&
                nearby.Count() == checkpointCount && nearby.All(p => (long?)p["valueBit64"] == 1), "follow spline checkpoints");
            var spline = layer["splines"]!.Single(row => (long?)row["splineId"] == splineId);
            var origin = spline["position"]!;
            var yaw = (double)spline["rotation"]!["y"]! * Math.PI / 180.0;
            Require((double?)spline["rotation"]!["x"] == 0 && (double?)spline["rotation"]!["z"] == 0 &&
                (bool?)spline["closed"] == false && spline["knots"]!.Count() > target, "follow spline transform");
            var checkpoints = new JArray(spline["knots"]!.Take(checkpointCount).Select(knot =>
            {
                var position = knot["Position"]!;
                var x = (double)position["x"]!;
                var z = (double)position["z"]!;
                return new JArray(
                    (float)((double)origin["x"]! + Math.Cos(yaw) * x + Math.Sin(yaw) * z),
                    (float)((double)origin["y"]! + (double)position["y"]!),
                    (float)((double)origin["z"]! - Math.Sin(yaw) * x + Math.Cos(yaw) * z));
            }));
            Require(checkpoints.Count == checkpointCount, "follow spline nodes");

            var graph = Source($"LevelScriptTemplateData/{spawnTemplate}");
            var cue = graph.SelectTokens("$.._eventKey.constValue").Select(t => (string?)t).ToHashSet();
            var actions = graph.SelectTokens("$.._eventName.constValue").Select(t => (string?)t).ToArray();
            Require(cue.IsSupersetOf(new[] { "#1a33f688", "#38f5ef60", "#669fc8f0" }) &&
                actions.SequenceEqual(new[] { "#2bdb1f54" }), spawnTemplate);
            var reward = (string?)Only(chest["properties"]!.Single(p => (string?)p["key"] == "reward_id")["value"]!["valueArray"])?["valueString"];
            var row = reward == null ? null : Read(Path.Combine(tableDir, "RewardTable.json"))[reward];
            Require(reward == $"reward_eco_map02_lv010_int_{chestId % 100000}" &&
                row?["itemBundles"] is JArray { Count: > 0 } && row["probItemBundles"] is JArray { Count: 0 }, "treasure reward");

            return new JObject
            {
                ["sceneId"] = scene, ["ownerScript"] = ownerId, ["moduleId"] = moduleId, ["spawnScript"] = spawnId,
                ["leaderId"] = leaderId, ["chestId"] = chestId, ["rewardId"] = reward,
                ["moduleDoneProperty"] = PropertyId(ownerBrief["propertyIdToKeyMap"], $"@{moduleId}_is_completed"),
                ["spawnProperty"] = PropertyId(spawnBrief["propertyIdToKeyMap"], "Spawn"),
                ["nearbyRadius"] = BitConverter.Int32BitsToSingle(checked((int)Property(curve, "radius"))),
                ["checkpoints"] = checkpoints,
                ["showEvent"] = "#1a33f688", ["animateEvent"] = "#38f5ef60",
                ["spawnEvent"] = "#2bdb1f54", ["confirmEvent"] = "#669fc8f0",
            };
        }

        private static void RequireButterfly(bool valid, ulong owner, string source)
        {
            if (!valid) throw new InvalidDataException($"Butterfly treasure binding {owner} changed in {source}.");
        }

        private static JObject ReadButterflyWave(JToken owner, JToken scatter, ulong ownerId, int curveIndex, int count)
        {
            const int triggerSlot = 80001;
            void Require(bool valid, string source) => RequireButterfly(valid, ownerId, source);
            JToken Resolve(JToken table, int slot) => table.Single(pair => (int?)pair[0] == slot)[1]!;
            JArray Pose(JToken actor, string name)
            {
                var values = new[] { "x", "y", "z" }.Select(axis => (float)actor[name]![axis]!).ToArray();
                Require(values.All(float.IsFinite), $"small butterfly {name}");
                return new JArray(values);
            }

            Require((int?)scatter["curveMoveIndex"] == curveIndex && (int?)scatter["triggerVolumeId"] == triggerSlot,
                "small butterfly wave trigger");
            var trigger = Resolve(owner["triggerVolumes"]!, triggerSlot);
            Require((string?)trigger["$type"] == "Beyond_Gameplay_LevelScriptTriggerVolumeDataForLeader" &&
                (int?)trigger["slotId"] == triggerSlot && (bool?)trigger["waitSrvRes"] == false, "small butterfly trigger volume");
            var entries = scatter["smallButterflyEntityList"]!;
            Require(entries.Count() == count, "small butterfly wave size");
            var actors = new JArray(entries.Select((entry, index) =>
            {
                var slot = 40001 + index;
                Require((ulong?)entry["logicId"] == ownerId && (bool?)entry["useSlotId"] == true &&
                    (int?)entry["slotId"] == slot, "small butterfly module slot reference");
                var actor = Resolve(owner["interactives"]!, slot);
                Require((string?)actor["entityDataIdKey"] == "int_small_butterfly" &&
                    (ulong?)actor["belongLevelScriptId"] == ownerId && (ulong?)actor["levelLogicId"] == 0 &&
                    (int?)actor["createState"] == 0 && (bool?)actor["isClientOnly"] == false &&
                    (bool?)actor["isLocked"] == false && actor["progressLockCondition"]?.Type == JTokenType.Null,
                    "small butterfly script placement");
                return new JObject { ["slot"] = slot, ["position"] = Pose(actor, "position"), ["rotation"] = Pose(actor, "rotation") };
            }));
            return new JObject { ["curveIndex"] = curveIndex, ["triggerSlot"] = triggerSlot, ["actors"] = actors };
        }
    }
}

#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject ButterflyTreasure(string tableDir, string jsonDir)
        {
            const string map = "map02_lv010";
            const int scene = 379;
            const ulong ownerId = 37900010027, moduleId = 37900010001, spawnId = 37900010028;
            const ulong leaderId = 37900010460, chestId = 37900010461;
            const string ownerTemplate = "LST_GuideButterfly_Graph", spawnTemplate = "LST_SpawnTreasureChest_Graph";
            JToken Source(string path) => Data(Path.Combine(jsonDir, path + ".json"));
            JToken Script(ulong id) => Source($"LevelScriptData/{map}/{id}");
            void Require(bool valid, string source)
            {
                if (!valid) throw new InvalidDataException($"Butterfly treasure binding changed in {source}.");
            }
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
                (bool?)module["disableWhenCompleted"] == true &&
                module["smallButterflyScatterInfoList"] is JArray { Count: 0 }, "GuideButterflyModuleData");
            var leader = layer["interactives"]!.Single(row => (ulong?)row["levelLogicId"] == leaderId);
            var chest = layer["interactives"]!.Single(row => (ulong?)row["levelLogicId"] == chestId);
            Require((string?)leader["entityDataIdKey"] == "int_leader_butterfly" && (int?)leader["createState"] == 0 &&
                Property(leader["properties"], "levelscriptId") == (long)ownerId &&
                (string?)chest["entityDataIdKey"] == "int_trchest_common_normal" && (int?)chest["createState"] == 1 &&
                leader["progressLockCondition"]?.Type == JTokenType.Null && chest["progressLockCondition"]?.Type == JTokenType.Null,
                "butterfly and chest placements");
            var curve = leader["componentProperties"]!.Single(pair => (int?)pair[0] == 89)[1]!;
            var target = checked((int)Property(curve, "curve_target_index"));
            var splineId = Property(curve, "spline_id");
            var nodes = curve.Single(p => (string?)p["key"] == "curve_node_index_list")["value"]!["valueArray"]!;
            var nearby = curve.Single(p => (string?)p["key"] == "wait_for_nearby_list")["value"]!["valueArray"]!;
            Require(target == 5 && nodes.Select(p => (int)p["valueBit64"]!).SequenceEqual(Enumerable.Range(0, target + 1)) &&
                nearby.Count() == target + 1 && nearby.All(p => (long?)p["valueBit64"] == 1), "follow spline checkpoints");
            var spline = layer["splines"]!.Single(row => (long?)row["splineId"] == splineId);
            var origin = spline["position"]!;
            var yaw = (double)spline["rotation"]!["y"]! * Math.PI / 180.0;
            Require((double?)spline["rotation"]!["x"] == 0 && (double?)spline["rotation"]!["z"] == 0 &&
                (bool?)spline["closed"] == false, "follow spline transform");
            var checkpoints = new JArray(spline["knots"]!.Take(target + 1).Select(knot =>
            {
                var position = knot["Position"]!;
                var x = (double)position["x"]!;
                var z = (double)position["z"]!;
                return new JArray(
                    (float)((double)origin["x"]! + Math.Cos(yaw) * x + Math.Sin(yaw) * z),
                    (float)((double)origin["y"]! + (double)position["y"]!),
                    (float)((double)origin["z"]! - Math.Sin(yaw) * x + Math.Cos(yaw) * z));
            }));
            Require(checkpoints.Count == target + 1, "follow spline nodes");

            var graph = Source($"LevelScriptTemplateData/{spawnTemplate}");
            var cue = graph.SelectTokens("$.._eventKey.constValue").Select(t => (string?)t).ToHashSet();
            var actions = graph.SelectTokens("$.._eventName.constValue").Select(t => (string?)t).ToArray();
            Require(cue.IsSupersetOf(new[] { "#1a33f688", "#38f5ef60", "#669fc8f0" }) &&
                actions.SequenceEqual(new[] { "#2bdb1f54" }), spawnTemplate);
            var reward = (string?)Only(chest["properties"]!.Single(p => (string?)p["key"] == "reward_id")["value"]!["valueArray"])?["valueString"];
            var row = reward == null ? null : Read(Path.Combine(tableDir, "RewardTable.json"))[reward];
            Require(row?["itemBundles"] is JArray { Count: > 0 } && row["probItemBundles"] is JArray { Count: 0 }, "treasure reward");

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
    }
}

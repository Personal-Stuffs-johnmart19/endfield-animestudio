#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject ValleyRopeApproach(string json)
        {
            const string level = "map01_lv001", questId = "e1m1_q#34", conditionId = "39552489", areaId = "e1m1_rope";
            const string reach = "Beyond.Gameplay.ReachDestination, Gameplay.Beyond";
            const string upperQuest = "e1m1_q#04", upperCondition = "69b3eff8", upperAreaId = "e1m1_04";
            const string baseQuest = "e1m1_q#25", baseCondition = "61d4c6e1", baseAreaId = "e1m1_003";
            const string innerQuest = "e1m1_q#05", innerCondition = "fe89cd1e", innerAreaId = "e1m1_05";
            const string passageQuest = "e1m1_q#31", passageCondition = "2c9a647a", passageAreaId = "e1m1_008";
            const string radioQuest = "e1m1_q#62", radioCondition = "142fc83f", radioAreaId = "e1m1_radio_e1m1_3d2";
            const string jumpQuest = "e1m1_q#19", jumpCondition = "a9c39760", jumpAreaId = "e1m1_jump";
            const int scene = 21;
            const ulong lowerId = 2100021147, upperId = 2100021148;
            var story = Data(Path.Combine(json, "MissionRuntimeAsset", "e1m1.json"));
            var quests = story["questDic"];
            var quest = quests?[questId];
            var objective = Only(quest?["objectiveList"]);
            var condition = objective?["condition"];
            var tracking = Only(objective?["trackingInfoList"]);
            var next = quests?[upperQuest];
            var upperObjective = Only(next?["objectiveList"]);
            var nextCondition = upperObjective?["condition"];
            var upperTracking = Only(upperObjective?["trackingInfoList"]);
            if ((string?)story["levelId"] != level || (int?)story["scope"] != 0 ||
                (string?)quest?["rewardId"] != "" || (int?)quest?["objectiveConditionNum"] != 1 ||
                (string?)Only(quest?["prevQuestIdList"]) != "e1m1_q#03" || !MainCondition(condition, conditionId, reach) ||
                (string?)condition?["_areaId"]?["constValue"] != areaId || (string?)condition?["_mapId"]?["constValue"] != level ||
                (string?)tracking?["missionAreaId"] != areaId || (string?)tracking?["sceneId"] != level ||
                (string?)next?["rewardId"] != "" || (int?)next?["objectiveConditionNum"] != 1 ||
                (string?)Only(next?["prevQuestIdList"]) != questId || !MainCondition(nextCondition, upperCondition, reach) ||
                (string?)nextCondition?["_areaId"]?["constValue"] != upperAreaId || (string?)nextCondition?["_mapId"]?["constValue"] != level ||
                (string?)upperTracking?["sceneId"] != level || (string?)upperTracking?["missionAreaId"] != upperAreaId)
                throw Changed("lower arrival and following upper approach");

            var baseRow = quests?[baseQuest];
            var baseObjective = Only(baseRow?["objectiveList"]);
            var baseGoal = baseObjective?["condition"];
            var baseTracking = Only(baseObjective?["trackingInfoList"]);
            var switchQuest = quests?["e1m1_q#26"];
            if ((string?)baseRow?["rewardId"] != "" || (int?)baseRow?["objectiveConditionNum"] != 1 ||
                (string?)Only(baseRow?["prevQuestIdList"]) != upperQuest || !MainCondition(baseGoal, baseCondition, reach) ||
                (string?)baseGoal?["_areaId"]?["constValue"] != baseAreaId || (string?)baseGoal?["_mapId"]?["constValue"] != level ||
                (string?)baseTracking?["sceneId"] != level || (string?)baseTracking?["missionAreaId"] != baseAreaId ||
                (string?)Only(switchQuest?["prevQuestIdList"]) != baseQuest ||
                !MainCondition(Only(switchQuest?["objectiveList"])?["condition"], "bd63f63a", ServerPlaceholder))
                throw Changed("base arrival and switch prerequisite");

            GatedArrival(innerQuest, innerCondition, innerAreaId, "e1m1_q#26", "e1m1_q#47", "e9236266");
            GatedArrival(passageQuest, passageCondition, passageAreaId, "e1m1_q#47", "e1m1_q#61", "4c45c893");
            GatedArrival(radioQuest, radioCondition, radioAreaId, "e1m1_q#61", jumpQuest, jumpCondition, reach);
            GatedArrival(jumpQuest, jumpCondition, jumpAreaId, radioQuest, "e1m1_q#06", "f305eb8f");

            var areas = Data(Path.Combine(json, "GameplayConfig", "MissionAreaTable.json"))["m_areas"]?[scene.ToString()];
            var area = areas?[areaId];
            var shape = area?["shape"];
            var radius = (float?)shape?["radius"] ?? 0f;
            var center = CommVector(shape?["position"]);
            var (upperCenter, upperHalf, upperYaw) = WalkBox(upperAreaId);
            var (baseCenter, baseHalf, baseYaw) = WalkBox(baseAreaId);
            var (innerCenter, innerHalf, innerYaw) = WalkBox(innerAreaId);
            var (passageCenter, passageHalf, passageYaw) = WalkBox(passageAreaId);
            var (radioCenter, radioHalf, radioYaw) = WalkBox(radioAreaId);
            var (jumpCenter, jumpHalf, jumpYaw) = WalkBox(jumpAreaId);
            if ((string?)area?["missionAreaId"] != areaId || (ulong?)area?["subDataParentId"] != 2100050000 ||
                (bool?)area?["activeOnTravelLine"] != false || (int?)shape?["type"] != 2 ||
                !(radius > 0 && float.IsFinite(radius)))
                throw Changed("ordinary lower sphere");

            var layer = Data(Path.Combine(json, "LevelData", level, level + "_lv_data_sub_02.json"));
            var interactives = layer["interactives"] as JArray;
            var lower = Port(lowerId, upperId, "int_rope_port_bottom");
            var higher = Port(upperId, lowerId, "int_rope_port_top_right");
            if ((int?)layer["levelIdNum"] != scene || DistanceSquared(lower.Position, center) > radius * radius ||
                DistanceSquared(higher.Position, center) <= radius * radius || higher.Position[1] <= lower.Position[1] ||
                higher.End[1] <= higher.Position[1] || upperCenter[1] <= lower.Position[1] || InUpper(higher.Position) || InUpper(higher.End))
                throw Changed("placement of the upper walk beyond the rope's dismount");

            var terminals = ValleyBaseTerminals(json, level, story, layer);
            return new JObject
            {
                ["sceneId"] = scene, ["questId"] = questId, ["conditionId"] = conditionId,
                ["center"] = new JArray(center), ["radius"] = radius,
                ["upper"] = new JObject
                {
                    ["questId"] = upperQuest, ["conditionId"] = upperCondition, ["center"] = new JArray(upperCenter),
                    ["half"] = new JArray(upperHalf), ["yaw"] = upperYaw,
                },
                ["terminal"] = terminals.First,
                ["secondTerminal"] = terminals.Second,
                ["base"] = new JObject
                {
                    ["questId"] = baseQuest, ["conditionId"] = baseCondition, ["center"] = new JArray(baseCenter),
                    ["half"] = new JArray(baseHalf), ["yaw"] = baseYaw,
                },
                ["inner"] = new JObject
                {
                    ["questId"] = innerQuest, ["conditionId"] = innerCondition, ["center"] = new JArray(innerCenter),
                    ["half"] = new JArray(innerHalf), ["yaw"] = innerYaw,
                },
                ["passage"] = new JObject
                {
                    ["questId"] = passageQuest, ["conditionId"] = passageCondition, ["center"] = new JArray(passageCenter),
                    ["half"] = new JArray(passageHalf), ["yaw"] = passageYaw,
                },
                ["radioWalk"] = new JObject
                {
                    ["questId"] = radioQuest, ["conditionId"] = radioCondition, ["center"] = new JArray(radioCenter),
                    ["half"] = new JArray(radioHalf), ["yaw"] = radioYaw,
                },
                ["jumpWalk"] = new JObject
                {
                    ["questId"] = jumpQuest, ["conditionId"] = jumpCondition, ["center"] = new JArray(jumpCenter),
                    ["half"] = new JArray(jumpHalf), ["yaw"] = jumpYaw,
                },
            };

            void GatedArrival(string id, string goalId, string targetArea, string predecessor, string successor,
                string successorCondition, string successorType = ServerPlaceholder)
            {
                var row = quests?[id];
                var goal = Only(row?["objectiveList"]);
                var arrivalCondition = goal?["condition"];
                var tracker = Only(goal?["trackingInfoList"]);
                var next = quests?[successor];
                var nextGoal = Only(next?["objectiveList"])?["condition"];
                if ((string?)row?["rewardId"] != "" || (int?)row?["objectiveConditionNum"] != 1 ||
                    (string?)Only(row?["prevQuestIdList"]) != predecessor || !MainCondition(arrivalCondition, goalId, reach) ||
                    (string?)arrivalCondition?["_areaId"]?["constValue"] != targetArea || (string?)arrivalCondition?["_mapId"]?["constValue"] != level ||
                    (string?)tracker?["sceneId"] != level || (string?)tracker?["missionAreaId"] != targetArea ||
                    (string?)Only(next?["prevQuestIdList"]) != id || !MainCondition(nextGoal, successorCondition, successorType))
                    throw Changed($"arrival {id} and its following objective");
            }

            (float[] Center, float[] Half, float Yaw) WalkBox(string id)
            {
                var placed = areas?[id];
                var box = placed?["shape"];
                var half = CommVector(box?["size"]).Select(value => value * 0.5f).ToArray();
                var angles = CommVector(box?["eulerAngles"]);
                if ((string?)placed?["missionAreaId"] != id || (ulong?)placed?["subDataParentId"] != 2100050000 ||
                    (bool?)placed?["activeOnTravelLine"] != false || (int?)box?["type"] != 1 || half.Any(value => value <= 0) ||
                    angles[0] != 0 || angles[2] != 0)
                    throw Changed($"ordinary arrival box {id}");
                return (CommVector(box?["position"]), half, angles[1]);
            }

            (float[] Position, float[] End) Port(ulong id, ulong target, string template)
            {
                var port = interactives?.SingleOrDefault(item => (ulong?)item["levelLogicId"] == id);
                var gate = port?["progressLockCondition"];
                var props = port?["properties"] as JArray;
                var peer = props?.SingleOrDefault(item => (string?)item["key"] == "target")?["value"];
                var state = props?.SingleOrDefault(item => (string?)item["key"] == "state")?["value"];
                if ((string?)port?["entityDataIdKey"] != template || (bool?)port?["isClientOnly"] != false ||
                    (string?)gate?["$type"] != "Beyond_Gameplay_SimpleConditionCheckQuestState" ||
                    (string?)gate?["questId"] != "e1m1_q#53" || (int?)gate?["compareOperator"] != 0 || (int?)gate?["compareTarget"] != 3 ||
                    (int?)peer?["type"] != 13 || (ulong?)Only(peer?["valueArray"])?["valueBit64"] != target ||
                    (int?)state?["type"] != 3 || (int?)Only(state?["valueArray"])?["valueBit64"] != 1)
                    throw Changed($"authored connection at rope port {id}");
                var end = props?.SingleOrDefault(item => (string?)item["key"] == "rope_end_pos")?["value"];
                if ((int?)end?["type"] != 11 || end?["valueArray"] is not JArray { Count: 3 } words)
                    throw Changed($"authored landing point at rope port {id}");
                var endpoint = words.Select(value => BitConverter.Int32BitsToSingle((int)value["valueBit64"]!)).ToArray();
                if (endpoint.Any(value => !float.IsFinite(value))) throw Changed($"finite rope landing at port {id}");
                return (CommVector(port?["position"]), endpoint);
            }

            bool InUpper(float[] point)
            {
                var dx = point[0] - upperCenter[0];
                var dz = point[2] - upperCenter[2];
                var radians = upperYaw * Math.PI / 180;
                var cos = Math.Cos(radians);
                var sin = Math.Sin(radians);
                return Math.Abs(cos * dx - sin * dz) <= upperHalf[0] &&
                    Math.Abs(point[1] - upperCenter[1]) <= upperHalf[1] &&
                    Math.Abs(sin * dx + cos * dz) <= upperHalf[2];
            }

            static float DistanceSquared(float[] a, float[] b) => a.Zip(b, (point, basis) => (point - basis) * (point - basis)).Sum();
            static InvalidDataException Changed(string part) => new($"The authored Valley rope approach {part} changed.");
        }
    }
}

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
                (string?)upperTracking?["sceneId"] != level || (string?)upperTracking?["missionAreaId"] != upperAreaId ||
                (string?)Only(quests?["e1m1_q#25"]?["prevQuestIdList"]) != upperQuest)
                throw Changed("lower arrival and following upper approach");

            var areas = Data(Path.Combine(json, "GameplayConfig", "MissionAreaTable.json"))["m_areas"]?[scene.ToString()];
            var area = areas?[areaId];
            var shape = area?["shape"];
            var radius = (float?)shape?["radius"] ?? 0f;
            var center = CommVector(shape?["position"]);
            var upper = areas?[upperAreaId];
            var upperShape = upper?["shape"];
            var upperCenter = CommVector(upperShape?["position"]);
            var upperHalf = CommVector(upperShape?["size"]).Select(value => value * 0.5f).ToArray();
            var upperAngles = CommVector(upperShape?["eulerAngles"]);
            if ((string?)area?["missionAreaId"] != areaId || (ulong?)area?["subDataParentId"] != 2100050000 ||
                (bool?)area?["activeOnTravelLine"] != false || (int?)shape?["type"] != 2 ||
                !(radius > 0 && float.IsFinite(radius)) || (int?)upperShape?["type"] != 1 ||
                (string?)upper?["missionAreaId"] != upperAreaId || (bool?)upper?["activeOnTravelLine"] != false ||
                (ulong?)upper?["subDataParentId"] != 2100050000 || upperHalf.Any(value => value <= 0) ||
                upperAngles[0] != 0 || upperAngles[2] != 0)
                throw Changed("ordinary lower sphere and upper area");

            var layer = Data(Path.Combine(json, "LevelData", level, level + "_lv_data_sub_02.json"));
            var interactives = layer["interactives"] as JArray;
            var lower = Port(lowerId, upperId, "int_rope_port_bottom");
            var higher = Port(upperId, lowerId, "int_rope_port_top_right");
            if ((int?)layer["levelIdNum"] != scene || DistanceSquared(lower.Position, center) > radius * radius ||
                DistanceSquared(higher.Position, center) <= radius * radius || higher.Position[1] <= lower.Position[1] ||
                higher.End[1] <= higher.Position[1] || upperCenter[1] <= lower.Position[1] || InUpper(higher.Position) || InUpper(higher.End))
                throw Changed("placement of the upper walk beyond the rope's dismount");

            return new JObject
            {
                ["sceneId"] = scene, ["questId"] = questId, ["conditionId"] = conditionId,
                ["center"] = new JArray(center), ["radius"] = radius,
                ["upper"] = new JObject
                {
                    ["questId"] = upperQuest, ["conditionId"] = upperCondition, ["center"] = new JArray(upperCenter),
                    ["half"] = new JArray(upperHalf), ["yaw"] = upperAngles[1],
                },
            };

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
                var radians = upperAngles[1] * Math.PI / 180;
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

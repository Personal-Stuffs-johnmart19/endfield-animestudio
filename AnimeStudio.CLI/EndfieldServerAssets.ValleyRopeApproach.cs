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
            const int scene = 21;
            const ulong lowerId = 2100021147, upperId = 2100021148;
            var story = Data(Path.Combine(json, "MissionRuntimeAsset", "e1m1.json"));
            var quests = story["questDic"];
            var quest = quests?[questId];
            var objective = Only(quest?["objectiveList"]);
            var condition = objective?["condition"];
            var tracking = Only(objective?["trackingInfoList"]);
            var next = quests?["e1m1_q#04"];
            var nextCondition = Only(next?["objectiveList"])?["condition"];
            if ((string?)story["levelId"] != level || (int?)story["scope"] != 0 ||
                (string?)quest?["rewardId"] != "" || (int?)quest?["objectiveConditionNum"] != 1 ||
                (string?)Only(quest?["prevQuestIdList"]) != "e1m1_q#03" || !MainCondition(condition, conditionId, reach) ||
                (string?)condition?["_areaId"]?["constValue"] != areaId || (string?)condition?["_mapId"]?["constValue"] != level ||
                (string?)tracking?["missionAreaId"] != areaId || (string?)tracking?["sceneId"] != level ||
                (string?)Only(next?["prevQuestIdList"]) != questId || !MainCondition(nextCondition, "69b3eff8", reach) ||
                (string?)nextCondition?["_areaId"]?["constValue"] != "e1m1_04" || (string?)nextCondition?["_mapId"]?["constValue"] != level)
                throw Changed("lower arrival and following upper approach");

            var areas = Data(Path.Combine(json, "GameplayConfig", "MissionAreaTable.json"))["m_areas"]?[scene.ToString()];
            var area = areas?[areaId];
            var shape = area?["shape"];
            var radius = (float?)shape?["radius"] ?? 0f;
            var center = CommVector(shape?["position"]);
            var upperArea = CommVector(areas?["e1m1_04"]?["shape"]?["position"]);
            if ((string?)area?["missionAreaId"] != areaId || (ulong?)area?["subDataParentId"] != 2100050000 ||
                (bool?)area?["activeOnTravelLine"] != false || (int?)shape?["type"] != 2 ||
                !(radius > 0 && float.IsFinite(radius)) || (int?)areas?["e1m1_04"]?["shape"]?["type"] != 1)
                throw Changed("ordinary lower sphere and upper area");

            var layer = Data(Path.Combine(json, "LevelData", level, level + "_lv_data_sub_02.json"));
            var interactives = layer["interactives"] as JArray;
            var lower = Port(lowerId, upperId, "int_rope_port_bottom");
            var upper = Port(upperId, lowerId, "int_rope_port_top_right");
            if ((int?)layer["levelIdNum"] != scene || DistanceSquared(lower, center) > radius * radius ||
                DistanceSquared(upper, center) <= radius * radius || upper[1] <= lower[1] || upperArea[1] <= lower[1])
                throw Changed("placement relative to both ends of the authored rope");

            return new JObject
            {
                ["sceneId"] = scene, ["questId"] = questId, ["conditionId"] = conditionId,
                ["center"] = new JArray(center), ["radius"] = radius,
            };

            float[] Port(ulong id, ulong target, string template)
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
                return CommVector(port?["position"]);
            }

            static float DistanceSquared(float[] a, float[] b) => a.Zip(b, (point, basis) => (point - basis) * (point - basis)).Sum();
            static InvalidDataException Changed(string part) => new($"The authored Valley rope approach {part} changed.");
        }
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject QuestArrivals(string json)
        {
            var routes = new JObject();
            AddRefiningArrivals(json, routes);
            AddBridgeSurveyArrival(json, routes);
            AddValleyPassArrivals(json, routes);
            AddValleyPassShelterSuccessorArrival(json, routes);
            AddSubPacReturnArrival(json, routes);
            AddSubPacDefenseArrival(json, routes);
            AddSettlementApproachArrival(json, routes);
            AddValleyRegionArrivals(json, routes);
            return new JObject { ["routes"] = routes };
        }

        private static void AddValleyRegionArrivals(string json, JObject routes)
        {
            const string missionId = "f1m26";
            const string levelId = "map01_lv001";
            var file = Path.Combine(json, "MissionRuntimeAsset", missionId + ".json");
            if (!File.Exists(file))
                return;

            var mission = Data(file);
            var level = Data(Path.Combine(json, "LevelConfig", levelId + ".json"));
            var layer = Data(Path.Combine(json, "LevelData", levelId, levelId + "_lv_data_sub_factory.json"));
            if ((string?)mission["missionId"] != missionId || (string?)mission["levelId"] != levelId ||
                (int?)mission["scope"] != 0 || (string?)level["m_id"] != levelId ||
                (int?)level["m_idNum"] != 21 || (int?)level["m_scope"] != 1 || (bool?)level["m_isDimensionLevel"] != false ||
                (string?)layer["sceneId"] != levelId || (int?)layer["levelIdNum"] != 21 ||
                layer["interactives"]?.Count(entity =>
                    (string?)entity["entityDataIdKey"] == "int_system_fac_region_upgrade" &&
                    (ulong?)entity["levelLogicId"] == 2100031057 && (bool?)entity["isClientOnly"] == false) != 1)
                throw new InvalidDataException("Valley Region Upgrade must use the authored Valley MAIN factory layer.");

            var quests = Pairs(mission["questDic"], file).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            var areas = Data(Path.Combine(json, "GameplayConfig", "MissionAreaTable.json"))["m_areas"]?["21"];
            Add("f1m26_q#2", "f1m26_q#1", "e59a9905", "f1m3_001");
            Add("f1m26_q#2d5", "f1m26_q#2", "9d21f90f", "f1m3_002");

            void Add(string questId, string predecessor, string conditionId, string areaId)
            {
                var quest = quests.GetValueOrDefault(questId);
                var objective = Only(quest?["objectiveList"]);
                var condition = objective?["condition"];
                var tracking = Only(objective?["trackingInfoList"]);
                var area = areas?[areaId];
                var shape = area?["shape"];
                if ((string?)quest?["questId"] != questId || (bool?)quest["overrideLevelId"] != false ||
                    (int?)quest["objectiveConditionNum"] != 1 || (string?)quest["rewardId"] != "" ||
                    (string?)Only(quest["prevQuestIdList"]) != predecessor ||
                    !MainCondition(condition, conditionId, "Beyond.Gameplay.ReachDestination, Gameplay.Beyond") ||
                    (string?)condition?["_mapId"]?["constValue"] != levelId ||
                    (string?)condition?["_areaId"]?["constValue"] != areaId ||
                    (string?)tracking?["$type"] != "Beyond.Gameplay.MissionAreaTrackingInfo, Gameplay.Beyond" ||
                    (string?)tracking["missionAreaId"] != areaId || (string?)tracking["sceneId"] != levelId ||
                    (string?)area?["missionAreaId"] != areaId || (ulong?)area["subDataParentId"] != 2100590000 ||
                    (bool?)area["activeOnTravelLine"] != false || (int?)shape?["type"] != 1 ||
                    Vector(shape["eulerAngles"]).Any(rotation => rotation != 0))
                    throw new InvalidDataException($"{questId} no longer matches authored Valley factory arrival {areaId}.");

                var center = Vector(shape["position"]);
                var half = Vector(shape["size"]).Select(size => size / 2).ToArray();
                if (center.Any(value => !float.IsFinite(value)) || half.Any(value => !float.IsFinite(value) || value <= 0))
                    throw new InvalidDataException($"{areaId} has invalid Valley factory arrival bounds.");
                routes.Add(questId, new JObject
                {
                    ["missionId"] = missionId, ["conditionId"] = conditionId, ["sceneId"] = 21,
                    ["center"] = new JArray(center), ["bounds"] = new JObject { ["box"] = new JArray(half) },
                });
            }

            static float[] Vector(JToken? value) =>
                new[] { "x", "y", "z" }.Select(axis => (float?)value?[axis] ?? float.NaN).ToArray();
        }

        private static void AddRefiningArrivals(string json, JObject routes)
        {
            const string missionId = "e1m3";
            const string conditionType = "Beyond.Gameplay.ReachDestination, Gameplay.Beyond";
            var missionFile = Path.Combine(json, "MissionRuntimeAsset", missionId + ".json");
            if (!File.Exists(missionFile))
                return;

            var mission = Data(missionFile);
            if ((string?)mission["missionId"] != missionId || (string?)mission["levelId"] != "map01_lv001")
                throw new InvalidDataException("The Refining Unit mission must use the Valley MAIN scene.");

            const string levelId = "map01_lv001";
            var level = Data(Path.Combine(json, "LevelConfig", levelId + ".json"));
            if ((string?)level["m_id"] != levelId || (int?)level["m_scope"] != 1 ||
                (bool?)level["m_isDimensionLevel"] != false || (int?)level["m_idNum"] is not > 0)
                throw new InvalidDataException("The Refining Unit arrival scene has changed.");
            var sceneId = (int)level["m_idNum"]!;
            var layer = Data(Path.Combine(json, "LevelData", levelId, levelId + "_lv_data_sub_e1m3.json"));
            if ((string?)layer["sceneId"] != levelId || (int?)layer["levelIdNum"] != sceneId)
                throw new InvalidDataException("The Refining Unit arrival layer does not match the scene.");
            var areas = Data(Path.Combine(json, "GameplayConfig", "MissionAreaTable.json"))
                ["m_areas"]?[sceneId.ToString(CultureInfo.InvariantCulture)];
            var quests = Pairs(mission["questDic"], missionFile).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            Add("e1m3_q#51", "e1m3_q#40", "e1m3_001", 1);
            Add("e1m3_q#2", "e1m3_q#3", "e1m3_007", 2);
            Add("e1m3_q#10", "e1m3_q#67", "e1m3_004", 1);
            if (quests.ContainsKey("e1m3_q#54"))
                Add("e1m3_q#54", "e1m3_q#15", "e1m3_001", 1);
            if (quests.ContainsKey(MiningAreaQuest))
                Add(MiningAreaQuest, RefiningReturnQuest, "e1m3_007", 2);
            if (quests.ContainsKey(MiningNextArrivalQuest))
                Add(MiningNextArrivalQuest, MiningGuideQuest, "e1m3_020", 1);
            if (quests.ContainsKey(MaymayApproachQuest))
                Add(MaymayApproachQuest, "e1m3_q#75", "e1m3_010", 1, oriented: true, expectedConditionId: "375884fa");
            if (quests.ContainsKey("e1m3_q#29"))
                Add("e1m3_q#29", MaymayRockQuest, "e1m3_012", 1, oriented: true, expectedConditionId: "53610ee3");
            if (quests.ContainsKey(AndreBasementApproachQuest))
                Add(AndreBasementApproachQuest, "e1m3_q#66", "e1m3_014", 1, expectedConditionId: "7a7ac529");
            if (quests.ContainsKey("e1m3_q#42"))
                Add("e1m3_q#42", "e1m3_q#38", "e1m3_016", 1, expectedConditionId: "1b764a9b");

            void Add(string id, string predecessor, string areaId, int expectedShape, bool oriented = false, string? expectedConditionId = null)
            {
                var quest = quests.GetValueOrDefault(id);
                if ((string?)quest?["questId"] != id || (bool?)quest["overrideLevelId"] != false ||
                    !string.IsNullOrEmpty((string?)quest["rewardId"]) || (int?)quest["objectiveConditionNum"] != 1 ||
                    quest["prevQuestIdList"] is not JArray { Count: 1 } previous || (string?)previous[0] != predecessor ||
                    quest["objectiveList"] is not JArray { Count: 1 } objectives)
                    throw new InvalidDataException($"{id} does not match the expected arrival quest.");
                var condition = objectives[0]["condition"];
                if ((string?)condition?["$type"] != conditionType || (int?)condition["scopeMask"] != 1 ||
                    (bool?)condition["useGraphScope"] != true || (bool?)condition["useCurrentScope"] != false ||
                    (string?)condition["_mapId"]?["constValue"] != levelId ||
                    (string?)condition["_areaId"]?["constValue"] != areaId ||
                    (string?)condition["uniqueId"] is not { Length: > 0 } conditionId ||
                    (expectedConditionId != null && conditionId != expectedConditionId))
                    throw new InvalidDataException($"{id} does not match the expected MAIN arrival condition.");

                var area = areas?[areaId];
                var shape = area?["shape"];
                var angles = Vector(shape?["eulerAngles"], areaId);
                if ((string?)area?["missionAreaId"] != areaId || (bool?)area["activeOnTravelLine"] != false ||
                    (ulong?)area["subDataParentId"] != 2100130000 || (int?)shape?["type"] != expectedShape ||
                    angles[0] != 0 || angles[2] != 0 || (oriented ? expectedShape != 1 || angles[1] == 0 : angles[1] != 0))
                    throw new InvalidDataException($"{areaId} does not match the expected placed arrival shape.");
                var center = Vector(shape?["position"], areaId);
                var extents = expectedShape == 1
                    ? Vector(shape?["size"], areaId).Select(size => size / 2).ToArray()
                    : new[] { (float?)shape?["radius"] ?? float.NaN };
                if (extents.Any(value => !float.IsFinite(value) || value <= 0))
                    throw new InvalidDataException($"{areaId} has invalid arrival bounds.");

                routes.Add(id, new JObject
                {
                    ["missionId"] = missionId, ["conditionId"] = conditionId, ["sceneId"] = sceneId,
                    ["center"] = new JArray(center),
                    ["bounds"] = oriented ? new JObject { ["orientedBox"] = new JObject { ["half"] = new JArray(extents), ["yaw"] = angles[1] } } :
                        expectedShape == 1 ? new JObject { ["box"] = new JArray(extents) } :
                        new JObject { ["sphere"] = extents[0] },
                });
            }

            static float[] Vector(JToken? value, string area)
            {
                var components = new[] { "x", "y", "z" }.Select(axis => (float?)value?[axis] ?? float.NaN).ToArray();
                if (components.Any(component => !float.IsFinite(component)))
                    throw new InvalidDataException($"{area} has an invalid arrival vector.");
                return components;
            }
        }
    }
}

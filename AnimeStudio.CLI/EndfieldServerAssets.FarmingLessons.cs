#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject FarmingLessons(string tables, string json)
        {
            const string valley = "f1m10";
            const string wuling = "f1m10d1";
            const string wulingLevel = "map02_lv002";
            const string valleyLevel = "map01_lv005";

            var valleyMission = ReadMission(valley, valleyLevel);
            var wulingMission = ReadMission(wuling, wulingLevel);
            var plots = (JArray)FactoryPlots(tables, json)["plots"]!;
            var areaCondition = Condition(wulingMission, wuling, 6, 1, "ReachDestination");
            var areaId = (string?)Value(areaCondition, "_areaId");
            if ((string?)Value(areaCondition, "_mapId") != wulingLevel || areaId != "f1m10d1_002")
                throw new InvalidDataException("The Wuling farming lesson no longer leads to the authored arrival area.");

            var area = Data(Path.Combine(json, "GameplayConfig", "MissionAreaTable.json"))["m_areas"]?["228"]?[areaId];
            var shape = area?["shape"];
            if ((string?)area?["missionAreaId"] != areaId || (ulong?)area["subDataParentId"] != 22800820000 ||
                (bool?)area["activeOnTravelLine"] != false || (int?)shape?["type"] != 2 ||
                (float?)shape["radius"] is not float radius || !float.IsFinite(radius) || radius <= 0 ||
                shape["position"] is not JObject position)
                throw new InvalidDataException("The Wuling farming arrival area no longer has its authored sphere.");

            var arrival = Objective(wuling, 6, areaCondition);
            arrival.Add("sceneId", 228);
            arrival.Add("center", new JArray(Coordinate("x"), Coordinate("y"), Coordinate("z")));
            arrival.Add("bounds", new JObject { ["sphere"] = radius });

            return new JObject
            {
                ["routes"] = new JArray
                {
                    new JObject
                    {
                        ["missionId"] = valley,
                        ["backpack"] = new JArray(Backpack(valleyMission, valley, 8, 11)),
                    },
                    new JObject
                    {
                        ["missionId"] = wuling,
                        ["backpack"] = new JArray(Backpack(wulingMission, wuling, 2, 4), Backpack(wulingMission, wuling, 3, 2)),
                        ["soil"] = Soil(wulingMission, wuling, 7, 3, wulingLevel),
                        ["arrival"] = arrival,
                    },
                },
            };

            float Coordinate(string axis) => (float?)position[axis] is float value && float.IsFinite(value)
                ? value : throw new InvalidDataException($"Invalid farming arrival position axis {axis}.");

            JObject Soil(JToken mission, string missionId, int quest, int predecessor, string level)
            {
                var condition = Condition(mission, missionId, quest, predecessor, "CheckFacSoilPlacedInPanel");
                if ((string?)Value(condition, "sceneName") != level ||
                    (int?)Value(condition, "panelIndex") is not int panel ||
                    (string?)Value(condition, "buildingId") is not { Length: > 0 } building ||
                    (int?)Value(condition, "_compareOperator") != 3 ||
                    (int?)Value(condition, "_progressToCompare") is not int count || count <= 0)
                    throw new InvalidDataException("Invalid farming soil target.");

                var plot = plots.SingleOrDefault(row => (string?)row["levelId"] == level &&
                    (string?)row["kind"] == "crop" && (int?)row["index"] == panel)
                    ?? throw new InvalidDataException("The farming soil target has no authored crop panel.");
                if (count > (int?)plot["maxCount"])
                    throw new InvalidDataException("The farming soil target exceeds the crop panel capacity.");

                var result = Objective(missionId, quest, condition);
                result.Add("sceneId", plot["sceneId"]!);
                result.Add("mapId", plot["mapId"]!);
                result.Add("chapterId", plot["chapterId"]!);
                result.Add("panelIndex", panel);
                result.Add("buildingId", building);
                result.Add("count", count);
                return result;
            }

            JToken ReadMission(string missionId, string level)
            {
                var file = Path.Combine(json, "MissionRuntimeAsset", missionId + ".json");
                var mission = Data(file);
                if ((string?)mission["missionId"] != missionId || (string?)mission["levelId"] != level)
                    throw new InvalidDataException($"{file} does not contain the expected farming lesson.");
                return mission;
            }
        }

        private static JObject Backpack(JToken mission, string missionId, int quest, int predecessor)
        {
            var condition = Condition(mission, missionId, quest, predecessor, "PlayerHasItemInItemBag");
            if ((int?)Value(condition, "_compareOperator") != 3 ||
                (int?)Value(condition, "_targetItemCount") is not int count || count <= 0 ||
                (string?)Value(condition, "_itemId") is not { Length: > 0 } item)
                throw new InvalidDataException($"Invalid farming backpack target for {missionId}_q#{quest}.");
            var result = Objective(missionId, quest, condition);
            result.Add("itemId", item);
            result.Add("count", count);
            return result;
        }

        private static JObject Condition(JToken mission, string id, int number, int predecessor, string type)
        {
            var key = $"{id}_q#{number}";
            var quest = Pairs(mission["questDic"], id).SingleOrDefault(row => row.Key == key).Value;
            if ((string?)quest?["questId"] != key || (bool?)quest["overrideLevelId"] != false ||
                (int?)quest["objectiveConditionNum"] != 1 ||
                quest["prevQuestIdList"] is not JArray { Count: 1 } previous ||
                (string?)previous[0] != $"{id}_q#{predecessor}" ||
                quest["objectiveList"] is not JArray { Count: 1 } objectives ||
                objectives[0]["condition"] is not JObject condition ||
                (string?)condition["$type"] != $"Beyond.Gameplay.{type}, Gameplay.Beyond" ||
                (string?)condition["uniqueId"] is not { Length: > 0 } ||
                (bool?)condition["useCurrentScope"] != false || (int?)condition["scopeMask"] != 1 ||
                (bool?)condition["useGraphScope"] != true)
                throw new InvalidDataException($"{key} no longer has the expected farming objective.");
            return condition;
        }

        private static JObject Objective(string mission, int quest, JObject condition) => new()
        {
            ["questId"] = $"{mission}_q#{quest}",
            ["conditionId"] = condition["uniqueId"]!,
        };

        private static JToken? Value(JObject condition, string member) => condition[member]?["constValue"];
    }
}

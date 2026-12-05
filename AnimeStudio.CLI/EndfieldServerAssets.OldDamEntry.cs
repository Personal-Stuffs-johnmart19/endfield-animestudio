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
        internal static JObject OldDamEntry(string tableDir, string jsonDir, string storyDir)
        {
            const string mission = "c40m1";
            const string source = "map02_lv004";
            const string destination = "map02_lv011";
            const int sourceScene = 234;
            const int destinationScene = 422;
            const string prerequisite = "e10m4";
            const string activityId = "CharacterGuide_sweetpie";
            const string jumpId = "jump_mission_activity_CharacterGuide_sweetpie";
            const string approach = "c40m1_q#2";
            const string conditionId = "42e8a49b";
            const string trail = "c40m1_q#3";
            const string areaId = "c40m1_002";
            const int gridWidth = 128;

            var missionPath = Path.Combine(jsonDir, "MissionRuntimeAsset", mission + ".json");
            var result = new JObject { ["route"] = JValue.CreateNull() };
            if (!File.Exists(missionPath)) return result;

            var activity = Data(Path.Combine(tableDir, "ActivityTable.json"))[activityId];
            var gate = Only(activity?["conditions"]);
            var jump = Data(Path.Combine(tableDir, "SystemJumpTable.json"))[jumpId];
            if ((string?)activity?["detailJumpId"] != jumpId || (string?)jump?["phaseId"] != "Mission" ||
                (string?)JObject.Parse((string?)jump?["phaseArgs"] ?? "{}")["autoSelectList"]?[0] != mission ||
                (string?)gate?["conditionId"] != activityId + "_unlock1" || (int?)gate?["conditionType"] != 19 ||
                (int?)gate?["compareOperator"] != 3 || gate?["parameters"] is not JArray { Count: 3 } gates ||
                (string?)Only(gates[0]["valueStringList"]) != prerequisite || (int?)Only(gates[2]["valueIntList"]) != 3)
                throw new InvalidDataException("Old Dam no longer has the authored character-guide prerequisite.");

            var authored = Data(missionPath);
            var quests = Pairs(authored["questDic"], missionPath).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            string[] sequence = ["c40m1_q#1", "c40m1_q#11", approach, trail];
            var condition = Only(quests.GetValueOrDefault(approach)?["objectiveList"])?["condition"];
            var tracking = Only(Only(quests.GetValueOrDefault(trail)?["objectiveList"])?["trackingInfoList"]);
            if ((string?)authored["missionId"] != mission || (string?)authored["levelId"] != destination ||
                (int?)authored["missionType"] != 1 || (int?)authored["missionChapterBitmask"] != 2 ||
                !authored["mainPathQuests"]!.Values<string>().Take(sequence.Length).SequenceEqual(sequence) ||
                sequence.Where((id, i) => !OldDamQuest(quests.GetValueOrDefault(id), id, i == 0 ? null : sequence[i - 1])).Any() ||
                !MainCondition(condition, conditionId, ServerPlaceholder) || (int?)condition?["_comparer"]?["constValue"] != 3 ||
                (int?)condition?["_progressToCompare"]?["constValue"] != 2 ||
                (string?)tracking?["sceneId"] != source || (string?)tracking?["missionAreaId"] != areaId)
                throw new InvalidDataException("Old Dam no longer has its authored approach and tracked trail quests.");

            ValidateLevel(source, sourceScene);
            ValidateLevel(destination, destinationScene);
            var map = Data(Path.Combine(jsonDir, "MapConfig", "map02.json"));
            const int maxGrid = 64;
            var side = (int?)map["sideGridNum"] ?? 0;
            if ((string?)map["mapIdStr"] != "map02" || (bool?)map["isSeamless"] != true || side is <= 0 or > maxGrid ||
                map["levelIds"] is not JArray indices || indices.Count != side * side)
                throw new InvalidDataException("The Wuling seamless map grid no longer matches Old Dam.");

            var areas = Data(Path.Combine(jsonDir, "GameplayConfig", "MissionAreaTable.json"))["m_areas"];
            var sourceArea = areas?["234"]?[areaId];
            var destArea = areas?["422"]?[areaId];
            if ((string?)sourceArea?["missionAreaId"] != areaId || (string?)destArea?["missionAreaId"] != areaId ||
                sourceArea?["trackingRouteInfo"]?["points"] is not JArray { Count: >= 2 } points)
                throw new InvalidDataException("Old Dam is missing a two-sided c40m1 trail.");
            var start = Position(points[^2]!["worldPos"]!);
            var end = Position(points[^1]!["worldPos"]!);
            var before = Cell(start);
            var after = Cell(end);
            if (before.x != after.x + 1 || before.z != after.z || Owner(before) != sourceScene || Owner(after) != destinationScene)
                throw new InvalidDataException("The authored trail no longer crosses the Wuling west face into Old Dam.");
            var x = before.x * (double)gridWidth;
            var f = (x - start[0]) / (end[0] - start[0]);
            var crossing = new JArray(x, start[1] + f * (end[1] - start[1]), start[2] + f * (end[2] - start[2]));

            result["route"] = new JObject
            {
                ["prerequisiteMissionId"] = prerequisite,
                ["missionId"] = mission,
                ["firstQuestId"] = sequence[0],
                ["conversationQuestId"] = sequence[1],
                ["approachQuestId"] = approach,
                ["approachConditionId"] = conditionId,
                ["approachProgress"] = (int)condition!["_progressToCompare"]!["constValue"]!,
                ["trailQuestId"] = trail,
                ["sourceLevelId"] = source,
                ["sourceScene"] = sourceScene,
                ["destinationLevelId"] = destination,
                ["destinationScene"] = destinationScene,
                ["sourceCell"] = new JArray(before.x, before.z),
                ["destinationCell"] = new JArray(after.x, after.z),
                ["crossing"] = crossing,
                ["crowd"] = OldDamCrowd(jsonDir, quests[sequence[0]]),
                ["approach"] = OldDamApproach(jsonDir, source, sourceScene),
                ["trail"] = OldDamTrail(jsonDir, storyDir, destination, destinationScene, quests[trail]),
                ["cave"] = OldDamCave(jsonDir, destination, destinationScene, quests["c40m1_q#4"]),
                ["encounter"] = OldDamEncounter(jsonDir, destination, destinationScene, quests["c40m1_q#5"]),
                ["daPan"] = OldDamDaPan(jsonDir, storyDir, destination, destinationScene, quests["c40m1_q#6"]),
                ["wakeDaPan"] = OldDamWakeDaPan(jsonDir, storyDir, destination, destinationScene, quests["c40m1_q#7"], quests["c40m1_q#8"]),
                ["lookout"] = OldDamLookout(jsonDir, destination, destinationScene, quests["c40m1_q#8"], quests["c40m1_q#12"]),
                ["rainbowApproach"] = OldDamRainbowApproach(jsonDir, storyDir, destination, destinationScene, quests["c40m1_q#12"], quests["c40m1_q#13"]),
                ["rainbowMushroom"] = OldDamRainbowMushroom(jsonDir, destination, destinationScene, quests["c40m1_q#13"], quests["c40m1_q#10"]),
                ["interiorApproach"] = OldDamInteriorApproach(jsonDir, storyDir, destination, destinationScene, quests["c40m1_q#10"], quests["c40m1_q#9"]),
                ["sideDoor"] = OldDamSideDoor(jsonDir, destination, destinationScene, authored, quests["c40m1_q#9"]),
                ["adventure"] = OldDamAdventure(jsonDir, destination, destinationScene),
            };
            return result;

            void ValidateLevel(string id, int scene)
            {
                var level = Data(Path.Combine(jsonDir, "LevelConfig", id + ".json"));
                if ((string?)level["m_id"] != id || (int?)level["m_idNum"] != scene || (int?)level["m_scope"] != 1 ||
                    (string?)level["m_mapIdStr"] != "map02" || (bool?)level["m_isDimensionLevel"] != false ||
                    (bool?)level["m_isSeamless"] != true)
                    throw new InvalidDataException($"{id} no longer matches the authored Old Dam movement scene.");
            }

            static bool OldDamQuest(JToken? quest, string id, string? previous) =>
                (string?)quest?["questId"] == id && (int?)quest["questType"] == 0 &&
                (int?)quest["objectiveConditionNum"] == 1 && quest["objectiveList"] is JArray { Count: 1 } &&
                quest["prevQuestIdList"] is JArray prior && (previous == null ? prior.Count == 0 : (string?)Only(prior) == previous);
            static double[] Position(JToken point) => [(double)point["x"]!, (double)point["y"]!, (double)point["z"]!];
            static (int x, int z) Cell(double[] point) => ((int)Math.Floor(point[0] / gridWidth), (int)Math.Floor(point[2] / gridWidth));
            int Owner((int x, int z) cell)
            {
                var x = cell.x + side / 2;
                var z = cell.z + side / 2;
                return x >= 0 && z >= 0 && x < side && z < side ? (int)indices[z * side + x]! : 0;
            }
        }
    }
}

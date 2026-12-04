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
        private const string MiningAreaQuest = "e1m3_q#18";
        private const string MiningPlacementQuest = "e1m3_q#19";
        private const string MiningGuideQuest = "e1m3_q#20";
        private const string MiningGuide = "guide_group_open_miner";
        private const string MiningNextArrivalQuest = "e1m3_q#56";

        internal static JObject RefiningMining(string tableDir, string jsonDir, JToken mission,
            IReadOnlyDictionary<string, JToken> quests, JToken? areas, JObject rig)
        {
            const string level = "map01_lv001";
            const string areaId = "e1m3_007";
            const string miner = "miner_1";
            const string ore = "item_originium_ore";
            const string backpackQuest = "e1m3_q#21";
            const string rarerOre = "item_crystal_shell";
            const string type = ", Gameplay.Beyond";
            string[] route = [MiningAreaQuest, MiningPlacementQuest, MiningGuideQuest, MiningNextArrivalQuest, backpackQuest];
            var ordered = (mission["mainPathQuests"] as JArray)?.Values<string>().ToArray() ?? Array.Empty<string>();
            var start = Array.IndexOf(ordered, MiningAreaQuest);
            Require((string?)mission["missionId"] == "e1m3" && (string?)mission["levelId"] == level && (int?)mission["scope"] == 0 &&
                start >= 0 && ordered.Skip(start).Take(route.Length).SequenceEqual(route), "main quest order");
            var arrival = Condition(MiningAreaQuest, RefiningReturnQuest, "5c93a906", "ReachDestination");
            Require((string?)Value(arrival, "_areaId") == areaId && (string?)Value(arrival, "_mapId") == level, "arrival area");
            var place = Condition(MiningPlacementQuest, MiningAreaQuest, "b5507dab", "CheckBuildingStateInArea");
            Require((string?)Value(place, "_facBuildingId") == miner && (int?)Value(place, "_facStateType") == 10 &&
                (int?)Value(place, "_targetCount") == 1 && (string?)Value(place, "_targetAreaId") == areaId &&
                (string?)Value(place, "_targetMapId") == level, "one Mining Rig committed in the authored area");
            var guide = Condition(MiningGuideQuest, MiningPlacementQuest, "f6864ef9", "CheckGuideGroupComplete");
            Require((string?)Value(guide, "_guideGroupId") == MiningGuide && (int?)Value(guide, "_completeType") == 0, "mining guide completion ownership");
            var nextArrival = Condition(MiningNextArrivalQuest, MiningGuideQuest, "2c18b8ee", "ReachDestination");
            Require((string?)Value(nextArrival, "_areaId") == "e1m3_020" && (string?)Value(nextArrival, "_mapId") == level, "next arrival area");
            var backpack = Condition(backpackQuest, MiningNextArrivalQuest, "b35942f3", "PlayerHasItemInItemBag");
            Require((string?)Value(backpack, "_itemId") == rarerOre && (int?)Value(backpack, "_compareOperator") == 3 &&
                (int?)Value(backpack, "_targetItemCount") == 30, "minimum backpack Origocrust");

            var minerTable = Data(Path.Combine(tableDir, "FactoryMinerTable.json"))[miner];
            var capacity = Data(Path.Combine(tableDir, "FactoryItemTable.json"))[ore];
            var rate = minerTable?["mineable"] is JArray { Count: 1 } yields ? yields[0] : null;
            Require((string?)rig["templateId"] == miner && rig["size"]!.Values<int>().SequenceEqual(new[] { 3, 3, 3 }) &&
                (int?)rig["bandwidth"] == 2 && rig["inputPorts"] is JArray { Count: 0 } && rig["outputPorts"] is JArray { Count: 3 }, "Mining Rig footprint and ports");
            Require((string?)minerTable?["id"] == miner && (bool?)minerTable["hasDroneMode"] == false &&
                (int?)minerTable["msPerRound"] == 3000 && (int?)minerTable["msTransferCD"] == 0 &&
                (string?)rate?["miningItemId"] == ore && (int?)rate["produceRate"] == 1 &&
                (string?)rate["consumeItem"]?["id"] == "" && (int?)rate["consumeItem"]?["count"] == 0 &&
                (string?)capacity?["id"] == ore && (int?)capacity["buildingBufferStackLimit"] == 50, "solid ore production and buffer capacity");
            var drill = Cell(minerTable!["minePosition"]);
            Require(drill.SequenceEqual(new[] { 1, 0, 1 }), "Mining Rig drill offset");

            var area = areas?[areaId];
            var sphere = area?["shape"];
            var center = Vector(sphere?["position"]);
            var radius = (float?)sphere?["radius"] ?? float.NaN;
            Require((string?)area?["missionAreaId"] == areaId && (bool?)area["activeOnTravelLine"] == false &&
                (ulong?)area["subDataParentId"] == 2100130000 && (int?)sphere?["type"] == 2 &&
                float.IsFinite(radius) && radius > 0, "mounted Valley mining sphere");
            var layer = Data(Path.Combine(jsonDir, "LevelData", level, level + "_lv_data_sub_factory.json"));
            if ((string?)layer["sceneId"] != level || (int?)layer["levelIdNum"] != 21 || layer["factoryMines"] is not JArray mines)
                throw new InvalidDataException("The Refining Unit mining route has no authored Valley factory layer.");
            var nodes = mines.Where(row => (string?)row["itemId"] == ore)
                .Select(row => (Id: (ulong?)row["logicMineDataId"] ?? 0, Proto: (string?)row["protoId"], Cell: Cell(row["trans"]?["voxelPosition"])))
                .Where(row => row.Cell.Zip(center).Sum(axis => (axis.First - axis.Second) * (axis.First - axis.Second)) <= radius * radius)
                .OrderBy(row => row.Id).ToArray();
            Require(nodes.Select(row => row.Id).SequenceEqual(new[] { 2100030883UL, 2100030890UL }) &&
                nodes.All(row => row.Proto == "originium_mine_01"), "two authored Originium mines in the mission sphere");
            var registry = Data(Path.Combine(jsonDir, "GameplayConfig", "WorldEntityRegistry.json"))["worldEntityBriefInfos"];
            foreach (var node in nodes)
            {
                var brief = registry?[node.Id.ToString(CultureInfo.InvariantCulture)];
                var position = Vector(brief?["position"]);
                Require((int?)brief?["entityType"] == 32 && (string?)brief["detailId"] == "int_doodad_core_mine_originium" &&
                    position[0] == node.Cell[0] + 0.5f && position[1] == node.Cell[1] && position[2] == node.Cell[2] + 0.5f,
                    $"mine {node.Id} registry pose and voxel agreement");
            }

            return new JObject
            {
                ["placementQuestId"] = MiningPlacementQuest, ["placementConditionId"] = (string)place["uniqueId"]!,
                ["predecessor"] = MiningAreaQuest, ["areaQuestId"] = MiningAreaQuest, ["rig"] = rig,
                ["drillOffset"] = new JArray(drill), ["mineItemId"] = ore,
                ["mineNodes"] = new JArray(nodes.Select(row => new JObject { ["id"] = row.Id, ["cell"] = new JArray(row.Cell) })),
                ["guideQuestId"] = MiningGuideQuest, ["guideConditionId"] = (string)guide["uniqueId"]!, ["guideGroupId"] = MiningGuide,
                // The native FCComponentPos values are CacheOut1 and Collector.
                ["outputComponentPosition"] = 51, ["collectorComponentPosition"] = 16,
                ["cycleMs"] = (int)minerTable["msPerRound"]!, ["capacity"] = (int)capacity!["buildingBufferStackLimit"]!,
                ["backpackGoal"] = new JObject
                {
                    ["questId"] = backpackQuest, ["conditionId"] = (string)backpack["uniqueId"]!, ["predecessor"] = MiningNextArrivalQuest,
                    ["itemId"] = rarerOre, ["count"] = (int)Value(backpack, "_targetItemCount")!,
                },
            };

            JToken Condition(string id, string predecessor, string conditionId, string name)
            {
                var quest = quests.GetValueOrDefault(id);
                if ((string?)quest?["questId"] != id || (bool?)quest["overrideLevelId"] != false || (string?)quest["rewardId"] != "" ||
                    (int?)quest["objectiveConditionNum"] != 1 || quest["prevQuestIdList"] is not JArray { Count: 1 } previous || (string?)previous[0] != predecessor ||
                    quest["objectiveList"] is not JArray { Count: 1 } objectives || objectives[0]["condition"] is not JObject condition ||
                    (string?)condition["$type"] != "Beyond.Gameplay." + name + type || (string?)condition["uniqueId"] != conditionId ||
                    (int?)condition["scopeMask"] != 1 || (bool?)condition["useGraphScope"] != true || (bool?)condition["useCurrentScope"] != false)
                    throw new InvalidDataException($"The Refining Unit mining route changed its MAIN objective for {id}.");
                return condition;
            }

            static JToken? Value(JToken condition, string field) => condition[field]?["constValue"];

            static int[] Cell(JToken? vector)
            {
                var coordinates = new[] { "x", "y", "z" }.Select(axis => vector?[axis]).ToArray();
                Require(coordinates.All(value => value?.Type == JTokenType.Integer), "integral mining cell coordinates");
                return coordinates.Select(value => (int)value!).ToArray();
            }

            static float[] Vector(JToken? vector)
            {
                var coordinates = new[] { "x", "y", "z" }.Select(axis => (float?)vector?[axis] ?? float.NaN).ToArray();
                Require(coordinates.All(float.IsFinite), "finite mining coordinates");
                return coordinates;
            }

            static void Require(bool valid, string detail)
            {
                if (!valid) throw new InvalidDataException($"The Refining Unit mining route changed its {detail}.");
            }
        }
    }
}

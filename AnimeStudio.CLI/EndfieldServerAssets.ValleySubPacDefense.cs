#nullable enable
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private const string SubPacDefenseKitQuest = "e1m6_q#6";
        private const string SubPacDefenseKitCondition = "f6614ffb";
        private const string SubPacDefenseArrival = "e1m6_q#6d1";
        private const string SubPacDefenseArrivalCondition = "f7c4b8ef";
        private const string TurretRecipe = "battle_turret_1";
        private const string TurretKit = "item_port_battle_turret_1";
        private const string TurretBlueprint = "item_bp_battle_turret_1";
        private const string TurretTech = "tech_tundra_1_battle_turret_1";

        private static JObject ExportSubPacDefenseSupply(string tableDir, IReadOnlyDictionary<string, JToken> quests)
        {
            var quest = quests.GetValueOrDefault(SubPacDefenseKitQuest);
            var condition = Only(quest?["objectiveList"])?["condition"];
            if (!BridgeChainQuest(quest, SubPacDefenseKitQuest, SubPacReturnQuest, 1) ||
                !MainCondition(condition, SubPacDefenseKitCondition, "Beyond.Gameplay.PlayerHasItem, Gameplay.Beyond") ||
                (string?)condition?["_itemId"]?["constValue"] != TurretKit || (int?)condition["_comparer"]?["constValue"] != 3 ||
                (int?)condition["_progressToCompare"]?["constValue"] != 3)
                throw new InvalidDataException("The Sub-PAC defense supply no longer requires three turret kits after the Crystal Shell lesson.");

            JToken? Row(string table, string id) => Data(Path.Combine(tableDir, table + ".json"))[id];
            var tech = Row("FacSTTNodeTable", TurretTech);
            var action = tech?["action"];
            var group = Row("FacSTTGroupTable", "tech_group_tundra");
            var layer = Row("FacSTTLayerTable", "tech_group_tundra_originium");
            var recipe = Row("FactoryHubCraftTable", TurretRecipe);
            var cost = Only(recipe?["ingredients"]);
            var outcome = Only(recipe?["outcomes"]);
            var blueprint = Only(tech?["unlockReward"]);
            if ((string?)tech?["techId"] != TurretTech || (bool?)tech["alreadyUnlock"] != true || (bool?)tech["defaultHidden"] != false ||
                tech["preNode"] is not JArray { Count: 0 } || tech["conditions"] is not JArray { Count: 0 } ||
                (string?)tech["groupId"] != "tech_group_tundra" || (string?)tech["layer"] != "tech_group_tundra_originium" ||
                (string?)group?["domainId"] != "domain_1" || layer?["techIds"]?.Values<string>().Contains(TurretTech) != true ||
                (int?)action?["actionType"] != 501 || (string?)Only(Only(action["parameters"])?["valueStringList"]) != TurretBlueprint ||
                (string?)blueprint?["itemId"] != TurretBlueprint || (int?)blueprint["count"] != 0 ||
                (string?)Row("MachineBlueprint2MachineItemTable", TurretBlueprint)?["itemId"] != TurretKit ||
                (string?)Row("MachineId2MachineTechIdTable", TurretKit)?["techId"] != TurretTech ||
                (string?)recipe?["id"] != TurretRecipe || (bool?)recipe["defaultUnlock"] != false || (int?)recipe["usableLevel"] != 1 ||
                (string?)cost?["id"] != "item_crystal_shell" || (int?)cost["count"] != 10 ||
                (string?)outcome?["id"] != TurretKit || (int?)outcome["count"] != 1)
                throw new InvalidDataException("The default turret technology no longer grants the authored workshop recipe.");

            return new JObject
            {
                ["questId"] = SubPacDefenseKitQuest, ["conditionId"] = SubPacDefenseKitCondition,
                ["predecessor"] = SubPacReturnQuest, ["kitItemId"] = (string)outcome["id"]!,
                ["kitCount"] = (int)condition["_progressToCompare"]!["constValue"]!,
                ["recipeId"] = (string)recipe["id"]!, ["technologyId"] = (string)tech["techId"]!,
            };
        }

        private static void AddSubPacDefenseArrival(string json, JObject routes)
        {
            var path = Path.Combine(json, "MissionRuntimeAsset", ValleyCampMission + ".json");
            if (!File.Exists(path)) return;
            var mission = Data(path);
            var quests = Pairs(mission["questDic"], path).ToDictionary(row => row.Key, row => row.Value);
            if (!quests.TryGetValue(SubPacDefenseArrival, out var quest)) return;

            const string areaId = "ma_e1m6_5";
            var objective = Only(quest["objectiveList"]);
            var condition = objective?["condition"];
            var tracking = Only(objective?["trackingInfoList"]);
            var area = Data(Path.Combine(json, "GameplayConfig", "MissionAreaTable.json"))
                ["m_areas"]?[ValleyPassDestinationScene.ToString(CultureInfo.InvariantCulture)]?[areaId];
            if ((string?)mission["missionId"] != ValleyCampMission || (string?)mission["levelId"] != ValleyPassDestination ||
                !BridgeChainQuest(quest, SubPacDefenseArrival, SubPacDefenseKitQuest, 1) ||
                !MainCondition(condition, SubPacDefenseArrivalCondition, "Beyond.Gameplay.ReachDestination, Gameplay.Beyond") ||
                (string?)condition?["_areaId"]?["constValue"] != areaId ||
                (string?)condition["_mapId"]?["constValue"] != ValleyPassDestination ||
                (string?)tracking?["$type"] != "Beyond.Gameplay.MissionAreaTrackingInfo, Gameplay.Beyond" ||
                (string?)tracking["missionAreaId"] != areaId || (string?)tracking["sceneId"] != ValleyPassDestination ||
                (string?)area?["missionAreaId"] != areaId || (ulong?)area["subDataParentId"] != SubPacLessonScript ||
                (bool?)area["activeOnTravelLine"] != false)
                throw new InvalidDataException("The defense approach no longer uses the authored turret area after the kit objective.");

            var shape = area["shape"];
            if ((int?)shape?["type"] != 2 || (float?)shape["radius"] != 20f ||
                CommVector(shape["eulerAngles"]).Any(angle => angle != 0f))
                throw new InvalidDataException("The authored defense approach sphere changed.");
            var center = CommVector(shape["position"]);
            var radius = (float)shape["radius"]!;
            routes.Add(SubPacDefenseArrival, new JObject
            {
                ["missionId"] = ValleyCampMission, ["conditionId"] = SubPacDefenseArrivalCondition,
                ["sceneId"] = ValleyPassDestinationScene, ["center"] = new JArray(center), ["bounds"] = new JObject { ["sphere"] = radius },
            });
        }
    }
}

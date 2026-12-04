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
        private const string BridgeSurveyQuest = "e1m4_q#10";
        private const string BridgeSurveyCondition = "d67f540a";
        private const string BridgeSurveyStageCondition = "205fc4ce";
        private const string BridgeSurveyPowerCondition = "c400fa3f";
        private const string BridgeSurveyEvent = "#e2e0953a";
        private const string BridgeSurveyDialogue = "dlg_e1m4_4";
        private const string BridgeSurveyOption = "option_dlg_e1m4_4_1_001";
        private const ulong BridgeSurveyScript = 2100170011;
        private const int BridgeSurveyDialogueId = 189;
        private const int BridgeSurveyOptionId = 2105;
        private const int BridgeSurveySlot = 80001;
        private const int BridgeSurveyStage = 1;
        private const string BridgeArrivalQuest = "e1m4_q#5";

        private static JToken ValleyBridgeSurvey(string jsonDir, string storyDir, JToken missionLayer, IReadOnlyDictionary<string, JToken> quests)
        {
            var quest = quests.GetValueOrDefault(BridgeSurveyQuest);
            if (quest == null) return JValue.CreateNull();
            var condition = Only(quest["objectiveList"])?["condition"];
            if (!BridgeChainQuest(quest, BridgeSurveyQuest, BridgeInspectionQuest, 1) ||
                !BridgeOr(condition, BridgeSurveyCondition, out var leaves) ||
                !MainCondition(leaves[0], BridgeSurveyStageCondition, "Beyond.Gameplay.CheckLevelScriptStage, Gameplay.Beyond") ||
                (string?)leaves[0]["levelId"]?["constValue"] != BridgeLevel ||
                (ulong?)leaves[0]["scriptId"]?["constValue"]?["scriptId"] != BridgeSurveyScript ||
                (int?)leaves[0]["_compareOperator"]?["constValue"] != 0 ||
                (int?)leaves[0]["_progressToCompare"]?["constValue"] != BridgeSurveyStage ||
                !BridgeSwitchBool(leaves[1], BridgeSurveyPowerCondition, "Check_HasPower"))
                throw new InvalidDataException("The Valley bridge survey no longer has its authored stage and power alternatives.");

            var script = BridgeInspectionScriptData(jsonDir, missionLayer, BridgeSurveyScript, 1, 3248815085858378086L, out _);
            var graph = script["actionMap"]?["dataMap"];
            var header = Only(graph?["headerList"]);
            if (!BridgeInspectionNode(header, "ScriptEvent_OnLeaderEnterTriggerVolume", 4, false) ||
                (string?)header?["_uid"] != "e3ef870f" || (int?)header["_triggerTarget"] != 0 ||
                (int?)header["_triggerActiveDuring"] != 0 || (bool?)header["_filterMode"] != true ||
                (bool?)BppcScriptConstant(header, "_validate") != true || (int?)header["_nextID"] != 5 ||
                (int?)BppcScriptConstant(header, "_triggerSlotIdFilter") != BridgeSurveySlot ||
                graph?["actionList"] is not JArray { Count: 2 } actions ||
                !BridgeInspectionNode(actions[0], "StartDialogAction", 5, true) || (int?)actions[0]["_nextID"] != 6 ||
                (string?)BppcScriptConstant(actions[0], "_dialogId") != BridgeSurveyDialogue ||
                (bool?)BppcScriptConstant(actions[0], "_shouldWaitForFinish") != true ||
                !BridgeInspectionCallback(actions[1], 6, BridgeSurveyEvent))
                throw new InvalidDataException("The Valley bridge survey no longer links its leader trigger to the authored dialogue and empty callback.");

            var (center, yaw, bounds) = BppcLeaderGeometry(script, BridgeSurveySlot, expectedShape: 1);
            var (activationCenter, activationRadius) = BridgeInspectionSphere(script["activeShapeList"], 125f);
            if (!center.SequenceEqual(activationCenter))
                throw new InvalidDataException("The bridge survey box and activation sphere no longer share their authored center.");

            var registryPath = Path.Combine(jsonDir, "GameplayConfig", "DialogIdTable.json");
            var registry = DialogIds(registryPath);
            var brief = Pairs(Data(registryPath)["dialogBriefInfo"], registryPath).SingleOrDefault(row => row.Key == BridgeSurveyDialogue).Value;
            var source = File.ReadLines(Path.Combine(storyDir, EndfieldStoryGraphs.IndexFile))
                .Where(line => line.Contains(BridgeSurveyDialogue, StringComparison.Ordinal)).Select(JObject.Parse)
                .SingleOrDefault(row => (string?)row["asset_name"] == BridgeSurveyDialogue);
            if ((string?)brief?["dialogId"] != BridgeSurveyDialogue || (int?)brief["dialogType"] != 2 ||
                brief["npcProxyIds"] is not (null or { Type: JTokenType.Null } or JArray { Count: 0 }) ||
                (int?)registry["dialogs"]?[BridgeSurveyDialogue] != BridgeSurveyDialogueId || source == null)
                throw new InvalidDataException("The Valley bridge survey lost its scripted, proxy-free dialogue binding.");
            var (option, finish) = BridgeSurveyChoice(ReadDialogueGraph(storyDir, source), registry["options"]!);
            return new JObject
            {
                ["questId"] = BridgeSurveyQuest, ["conditionId"] = BridgeSurveyCondition, ["predecessor"] = BridgeInspectionQuest,
                ["scriptId"] = BridgeSurveyScript, ["activationCenter"] = new JArray(activationCenter), ["activationRadius"] = activationRadius,
                ["slot"] = BridgeSurveySlot, ["center"] = new JArray(center), ["yaw"] = yaw, ["half"] = bounds["box"]!.DeepClone(),
                ["dialogId"] = BridgeSurveyDialogueId, ["optionId"] = option, ["finishId"] = finish,
                ["terminalEvent"] = BridgeSurveyEvent, ["stage"] = BridgeSurveyStage, ["stageConditionId"] = BridgeSurveyStageCondition,
                ["powerConditionId"] = BridgeSurveyPowerCondition,
            };
        }

        internal static (int Option, int Finish) BridgeSurveyChoice(JObject graph, JToken numbers)
        {
            const string prefix = "Beyond.Gameplay.Dialog";
            string[] chain = ["0", "1", "5", "6", "8"];
            if ((int?)graph["derivedData"]?["_dialogType"] != 2 || graph["nodes"] is not JArray nodes || graph["connections"] is not JArray edges)
                throw new InvalidDataException("The Valley bridge survey has no scripted dialogue graph.");
            var controls = nodes.Where(node => (string?)node["$type"] is not (prefix + "TreeExActorNode" or prefix + "TreeExSummaryNode"))
                .ToDictionary(node => (string)node["$id"]!, StringComparer.Ordinal);
            var authoredEdges = chain.Zip(chain.Skip(1), (source, target) => (Source: (string?)source, Target: (string?)target));
            if (controls.Count != chain.Length || !chain.All(controls.ContainsKey) ||
                !chain.All(id => (string?)controls[id]["$type"] == (prefix + (id switch
                {
                    "0" => "TransitionNode", "5" => "TreeOptionNode", "8" => "TreeFinishNode", _ => "TreeTrunkNode",
                }))) ||
                !edges.Select(edge => (Source: (string?)edge["_sourceNode"]?["$ref"], Target: (string?)edge["_targetNode"]?["$ref"]))
                    .Where(link => link.Target != null && controls.ContainsKey(link.Target)).SequenceEqual(authoredEdges) ||
                !AuthoredDialogueOptions(controls["5"], numbers, (BridgeSurveyOption, 1042, BridgeSurveyOptionId)) || !RefiningFinish(controls["8"], 0))
                throw new InvalidDataException("The Valley bridge survey no longer requires the one authored choice and finish.");
            return ((int)numbers[BridgeSurveyOption]!, 0);
        }

        private static void AddBridgeSurveyArrival(string jsonDir, JObject routes)
        {
            const string conditionId = "bb0cb6ef";
            const string areaId = "e1m4_5";
            var missionPath = Path.Combine(jsonDir, "MissionRuntimeAsset", BridgeMission + ".json");
            if (!File.Exists(missionPath)) return;
            var mission = Data(missionPath);
            var quests = Pairs(mission["questDic"], missionPath).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var quest = quests.GetValueOrDefault(BridgeArrivalQuest);
            if (quest == null) return;
            var condition = Only(quest["objectiveList"])?["condition"];
            if ((string?)mission["missionId"] != BridgeMission || (string?)mission["levelId"] != BridgeLevel || (int?)mission["scope"] != 0 ||
                !BridgeChainQuest(quests.GetValueOrDefault(BridgeSurveyQuest), BridgeSurveyQuest, BridgeInspectionQuest, 1) ||
                !BridgeChainQuest(quest, BridgeArrivalQuest, BridgeSurveyQuest, 1) || !BridgeOr(condition, conditionId, out var leaves) ||
                !MainCondition(leaves[0], "a0af44db", "Beyond.Gameplay.ReachDestination, Gameplay.Beyond") ||
                (string?)leaves[0]["_mapId"]?["constValue"] != BridgeLevel || (string?)leaves[0]["_areaId"]?["constValue"] != areaId ||
                !BridgeSwitchBool(leaves[1], "56bbfbdf", "Check_HasPower"))
                throw new InvalidDataException("The Valley bridge arrival no longer has its authored arrival and power alternatives.");

            var scene = Data(Path.Combine(jsonDir, "LevelConfig", BridgeLevel + ".json"));
            var areas = Data(Path.Combine(jsonDir, "GameplayConfig", "MissionAreaTable.json"))["m_areas"]?[BridgeScene.ToString(CultureInfo.InvariantCulture)];
            var area = areas?[areaId];
            var shape = area?["shape"];
            if ((string?)scene["m_id"] != BridgeLevel || (int?)scene["m_idNum"] != BridgeScene ||
                (int?)scene["m_scope"] != 1 || (bool?)scene["m_isDimensionLevel"] != false ||
                (string?)area?["missionAreaId"] != areaId || (bool?)area["activeOnTravelLine"] != false ||
                (ulong?)area["subDataParentId"] != 2100170000 || (int?)shape?["type"] != 2 || (float?)shape["radius"] != 15f)
                throw new InvalidDataException("The Valley bridge arrival no longer matches the authored MAIN sphere.");

            // ReachDestination ignores the rotation and box size for the authored sphere.
            routes.Add(BridgeArrivalQuest, new JObject
            {
                ["missionId"] = BridgeMission, ["conditionId"] = conditionId, ["sceneId"] = BridgeScene,
                ["center"] = new JArray(CommVector(shape["position"])), ["bounds"] = new JObject { ["sphere"] = (float)shape["radius"]! },
            });
        }

        private static bool BridgeOr(JToken? condition, string id, out JArray leaves)
        {
            if (MainCondition(condition, id, "Beyond.Gameplay.CombineCondition, Gameplay.Beyond") &&
                (string?)condition?["conditionEvalString"] == "{0}or{1}" && condition["subConditions"] is JArray { Count: 2 } pair)
            {
                leaves = pair;
                return true;
            }
            leaves = null!;
            return false;
        }
    }
}

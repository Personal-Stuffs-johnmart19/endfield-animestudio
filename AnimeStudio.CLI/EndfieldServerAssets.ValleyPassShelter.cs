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
        private const string ValleyPassShelterApproachQuest = "e1m5_q#9d5";
        private const string ValleyPassShelterApproachCondition = "420e2e8b";
        private const string ValleyPassShelterAjiQuest = "e1m5_q#10";
        private const string ValleyPassShelterSothQuest = "e1m5_q#11";
        private const string ValleyPassShelterApproachDialogue = "dlg_e1m5_4";
        private const string ValleyPassShelterAjiDialogue = "dlg_e1m5_5";
        private const string ValleyPassShelterSothDialogue = "dlg_e1m5_6";
        private const string ValleyPassShelterAction = "6bf84d1e";
        private const string ValleyPassShelterValidation = "TpForLs_200010017_" + ValleyPassShelterAction;
        private const string ValleyPassShelterSuccessorMission = "e1m6";

        private static bool HasValleyPassShelterQuests(IReadOnlyDictionary<string, JToken> quests)
        {
            if (!quests.ContainsKey(ValleyPassShelterApproachQuest) && !quests.ContainsKey(ValleyPassShelterAjiQuest) &&
                !quests.ContainsKey(ValleyPassShelterSothQuest)) return false;
            if (!HasValleyPassSecondQuests(quests) ||
                !BridgeChainQuest(quests.GetValueOrDefault(ValleyPassShelterApproachQuest), ValleyPassShelterApproachQuest, ValleyPassSecondExitQuest, 1) ||
                !BridgeChainQuest(quests.GetValueOrDefault(ValleyPassShelterAjiQuest), ValleyPassShelterAjiQuest, ValleyPassShelterApproachQuest, 1) ||
                !BridgeChainQuest(quests.GetValueOrDefault(ValleyPassShelterSothQuest), ValleyPassShelterSothQuest, ValleyPassShelterAjiQuest, 1))
                throw new InvalidDataException("The Valley Pass shelter no longer follows the authored q9d5, q10 and q11 quest chain.");
            return true;
        }

        private static JObject ValleyPassShelter(string tableDir, string jsonDir, string storyDir, IReadOnlyDictionary<string, JToken> quests, JObject approach)
        {
            var arrival = ValleyPassArrival(quests[ValleyPassSecondExitQuest], jsonDir, ValleyPassDestination,
                ValleyPassDestinationScene, 200010000, "ma_e1m5_7", ValleyPassSecondExitCondition);
            if (!CommVectorMatches(arrival["center"]!.Values<float>().ToArray(), approach["volumeCenter"]!.Values<float>().ToArray()) ||
                !JToken.DeepEquals(arrival["bounds"]?["orientedBox"]?["half"], approach["bounds"]?["orientedBox"]?["half"]) ||
                MathF.Abs((float)arrival["bounds"]!["orientedBox"]!["yaw"]! - (float)approach["bounds"]!["orientedBox"]!["yaw"]!) >= 0.001f)
                throw new InvalidDataException("The Valley Pass shelter cutscene no longer starts in the authored q9 arrival box.");
            ValidateValleyPassShelterCompletion(tableDir, jsonDir);

            var config = Path.Combine(jsonDir, "GameplayConfig");
            var proxies = NpcProxyDefinitions(config)["proxies"]!;
            var path = Path.Combine(config, "NpcProxyTable.json");
            var placements = Pairs(Data(path)["dataTable"], path).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            var world = Data(Path.Combine(config, "WorldEntityRegistry.json"))["npcProxyBriefInfos"];
            const string ajiTracker = "aji_map01_e1m5shelter";
            const string soth = "suosi_map01_e1m5shelter";
            if ((int?)proxies[ajiTracker]?["proxyNumId"] != 752 || proxies[ajiTracker]?["dialogueVariants"] is not JArray ambient ||
                ambient.Any(variant => (string?)variant["dialogId"] == ValleyPassShelterAjiDialogue))
                throw new InvalidDataException("The Valley Pass shelter Aji tracker no longer points to the separate ambient proxy.");
            return new JObject
            {
                ["approach"] = approach,
                ["conversations"] = new JArray(
                    Conversation(ValleyPassShelterAjiQuest, ValleyPassShelterApproachQuest, "648a00d9", ajiTracker,
                        "aji_sp_map01_e1m5injured", 1870, 200010008, "aji_sp_map01", ValleyPassShelterAjiDialogue, 132, ""),
                    Conversation(ValleyPassShelterSothQuest, ValleyPassShelterAjiQuest, "79ecde3c", soth,
                        soth, 755, 200010006, "suosi_map01", ValleyPassShelterSothDialogue, 276, ValleyPassMission)),
            };

            JObject Conversation(string quest, string previous, string conditionId, string trackerId, string proxyId, int number,
                ulong segmentId, string npc, string dialogue, int dialogueNumber, string variantMission)
            {
                var objective = Only(quests[quest]["objectiveList"]);
                var condition = objective?["condition"];
                if (!MainCondition(condition, conditionId, "Beyond.Gameplay.CheckTalkOptionFinish, Gameplay.Beyond") ||
                    (string?)condition?["_dialogId"]?["constValue"] != dialogue || (int?)condition?["_finishId"]?["constValue"] != -1 ||
                    !ValleyPassShelterTracker(Only(objective?["trackingInfoList"]), trackerId))
                    throw new InvalidDataException($"{quest} no longer checks the authored shelter dialogue and tracker.");
                var proxy = proxies[proxyId];
                var placed = placements.GetValueOrDefault(proxyId);
                var brief = world?[segmentId.ToString(CultureInfo.InvariantCulture)];
                const int slot = 2;
                if ((int?)proxy?["proxyNumId"] != number || (string?)proxy["mapId"] != "map01" || (string?)proxy["npcId"] != npc ||
                    (int?)proxy["npcProxyType"] != 0 || proxy["dialogueVariants"] is not JArray { Count: 2 } variants ||
                    (string?)variants[0]["dialogId"] != "" || (string?)variants[slot - 1]["dialogId"] != dialogue ||
                    ((string?)variants[slot - 1]["missionId"] ?? "") != variantMission ||
                    (bool?)variants[slot - 1]["addDialogExOption"] != false || variants[slot - 1]["dialogExOptionData"] is not JArray { Count: 0 } ||
                    (string?)placed?["levelId"] != ValleyPassDestination || (ulong?)placed["subDataParentId"] != 200010000 ||
                    (int?)placed["entityType"] != 256 || (int?)placed["createState"] != 0 || (bool?)placed["controlByLevelScript"] != false ||
                    (string?)brief?["proxyId"] != proxyId || (ulong?)brief["segmentIdGlobal"] != segmentId)
                    throw new InvalidDataException($"{quest} no longer binds the authored shelter NPC and dialogue slot.");
                var center = CommVector(placed["position"]);
                if (!CommVectorMatches(center, CommVector(brief["position"])))
                    throw new InvalidDataException($"{quest} has different shelter NPC poses in NpcProxyTable and the world registry.");
                var (paths, finishes) = ValleyPassRoadDialogueContract(jsonDir, storyDir, dialogue, dialogueNumber);
                return new JObject
                {
                    ["questId"] = quest, ["predecessor"] = previous, ["conditionId"] = conditionId, ["proxyId"] = proxyId,
                    ["proxyNumId"] = number, ["slot"] = slot, ["center"] = new JArray(center), ["dialogId"] = dialogueNumber,
                    ["dialogFinishIds"] = finishes, ["dialogOptionPaths"] = paths,
                };
            }
        }

        private static bool ValleyPassShelterTracker(JToken? tracker, string proxyId) =>
            (string?)tracker?["$type"] == "Beyond.Gameplay.NpcProxyTrackingInfo, Gameplay.Beyond" &&
            (bool?)tracker["useFilterCondition"] == false && (string?)tracker["sceneId"] == ValleyPassDestination &&
            (string?)tracker["npcProxyId"] == proxyId;

        private static void ValidateValleyPassShelterCompletion(string tableDir, string jsonDir)
        {
            const string rewardId = "reward_mission_e1m5";
            var missionDir = Path.Combine(jsonDir, "MissionRuntimeAsset");
            var mission = Data(Path.Combine(missionDir, ValleyPassMission + ".json"));
            var path = (mission["mainPathQuests"] as JArray)?.Values<string>().TakeLast(3).ToArray();
            var reward = Read(Path.Combine(tableDir, "RewardTable.json"))[rewardId];
            if (path?.SequenceEqual(new[] { ValleyPassShelterApproachQuest, ValleyPassShelterAjiQuest, ValleyPassShelterSothQuest }) != true ||
                (string?)mission["rewardId"] != rewardId || (string?)reward?["rewardId"] != rewardId ||
                reward["itemBundles"] is not JArray { Count: > 0 } || reward["probItemBundles"] is not JArray { Count: 0 })
                throw new InvalidDataException("The Valley Pass mission no longer has the authored shelter finale and deterministic reward.");
            ValidateValleyPassAcceptance(missionDir, ValleyPassShelterSuccessorMission, ValleyPassDestination);
        }

        private static void AddValleyPassShelterSuccessorArrival(string jsonDir, JObject routes)
        {
            const string arrival = "e1m6_q#0d5";
            const string next = "e1m6_q#1";
            var missionDir = Path.Combine(jsonDir, "MissionRuntimeAsset");
            var path = Path.Combine(missionDir, ValleyPassShelterSuccessorMission + ".json");
            if (!File.Exists(path)) return;
            var mission = Data(path);
            var quests = Pairs(mission["questDic"], path).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            if ((string?)mission["missionId"] != ValleyPassShelterSuccessorMission || (int?)mission["missionType"] != 0 ||
                (int?)mission["scope"] != 0 || (int?)mission["missionChapterBitmask"] != 1 || (string?)mission["levelId"] != ValleyPassDestination ||
                mission["mainPathQuests"] is not JArray main || !main.Values<string>().Take(2).SequenceEqual(new[] { arrival, next }) ||
                !BridgeChainQuest(quests.GetValueOrDefault(arrival), arrival, null, 1) ||
                !BridgeChainQuest(quests.GetValueOrDefault(next), next, arrival, 1))
                throw new InvalidDataException("The next Valley Pass mission no longer begins with its authored arrival quest.");
            ValidateValleyPassAcceptance(missionDir, ValleyPassShelterSuccessorMission, ValleyPassDestination);
            ValleyPassLayer(jsonDir, ValleyPassDestination, ValleyPassDestinationScene, ValleyPassShelterSuccessorMission);
            routes.Add(arrival, ValleyPassArrival(quests[arrival], jsonDir, ValleyPassDestination, ValleyPassDestinationScene,
                200020000, "ma_e1m6_1", "9db6a719", ValleyPassShelterSuccessorMission));
        }

        private static (JArray Options, JArray Finishes) ValleyPassShelterDialogueContract(JObject graph, JToken options, string dialogue)
        {
            const string prefix = "Beyond.Gameplay.Dialog";
            if ((int?)graph["derivedData"]?["_dialogType"] != 2 || graph["nodes"] is not JArray nodes || graph["connections"] is not JArray links)
                throw new InvalidDataException($"{dialogue} is missing the authored shelter dialogue graph.");
            var scriptNodes = nodes.Where(node => (string?)node["$type"] is not (prefix + "TreeExActorNode" or prefix + "TreeExCameraNode" or prefix + "TreeExSummaryNode"))
                .ToDictionary(node => (string)node["$id"]!, StringComparer.Ordinal);
            var scriptEdges = links.Select(link => ((string?)link["_sourceNode"]?["$ref"], (string?)link["_targetNode"]?["$ref"]))
                .Where(edge => edge.Item1 != null && edge.Item2 != null && scriptNodes.ContainsKey(edge.Item1) && scriptNodes.ContainsKey(edge.Item2))
                .ToArray();

            if (dialogue == ValleyPassShelterApproachDialogue)
            {
                string[] route = ["0", "1", "5", "6", "7", "11", "12", "13", "14", "15", "16", "17", "18", "20", "25", "26",
                    "27", "28", "29", "33", "34", "35", "36", "37", "38", "40", "41"];
                string[] transitions = ["0", "5", "25", "26"];
                if (!MatchesEdges(Edges(route)) || !transitions.All(id => Is(id, "TransitionNode")) ||
                    !route.SkipLast(1).Except(transitions).All(id => Is(id, "TreeTrunkNode")) || !Finish("41"))
                    throw new InvalidDataException("The Valley Pass shelter approach no longer reaches its option-free finish.");
                return (new JArray { new JArray() }, new JArray(0));
            }
            if (dialogue == ValleyPassShelterAjiDialogue)
            {
                var action = scriptNodes.GetValueOrDefault("0")?["_actionData"];
                if (!MatchesEdges(Edges(["0", "1"])) || !Is("0", "TreeCinematicNode") || !Finish("1") ||
                    (string?)action?["$type"] != prefix + "CinematicActData" || (string?)action["name"] != "dlgtl_e1m5_5_sub_1" ||
                    (int?)action["cinematicType"] != 2)
                    throw new InvalidDataException("The injured Aji dialogue no longer has its authored cinematic and option-free finish.");
                return (new JArray { new JArray() }, new JArray(0));
            }

            (string?, string?)[] sothEdges = [("0", "1"), ("1", "2"), ("1", "6"), ("1", "10"), ("2", "3"), ("3", "4"),
                ("4", "1"), ("6", "7"), ("7", "9"), ("9", "1"), ("10", "11"), ("11", "12"), ("12", "13"), ("13", "14"),
                ("14", "15"), ("15", "19"), ("19", "20"), ("19", "20"), ("20", "25"), ("25", "26"), ("26", "27"),
                ("26", "27"), ("27", "29"), ("29", "30"), ("29", "30"), ("30", "31"), ("31", "33"), ("33", "34"), ("34", "36"), ("36", "37")];
            string[] choiceNodes = ["1", "19", "26", "29"];
            if (!MatchesEdges(sothEdges) || !Finish("37") || !choiceNodes.All(id => Is(id, "TreeOptionNode")) ||
                !scriptNodes.Keys.Except(choiceNodes).Where(id => id != "37").All(id => Is(id, "TreeTrunkNode")))
                throw new InvalidDataException("Soth's shelter dialogue no longer has the two optional loops and the authored finish path.");

            var first = ChoiceNumbers("1", "1", (228, 229), (31, 230), (32, 2065));
            var second = ChoiceNumbers("19", "2", (230, 231), (33, 2066));
            var third = ChoiceNumbers("26", "3", (1053, 1168), (34, 2067));
            var fourth = ChoiceNumbers("29", "4", (1053, 2068), (34, 2069));
            return (ValleyPassShelterOptions(first, second, third, fourth), new JArray(0));

            bool Is(string id, string nodeType) => (string?)scriptNodes.GetValueOrDefault(id)?["$type"] == prefix + nodeType;
            bool Finish(string id) => Is(id, "TreeFinishNode") && RefiningFinish(scriptNodes[id], 0);
            bool MatchesEdges(IEnumerable<(string?, string?)> expected) =>
                expected.SequenceEqual(scriptEdges) && scriptNodes.Count == scriptEdges.SelectMany(edge => new[] { edge.Item1, edge.Item2 }).Distinct().Count();
            static IEnumerable<(string?, string?)> Edges(string[] path) =>
                path.Zip(path.Skip(1)).Select(edge => ((string?)edge.First, (string?)edge.Second));
            int[] ChoiceNumbers(string node, string group, params (int Logic, int Wire)[] values)
            {
                var authored = values.Select((entry, index) => (Id: "option_dlg_e1m5_6_" + group + "_00" + (index + 1), entry.Logic, entry.Wire)).ToArray();
                if (!AuthoredDialogueOptions(scriptNodes[node], options, authored))
                    throw new InvalidDataException($"Soth's dialogue option group {group} has different authored choices.");
                return authored.Select(entry => (int)options[entry.Id]!).ToArray();
            }
        }

        internal static JArray ValleyPassShelterOptions(int[] first, int[] second, int[] third, int[] fourth)
        {
            // Choosing a loop option again moves it to the end of the client finish list (#72797).
            int[][] prefixes = [[], [first[0]], [first[1]], [first[0], first[1]], [first[1], first[0]]];
            return new JArray(from prefix in prefixes
                              from a in second
                              from b in third
                              from c in fourth
                              select new JArray(prefix.Concat(new[] { first[2], a, b, c })));
        }
    }
}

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
        private const string ValleyPassSecondApproachQuest = "e1m5_q#7d5";
        private const string ValleyPassSecondFightQuest = "e1m5_q#8";
        private const string ValleyPassSecondAftermathQuest = "e1m5_q#8d9";
        private const string ValleyPassSecondExitQuest = "e1m5_q#9";
        private const string ValleyPassSecondApproachCondition = "087b5248";
        private const string ValleyPassSecondFightCondition = "372c2cd2";
        private const string ValleyPassSecondAftermathCondition = "a271af88";
        private const string ValleyPassSecondExitCondition = "6e597b79";
        private const string ValleyPassSecondRoadDialogue = "dlg_e1m5_2";
        private const string ValleyPassSecondAftermathDialogue = "dlg_e1m5_3";
        private const string ValleyPassSecondRoadAction = "a5a62810";
        private const string ValleyPassSecondRoadValidation = "TpForLs_200010015_" + ValleyPassSecondRoadAction;
        private static readonly (ulong LogicId, string Template, int Level)[] ValleyPassSecondEnemies =
        [
            (200001306, "eny_0029_lbmob", 12),
            (200001307, "eny_0029_lbmob", 12),
            (200001271, "eny_0050_hound", 12),
            (200001272, "eny_0033_lbhunt", 15),
            (200001354, "eny_0018_lbtough", 14),
        ];

        private static bool HasValleyPassSecondQuests(IReadOnlyDictionary<string, JToken> quests)
        {
            if (!quests.ContainsKey(ValleyPassSecondApproachQuest) && !quests.ContainsKey(ValleyPassSecondFightQuest) &&
                !quests.ContainsKey(ValleyPassSecondAftermathQuest) && !quests.ContainsKey(ValleyPassSecondExitQuest)) return false;
            if (!BridgeChainQuest(quests.GetValueOrDefault(ValleyPassSecondApproachQuest), ValleyPassSecondApproachQuest, ValleyPassRoadExitQuest, 1) ||
                !BridgeChainQuest(quests.GetValueOrDefault(ValleyPassSecondFightQuest), ValleyPassSecondFightQuest, ValleyPassSecondApproachQuest, 1) ||
                !BridgeChainQuest(quests.GetValueOrDefault(ValleyPassSecondAftermathQuest), ValleyPassSecondAftermathQuest, ValleyPassSecondFightQuest, 1) ||
                !BridgeChainQuest(quests.GetValueOrDefault(ValleyPassSecondExitQuest), ValleyPassSecondExitQuest, ValleyPassSecondAftermathQuest, 1))
                throw new InvalidDataException("The Valley Pass second road no longer follows the authored q7d5, q8, q8d9, and q9 quest chain.");
            return true;
        }

        private static void ValidateValleyPassSecondWall(string jsonDir)
        {
            var layer = Data(Path.Combine(jsonDir, "LevelData", ValleyPassDestination, ValleyPassDestination + "_lv_data.json"));
            var wall = (layer["airWalls"] as JArray)?.SingleOrDefault(row => (ulong?)row["groupId"] == 200000027);
            var check = wall?["checkData"];
            var mission = check?["missionData"];
            var down = Only(mission?["downReason"]);
            if ((bool?)wall?["defaultOn"] != true || (ulong?)wall["scriptId"] != 0 || (ulong?)wall["slotId"] != 0 ||
                (int?)check?["checkType"] != 1 || (bool?)mission?["isDownAny"] != true || (bool?)mission["isRiseAny"] != false ||
                mission["riseReason"] is not (null or { Type: JTokenType.Null } or JArray { Count: 0 }) ||
                (bool?)down?["isQuest"] != true || (bool?)down["isSame"] != true || (int?)down["detailState"] != 3 ||
                (string?)down["id"] != ValleyPassSecondFightQuest)
                throw new InvalidDataException("The Valley Pass road wall no longer opens through the client's authored q8 completion condition.");
        }

        private static (JArray Options, JArray Finishes) ValleyPassSecondDialogueContract(JObject graph, JToken options, string dialogue)
        {
            const string prefix = "Beyond.Gameplay.Dialog";
            if ((int?)graph["derivedData"]?["_dialogType"] != 2 || graph["nodes"] is not JArray nodes || graph["connections"] is not JArray links)
                throw new InvalidDataException($"{dialogue} is missing the authored Valley Pass dialogue graph.");
            var scriptNodes = nodes.Where(node => (string?)node["$type"] is not (prefix + "TreeExActorNode" or prefix + "TreeExCameraNode" or prefix + "TreeExSummaryNode"))
                .ToDictionary(node => (string)node["$id"]!, StringComparer.Ordinal);
            var scriptEdges = links.Select(link => ((string?)link["_sourceNode"]?["$ref"], (string?)link["_targetNode"]?["$ref"]))
                .Where(edge => edge.Item1 != null && edge.Item2 != null && scriptNodes.ContainsKey(edge.Item1) && scriptNodes.ContainsKey(edge.Item2))
                .ToArray();
            if (dialogue == ValleyPassSecondRoadDialogue)
            {
                string[] path = ["0", "1", "2", "3", "4", "5", "12"];
                if (!MatchesPath(path) || !Is("0", "TransitionNode") || !path.Skip(1).SkipLast(1).All(id => Is(id, "TreeTrunkNode")) ||
                    !Is("12", "TreeFinishNode") || !RefiningFinish(scriptNodes["12"], 0))
                    throw new InvalidDataException("The Valley Pass second road dialogue no longer reaches its finish without a choice.");
                return (new JArray { new JArray() }, new JArray(0));
            }

            string[] main = ["0", "1", "2", "3", "4", "6", "7", "8", "9", "10", "11", "12", "14", "18", "19", "20", "22",
                "23", "25", "26", "28", "29", "30", "31", "37", "38", "39", "40", "41", "43", "48", "49", "50", "51", "52", "53", "54"];
            string[] transitions = ["3", "22", "49", "66"];
            string[] choiceNodes = ["2", "10", "48"];
            string[] nonTrunks = [.. transitions, .. choiceNodes, "54"];
            const string first = "option_dlg_e1m5_3_1_001";
            const string second = "option_dlg_e1m5_3_2_001";
            const string a = "option_dlg_e1m5_3_3_001";
            const string b = "option_dlg_e1m5_3_3_002";
            if (!MatchesPath(main, ("48", "66"), ("66", "49")) ||
                !scriptEdges.Where(edge => edge.Item1 == "48").Select(edge => edge.Item2).SequenceEqual(new[] { "49", "66" }) ||
                !transitions.All(id => Is(id, "TransitionNode")) ||
                !choiceNodes.All(id => Is(id, "TreeOptionNode")) || !main.Except(nonTrunks).All(id => Is(id, "TreeTrunkNode")) ||
                !Is("54", "TreeFinishNode") || !RefiningFinish(scriptNodes["54"], 0) ||
                !AuthoredDialogueOptions(scriptNodes["2"], options, (first, 165, 130)) ||
                !AuthoredDialogueOptions(scriptNodes["10"], options, (second, 1107, 154)) ||
                !AuthoredDialogueOptions(scriptNodes["48"], options, (a, 18, 1173), (b, 8, 1174)))
                throw new InvalidDataException("The Valley Pass second aftermath no longer has both authored paths to the same finish.");

            return (new JArray(Path(a), Path(b)), new JArray(0));

            JArray Path(string last) => new((int)options[first]!, (int)options[second]!, (int)options[last]!);
            bool Is(string id, string nodeType) => (string?)scriptNodes.GetValueOrDefault(id)?["$type"] == prefix + nodeType;
            bool MatchesPath(string[] main, params (string?, string?)[] alternatives)
            {
                var expected = main.Zip(main.Skip(1)).Select(edge => ((string?)edge.First, (string?)edge.Second)).Concat(alternatives).ToArray();
                return scriptNodes.Count == expected.SelectMany(edge => new[] { edge.Item1, edge.Item2 }).Distinct().Count() &&
                    scriptEdges.Length == expected.Length && expected.ToHashSet().SetEquals(scriptEdges);
            }
        }
    }
}

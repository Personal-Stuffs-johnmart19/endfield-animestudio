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
        private const string ValleyCampOutpostQuest = "e1m6_q#2d7";
        private const string ValleyCampOutpostDialogue = "dlg_e1m6_2";
        private const string ValleyCampOutpostAction = "457c76a1";
        private const string ValleyCampOutpostValidation = "TpForLs_200020006_" + ValleyCampOutpostAction;

        internal static JObject? ValleyCampOutpost(string jsonDir, string storyDir)
        {
            var missionDir = Path.Combine(jsonDir, "MissionRuntimeAsset");
            var path = Path.Combine(missionDir, ValleyCampMission + ".json");
            if (!File.Exists(path)) return null;
            var mission = Data(path);
            var quests = Pairs(mission["questDic"], path).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var main = (mission["mainPathQuests"] as JArray)?.Values<string>().ToArray();
            var quest = quests.GetValueOrDefault(ValleyCampOutpostQuest);
            if (quest == null && main?.Contains(ValleyCampOutpostQuest) != true) return null;

            string[] opening = [ValleyCampArrivalQuest, ValleyCampBriefingQuest, ValleyCampFightQuest, ValleyCampOutpostQuest];
            if ((string?)mission["missionId"] != ValleyCampMission || (int?)mission["missionType"] != 0 || (int?)mission["scope"] != 0 ||
                (int?)mission["missionChapterBitmask"] != 1 || (string?)mission["levelId"] != ValleyPassDestination ||
                main?.Take(opening.Length).SequenceEqual(opening) != true ||
                !BridgeChainQuest(quests.GetValueOrDefault(ValleyCampFightQuest), ValleyCampFightQuest, ValleyCampBriefingQuest, 1) ||
                !BridgeChainQuest(quest, ValleyCampOutpostQuest, ValleyCampFightQuest, 1))
                throw new InvalidDataException("The Valley Camp outpost no longer follows the authored q2 encounter.");

            ValleyCampFightTarget(Only(quests[ValleyCampFightQuest]["objectiveList"])!["condition"]!);
            ValidateValleyPassAcceptance(missionDir, ValleyCampMission, ValleyPassDestination);
            var layer = ValleyPassLayer(jsonDir, ValleyPassDestination, ValleyPassDestinationScene, ValleyCampMission);
            var tracker = Only(Only(quest!["objectiveList"])?["trackingInfoList"]);
            if ((string?)tracker?["$type"] != "Beyond.Gameplay.PosTrackingInfo, Gameplay.Beyond" ||
                (bool?)tracker["useFilterCondition"] != false || (float?)tracker["guidingArea"] != 50f)
                throw new InvalidDataException("The Valley Camp outpost no longer has its authored position tracker.");
            var approach = ValleyPassDialogueTrigger(jsonDir, storyDir, layer, quest, ValleyCampFightQuest, "7eddb002", 200020006,
                -2881900653305398840L, "21e02f18", ValleyCampOutpostAction, ValleyCampOutpostDialogue, "#48b7690f", 99,
                expectedShape: 2, validationId: ValleyCampOutpostValidation, validationParent: 200020000);
            if ((float?)approach["bounds"]?["sphere"] != 50f)
                throw new InvalidDataException("The Valley Camp outpost leader trigger no longer uses its authored sphere.");
            return new JObject { ["missionId"] = ValleyCampMission, ["approach"] = approach };
        }

        private static (JArray Options, JArray Finishes) ValleyCampOutpostDialogueContract(JObject graph, JToken options)
        {
            if (graph["nodes"] is not JArray { Count: 17 } original || (string?)original[16]["$id"] != null ||
                (string?)original[16]["$type"] != "Beyond.Gameplay.DialogTreeExActorNode")
                throw new InvalidDataException("The Valley Camp outpost dialogue no longer has the authored detached actor configuration.");
            // The trailing actor has no graph identity and is not a playable node.
            var rooted = new JObject { ["nodes"] = new JArray(original.Take(16)), ["derivedData"] = graph["derivedData"], ["connections"] = graph["connections"] };
            var nodes = RootedDialogueNodes(rooted, 2,
                ["TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TreeOptionNode", "TreeTrunkNode", "TreeTrunkNode",
                    "TreeTrunkNode", "TreeFinishNode", "TreeExActorNode", "TreeExActorNode", "TreeExActorNode", "TreeExActorNode",
                    "TreeExActorNode", "TreeExActorNode", "TreeExSummaryNode"],
                [("0", "1"), ("0", "14"), ("0", "15"), ("1", "2"), ("1", "13"), ("2", "3"), ("3", "4"), ("4", "5"),
                    ("5", "6"), ("5", "9"), ("5", "10"), ("5", "11"), ("5", "12"), ("6", "7"), ("7", "8")],
                "The Valley Camp outpost dialogue");
            const string option = "option_dlg_e1m6_2_1_001";
            if (!AuthoredDialogueOptions(nodes[4], options, (option, 106, 1172)) || !RefiningFinish(nodes[8], 0))
                throw new InvalidDataException("The Valley Camp outpost dialogue no longer reaches its authored finish after choice 1172.");
            return (new JArray { new JArray((int)options[option]!) }, new JArray(0));
        }
    }
}

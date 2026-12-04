#nullable enable
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private const string SubPacDefenseReportQuest = "e1m6_q#7";

        private static JObject ExportSubPacDefenseReport(string jsonDir, string storyDir, IReadOnlyDictionary<string, JToken> quests)
        {
            const string predecessor = "e1m6_q#6d7";
            const string conditionId = "5f95ae1d";
            const string proxyId = "suosi_map01_e1m6guntower";
            const string dialogueId = "dlg_e1m6_6";
            const int dialogueNumber = 924;
            const int proxyNumber = 765;
            const int slot = 2;
            const ulong actorId = 200020002;
            var quest = quests.GetValueOrDefault(SubPacDefenseReportQuest);
            var objective = Only(quest?["objectiveList"]);
            var condition = objective?["condition"];
            if (!BridgeChainQuest(quest, SubPacDefenseReportQuest, predecessor, 1) ||
                !MainCondition(condition, conditionId, "Beyond.Gameplay.CheckTalkOptionFinish, Gameplay.Beyond") ||
                (string?)condition?["_dialogId"]?["constValue"] != dialogueId ||
                (int?)condition["_finishId"]?["constValue"] != -1 ||
                !ValleyPassShelterTracker(Only(objective?["trackingInfoList"]), proxyId))
                throw new InvalidDataException("The Valley defense report no longer checks Soth's authored gun tower dialogue.");

            var gameplay = Path.Combine(jsonDir, "GameplayConfig");
            var proxy = NpcProxyDefinitions(gameplay)["proxies"]?[proxyId];
            var placement = proxy?["placement"];
            if ((int?)proxy?["proxyNumId"] != proxyNumber || (string?)proxy["npcId"] != "suosi_map01" ||
                (string?)proxy["mapId"] != "map01" || (int?)proxy["npcProxyType"] != 0 ||
                (string?)placement?["levelId"] != ValleyPassDestination || (int?)placement["createState"] != 0 ||
                (bool?)placement["controlByLevelScript"] != false ||
                proxy["dialogueVariants"] is not JArray { Count: 3 } variants ||
                (string?)variants[slot - 1]["dialogId"] != dialogueId ||
                (string?)variants[slot - 1]["missionId"] != ValleyCampMission ||
                (bool?)variants[slot - 1]["addDialogExOption"] != false ||
                variants[slot - 1]["dialogExOptionData"] is not JArray { Count: 0 })
                throw new InvalidDataException("The Valley defense report no longer binds Soth's second NPC dialogue variant.");

            var world = Data(Path.Combine(gameplay, "WorldEntityRegistry.json"))["npcProxyBriefInfos"];
            var entity = world?["200020002"];
            if ((ulong?)entity?["segmentIdGlobal"] != actorId || (string?)entity["proxyId"] != proxyId)
                throw new InvalidDataException("Soth's gun tower proxy no longer matches its world entity.");

            var graph = ReadValleyPassScriptedDialogue(jsonDir, storyDir, dialogueId, dialogueNumber, out _);
            var nodes = RootedDialogueNodes(graph, 2,
                ["TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TreeFinishNode", "TreeExActorNode", "TreeExActorNode",
                    "TreeExActorNode", "TreeExActorNode", "TreeExActorNode", "TreeExActorNode"],
                [("0", "1"), ("0", "4"), ("0", "5"), ("0", "6"), ("0", "7"), ("0", "8"), ("0", "9"), ("1", "2"), ("2", "3")],
                "Soth's Valley defense report");
            if (!RefiningFinish(nodes[3], 0))
                throw new InvalidDataException("Soth's Valley defense report no longer ends with its option-free finish.");

            return new JObject
            {
                ["questId"] = SubPacDefenseReportQuest, ["predecessor"] = predecessor, ["conditionId"] = conditionId,
                ["proxyId"] = proxyId, ["proxyNumId"] = proxyNumber, ["slot"] = slot,
                ["center"] = new JArray(CommVector(entity["position"])),
                ["dialogueKey"] = dialogueId, ["dialogId"] = dialogueNumber, ["finishId"] = 0,
            };
        }
    }
}

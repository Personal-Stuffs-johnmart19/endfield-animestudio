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
        private const string SettlementReportQuest = "e1m6_q#9d7";
        private const string SettlementApproachQuest = "e1m6_q#10";
        private const string SettlementApproachCondition = "9f0e3994";
        private const string SettlementLeadProxy = "dannier_map01_e1m6lead";

        private static JObject? ExportSettlementDeparture(string json, string story)
        {
            const string questId = "e1m6_q#10d5";
            const string conditionId = "ff889fac";
            const string dialogue = "dlg_e1m6_8";
            const int dialogueId = 1147;
            const ulong scriptId = 200020009;
            const string actionId = "dc75c105";
            const string terminal = "#ee0e466c";
            const string validationId = "TpForLs_200020009_" + actionId;
            var path = Path.Combine(json, "MissionRuntimeAsset", ValleyCampMission + ".json");
            if (!File.Exists(path)) return null;
            var mission = Data(path);
            var quests = Pairs(mission["questDic"], path).ToDictionary(entry => entry.Key, entry => entry.Value);
            var main = (mission["mainPathQuests"] as JArray)?.Values<string>().ToArray();
            if (!quests.TryGetValue(questId, out var quest) && main?.Contains(questId) != true) return null;
            if ((string?)mission["missionId"] != ValleyCampMission || (string?)mission["levelId"] != ValleyPassDestination ||
                !BridgeChainQuest(quest, questId, SettlementApproachQuest, 1) ||
                main?.SkipWhile(id => id != SettlementApproachQuest).Take(3)
                    .SequenceEqual(new[] { SettlementApproachQuest, questId, "e1m6_q#11" }) != true)
                throw new InvalidDataException("The settlement departure no longer follows Dannier's arrival.");
            var tracker = SubPacTracking(quest!, conditionId);
            if ((string?)tracker["$type"] != "Beyond.Gameplay.PosTrackingInfo, Gameplay.Beyond" ||
                (float?)tracker["guidingArea"] != 0f ||
                !CommVectorMatches(CommVector(tracker["trackingPos"]), [-685.51f, 130.0604f, 188.17f]))
                throw new InvalidDataException("The settlement departure tracking target changed.");

            var layer = ValleyPassLayer(json, ValleyPassDestination, ValleyPassDestinationScene, ValleyCampMission);
            var script = ValleyPassRoadScript(json, layer, scriptId, -2870631146526325864L);
            var (center, _, bounds) = BppcLeaderGeometry(script, ValleyPassSlot, expectedShape: 2);
            var (active, radius) = BridgeInspectionSphere(script["activeShapeList"], 58f);
            if ((float?)bounds["sphere"] != 15f || !CommVectorMatches(center, active))
                throw new InvalidDataException("The settlement departure trigger no longer uses the authored overlapping spheres.");

            var map = script["actionMap"]?["dataMap"];
            var header = Only(map?["headerList"]);
            if (!SubPacNode(header, "ScriptEvent_OnLeaderEnterTriggerVolume", 3, "502e2db1", 4, current: false) ||
                (int?)BppcScriptConstant(header, "_triggerSlotIdFilter") != ValleyPassSlot ||
                (bool?)BppcScriptConstant(header, "_validate") != true || (bool?)header?["_filterMode"] != true ||
                (int?)header?["_triggerActiveDuring"] != 0 || (int?)header?["_triggerTarget"] != 0 ||
                map?["getterList"] is not JArray { Count: 0 } || map["actionList"] is not JArray { Count: 2 } actions ||
                !SubPacNode(actions[0], "StartDialogAndTeleportAction", 4, actionId, 5, current: true) ||
                (string?)BppcScriptConstant(actions[0], "_dialogId") != dialogue ||
                !BridgeInspectionCallback(actions[1], 5, terminal) ||
                actions[1]["_callClientOutputUIDs"] is not (null or { Type: JTokenType.Null }))
                throw new InvalidDataException("The settlement departure no longer has its authored dialogue, teleport and waiting callback.");

            var graph = ReadValleyPassScriptedDialogue(json, story, dialogue, dialogueId, out var numbers);
            // The client graph has two detached actor nodes without IDs outside the rooted sequence.
            if (graph["nodes"] is not JArray { Count: 24 } allNodes || allNodes.Skip(22).Any(node =>
                node["$id"] != null || (string?)node["$type"] != "Beyond.Gameplay.DialogTreeExActorNode"))
                throw new InvalidDataException("The settlement departure has unexpected detached dialogue nodes.");
            graph["nodes"] = new JArray(allNodes.Take(22).Select(node => node.DeepClone()));
            var nodes = RootedDialogueNodes(graph, 2,
                ["TransitionNode", "TreeOptionNode", "TransitionNode", "TreeTrunkNode", "TreeExActorNode", "TransitionNode",
                    "TreeOptionNode", "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TransitionNode", "TreeOptionNode",
                    "TransitionNode", "TransitionNode", "TransitionNode", "TreeFinishNode", "TransitionNode", "TreeExCameraNode",
                    "TreeExActorNode", "TreeExActorNode", "TreeExActorNode", "TreeExSummaryNode"],
                [("0", "1"), ("1", "2"), ("2", "3"), ("3", "4"), ("3", "5"), ("3", "21"), ("5", "6"), ("6", "7"),
                    ("7", "8"), ("8", "9"), ("8", "18"), ("8", "19"), ("8", "20"), ("9", "10"), ("9", "17"), ("10", "11"),
                    ("11", "12"), ("11", "16"), ("12", "13"), ("13", "14"), ("14", "15"), ("16", "13")],
                "The settlement departure dialogue");
            if (!AuthoredDialogueOptions(nodes[1], numbers, ("option_dlg_e1m6_8_1_001", 1, 1482)) ||
                !AuthoredDialogueOptions(nodes[6], numbers, ("option_dlg_e1m6_8_2_001", 1, 1991)) ||
                !AuthoredDialogueOptions(nodes[11], numbers, ("option_dlg_e1m6_8_3_001", 1, 1992), ("option_dlg_e1m6_8_3_002", 1, 1993)) ||
                !RefiningFinish(nodes[15], 0))
                throw new InvalidDataException("The settlement departure no longer has its two authored option paths.");

            return new JObject
            {
                ["missionId"] = ValleyCampMission,
                ["approach"] = new JObject
                {
                    ["questId"] = questId, ["predecessor"] = SettlementApproachQuest, ["conditionId"] = conditionId,
                    ["scriptId"] = scriptId, ["volumeSlot"] = ValleyPassSlot, ["volumeCenter"] = new JArray(center), ["bounds"] = bounds,
                    ["activationCenter"] = new JArray(active), ["activationRadius"] = radius,
                    ["callbackEvent"] = terminal, ["dialogId"] = dialogueId, ["dialogFinishIds"] = new JArray(0),
                    ["dialogOptionPaths"] = new JArray(new JArray(1482, 1991, 1992), new JArray(1482, 1991, 1993)),
                    ["teleport"] = ValleyPassRoadLanding(json, actions[0], validationId, actionId, 200020000),
                },
            };
        }


        private static JObject ExportSettlementHandoff(string json, string story, IReadOnlyDictionary<string, JToken> quests)
        {
            const string conditionId = "fc222a2f";
            const string dialogue = "dlg_e1m6_7d5";
            const string proxyId = "suosi_map01_default";
            const int dialogueNumber = 1833;
            var quest = quests.GetValueOrDefault(SettlementReportQuest);
            var objective = Only(quest?["objectiveList"]);
            var condition = objective?["condition"];
            if (!BridgeChainQuest(quest, SettlementReportQuest, SettlementGuideQuest, 1) ||
                !MainCondition(condition, conditionId, "Beyond.Gameplay.CheckTalkOptionFinish, Gameplay.Beyond") ||
                (string?)condition?["_dialogId"]?["constValue"] != dialogue ||
                (int?)condition["_finishId"]?["constValue"] != -1 ||
                !ValleyPassShelterTracker(Only(objective?["trackingInfoList"]), proxyId))
                throw new InvalidDataException("The post-settlement quest no longer checks Soth's authored finish.");

            var gameplay = Path.Combine(json, "GameplayConfig");
            var proxies = NpcProxyDefinitions(gameplay)["proxies"];
            VerifyVariant(proxies?[proxyId], 754, "suosi_map01", dialogue);
            VerifyVariant(proxies?[SettlementLeadProxy], 767, "dannier_map01", "");
            SettlementApproach(quests.GetValueOrDefault(SettlementApproachQuest));

            var entity = Data(Path.Combine(gameplay, "WorldEntityRegistry.json"))["npcProxyBriefInfos"]?["200220000"];
            if ((ulong?)entity?["segmentIdGlobal"] != 200220000 || (string?)entity["proxyId"] != proxyId)
                throw new InvalidDataException("Soth's settlement proxy no longer matches the world placement.");

            var graph = ReadValleyPassScriptedDialogue(json, story, dialogue, dialogueNumber, out _);
            var nodes = RootedDialogueNodes(graph, 2,
                ["TreeTrunkNode", "TreeExActorNode", "TreeExActorNode", "TreeExActorNode", "TreeExSummaryNode", "TreeExActorNode",
                    "TreeExActorNode", "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode",
                    "TreeTrunkNode", "TreeTrunkNode", "TreeFinishNode", "TreeExActorNode", "TreeExActorNode"],
                [("0", "1"), ("0", "2"), ("0", "3"), ("0", "4"), ("0", "5"), ("0", "6"), ("0", "7"),
                    ("7", "8"), ("8", "9"), ("8", "16"), ("9", "10"), ("10", "11"), ("10", "15"),
                    ("11", "12"), ("12", "13"), ("13", "14")], "Soth's post-settlement dialogue");
            if (!RefiningFinish(nodes[14], 0))
                throw new InvalidDataException("Soth's post-settlement dialogue no longer has its option-free finish.");

            return new JObject
            {
                ["report"] = new JObject
                {
                    ["questId"] = SettlementReportQuest, ["predecessor"] = SettlementGuideQuest, ["conditionId"] = conditionId,
                    ["proxyId"] = proxyId, ["proxyNumId"] = 754, ["slot"] = 1, ["center"] = new JArray(CommVector(entity["position"])),
                    ["dialogueKey"] = dialogue, ["dialogId"] = dialogueNumber, ["finishId"] = 0,
                },
                ["approach"] = new JObject
                {
                    ["questId"] = SettlementApproachQuest, ["conditionId"] = SettlementApproachCondition,
                    ["proxyId"] = SettlementLeadProxy, ["proxyNumId"] = 767, ["slot"] = 1,
                },
            };

            static void VerifyVariant(JToken? proxy, int number, string npc, string dialogue)
            {
                var placement = proxy?["placement"];
                var first = (proxy?["dialogueVariants"] as JArray)?.FirstOrDefault();
                if ((int?)proxy?["proxyNumId"] != number || (string?)proxy["npcId"] != npc || (string?)proxy["mapId"] != "map01" ||
                    (int?)proxy["npcProxyType"] != 0 || (string?)placement?["levelId"] != ValleyPassDestination ||
                    (int?)placement["createState"] != 0 || (bool?)placement["controlByLevelScript"] != false ||
                    (string?)first?["dialogId"] != dialogue || (string?)first["missionId"] != ValleyCampMission ||
                    (bool?)first["addDialogExOption"] != false || first["dialogExOptionData"] is not JArray { Count: 0 })
                    throw new InvalidDataException($"The Valley settlement handoff NPC variant {number} changed.");
            }
        }

        private static void SettlementApproach(JToken? quest)
        {
            var objective = Only(quest?["objectiveList"]);
            var condition = objective?["condition"];
            if (!BridgeChainQuest(quest, SettlementApproachQuest, SettlementReportQuest, 1) ||
                !MainCondition(condition, SettlementApproachCondition, "Beyond.Gameplay.ReachDestination, Gameplay.Beyond") ||
                (string?)condition?["_areaId"]?["constValue"] != "ma_e1m6_6" ||
                (string?)condition?["_mapId"]?["constValue"] != ValleyPassDestination ||
                !ValleyPassShelterTracker(Only(objective?["trackingInfoList"]), SettlementLeadProxy))
                throw new InvalidDataException("The post-settlement approach no longer uses Dannier's authored mission area.");
        }

        private static void AddSettlementApproachArrival(string json, JObject routes)
        {
            const string areaId = "ma_e1m6_6";
            var path = Path.Combine(json, "MissionRuntimeAsset", ValleyCampMission + ".json");
            if (!File.Exists(path)) return;
            var mission = Data(path);
            var quests = Pairs(mission["questDic"], path).ToDictionary(entry => entry.Key, entry => entry.Value);
            if (!quests.TryGetValue(SettlementApproachQuest, out var quest)) return;
            SettlementApproach(quest);

            var area = Data(Path.Combine(json, "GameplayConfig", "MissionAreaTable.json"))["m_areas"]
                ?[ValleyPassDestinationScene.ToString(CultureInfo.InvariantCulture)]?[areaId];
            var shape = area?["shape"];
            if ((string?)mission["missionId"] != ValleyCampMission || (string?)mission["levelId"] != ValleyPassDestination ||
                (string?)area?["missionAreaId"] != areaId || (ulong?)area["subDataParentId"] != 200020000 ||
                (bool?)area["activeOnTravelLine"] != false || (int?)shape?["type"] != 2 ||
                (float?)shape["radius"] is not 15f || CommVector(shape["eulerAngles"]).Any(angle => angle != 0f))
                throw new InvalidDataException("The authored Valley settlement approach sphere changed.");

            routes.Add(SettlementApproachQuest, new JObject
            {
                ["missionId"] = ValleyCampMission, ["conditionId"] = SettlementApproachCondition, ["sceneId"] = ValleyPassDestinationScene,
                ["center"] = new JArray(CommVector(shape["position"])), ["bounds"] = new JObject { ["sphere"] = (float)shape["radius"]! },
            });
        }
    }
}

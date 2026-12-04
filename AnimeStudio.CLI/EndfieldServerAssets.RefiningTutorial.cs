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
        private const string RefiningHandoffTrigger = "E1M3ShowSharedBuilding";
        private const ulong RefiningHandoffScript = 2100130038;

        internal static JObject RefiningTutorial(string tableDir, string jsonDir, string storyDir)
        {
            const string missionId = "e1m3";
            const string levelId = "map01_lv001";
            const string introId = "e1m3_q#3";
            const string oreId = "e1m3_q#4";
            const string followUpId = "e1m3_q#5";
            const string productionId = "e1m3_q#9";
            const string handoffPredecessor = "e1m3_q#64";
            const string handoffId = "e1m3_q#16";
            const string exitQuestId = "e1m3_q#72";
            const string arrivalQuestId = "e1m3_q#67";
            const string oreItem = "item_originium_ore";
            var missionPath = Path.Combine(jsonDir, "MissionRuntimeAsset", missionId + ".json");
            if (!File.Exists(missionPath)) return new JObject { ["tutorial"] = JValue.CreateNull() };

            var mission = Data(missionPath);
            Require((string?)mission["missionId"] == missionId && (string?)mission["levelId"] == levelId,
                "Valley story mission identity");
            var mainPath = (JArray)mission["mainPathQuests"]!;
            Require(mainPath.Values<string>().Take(13).SequenceEqual(new[]
            {
                "e1m3_q#40", "e1m3_q#51", introId, followUpId, "e1m3_q#6", "e1m3_q#7",
                "e1m3_q#8", productionId, handoffPredecessor, handoffId, exitQuestId, arrivalQuestId, "e1m3_q#10",
            }),
                "Refining Unit main quest sequence");
            var quests = Pairs(mission["questDic"], missionPath).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var intro = Objective(introId, "e1m3_q#51");
            _ = Objective("e1m3_q#2", introId);
            var ore = Objective(oreId, "e1m3_q#2");
            var followUp = Objective(followUpId, oreId, introId);
            _ = Objective("e1m3_q#6", followUpId);
            _ = Objective(productionId, "e1m3_q#8");
            var handoff = Objective(handoffId, handoffPredecessor);
            var exit = Objective(exitQuestId, handoffId);
            var exitCondition = exit["condition"]!;
            Require((string?)exitCondition["$type"] == ServerPlaceholder &&
                (int?)exitCondition["_comparer"]?["constValue"] == 3 && (int?)exitCondition["_progressToCompare"]?["constValue"] == 1,
                "server-owned exit objective");
            EmptyBridge(handoffPredecessor, productionId);
            EmptyBridge(arrivalQuestId, exitQuestId);
            _ = Objective("e1m3_q#10", arrivalQuestId);
            var oreCondition = ore["condition"]!;
            Require((string?)oreCondition["$type"] == "Beyond.Gameplay.PlayerHasItemInItemBag, Gameplay.Beyond" &&
                (string?)oreCondition["_itemId"]?["constValue"] == oreItem &&
                (int?)oreCondition["_compareOperator"]?["constValue"] == 3 &&
                (int?)oreCondition["_targetItemCount"]?["constValue"] is > 0, "minimum backpack Originium Ore");

            var level = Data(Path.Combine(jsonDir, "LevelConfig", levelId + ".json"));
            Require((string?)level["m_id"] == levelId && (int?)level["m_scope"] == 1 &&
                (bool?)level["m_isDimensionLevel"] == false && (int?)level["m_idNum"] is > 0 && (string?)level["m_mapIdStr"] == "map01",
                "Valley scene identity");
            var config = Path.Combine(jsonDir, "GameplayConfig");
            var proxies = NpcProxyDefinitions(config)["proxies"]!;
            var proxyId = TrackingProxy(intro);
            Require(proxyId == "andrew_map01_e1m3Factory" && TrackingProxy(followUp) == proxyId &&
                TrackingProxy(handoff) == proxyId && TrackingProxy(exit) == proxyId,
                "conversations are tracked to Andre's factory proxy");
            var proxy = proxies[proxyId];
            Require((string?)proxy?["npcId"] == "andrew_map01" && (string?)proxy["mapId"] == "map01" &&
                (int?)proxy["proxyNumId"] is > 0 && (int?)proxy["npcProxyType"] == 0 &&
                (string?)proxy["placement"]?["levelId"] == levelId &&
                (bool?)proxy["placement"]?["controlByLevelScript"] == false && (int?)proxy["placement"]?["createState"] == 0,
                "normal world NPC placement");
            var variants = (JArray)proxy!["dialogueVariants"]!;
            var registryPath = Path.Combine(config, "DialogIdTable.json");
            var registry = DialogIds(registryPath);
            var numbers = registry["dialogs"]!;
            var brief = Pairs(Data(registryPath)["dialogBriefInfo"], registryPath).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var sources = File.ReadLines(Path.Combine(storyDir, EndfieldStoryGraphs.IndexFile)).Where(line => !string.IsNullOrWhiteSpace(line))
                .Select(JObject.Parse).ToLookup(row => (string?)row["asset_name"], StringComparer.Ordinal);
            var sceneId = (int)level["m_idNum"]!;
            var handoffDialog = Dialog(handoffId, handoff, 6, RefiningHandoffTrigger);
            var callback = RefiningHandoffCallback(LoadValleyStoryScript(jsonDir, levelId, sceneId, RefiningHandoffScript), handoffId);
            var travel = LoadRefiningTravel(jsonDir, levelId, sceneId, exitQuestId, exitCondition, arrivalQuestId,
                (string)handoff["condition"]!["_dialogId"]!["constValue"]!);

            var result = new JObject
            {
                ["tutorial"] = new JObject
                {
                    ["missionId"] = missionId, ["sceneId"] = sceneId, ["proxyId"] = proxyId,
                    ["ore"] = new JObject
                    {
                        ["questId"] = oreId, ["conditionId"] = (string)oreCondition["uniqueId"]!,
                        ["itemId"] = oreItem, ["count"] = (int)oreCondition["_targetItemCount"]!["constValue"]!,
                    },
                    ["intro"] = Dialog(introId, intro, 2),
                    ["followUp"] = Dialog(followUpId, followUp, 4),
                    ["handoff"] = handoffDialog,
                    ["handoffPredecessor"] = handoffPredecessor,
                    ["handoffCallback"] = callback,
                    ["travel"] = travel,
                },
            };
            if (quests.ContainsKey(RefiningReturnQuest) || quests.ContainsKey(RefiningSubmitQuest) ||
                mainPath.Values<string>().Contains(RefiningReturnQuest, StringComparer.Ordinal))
                result["returnRoute"] = ReturnRoute();
            if (quests.ContainsKey(OrigocrustDialogueQuest) || quests.ContainsKey(OrigocrustSubmitQuest) ||
                mainPath.Values<string>().Contains(OrigocrustDialogueQuest, StringComparer.Ordinal))
                result["origocrustTurnIn"] = OrigocrustTurnIn();
            if (quests.ContainsKey(DirectorMessageQuest) || mainPath.Values<string>().Contains(DirectorMessageQuest, StringComparer.Ordinal))
                result["directorMessage"] = DirectorMessage();
            return result;

            JObject DirectorMessage()
            {
                var index = mainPath.Values<string>().TakeWhile(id => id != OrigocrustDialogueQuest).Count();
                Require(mainPath.Values<string>().Skip(index).Take(3).SequenceEqual(new[] { OrigocrustDialogueQuest, DirectorMessageQuest, "e1m3_q#34" }),
                    "Director Qin message in the main quest sequence");
                _ = Objective("e1m3_q#34", DirectorMessageQuest);
                var condition = Objective(DirectorMessageQuest, OrigocrustDialogueQuest)["condition"]!;
                Require(sceneId == 21 && (string?)condition["$type"] == ServerPlaceholder && (string?)condition["uniqueId"] == "b48f3d68" &&
                    (int?)condition["_comparer"]?["constValue"] == 0 && (int?)condition["_progressToCompare"]?["constValue"] == 1,
                    "Director Qin message objective");

                var graph = ReadDialogueGraph(storyDir, sources[DirectorMessageDialogue].Single());
                var finish = RefiningDialogueFinish(graph, DirectorMessageDialogue);
                Require((int?)numbers[DirectorMessageDialogue] == 107 && (int?)graph["derivedData"]?["_dialogType"] == 2 && finish == 0 &&
                    brief.TryGetValue(DirectorMessageDialogue, out var entry) && (int?)entry["dialogType"] == 2 &&
                    entry["npcProxyIds"] is (null or { Type: JTokenType.Null } or JArray { Count: 0 }), "Director Qin message's local dialogue");
                var remote = Data(Path.Combine(tableDir, "RemoteCommonTable.json"))[DirectorMessageRemote];
                Require(remote?["remoteCommSingleDataList"] is JArray { Count: > 0 } lines &&
                    lines[0]["actorList"] is JArray actors && actors.Values<string>().Contains("npc_1002_qinjc"), "Director Qin remote communication");
                var script = LoadValleyStoryScript(jsonDir, levelId, sceneId, DirectorMessageScript, out var scriptBrief);
                var validation = Data(Path.Combine(config, "LevelScriptTeleportValidationDataTable.json"))["teleportValidationDatas"];
                var route = DirectorMessageBindings(script, scriptBrief, validation, levelId);
                route["questId"] = DirectorMessageQuest;
                route["conditionId"] = (string)condition["uniqueId"]!;
                route["predecessor"] = OrigocrustDialogueQuest;
                route["sceneId"] = sceneId;
                route["dialogId"] = (int)numbers[DirectorMessageDialogue]!;
                route["finishId"] = finish;
                return route;
            }

            JObject OrigocrustTurnIn()
            {
                const string prerequisite = "e1m3_q#21";
                var index = mainPath.Values<string>().TakeWhile(id => id != prerequisite).Count();
                Require(mainPath.Values<string>().Skip(index).Take(2).SequenceEqual(new[] { prerequisite, OrigocrustDialogueQuest }),
                    "Origocrust return in the main quest sequence");
                var collected = Objective(prerequisite, MiningNextArrivalQuest)["condition"]!;
                var dialogue = Objective(OrigocrustDialogueQuest, prerequisite);
                var payment = Objective(OrigocrustSubmitQuest, prerequisite)["condition"]!;
                Require((string?)collected["$type"] == "Beyond.Gameplay.PlayerHasItemInItemBag, Gameplay.Beyond" &&
                    (string?)collected["uniqueId"] == "b35942f3" && (int?)collected["_compareOperator"]?["constValue"] == 3 &&
                    (string?)collected["_itemId"]?["constValue"] == OrigocrustItem && (int?)collected["_targetItemCount"]?["constValue"] == 30,
                    "Origocrust backpack prerequisite");
                Require(sceneId == 21 && (int?)proxy["proxyNumId"] == 776 && TrackingProxy(dialogue) == proxyId &&
                    (string?)dialogue["condition"]?["uniqueId"] == "6ea61fa8" &&
                    (string?)dialogue["condition"]?["_dialogId"]?["constValue"] == OrigocrustDialogue &&
                    (int?)dialogue["condition"]?["_finishId"]?["constValue"] == 0 && (int?)numbers[OrigocrustDialogue] == 98 &&
                    brief.TryGetValue(OrigocrustDialogue, out var entry) && (int?)entry["dialogType"] == 2 &&
                    entry["npcProxyIds"] is (null or { Type: JTokenType.Null } or JArray { Count: 0 }), "Origocrust NPC dialogue objective");
                Require((string?)payment["$type"] == ServerPlaceholder && (string?)payment["uniqueId"] == "a62c698f" &&
                    (int?)payment["_comparer"]?["constValue"] == 0 && (int?)payment["_progressToCompare"]?["constValue"] == 1,
                    "Origocrust payment objective");

                var options = registry["options"]!;
                return new JObject
                {
                    ["arrivalQuestId"] = prerequisite,
                    ["dialogue"] = Dialog(OrigocrustDialogueQuest, dialogue, 10, finishFromGraph: graph => OrigocrustDialogueFinish(graph, options)),
                    ["cancelFinishId"] = 1,
                    ["submission"] = new JObject
                    {
                        ["questId"] = OrigocrustSubmitQuest, ["conditionId"] = (string)payment["uniqueId"]!,
                        ["submitId"] = OrigocrustSubmitId, ["itemId"] = OrigocrustItem, ["count"] = OrigocrustSubmitCount(tableDir),
                    },
                    ["firstOptions"] = new JArray((int)options[OrigocrustFirstOption]!, (int)options[OrigocrustAlternateOption]!),
                    ["secondOption"] = (int)options[OrigocrustSecondOption]!,
                };
            }

            JObject ReturnRoute()
            {
                const string arrival = "e1m3_q#54";
                const string follow = "e1m3_q#18";
                var index = mainPath.Values<string>().TakeWhile(id => id != arrival).Count();
                Require(mainPath.Values<string>().Skip(index).Take(3).SequenceEqual(new[] { arrival, RefiningReturnQuest, follow }),
                    "return to Andre in the main quest sequence");
                _ = Objective(arrival, "e1m3_q#15");
                _ = Objective(follow, RefiningReturnQuest);
                var returns = Objective(RefiningReturnQuest, arrival);
                var payment = Objective(RefiningSubmitQuest, arrival)["condition"]!;
                Require(sceneId == 21 && (int?)proxy["proxyNumId"] == 776 && TrackingProxy(returns) == proxyId &&
                    (string?)returns["condition"]?["uniqueId"] == "c89edbfa" &&
                    (string?)returns["condition"]?["_dialogId"]?["constValue"] == RefiningReturnDialogue &&
                    (int?)returns["condition"]?["_finishId"]?["constValue"] == 0 &&
                    (int?)numbers[RefiningReturnDialogue] == 105 &&
                    brief.TryGetValue(RefiningReturnDialogue, out var returnBrief) && (int?)returnBrief["dialogType"] == 1 &&
                    returnBrief["npcProxyIds"] is JArray { Count: 1 } returnProxies && (string?)returnProxies[0] == proxyId,
                    "return dialogue objective and NPC ownership");
                Require((string?)payment["$type"] == ServerPlaceholder && (string?)payment["uniqueId"] == "63aad9fa" &&
                    (int?)payment["_comparer"]?["constValue"] == 0 && (int?)payment["_progressToCompare"]?["constValue"] == 1,
                    "Prototype Parts submission objective");

                var source = Objective(TrappedCrew.QuestId, TrappedCrew.Predecessor)["condition"]!;
                Require((string?)source["$type"] == ServerPlaceholder && (string?)source["uniqueId"] == TrappedCrew.ConditionId &&
                    (int?)source["_comparer"]?["constValue"] == 0 && (int?)source["_progressToCompare"]?["constValue"] == 1,
                    "Prototype Parts crew handoff objective");
                _ = BppcCrewTrigger(LoadValleyStoryScript(jsonDir, levelId, sceneId, TrappedCrew.ScriptId));
                var (sourceDialogId, sourceFinishId) = BppcCrewDialog(registryPath, storyDir);
                var sourceGraph = ReadDialogueGraph(storyDir, sources[TrappedCrew.Dialogue].Single());
                var (item, count) = RefiningReturnParts(tableDir, sourceGraph);
                return new JObject
                {
                    ["arrivalQuestId"] = arrival,
                    ["dialogue"] = Dialog(RefiningReturnQuest, returns, 8, finishFromGraph: RefiningReturnDialogueFinish),
                    ["cancelFinishId"] = RefiningReturnCancelFinish,
                    ["submission"] = new JObject
                    {
                        ["questId"] = RefiningSubmitQuest, ["conditionId"] = (string)payment["uniqueId"]!,
                        ["submitId"] = RefiningReturnSubmitId, ["itemId"] = item, ["count"] = count,
                    },
                    ["source"] = new JObject
                    {
                        ["questId"] = TrappedCrew.QuestId, ["dialogId"] = sourceDialogId,
                        ["finishId"] = sourceFinishId, ["summaryId"] = RefiningReturnSummary,
                    },
                };
            }

            JToken Objective(string id, params string[] predecessors)
            {
                var q = quests.GetValueOrDefault(id);
                if ((string?)q?["questId"] != id || (bool?)q["overrideLevelId"] != false ||
                    !string.IsNullOrEmpty((string?)q["rewardId"]) || (int?)q["objectiveConditionNum"] != 1 ||
                    q["prevQuestIdList"] is not JArray previous || !previous.Values<string>().SequenceEqual(predecessors) ||
                    q["objectiveList"] is not JArray { Count: 1 } objectives ||
                    objectives[0]["condition"] is not JObject condition || (string?)condition["uniqueId"] is not { Length: > 0 } ||
                    (int?)condition["scopeMask"] != 1 || (bool?)condition["useGraphScope"] != true ||
                    (bool?)condition["useCurrentScope"] != false)
                    throw new InvalidDataException($"Refining Unit {id} changed its objective or predecessors.");
                return objectives[0];
            }

            void EmptyBridge(string id, string predecessor)
            {
                var bridge = quests.GetValueOrDefault(id);
                Require((string?)bridge?["questId"] == id && (bool?)bridge["overrideLevelId"] == false &&
                    (string?)bridge["rewardId"] == "" && (int?)bridge["objectiveConditionNum"] == 0 &&
                    bridge["objectiveList"] is JArray { Count: 0 } &&
                    bridge["prevQuestIdList"] is JArray { Count: 1 } previous && (string?)previous[0] == predecessor,
                    $"zero-objective {id} bridge after {predecessor}");
            }

            static string TrackingProxy(JToken objective)
            {
                if (objective["trackingInfoList"] is not JArray { Count: 1 } tracking ||
                    (string?)tracking[0]["$type"] != "Beyond.Gameplay.NpcProxyTrackingInfo, Gameplay.Beyond" ||
                    (bool?)tracking[0]["useFilterCondition"] != false || (string?)tracking[0]["sceneId"] != levelId ||
                    (string?)tracking[0]["npcProxyId"] is not { Length: > 0 } id)
                    throw new InvalidDataException("The Refining Unit dialogue objective has no unfiltered Valley NPC tracking target.");
                return id;
            }

            JObject Dialog(string questId, JToken objective, int expectedSlot, string? requiredEvent = null, Func<JObject, int>? finishFromGraph = null)
            {
                var condition = objective["condition"]!;
                if ((string?)condition["$type"] != "Beyond.Gameplay.CheckTalkOptionFinish, Gameplay.Beyond" ||
                    (string?)condition["_dialogId"]?["constValue"] is not { Length: > 0 } name ||
                    (int?)condition["_finishId"]?["constValue"] is not int authoredFinish ||
                    (int?)numbers[name] is not int dialogId || dialogId <= 0)
                    throw new InvalidDataException($"Refining Unit {questId} changed its dialogue condition.");

                var slots = variants.Select((node, index) => (node, index)).Where(row => (string?)row.node["dialogId"] == name).ToArray();
                Require(slots.Length == 1 && slots[0].index + 1 == expectedSlot && (string?)slots[0].node["missionId"] == missionId &&
                    (bool?)slots[0].node["addDialogExOption"] == false, $"{name} authored NPC slot");
                var matches = sources[name].Take(2).ToArray();
                Require(matches.Length == 1, $"{name} story graph identity");
                var graph = ReadDialogueGraph(storyDir, matches[0]);
                Require(brief.TryGetValue(name, out var info) && (int?)info["dialogType"] is int dialogType &&
                    (int?)graph["derivedData"]?["_dialogType"] == dialogType, $"{name} dialog type");
                var finishId = finishFromGraph == null ? RefiningDialogueFinish(graph, name, requiredEvent) : finishFromGraph(graph);
                Require(authoredFinish == -1 || authoredFinish == finishId, $"{name} quest finish check");
                return new JObject
                {
                    ["questId"] = questId, ["conditionId"] = (string)condition["uniqueId"]!,
                    ["slot"] = expectedSlot, ["dialogId"] = dialogId, ["finishId"] = finishId,
                };
            }

            static void Require(bool condition, string detail)
            {
                if (!condition) throw new InvalidDataException($"Refining Unit tutorial changed its {detail}.");
            }
        }

        private static JToken LoadValleyStoryScript(string json, string level, int scene, ulong scriptId) =>
            LoadValleyStoryScript(json, level, scene, scriptId, out _);

        private static JToken LoadValleyStoryScript(string json, string level, int scene, ulong scriptId, out JToken brief)
        {
            var layer = Data(Path.Combine(json, "LevelData", level, level + "_lv_data_sub_e1m3.json"));
            var row = (layer["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(pair =>
                pair is JArray { Count: 2 } && (ulong?)pair[0] == scriptId)?[1];
            if ((string?)layer["sceneId"] != level || (int?)layer["levelIdNum"] != scene ||
                (ulong?)row?["scriptId"] != scriptId || (int?)row["levelScriptType"] != 1)
                throw new InvalidDataException($"Story script {scriptId} is not bound to the Valley mission layer.");
            brief = row;
            return Data(Path.Combine(json, "LevelScriptData", level, FormattableString.Invariant($"{scriptId}.json")));
        }

        internal static JObject RefiningHandoffCallback(JToken script, string questId)
        {
            const string prefix = "Beyond_Gameplay_Actions_";
            const string packetEvent = "#99b5a692";
            var map = script["actionMap"]?["dataMap"];
            var header = (map?["headerList"] as JArray)?.SingleOrDefault(row =>
                (string?)row["$type"] == prefix + "LevelEvent_OnCustomEvent" &&
                (string?)Const(row, "_eventKey") == RefiningHandoffTrigger);
            var guard = (map?["getterList"] as JArray)?.SingleOrDefault(row =>
                (int?)row["_ID"] == (int?)Indirection(header, "_validate"));
            var quest = (map?["getterList"] as JArray)?.SingleOrDefault(row =>
                (int?)row["_ID"] == (int?)Indirection(guard, "_valueA"));
            var send = (map?["actionList"] as JArray)?.SingleOrDefault(row => (int?)row["_ID"] == (int?)header?["_nextID"]);
            if ((ulong?)script["scriptId"] != RefiningHandoffScript || (int?)script["startType"] != 1 ||
                !Main(header, false) || (bool?)header?["_filterMode"] != false ||
                !Main(guard, false) || (string?)guard?["$type"] != prefix + "CompareQuestState" ||
                (int?)Const(guard, "_comparer") != 0 || (int?)Const(guard, "_valueB") != 2 ||
                !Main(quest, false) || (string?)quest?["$type"] != prefix + "GetQuestState" ||
                (string?)Const(quest, "_questId") != questId ||
                !Main(send, true) || (string?)send?["$type"] != prefix + "CallServer" ||
                (string?)send["_uid"] != packetEvent[1..] || (string?)Const(send, "_eventName") != packetEvent ||
                (bool?)send["_useCustomEvent"] != false || (bool?)send["_withEventArgs"] != false ||
                (bool?)send["_waitForCallback"] != true || (int?)send["_nextID"] != -1)
                throw new InvalidDataException("The Refining Unit handoff is not a guarded MAIN callback without arguments.");
            return new JObject { ["scriptId"] = RefiningHandoffScript, ["eventName"] = packetEvent };

            static JToken? Const(JToken? node, string field) =>
                (int?)node?[field]?["paramSource"] == 0 ? node[field]?["constValue"] : null;
            static JToken? Indirection(JToken? node, string field) =>
                (int?)node?[field]?["paramSource"] == -1 ? node[field]?["idRef"] : null;
            static bool Main(JToken? node, bool current) => (int?)node?["scopeMask"] == 1 &&
                (bool?)node["useCurrentScope"] == current && (bool?)node["useGraphScope"] == true;
        }

        internal static int RefiningDialogueFinish(JObject graph, string name, string? requiredEvent = null, string? requiredOption = null)
        {
            const string prefix = "Beyond.Gameplay.DialogTree";
            const string trunk = prefix + "TrunkNode";
            const string transitionType = "Beyond.Gameplay.DialogTransitionNode";
            const string optionType = prefix + "OptionNode";
            if (graph["nodes"] is not JArray { Count: > 0 } nodes ||
                (string?)nodes[0]["$type"] != (requiredOption == null ? trunk : transitionType) ||
                (string?)nodes[0]["$id"] is not { Length: > 0 } entry || graph["connections"] is not JArray connections)
                throw new InvalidDataException($"Refining dialogue {name} has no usable graph entry.");
            var byId = nodes.Where(node => (string?)node["$id"] != null)
                .ToDictionary(node => (string)node["$id"]!, StringComparer.Ordinal);
            var edges = connections.Select(connection =>
                (From: (string?)connection["_sourceNode"]?["$ref"], To: (string?)connection["_targetNode"]?["$ref"])).ToArray();
            if (edges.Any(edge => edge.From == null || edge.To == null || !byId.ContainsKey(edge.From) ||
                !byId.ContainsKey(edge.To) || edge.To == entry))
                throw new InvalidDataException($"Refining dialogue {name} has invalid graph connections.");
            var outgoing = edges.ToLookup(edge => edge.From, edge => edge.To!, StringComparer.Ordinal);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var matchingEvents = 0;
            var choiceVisited = false;
            // Only follow playable edges from the entry node. Detached finishes are absent from this conversation.
            while (visited.Add(entry))
            {
                var node = byId[entry];
                var type = (string?)node["$type"];
                var next = outgoing[entry].Where(id => !IsDecoration(id)).Take(2).ToArray();
                if (requiredEvent != null && type == transitionType && node["_transitionData"] is JObject transition)
                {
                    var direct = transition["actions"] as JArray ?? new JArray();
                    var groups = transition["_actionGroups"] as JArray ?? new JArray();
                    matchingEvents += direct.Concat(groups.OfType<JObject>().SelectMany(group => group["actions"] as JArray ?? new JArray())).Count(action =>
                        (string?)action["$type"] == "Beyond.Gameplay.DialogLevelEventActionData" &&
                        (string?)action["eventName"] == requiredEvent);
                }
                if (type == prefix + "FinishNode" && next.Length == 0 && node["finishNum"] == null &&
                    ((int?)node["dialogFinishType"] ?? 0) == 0 && ((int?)node["finishId"] ?? 0) is >= 0 and int finish &&
                    (requiredEvent == null || matchingEvents == 1) && (requiredOption == null || choiceVisited))
                    return finish;
                if (node["finishId"] != null || next.Length != 1)
                    break;
                if (type == optionType)
                {
                    if (requiredOption == null || choiceVisited || node["_normalOptions"] is not JArray { Count: 1 } options ||
                        (bool?)node["_canSkip"] == true || (bool?)node["_hasExOption"] == true ||
                        (string?)options[0]["_optionId"] != requiredOption || (int?)options[0]["logicId"] is not >= 0)
                        break;
                    choiceVisited = true;
                }
                else if (type is not (trunk or transitionType))
                    break;
                entry = next[0];
            }
            throw new InvalidDataException($"Refining dialogue {name} has no unique playable finish from the entry node.");

            bool IsDecoration(string id) => !outgoing[id].Any() && (string?)byId[id]["$type"] is
                prefix + "ExActorNode" or prefix + "ExSummaryNode" or prefix + "ExCameraNode";
        }
    }
}

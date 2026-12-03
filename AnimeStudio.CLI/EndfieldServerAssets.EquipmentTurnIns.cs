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
        internal static JObject EquipmentTurnInRoutes(string tableDir, string jsonDir, string storyDir)
        {
            var equipment = (JObject)Read(Path.Combine(tableDir, "EquipTable.json"));
            var submits = (JObject)Read(Path.Combine(tableDir, "SubmitItem.json"));
            var bills = new Dictionary<string, string[]>(StringComparer.Ordinal);
            foreach (var row in submits.Properties())
            {
                var terms = (JArray)row.Value["paramData"]!;
                var ids = terms.Select(term => term["paramList"]?[0]?["valueStringList"] as JArray).ToArray();
                if (!ids.Any(list => list != null && list.Values<string>().Any(id => id != null && equipment.ContainsKey(id)))) continue;
                if (terms.Count > 16 || terms.Where((term, i) => (int?)term["type"] != 1 || ids[i] is not { Count: 1 } ||
                    !equipment.ContainsKey((string)ids[i]![0]!) || term["paramList"]?[1]?["valueIntList"] is not JArray { Count: 1 } count || (int?)count[0] != 1).Any())
                    throw new InvalidDataException($"Equipment submission {row.Name} does not have one equipment instance per Common term.");
                bills.Add(row.Name, ids.Select(list => (string)list![0]!).ToArray());
            }
            var routes = new JObject();
            if (bills.Count == 0) return new JObject { ["routes"] = routes };

            var configDir = Path.Combine(jsonDir, "GameplayConfig");
            var registryPath = Path.Combine(configDir, "DialogIdTable.json");
            var registry = DialogIds(registryPath);
            var names = ((JObject)registry["dialogs"]!).Properties().ToDictionary(p => p.Value.ToString(), p => p.Name, StringComparer.Ordinal);
            var contracts = (JObject)DialogContracts(registryPath, storyDir)["dialogs"]!;
            var manifest = File.ReadLines(Path.Combine(storyDir, EndfieldStoryGraphs.IndexFile)).Where(line => !string.IsNullOrWhiteSpace(line))
                .Select(JObject.Parse).ToLookup(row => (string?)row["asset_name"], StringComparer.Ordinal);
            var proxies = (JObject)NpcProxyDefinitions(configDir)["proxies"]!;
            var matchedBills = new HashSet<string>(StringComparer.Ordinal);
            foreach (var dialog in contracts.Properties())
            foreach (var submit in (JArray)dialog.Value["submissions"]!)
            {
                var id = (string)submit["submitId"]!;
                if (!bills.TryGetValue(id, out var itemIds)) continue;
                var name = names[dialog.Name];
                var graph = ReadDialogueGraph(storyDir, manifest[name].Single());
                var (finish, option) = PaymentBranch(graph, (string)submit["nodeId"]!, (JObject)registry["options"]!, name);
                var submittedQuestId = (string)submit["questId"]!;
                if (submit["objectId"] is { Type: not JTokenType.Null })
                    throw new InvalidDataException($"Equipment submission {id} belongs to an interactive.");
                var (missionId, dialogueQuest, dialogueObjective, submittedObjective, proxyId, levelId) = PaymentQuests(
                    Path.Combine(jsonDir, "MissionRuntimeAsset"), name, finish, submittedQuestId);
                if (proxies[proxyId] is not JObject proxy || proxy["placement"] is not JObject placement ||
                    (string?)placement["levelId"] != levelId || (bool?)placement["controlByLevelScript"] != false ||
                    (int?)placement["createState"] != 0 || (int?)proxy["npcProxyType"] != 0)
                    throw new InvalidDataException($"Equipment submission {id} lacks an authored world NPC placement.");
                var slots = ((JArray)proxy["dialogueVariants"]!).Select((value, slot) => (value, slot)).Where(row => (string?)row.value["dialogId"] == name).ToArray();
                if (slots.Length != 1 || !matchedBills.Add(id) || routes.ContainsKey(dialog.Name))
                    throw new InvalidDataException($"Equipment submission {id} has an ambiguous NPC slot or dialogue.");
                routes.Add(dialog.Name, new JObject
                {
                    ["submitId"] = id, ["missionId"] = missionId, ["levelId"] = levelId,
                    ["dialogueQuestId"] = dialogueQuest, ["dialogueConditionId"] = dialogueObjective,
                    ["submitQuestId"] = submittedQuestId, ["submitConditionId"] = submittedObjective,
                    ["proxyId"] = proxyId, ["proxySlot"] = slots[0].slot + 1,
                    ["finishId"] = finish, ["optionId"] = option, ["itemIds"] = new JArray(itemIds),
                });
            }
            if (matchedBills.Count != bills.Count)
                throw new InvalidDataException("Equipment submissions without an owned dialogue: " + string.Join(", ", bills.Keys.Except(matchedBills)));
            return new JObject { ["routes"] = routes };
        }

        private static (int Finish, int Option) PaymentBranch(JObject graph, string submitNode, JObject numbers, string name)
        {
            const string prefix = "Beyond.Gameplay.DialogTree";
            var nodes = ((JArray)graph["nodes"]!).ToDictionary(n => (string)n["$id"]!, StringComparer.Ordinal);
            var connections = ((JArray)graph["connections"]!).Select(e =>
                (Source: (string)e["_sourceNode"]!["$ref"]!, Target: (string)e["_targetNode"]!["$ref"]!)).ToArray();
            var outgoing = connections.ToLookup(e => e.Source, e => e.Target, StringComparer.Ordinal);
            var inputs = connections.Where(e => e.Target == submitNode).ToArray();
            if (inputs.Length != 1 || nodes[inputs[0].Source] is not JObject choice ||
                (string?)choice["$type"] != prefix + "OptionNode" || choice["_normalOptions"] is not JArray options)
                throw new InvalidDataException($"Equipment payment in {name} is not reached from one authored option.");
            var targets = outgoing[inputs[0].Source].ToArray();
            if (targets.Length != options.Count)
                throw new InvalidDataException($"Equipment payment choice in {name} has nonstandard branches.");
            var index = Array.IndexOf(targets, submitNode);
            var option = (int?)numbers[(string)options[index]!["_optionId"]!] ?? throw new InvalidDataException($"Equipment payment option in {name} has no wire ID.");
            var results = outgoing[submitNode].ToArray();
            // SubmitItemCtrl.ClosePanel takes output zero on success and output one on cancel.
            if (results.Length != 2)
                throw new InvalidDataException($"Equipment payment in {name} has no distinct success and cancel outputs.");

            int Finish(string start)
            {
                var at = start;
                var seen = new HashSet<string>(StringComparer.Ordinal);
                while (seen.Add(at) && nodes.TryGetValue(at, out var node))
                {
                    if ((string?)node["$type"] == prefix + "FinishNode" && ((int?)node["dialogFinishType"] ?? 0) == 0)
                        return (int?)node["finishId"] ?? 0;
                    if ((string?)node["$type"] != prefix + "TrunkNode") break;
                    var main = outgoing[at].Where(id => (string?)nodes[id]["$type"] != prefix + "ExActorNode" &&
                        (string?)nodes[id]["$type"] != prefix + "ExSummaryNode").ToArray();
                    if (main.Length != 1) break;
                    at = main[0];
                }
                throw new InvalidDataException($"Equipment payment branch in {name} has no unambiguous finish.");
            }

            var success = Finish(results[0]);
            if (success == Finish(results[1]))
                throw new InvalidDataException($"Equipment payment success and cancel share a finish in {name}.");
            return (success, option);
        }

        private static (string Mission, string DialogueQuest, string DialogueCondition, string SubmitCondition, string Proxy, string Level) PaymentQuests(
            string missionDir, string dialog, int finish, string submitQuestId)
        {
            foreach (var file in MissionFiles(missionDir))
            {
                var mission = (JObject)Data(file);
                var quests = (JObject)mission["questDic"]!;
                if (quests[submitQuestId] is not JObject submitted) continue;
                var submittedObjective = SinglePaymentObjective(submitted);
                var condition = (JObject)submittedObjective["condition"]!;
                if ((string?)condition["$type"] != ServerPlaceholder || (int?)condition["_progressToCompare"]?["constValue"] != 1)
                    throw new InvalidDataException($"Equipment submission quest {submitQuestId} lacks a single server receipt objective.");
                var candidates = new List<(string Quest, string Condition, string Proxy, string Level)>();
                foreach (var quest in quests.Properties())
                foreach (var objective in quest.Value["objectiveList"] as JArray ?? new JArray())
                {
                    var c = objective["condition"];
                    if ((string?)c?["$type"] != "Beyond.Gameplay.CheckTalkOptionFinish, Gameplay.Beyond" ||
                        (string?)c?["_dialogId"]?["constValue"] != dialog || (int?)c?["_finishId"]?["constValue"] != finish ||
                        !JToken.DeepEquals(quest.Value["prevQuestIdList"], submitted["prevQuestIdList"])) continue;
                    _ = SinglePaymentObjective(quest.Value);
                    var target = ((JArray?)objective["trackingInfoList"] ?? new JArray()).Single(row =>
                        (string?)row["$type"] == "Beyond.Gameplay.NpcProxyTrackingInfo, Gameplay.Beyond" && (bool?)row["useFilterCondition"] == false);
                    candidates.Add((quest.Name, (string)c!["uniqueId"]!, (string)target["npcProxyId"]!, (string)target["sceneId"]!));
                }
                var owner = candidates.Single();
                return ((string)mission["missionId"]!, owner.Quest, owner.Condition, (string)condition["uniqueId"]!, owner.Proxy, owner.Level);
            }
            throw new InvalidDataException($"Equipment hand-in quest {submitQuestId} is missing from MissionRuntimeAsset.");
        }

        private static JToken SinglePaymentObjective(JToken quest)
        {
            if (quest["objectiveList"] is not JArray { Count: 1 } objectives || (int?)quest["objectiveConditionNum"] != 1 ||
                !string.IsNullOrEmpty((string?)quest["rewardId"]))
                throw new InvalidDataException($"Equipment hand-in quest {(string?)quest["questId"]} needs a single objective and no direct reward.");
            return objectives[0];
        }
    }
}

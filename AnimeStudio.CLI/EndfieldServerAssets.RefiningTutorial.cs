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
        internal static JObject RefiningTutorial(string jsonDir, string storyDir)
        {
            const string missionId = "e1m3";
            const string levelId = "map01_lv001";
            const string introId = "e1m3_q#3";
            const string oreId = "e1m3_q#4";
            const string followUpId = "e1m3_q#5";
            const string oreItem = "item_originium_ore";
            var missionPath = Path.Combine(jsonDir, "MissionRuntimeAsset", missionId + ".json");
            if (!File.Exists(missionPath)) return new JObject { ["tutorial"] = JValue.CreateNull() };

            var mission = Data(missionPath);
            Require((string?)mission["missionId"] == missionId && (string?)mission["levelId"] == levelId,
                "Valley story mission identity");
            var mainPath = (JArray)mission["mainPathQuests"]!;
            Require(mainPath.Values<string>().Take(5).SequenceEqual(new[] { "e1m3_q#40", "e1m3_q#51", introId, followUpId, "e1m3_q#6" }),
                "Refining Unit main quest sequence");
            var quests = Pairs(mission["questDic"], missionPath).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var intro = Objective(introId, "e1m3_q#51");
            _ = Objective("e1m3_q#2", introId);
            var ore = Objective(oreId, "e1m3_q#2");
            var followUp = Objective(followUpId, oreId, introId);
            _ = Objective("e1m3_q#6", followUpId);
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
            Require(proxyId == "andrew_map01_e1m3Factory" && TrackingProxy(followUp) == proxyId,
                "both conversations are tracked to Andre's factory proxy");
            var proxy = proxies[proxyId];
            Require((string?)proxy?["npcId"] == "andrew_map01" && (string?)proxy["mapId"] == "map01" &&
                (int?)proxy["proxyNumId"] is > 0 && (int?)proxy["npcProxyType"] == 0 &&
                (string?)proxy["placement"]?["levelId"] == levelId &&
                (bool?)proxy["placement"]?["controlByLevelScript"] == false && (int?)proxy["placement"]?["createState"] == 0,
                "normal world NPC placement");
            var variants = (JArray)proxy!["dialogueVariants"]!;
            var registryPath = Path.Combine(config, "DialogIdTable.json");
            var numbers = DialogIds(registryPath)["dialogs"]!;
            var brief = Pairs(Data(registryPath)["dialogBriefInfo"], registryPath).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var sources = File.ReadLines(Path.Combine(storyDir, EndfieldStoryGraphs.IndexFile)).Where(line => !string.IsNullOrWhiteSpace(line))
                .Select(JObject.Parse).ToLookup(row => (string?)row["asset_name"], StringComparer.Ordinal);

            return new JObject
            {
                ["tutorial"] = new JObject
                {
                    ["missionId"] = missionId, ["sceneId"] = (int)level["m_idNum"]!, ["proxyId"] = proxyId,
                    ["ore"] = new JObject
                    {
                        ["questId"] = oreId, ["conditionId"] = (string)oreCondition["uniqueId"]!,
                        ["itemId"] = oreItem, ["count"] = (int)oreCondition["_targetItemCount"]!["constValue"]!,
                    },
                    ["intro"] = Dialog(introId, intro, 2),
                    ["followUp"] = Dialog(followUpId, followUp, 4),
                },
            };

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

            static string TrackingProxy(JToken objective)
            {
                if (objective["trackingInfoList"] is not JArray { Count: 1 } tracking ||
                    (string?)tracking[0]["$type"] != "Beyond.Gameplay.NpcProxyTrackingInfo, Gameplay.Beyond" ||
                    (bool?)tracking[0]["useFilterCondition"] != false || (string?)tracking[0]["sceneId"] != levelId ||
                    (string?)tracking[0]["npcProxyId"] is not { Length: > 0 } id)
                    throw new InvalidDataException("The Refining Unit dialogue objective has no unfiltered Valley NPC tracking target.");
                return id;
            }

            JObject Dialog(string questId, JToken objective, int expectedSlot)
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
                var finishId = RefiningDialogueFinish(graph, name);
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

        internal static int RefiningDialogueFinish(JObject graph, string name)
        {
            const string prefix = "Beyond.Gameplay.DialogTree";
            const string trunk = prefix + "TrunkNode";
            if (graph["nodes"] is not JArray { Count: > 0 } nodes || (string?)nodes[0]["$type"] != trunk ||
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
            // Only follow playable edges from the entry node. Detached finishes are absent from this conversation.
            while (visited.Add(entry))
            {
                var node = byId[entry];
                var type = (string?)node["$type"];
                var next = outgoing[entry].Where(id => !IsDecoration(id)).Take(2).ToArray();
                if (type == prefix + "FinishNode" && next.Length == 0 && node["finishNum"] == null &&
                    ((int?)node["dialogFinishType"] ?? 0) == 0 && ((int?)node["finishId"] ?? 0) is >= 0 and int finish)
                    return finish;
                if (type is not (trunk or "Beyond.Gameplay.DialogTransitionNode") || node["finishId"] != null || next.Length != 1)
                    break;
                entry = next[0];
            }
            throw new InvalidDataException($"Refining dialogue {name} has no unique playable finish from the entry node.");

            bool IsDecoration(string id) => !outgoing[id].Any() && (string?)byId[id]["$type"] is
                prefix + "ExActorNode" or prefix + "ExSummaryNode" or prefix + "ExCameraNode";
        }
    }
}

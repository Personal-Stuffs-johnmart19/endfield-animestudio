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
        private const string SettlementGuideQuest = "e1m6_q#9d5";
        private const string SettlementGuideCondition = "53cd64ee";
        private const string ValleySupplyGuide = "guide_group_settlement_supply";
        private const string ValleyLeaderGuide = "guide_group_settlement_leader";
        private const string ValleySettlementId = "stm_tundra_1";
        private const string GuideTradeItem = "item_crystal_shell";

        private static JObject ExportValleySettlement(string tables, string guideAssets, IReadOnlyDictionary<string, JToken> quests)
        {
            const string chapter = "domain_1";
            var quest = quests.GetValueOrDefault(SettlementGuideQuest);
            var objective = Only(quest?["objectiveList"])?["condition"];
            if (!BridgeChainQuest(quest, SettlementGuideQuest, DefenseCombatQuest, 1) ||
                !MainCondition(objective, SettlementGuideCondition, "Beyond.Gameplay.CheckGuideGroupComplete, Gameplay.Beyond") ||
                (string?)objective?["_guideGroupId"]?["constValue"] != ValleyLeaderGuide ||
                (int?)objective["_completeType"]?["constValue"] != 0)
                throw new InvalidDataException("The Valley settlement quest no longer requires the authored leader guide.");

            if (!Directory.Exists(guideAssets))
                throw new DirectoryNotFoundException("ValleySubPac needs the converted settlement guides. Select their folder with --guide-assets.");
            var variants = new HashSet<string>(StringComparer.Ordinal);
            foreach (var path in Directory.EnumerateFiles(guideAssets, "guide_group_settlement_*.json", SearchOption.AllDirectories))
            {
                var filename = Path.GetFileName(path);
                if (!filename.StartsWith(ValleySupplyGuide, StringComparison.Ordinal) &&
                    !filename.StartsWith(ValleyLeaderGuide, StringComparison.Ordinal)) continue;
                var guide = Read(path);
                var name = (string?)guide["m_Name"];
                if (name is not (ValleySupplyGuide or ValleySupplyGuide + "_ct" or ValleySupplyGuide + "_mb" or ValleyLeaderGuide))
                    continue;
                if (!variants.Add(name) || !SettlementGuideGraph(guide, name == ValleyLeaderGuide))
                    throw new InvalidDataException($"The converted settlement guide {name} changed.");
            }
            if (variants.Count != 4)
                throw new InvalidDataException("The three supply guide versions and the leader guide are required.");

            var registry = Read(Path.Combine(tables, "SettlementBasicDataTable.json"));
            var town = registry[ValleySettlementId];
            var map = Read(Path.Combine(tables, "SettlementLevelPOIMapTable.json"));
            var domain = Read(Path.Combine(tables, "DomainDataTable.json"))[chapter];
            var constants = Read(Path.Combine(tables, "SettlementConst.json"));
            if ((string?)town?["settlementId"] != ValleySettlementId || (string?)town["domainId"] != chapter ||
                (string?)town["domainLevelId"] != ValleyPassDestination || (string?)map[ValleyPassDestination]?["settlementId"] != ValleySettlementId ||
                (string?)domain?["domainId"] != chapter || (string?)domain["domainGoldItemId"] != "item_domain_tundra_coupon" ||
                (string?)constants["tickSyncClientVarKey"] != "if_settlement_tick_sync" ||
                (int?)constants["produceMoneyDurationPerLoop"] is not > 0 || (long?)constants["stmMaxExp"] is not > 0 ||
                town["settlementLevelMap"] is not JObject levels || levels.Count != 4)
                throw new InvalidDataException("The first Valley settlement, domain coupon, or fund rules changed.");

            var tiers = new JArray();
            for (var tier = 1; tier <= levels.Count; ++tier)
            {
                var authored = levels[tier.ToString(System.Globalization.CultureInfo.InvariantCulture)];
                if ((bool?)authored?["isFinalMaxLevel"] != (tier == levels.Count) ||
                    (long?)authored["moneyMax"] is not > 0 || (long?)authored["moneyPeriod"] is not > 0 ||
                    (long?)authored["levelUpExp"] is not >= 0 || (string?)authored["upgradeMissionId"] is not string upgrade ||
                    (upgrade.Length == 0) != (tier == levels.Count) ||
                    authored["settlementTradeItemMap"] is not JObject offers)
                    throw new InvalidDataException($"The Valley settlement level {tier} is incomplete.");

                var trade = new JObject();
                foreach (var offer in offers.Properties())
                {
                    var row = offer.Value;
                    if (!string.IsNullOrEmpty((string?)row["activityId"]) || !string.IsNullOrEmpty((string?)row["timeId"])) continue;
                    if ((string?)row["itemId"] != offer.Name || (long?)row["rewardMoneyCount"] is not > 0 || (long?)row["stmExp"] is not >= 0)
                        throw new InvalidDataException($"The Valley settlement trade {offer.Name} is invalid.");
                    trade.Add(offer.Name, new JObject { ["money"] = (long)row["rewardMoneyCount"]!, ["exp"] = (long)row["stmExp"]! });
                }
                if ((long?)trade[GuideTradeItem]?["money"] != 1 || (long?)trade[GuideTradeItem]?["exp"] != 1)
                    throw new InvalidDataException("The Crystal Shell guide trade payout changed.");
                tiers.Add(new JObject
                {
                    ["moneyMax"] = (long)authored["moneyMax"]!, ["moneyPeriod"] = (long)authored["moneyPeriod"]!,
                    ["expCap"] = tier == levels.Count ? (long)constants["stmMaxExp"]! : (long)authored["levelUpExp"]!,
                    ["upgradeMission"] = upgrade, ["trade"] = trade,
                });
            }

            return new JObject
            {
                ["id"] = ValleySettlementId, ["chapter"] = chapter, ["walletItem"] = "item_domain_tundra_coupon",
                ["loopSeconds"] = (int)constants["produceMoneyDurationPerLoop"]!, ["tickVar"] = (string)constants["tickSyncClientVarKey"]!,
                ["questId"] = SettlementGuideQuest, ["conditionId"] = SettlementGuideCondition,
                ["predecessor"] = DefenseCombatQuest, ["supplyGuide"] = ValleySupplyGuide, ["leaderGuide"] = ValleyLeaderGuide,
                ["branchItem"] = GuideTradeItem, ["branchCount"] = 1, ["tiers"] = tiers,
            };
        }

        private static bool SettlementGuideGraph(JToken guide, bool leader)
        {
            const string game = "Beyond.Gameplay";
            var group = guide["groupInfo"];
            if ((bool?)guide["$animestudio"]?["managedReferencesRegistryFullyDecoded"] != true ||
                (int?)guide["guideScope"] != 1 || (int?)group?["clientOnly"] != 0 || (int?)group["type"] != 1 ||
                (long?)group["closeCondition"]?["rid"] != -2 || (long?)group["autoCloseCondition"]?["rid"] != -2 ||
                guide["stepInfos"]?["_valueData"] is not JArray steps || steps.Any(s => (int?)s["isKeyStep"] != 0) ||
                guide["references"]?["RefIds"] is not JArray references)
                return false;
            JToken? Ref(JToken? pointer) => references.SingleOrDefault(row => (long?)row["rid"] == (long?)pointer?["rid"]);
            var start = Ref(group["startCondition"]);
            if (leader)
            {
                if ((string?)group["id"] != ValleyLeaderGuide || steps is not JArray { Count: 1 } ||
                    (int?)group["startStepNodeId"] != 3 || (int?)steps[0]["id"] != 3 || (int?)steps[0]["nextStepId"] != -1 ||
                    (string?)Only(steps[0]["uiHighlightInfos"])?["path"] != "MainHudPanel/ExtraBg" ||
                    !MainGuideRule(start, "CombineCondition", game) || (string?)start?["data"]?["conditionEvalString"] != "{0} and {1}" ||
                    start["data"]?["subConditions"] is not JArray { Count: 2 } gates) return false;
                var supply = Ref(gates[1]);
                return MainGuideRule(Ref(gates[0]), "OnEnterMainHud", game + ".Conditions") &&
                    MainGuideRule(supply, "CheckGuideGroupComplete", game) &&
                    (string?)Constant(supply, "_guideGroupId") == ValleySupplyGuide && (int?)Constant(supply, "_completeType") == 0;
            }
            if ((string?)group["id"] != ValleySupplyGuide || !MainGuideRule(start, "InMainHud", game) ||
                Only(guide["branchInfos"]?["_valueData"]) is not JObject branch || (int?)branch["id"] != 9 ||
                (int?)branch["nextStepIfTrueId"] != 10 || (int?)branch["nextStepIfFalseId"] != 15)
                return false;
            var stock = Ref(branch["branchCondition"]);
            return MainGuideRule(stock, "DepotHasItem", game) && (string?)Constant(stock, "_itemId") == GuideTradeItem &&
                (int?)Constant(stock, "_compareOperator") == 3 && (int?)Constant(stock, "_targetItemCount") == 1 &&
                steps.Any(s => (int?)s["id"] == 10 && (int?)s["nextStepId"] == 11) &&
                steps.Any(s => (int?)s["id"] == 15 && (int?)s["nextStepId"] == 16);
        }
    }
}

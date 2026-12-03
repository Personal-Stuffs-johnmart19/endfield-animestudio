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
        private const string EquipmentEnhancementGuide = "guide_group_equip_enhance";
        private const string TeamGuide = "guide_group_team";

        internal static JObject QuestGuideRoutes(string missions, string guideAssets)
        {
            var routes = new JObject();
            AddRoute(routes, missions, guideAssets, "f1m20", "f1m20_q#3", EquipmentEnhancementGuide, teamGuide: false);
            AddRoute(routes, missions, guideAssets, "e1m1", "e1m1_q#42", TeamGuide, teamGuide: true);
            return new JObject { ["routes"] = routes };
        }

        private static void AddRoute(JObject routes, string missions, string guideAssets, string missionId, string questId,
            string groupId, bool teamGuide)
        {
            var missionFile = Path.Combine(missions, missionId + ".json");
            if (!File.Exists(missionFile))
                return;

            var mission = Data(missionFile);
            var quest = mission["questDic"]?[questId];
            var predecessors = quest?["prevQuestIdList"] as JArray;
            if (quest?["objectiveList"] is not JArray { Count: 1 } objectives ||
                (int?)quest["objectiveConditionNum"] != 1 || (string?)quest["rewardId"] != "" ||
                predecessors is not { Count: 1 } || mission["questDic"]?[(string)predecessors[0]!] == null)
                throw new InvalidDataException($"{groupId} needs one authored predecessor and one unrewarded objective.");
            var condition = objectives[0]["condition"];
            if ((string?)condition?["$type"] != "Beyond.Gameplay.CheckGuideGroupComplete, Gameplay.Beyond" ||
                (string?)condition?["_guideGroupId"]?["constValue"] != groupId ||
                (int?)condition?["_completeType"]?["constValue"] != 0 ||
                (string?)condition?["uniqueId"] is not { Length: > 0 } conditionId ||
                (string?)mission["missionId"] != missionId || (string?)mission["levelId"] is not { Length: > 0 } levelId ||
                (bool?)quest["overrideLevelId"] == true)
                throw new InvalidDataException($"{groupId} no longer matches its quest completion contract.");

            if (!Directory.Exists(guideAssets))
                throw new DirectoryNotFoundException($"QuestGuideRoutes needs the converted guide assets in {guideAssets}. Use --guide-assets to select that folder.");
            var variants = new HashSet<string>(StringComparer.Ordinal);
            string? closeCharacter = null;
            foreach (var file in Directory.EnumerateFiles(guideAssets, groupId + "*.json", SearchOption.AllDirectories))
            {
                var asset = Read(file);
                var name = (string?)asset["m_Name"];
                if (name == null || (name != groupId && name != groupId + "_ct" && name != groupId + "_mb"))
                    continue;
                var group = asset["groupInfo"];
                if (!variants.Add(name) || (string?)group?["id"] != groupId ||
                    (int?)asset["guideScope"] != 1 || (int?)group?["clientOnly"] != 0 || (int?)group?["type"] != 1 ||
                    (int?)group?["autoAcceptWhenComplete"] != 0 ||
                    (long?)group?["autoCloseCondition"]?["rid"] != -2 ||
                    asset["stepInfos"]?["_valueData"] is not JArray { Count: > 0 } steps ||
                    steps.Any(step => (int?)step["isKeyStep"] is not (0 or 1)) ||
                    steps.Count(step => (int?)step["isKeyStep"] == 1) != (teamGuide ? 1 : 0))
                    throw new InvalidDataException($"Guide asset {file} no longer has the supported server-owned completion path.");
                var startId = (int?)group!["startStepNodeId"];
                var start = steps.SingleOrDefault(step => (int?)step["id"] == startId);
                var startRid = (long?)group["startCondition"]?["rid"];
                var references = asset["references"]?["RefIds"] as JArray;
                var rule = references?.SingleOrDefault(row => (long?)row["rid"] == startRid);
                var closeRid = (long?)group["closeCondition"]?["rid"];
                if (teamGuide)
                {
                    var close = references?.SingleOrDefault(row => (long?)row["rid"] == closeRid);
                    var character = close?["data"]?["_charId"];
                    if (start == null || !RuleIs(rule, "InMainHud", "Beyond.Gameplay") ||
                        !RuleIs(close, "CheckCharInMainTeam", "Beyond.Gameplay") ||
                        (int?)character?["paramSource"] != 0 ||
                        (string?)character?["constValue"] is not { Length: > 0 } characterId ||
                        (closeCharacter != null && closeCharacter != characterId) ||
                        asset["branchInfos"]?["_valueData"] is not JArray { Count: 0 } ||
                        !HasLinearKeyStep(steps, start))
                        throw new InvalidDataException($"Guide asset {file} no longer provides the supported Team key step and close rule.");
                    closeCharacter = characterId;
                }
                else if (closeRid != -2 || (string?)start?["waitPanelOpenName"] != "EquipTech" ||
                         !RuleIs(rule, "OnUIPanelOpen", "Beyond.Gameplay.Conditions") ||
                         (int?)rule?["data"]?["_panelId"]?["paramSource"] != 0 ||
                         (string?)rule?["data"]?["_panelId"]?["constValue"] != "EquipTech")
                {
                    throw new InvalidDataException($"Guide asset {file} no longer starts in the Equipment Technology panel.");
                }
            }
            if (!variants.Contains(groupId) || !variants.Contains(groupId + "_ct") || (teamGuide && !variants.Contains(groupId + "_mb")))
                throw new InvalidDataException($"The configured device variants of {groupId} are needed in {guideAssets}.");

            routes.Add(groupId, new JObject
            {
                ["missionId"] = missionId,
                ["questId"] = questId,
                ["conditionId"] = conditionId,
                ["levelId"] = levelId,
                ["predecessor"] = (string)predecessors[0]!,
                // The Lua phase and GameSystemConfigTable name the systems behind these panels.
                ["requiredSystems"] = teamGuide ? new JArray(5) : new JArray(67, 253),
                ["keyStep"] = teamGuide,
                ["closeCharacter"] = closeCharacter,
            });
        }

        private static bool RuleIs(JToken? rule, string name, string nameSpace) =>
            (string?)rule?["type"]?["class"] == name && (string?)rule?["type"]?["ns"] == nameSpace &&
            (string?)rule?["type"]?["asm"] == "Gameplay.Beyond" && (bool?)rule?["data"]?["exactTypeTreeDecoded"] == true;

        private static bool HasLinearKeyStep(JArray steps, JToken start)
        {
            var indexed = steps.ToDictionary(step => (int)step["id"]!);
            var seen = new HashSet<int>();
            var step = start;
            var sawKey = false;
            while (seen.Add((int)step["id"]!))
            {
                sawKey |= (int?)step["isKeyStep"] == 1;
                if ((int?)step["nextStepId"] == -1)
                    return sawKey;
                if ((int?)step["nextStepId"] is not int next || !indexed.TryGetValue(next, out step))
                    return false;
            }
            return false;
        }
    }
}

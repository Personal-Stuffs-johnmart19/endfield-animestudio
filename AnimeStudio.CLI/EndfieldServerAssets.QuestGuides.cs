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
        private const string ValleyMapGuide = "guide_group_map";
        private const string ValleyHubMarker = "fac_mark_domain_1_hub";

        internal static JObject QuestGuideRoutes(string missions, string guideAssets)
        {
            var routes = new JObject();
            AddRoute(routes, missions, guideAssets, "f1m20", "f1m20_q#3", EquipmentEnhancementGuide);
            AddRoute(routes, missions, guideAssets, "e1m1", "e1m1_q#42", TeamGuide);
            AddRoute(routes, missions, guideAssets, "e1m2", "e1m2_q#24", ValleyMapGuide);
            return new JObject { ["routes"] = routes };
        }

        private static void AddRoute(JObject routes, string missions, string guideAssets, string missionId, string questId,
            string groupId)
        {
            var keyedGuide = groupId is TeamGuide or ValleyMapGuide;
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
            if (groupId == ValleyMapGuide && ((string?)predecessors[0] != "e1m2_q#15" || levelId != "map01_lv001" ||
                mission["mainPathQuests"] is not JArray { Count: > 0 } path || (string?)path.Last != questId))
                throw new InvalidDataException($"{groupId} is no longer the final Valley reboot quest after e1m2_q#15.");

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
                    steps.Count(step => (int?)step["isKeyStep"] == 1) != (keyedGuide ? 1 : 0))
                    throw new InvalidDataException($"Guide asset {file} no longer has the supported server-owned completion path.");
                var startId = (int?)group!["startStepNodeId"];
                var start = steps.SingleOrDefault(step => (int?)step["id"] == startId);
                var startRid = (long?)group["startCondition"]?["rid"];
                var references = asset["references"]?["RefIds"] as JArray;
                var rule = references?.SingleOrDefault(row => (long?)row["rid"] == startRid);
                var closeRid = (long?)group["closeCondition"]?["rid"];
                if (groupId == TeamGuide)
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
                else if (groupId == ValleyMapGuide)
                {
                    var close = references?.SingleOrDefault(row => (long?)row["rid"] == closeRid);
                    if (!RuleIs(rule, "InMainHud", "Beyond.Gameplay") ||
                        !RuleIs(close, "CheckMissionState", "Beyond.Gameplay") ||
                        (string?)Constant(close, "_missionId") != missionId ||
                        (int?)Constant(close, "_comparer") != 0 ||
                        (int?)Constant(close, "_targetMissionState") != 3 ||
                        references == null || !HasValleyMapPath(asset, steps, references, startId, levelId))
                        throw new InvalidDataException($"Guide asset {file} no longer follows the authored Valley Map path and close rule.");
                }
                else if (closeRid != -2 || (string?)start?["waitPanelOpenName"] != "EquipTech" ||
                         !RuleIs(rule, "OnUIPanelOpen", "Beyond.Gameplay.Conditions") ||
                         (int?)rule?["data"]?["_panelId"]?["paramSource"] != 0 ||
                         (string?)rule?["data"]?["_panelId"]?["constValue"] != "EquipTech")
                {
                    throw new InvalidDataException($"Guide asset {file} no longer starts in the Equipment Technology panel.");
                }
            }
            if (!variants.Contains(groupId) || !variants.Contains(groupId + "_ct") || (keyedGuide && !variants.Contains(groupId + "_mb")))
                throw new InvalidDataException($"The configured device variants of {groupId} are needed in {guideAssets}.");

            routes.Add(groupId, new JObject
            {
                ["missionId"] = missionId,
                ["questId"] = questId,
                ["conditionId"] = conditionId,
                ["levelId"] = levelId,
                ["predecessor"] = (string)predecessors[0]!,
                // PhaseConfig.lua and UnlockSystemType identify the UI gates. Map and RegionMap use the same gate.
                ["requiredSystems"] = groupId switch
                {
                    TeamGuide => new JArray(5),
                    ValleyMapGuide => new JArray(0, 2),
                    _ => new JArray(67, 253),
                },
                ["keyStep"] = keyedGuide,
                ["closeCharacter"] = closeCharacter,
            });
        }

        private static bool RuleIs(JToken? rule, string name, string nameSpace) =>
            (string?)rule?["type"]?["class"] == name && (string?)rule?["type"]?["ns"] == nameSpace &&
            (string?)rule?["type"]?["asm"] == "Gameplay.Beyond" && (bool?)rule?["data"]?["exactTypeTreeDecoded"] == true;

        private static JToken? Constant(JToken? rule, string field)
        {
            var param = rule?["data"]?[field];
            return (int?)param?["paramSource"] == 0 ? param?["constValue"] : null;
        }

        private static bool HasValleyMapPath(JToken asset, JArray steps, JArray references, int? start, string level)
        {
            if (start != 2 || !Step(2, 3) || !Step(3, 4, "Watch") || !Step(4, 5) || !Step(5, 6) ||
                !Step(6, 7) || !Step(7, 8, "RegionMap3D") || !Step(8, 9, "Map", key: true) ||
                asset["stepInfos"]?["_keyData"] is not JArray keys || !keys.Values<int>().SequenceEqual(steps.Select(step => (int)step["id"]!)) ||
                asset["branchInfos"]?["_valueData"] is not JArray { Count: 1 } branches ||
                asset["branchInfos"]?["_keyData"] is not JArray { Count: 1 } branchKeys || (int?)branchKeys[0] != 9)
                return false;
            var branch = branches[0];
            var branchRule = Reference(branch["branchCondition"]);
            if ((int?)branch["id"] != 9 || (int?)branch["nextStepIfTrueId"] != 10 || (int?)branch["nextStepIfFalseId"] != 14 ||
                !RuleIs(branchRule, "CheckMapMissionTrackingState", "Beyond.Gameplay.Conditions") ||
                (string?)Constant(branchRule, "_targetLevelId") != level ||
                asset["dataMap"]?["actionList"] is not JArray actions)
                return false;

            return Step(10, 11) && Step(11, 12) && Marker(11, 13, actions) && HubButton(12) &&
                   Step(14, 15) && Marker(14, 16, actions) && HubButton(15);

            JToken? FindStep(int id) => steps.SingleOrDefault(step => (int?)step["id"] == id);
            JToken? Reference(JToken? handle) => references.SingleOrDefault(row => (long?)row["rid"] == (long?)handle?["rid"]);
            bool Step(int id, int next, string? panel = null, bool key = false)
            {
                var step = FindStep(id);
                return (int?)step?["nextStepId"] == next && (int?)step?["isKeyStep"] == (key ? 1 : 0) &&
                       (panel == null || (string?)step?["waitPanelOpenName"] == panel);
            }

            bool Marker(int step, int action, JArray handles)
            {
                if ((int?)FindStep(step)?["startActionId"] != action)
                    return false;
                var rule = handles.Select(Reference).SingleOrDefault(row => (int?)row?["data"]?["_ID"] == action);
                return RuleIs(rule, "SelectMapMark", "Beyond.Gameplay.Actions") &&
                       (string?)Constant(rule, "_markInstId") == ValleyHubMarker && (int?)rule?["data"]?["_nextID"] == -1;
            }

            bool HubButton(int step) => Step(step, -1) &&
                FindStep(step)?["uiHighlightInfos"] is JArray highlights &&
                highlights.Any(highlight => (string?)highlight["path"] ==
                    "MapMarkDetailHubPanel/MapMarkDetailCommon/RightNode/Layout/BtnGroup/BigBtn");
        }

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

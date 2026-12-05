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
        private const string SubPacLoaderGuide = "guide_group_loader_e1m6";
        private const string SubPacLoaderQuest = "e1m6_q#5d1";
        private const string TeamGuide = "guide_group_team";
        private const string ValleyMapGuide = "guide_group_map";
        private const string RefiningGuide = "guide_group_open_furnance";
        private const string CharacterLevelGuide = "guide_group_char_levelup";
        private const string ValleyHubMarker = "fac_mark_domain_1_hub";
        private const string BridgeAdventureGuide = "guide_group_adventure_book";
        private const string BridgeAdventureQuest = "e1m4_q#18";
        private const string ValleyRegionGuide = "guide_group_fac_region_levelup";
        private const string ValleyRegionGuideQuest = "f1m26_q#3";

        private const string ValleySoilCraftGuide = "guide_group_farm_formulaUnlock";
        private const string ValleySoilCraftQuest = "f1m10_q#6";
        private const string ValleyPlotGuide = "guide_group_farm_intro";
        private const string ValleyMissingPlotKitGuide = "guide_group_farm_intro_1";
        private const string ValleyPlotGuideQuest = "f1m10_q#9";
        private const string ValleyPlotKit = "item_port_soil_sp_2";
        private const string WulingSoilGuide = "guide_group_soil_liquid_plant";
        private const string WulingSoilGuideQuest = "f1m10d1_q#9";

        internal static JObject QuestGuideRoutes(string missions, string guideAssets)
        {
            var routes = new JObject();
            AddRoute(routes, missions, guideAssets, "f1m20", "f1m20_q#3", EquipmentEnhancementGuide);
            AddRoute(routes, missions, guideAssets, "e1m1", "e1m1_q#42", TeamGuide);
            AddRoute(routes, missions, guideAssets, "e1m2", "e1m2_q#24", ValleyMapGuide);
            AddRoute(routes, missions, guideAssets, "e1m3", "e1m3_q#8", RefiningGuide);
            AddRoute(routes, missions, guideAssets, "e1m3", "e1m3_q#73", CharacterLevelGuide);
            AddRoute(routes, missions, guideAssets, "e1m3", MiningGuideQuest, MiningGuide);
            AddRoute(routes, missions, guideAssets, "e1m3", GrinderGuideQuest, GrinderGuideGroup);
            AddRoute(routes, missions, guideAssets, "e1m3", OpenGrinderQuest, OpenGrinderGuide);
            AddRoute(routes, missions, guideAssets, "e1m3", SemyonWeaponQuest, SemyonWeaponGuide);
            AddRoute(routes, missions, guideAssets, BridgeMission, BridgeAdventureQuest, BridgeAdventureGuide);
            AddRoute(routes, missions, guideAssets, ValleyCampMission, SubPacLoaderQuest, SubPacLoaderGuide);
            AddRoute(routes, missions, guideAssets, "f1m10", ValleySoilCraftQuest, ValleySoilCraftGuide);
            AddRoute(routes, missions, guideAssets, "f1m10", ValleyPlotGuideQuest, ValleyPlotGuide);
            AddRoute(routes, missions, guideAssets, "f1m10", ValleyPlotGuideQuest, ValleyMissingPlotKitGuide);
            AddRoute(routes, missions, guideAssets, "f1m10d1", WulingSoilGuideQuest, WulingSoilGuide);
            AddRoute(routes, missions, guideAssets, "f1m26", ValleyRegionGuideQuest, ValleyRegionGuide);
            return new JObject { ["routes"] = routes };
        }

        private static void AddRoute(JObject routes, string missions, string guideAssets, string missionId, string questId,
            string groupId)
        {
            var valleyPlot = groupId is ValleyPlotGuide or ValleyMissingPlotKitGuide;
            var needsMobile = valleyPlot || groupId is TeamGuide or ValleyMapGuide or CharacterLevelGuide or GrinderGuideGroup or SemyonWeaponGuide or BridgeAdventureGuide or ValleySoilCraftGuide;
            var keyedGuide = groupId is SubPacLoaderGuide or TeamGuide or ValleyMapGuide or RefiningGuide or MiningGuide or SemyonWeaponGuide;
            var keyCount = groupId switch { RefiningGuide => 3, SemyonWeaponGuide => 2, _ => keyedGuide ? 1 : 0 };
            var missionFile = Path.Combine(missions, missionId + ".json");
            if (!File.Exists(missionFile))
                return;

            var mission = Data(missionFile);
            var quests = Pairs(mission["questDic"], missionFile).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var quest = quests.GetValueOrDefault(questId);
            var mainPath = mission["mainPathQuests"] as JArray;
            if ((groupId is CharacterLevelGuide or MiningGuide or GrinderGuideGroup or OpenGrinderGuide or SemyonWeaponGuide or BridgeAdventureGuide or SubPacLoaderGuide) &&
                quest == null && mainPath?.Values<string>().Contains(questId) != true)
                return;
            var predecessors = quest?["prevQuestIdList"] as JArray;
            if (quest?["objectiveList"] is not JArray { Count: 1 } objectives ||
                (int?)quest["objectiveConditionNum"] != 1 || (string?)quest["rewardId"] != "" ||
                predecessors is not { Count: 1 } || !quests.ContainsKey((string)predecessors[0]!))
                throw new InvalidDataException($"{groupId} needs one authored predecessor and one unrewarded objective.");
            var condition = objectives[0]["condition"];
            if (groupId == GrinderGuideGroup) condition = GrinderGuideObjective(condition);
            var objective = condition;
            if (valleyPlot)
            {
                if (!MainCondition(objective, "a2c6934c", "Beyond.Gameplay.CombineCondition, Gameplay.Beyond") ||
                    (string?)objective?["conditionEvalString"] != "{0} or {1}" ||
                    objective?["subConditions"] is not JArray { Count: 2 } branches ||
                    !MainCondition(branches[0], "92fedfa6", "Beyond.Gameplay.CheckGuideGroupComplete, Gameplay.Beyond") ||
                    !MainCondition(branches[1], "038cac87", "Beyond.Gameplay.CheckFacSoilPlacedInPanel, Gameplay.Beyond") ||
                    (string?)predecessors[0] != "f1m10_q#7" || (string?)mission["levelId"] != "map01_lv005" ||
                    (int?)mission["scope"] != 0)
                    throw new InvalidDataException("The Valley planting guide is no longer an alternative to a placed crop.");
                condition = branches[0];
            }
            if ((string?)condition?["$type"] != "Beyond.Gameplay.CheckGuideGroupComplete, Gameplay.Beyond" ||
                (string?)condition?["_guideGroupId"]?["constValue"] != (valleyPlot ? ValleyPlotGuide : groupId) ||
                (int?)condition?["_completeType"]?["constValue"] != 0 ||
                (string?)objective?["uniqueId"] is not { Length: > 0 } conditionId ||
                (string?)mission["missionId"] != missionId || (string?)mission["levelId"] is not { Length: > 0 } levelId ||
                (bool?)quest["overrideLevelId"] == true)
                throw new InvalidDataException($"{groupId} no longer matches its quest completion contract.");
            if (groupId == SubPacLoaderGuide && ((string?)predecessors[0] != SubPacLessonQuest || levelId != ValleyPassDestination ||
                conditionId != "d7c69549" || (int?)condition["scopeMask"] != 1 || (bool?)condition["useGraphScope"] != true ||
                (bool?)condition["useCurrentScope"] != false || mainPath == null ||
                mainPath.Zip(mainPath.Skip(1)).Count(pair => (string?)pair.First == SubPacLessonQuest && (string?)pair.Second == questId) != 1))
                throw new InvalidDataException("The Sub-PAC Loader guide no longer follows the authored factory introduction.");
            if (groupId == ValleyMapGuide && ((string?)predecessors[0] != "e1m2_q#15" || levelId != "map01_lv001" ||
                mission["mainPathQuests"] is not JArray { Count: > 0 } path || (string?)path.Last != questId))
                throw new InvalidDataException($"{groupId} is no longer the final Valley reboot quest after e1m2_q#15.");
            if (groupId == RefiningGuide && ((string?)predecessors[0] != "e1m3_q#7" || levelId != "map01_lv001" ||
                (int?)condition["scopeMask"] != 1 || (bool?)condition["useGraphScope"] != true ||
                (bool?)condition["useCurrentScope"] != false))
                throw new InvalidDataException($"{groupId} must follow the powered Refining Unit in the Valley MAIN scene.");
            if (groupId == CharacterLevelGuide && ((string?)predecessors[0] != "e1m3_q#58" || levelId != "map01_lv001" ||
                (int?)mission["scope"] != 0 || (bool?)quest["overrideLevelId"] != false || conditionId != "70761d95" ||
                (int?)condition["scopeMask"] != 1 || (bool?)condition["useGraphScope"] != true ||
                (bool?)condition["useCurrentScope"] != false || mainPath == null ||
                mainPath.Zip(mainPath.Skip(1)).Count(pair => (string?)pair.First == "e1m3_q#58" && (string?)pair.Second == questId) != 1))
                throw new InvalidDataException($"{groupId} must follow the trapped-crew visit in the Valley MAIN scene.");
            if (groupId == MiningGuide && ((string?)predecessors[0] != MiningPlacementQuest || levelId != "map01_lv001" ||
                (int?)mission["scope"] != 0 || (bool?)quest["overrideLevelId"] != false || conditionId != "f6864ef9" ||
                (int?)condition["scopeMask"] != 1 || (bool?)condition["useGraphScope"] != true ||
                (bool?)condition["useCurrentScope"] != false || mainPath == null ||
                mainPath.Zip(mainPath.Skip(1)).Count(pair => (string?)pair.First == MiningPlacementQuest && (string?)pair.Second == questId) != 1))
                throw new InvalidDataException($"{groupId} must follow Mining Rig placement in the Valley MAIN scene.");
            if (groupId == GrinderGuideGroup && ((string?)predecessors[0] != DirectorMessageQuest || levelId != "map01_lv001" ||
                (int?)mission["scope"] != 0 || (bool?)quest["overrideLevelId"] != false ||
                mainPath == null || mainPath.Zip(mainPath.Skip(1)).Count(pair => (string?)pair.First == DirectorMessageQuest && (string?)pair.Second == questId) != 1))
                throw new InvalidDataException($"{groupId} must follow Director Qin's message in the Valley MAIN scene.");
            if (groupId == OpenGrinderGuide && ((string?)predecessors[0] != "e1m3_q#47" || levelId != "map01_lv001" ||
                (int?)mission["scope"] != 0 || (bool?)quest["overrideLevelId"] != false || conditionId != OpenGrinderCondition ||
                (int?)condition["scopeMask"] != 1 || (bool?)condition["useGraphScope"] != true ||
                (bool?)condition["useCurrentScope"] != false || mainPath == null ||
                mainPath.Zip(mainPath.Skip(1)).Count(pair => (string?)pair.First == "e1m3_q#47" && (string?)pair.Second == questId) != 1))
                throw new InvalidDataException($"{groupId} must follow Shredding Unit placement in the Valley MAIN scene.");
            if (groupId == SemyonWeaponGuide && ((string?)predecessors[0] != SemyonTalkQuest || levelId != "map01_lv001" ||
                (int?)mission["scope"] != 0 || (bool?)quest["overrideLevelId"] != false || conditionId != "156589b5" ||
                (int?)condition["scopeMask"] != 1 || (bool?)condition["useGraphScope"] != true ||
                (bool?)condition["useCurrentScope"] != false || mainPath == null ||
                mainPath.Zip(mainPath.Skip(1)).Count(pair => (string?)pair.First == SemyonTalkQuest && (string?)pair.Second == questId) != 1))
                throw new InvalidDataException($"{groupId} must follow Semyon's dialogue in the Valley MAIN scene.");
            if (groupId == BridgeAdventureGuide && ((int?)mission["scope"] != 0 || levelId != BridgeLevel ||
                !MainCondition(condition, "df91fb0f", "Beyond.Gameplay.CheckGuideGroupComplete, Gameplay.Beyond") ||
                !BridgeChainQuest(quest, BridgeAdventureQuest, BridgeRepairFollowUp, 1) ||
                !BridgeChainQuest(mission["questDic"]?["e1m4_q#20"], "e1m4_q#20", BridgeAdventureQuest, 0) ||
                mainPath == null || !mainPath.Values<string>().TakeLast(3).SequenceEqual(new[] { BridgeRepairFollowUp, BridgeAdventureQuest, "e1m4_q#20" })))
                throw new InvalidDataException($"{groupId} must follow the Valley bridge lowering and precede the last bridge quest.");

            if (groupId == ValleySoilCraftGuide && ((string?)predecessors[0] != "f1m10_q#5" ||
                !MainCondition(condition, "3ef48ca2", "Beyond.Gameplay.CheckGuideGroupComplete, Gameplay.Beyond") ||
                (int?)mission["scope"] != 0 || levelId != "map01_lv005" ||
                mainPath == null || mainPath.Zip(mainPath.Skip(1)).Count(pair =>
                    (string?)pair.First == ValleySoilCraftQuest && (string?)pair.Second == "f1m10_q#17") != 1))
                throw new InvalidDataException("The Valley soil crafting guide no longer opens the authored kit objective.");

            if (groupId == WulingSoilGuide && ((string?)predecessors[0] != "f1m10d1_q#8" ||
                conditionId != "10e75a19" || levelId != "map02_lv002" ||
                (int?)condition["scopeMask"] != 1 || (bool?)condition["useGraphScope"] != true ||
                (bool?)condition["useCurrentScope"] != false ||
                (string?)mainPath?.Last != WulingSoilGuideQuest))
                throw new InvalidDataException("The Wuling Soil guide must remain the final authored farming objective.");
            if (groupId == ValleyRegionGuide && ((string?)predecessors[0] != "f1m26_q#2d5" ||
                levelId != "map01_lv001" || (int?)mission["scope"] != 0 ||
                !MainCondition(condition, "21b1ac9b", "Beyond.Gameplay.CheckGuideGroupComplete, Gameplay.Beyond") ||
                mainPath == null || !mainPath.Values<string>().SkipWhile(id => id != "f1m26_q#2d5").Take(3)
                    .SequenceEqual(new[] { "f1m26_q#2d5", ValleyRegionGuideQuest, "f1m26_q#4" })))
                throw new InvalidDataException("The Valley region guide must follow the factory approach and precede Quartz Field research.");

            if (!Directory.Exists(guideAssets))
                throw new DirectoryNotFoundException($"QuestGuideRoutes needs the converted guide assets in {guideAssets}. Use --guide-assets to select that folder.");
            var variants = new HashSet<string>(StringComparer.Ordinal);
            string? closeCharacter = null;
            string? closeMissionId = null;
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
                    steps.Count(step => (int?)step["isKeyStep"] == 1) != keyCount)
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
                else if (groupId == RefiningGuide)
                {
                    if (closeRid != -2 || references == null || !HasRefiningGuidePath(asset, name, steps, references, startId, rule))
                        throw new InvalidDataException($"Guide asset {file} no longer follows the authored Refining Unit branches.");
                }
                else if (groupId == CharacterLevelGuide)
                {
                    var close = references?.SingleOrDefault(row => (long?)row["rid"] == closeRid);
                    if (!MainGuideRule(rule, "InMainHud", "Beyond.Gameplay") || !MainGuideRule(close, "CheckMissionState", "Beyond.Gameplay") ||
                        (string?)Constant(close, "_missionId") != missionId || (int?)Constant(close, "_comparer") != 0 ||
                        (int?)Constant(close, "_targetMissionState") != 3 || (int?)group["clientEndActionId"] != -1 ||
                        references == null || !HasCharacterLevelGuidePath(asset, name, steps, references, startId))
                        throw new InvalidDataException($"Guide asset {file} no longer follows the authored character-level panels and mission close rule.");
                    closeMissionId = missionId;
                }
                else if (groupId == MiningGuide)
                {
                    var close = references?.SingleOrDefault(row => (long?)row["rid"] == closeRid);
                    if (!MainGuideRule(rule, "OnUIPanelOpen", "Beyond.Gameplay.Conditions") || (string?)Constant(rule, "_panelId") != "FacMiner" ||
                        !MainGuideRule(close, "CheckMissionState", "Beyond.Gameplay") || (string?)Constant(close, "_missionId") != missionId ||
                        (int?)Constant(close, "_comparer") != 0 || (int?)Constant(close, "_targetMissionState") != 3 ||
                        (int?)group["clientEndActionId"] != -1 || !HasMiningGuidePath(asset, name, steps, startId))
                        throw new InvalidDataException($"Guide asset {file} no longer follows the authored mining cache collection and mission close rule.");
                    closeMissionId = missionId;
                }
                else if (groupId == GrinderGuideGroup)
                {
                    var close = references?.SingleOrDefault(row => (long?)row["rid"] == closeRid);
                    if (!MainGuideRule(rule, "InMainHud", "Beyond.Gameplay") || !MainGuideRule(close, "CheckMissionState", "Beyond.Gameplay") ||
                        (string?)Constant(close, "_missionId") != missionId || (int?)Constant(close, "_comparer") != 0 ||
                        (int?)Constant(close, "_targetMissionState") != 3 || (int?)group["clientEndActionId"] != -1 ||
                        references == null || !HasGrinderGuidePath(asset, name, steps, references, startId))
                        throw new InvalidDataException($"Guide asset {file} no longer follows the authored grinder craft and placement-mode paths.");
                    closeMissionId = missionId;
                }
                else if (groupId == OpenGrinderGuide)
                {
                    var close = references?.SingleOrDefault(row => (long?)row["rid"] == closeRid);
                    if (!MainGuideRule(close, "CheckMissionState", "Beyond.Gameplay") || (string?)Constant(close, "_missionId") != missionId ||
                        (int?)Constant(close, "_comparer") != 0 || (int?)Constant(close, "_targetMissionState") != 3 ||
                        references == null || !HasOpenGrinderGuidePath(asset, name, steps, references, startId, rule))
                        throw new InvalidDataException($"Guide asset {file} no longer follows the authored Shredding Unit panel and ore branches.");
                    closeMissionId = missionId;
                }
                else if (groupId == SemyonWeaponGuide)
                {
                    var close = references?.SingleOrDefault(row => (long?)row["rid"] == closeRid);
                    if (!MainGuideRule(rule, "InMainHud", "Beyond.Gameplay") || !MainGuideRule(close, "CheckMissionState", "Beyond.Gameplay") ||
                        (string?)Constant(close, "_missionId") != missionId || (int?)Constant(close, "_comparer") != 0 ||
                        (int?)Constant(close, "_targetMissionState") != 3 || references == null ||
                        !HasSemyonWeaponGuidePath(asset, name, steps, references, startId))
                        throw new InvalidDataException($"Guide asset {file} no longer follows the authored weapon equip and upgrade-panel paths.");
                    closeMissionId = missionId;
                }
                else if (groupId == BridgeAdventureGuide)
                {
                    var close = references?.SingleOrDefault(row => (long?)row["rid"] == closeRid);
                    if (!MainGuideRule(rule, "InMainHud", "Beyond.Gameplay") || !MainGuideRule(close, "CheckMissionState", "Beyond.Gameplay") ||
                        (string?)Constant(close, "_missionId") != missionId || (int?)Constant(close, "_comparer") != 0 ||
                        (int?)Constant(close, "_targetMissionState") != 3 || !HasBridgeAdventureGuidePath(asset, name, steps, startId))
                        throw new InvalidDataException($"Guide asset {file} no longer follows the authored Adventure Book panels and mission close.");
                    closeMissionId = missionId;
                }
                else if (groupId == ValleySoilCraftGuide)
                {
                    if (!HasValleySoilCraftPath(asset, name, steps, startId))
                        throw new InvalidDataException($"Guide asset {file} no longer has the authored Tartpepper Plot crafting path.");
                }
                else if (valleyPlot)
                {
                    if (!HasValleyPlotGuidePath(asset, groupId, name, steps, startId))
                        throw new InvalidDataException($"Guide asset {file} no longer has the authored Valley plot and backpack rules.");
                }
                else if (groupId == WulingSoilGuide)
                {
                    if (name != WulingSoilGuide || !IsWulingSoilGuide(asset, steps, start, closeRid))
                        throw new InvalidDataException($"Guide asset {file} no longer has the authored soil planting slides and manual finish.");
                }
                else if (groupId == ValleyRegionGuide)
                {
                    if (closeRid != -2 || (int?)group["clientEndActionId"] != -1 || references == null ||
                        !HasValleyRegionGuidePath(asset, name, steps, references, startId, rule))
                        throw new InvalidDataException($"Guide asset {file} no longer has the authored region and technology panel walkthrough.");
                }
                else if (groupId == SubPacLoaderGuide)
                {
                    if (closeRid != -2 || references == null || !HasSubPacLoaderPath(asset, name, steps, references, startId, rule))
                        throw new InvalidDataException($"Guide asset {file} no longer follows the authored Sub-PAC Loader panels and ore selection.");
                }
                else if (closeRid != -2 || (string?)start?["waitPanelOpenName"] != "EquipTech" ||
                         !RuleIs(rule, "OnUIPanelOpen", "Beyond.Gameplay.Conditions") ||
                         (int?)rule?["data"]?["_panelId"]?["paramSource"] != 0 ||
                         (string?)rule?["data"]?["_panelId"]?["constValue"] != "EquipTech")
                {
                    throw new InvalidDataException($"Guide asset {file} no longer starts in the Equipment Technology panel.");
                }
            }
            if (groupId == WulingSoilGuide ? variants.Count != 1 :
                !variants.Contains(groupId) || !variants.Contains(groupId + "_ct") ||
                (needsMobile && !variants.Contains(groupId + "_mb")) ||
                ((groupId is RefiningGuide or MiningGuide or OpenGrinderGuide or SubPacLoaderGuide or ValleyRegionGuide) && variants.Count != 2))
                throw new InvalidDataException($"The configured device variants of {groupId} are needed in {guideAssets}.");

            var route = new JObject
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
                    BridgeAdventureGuide => new JArray(652),
                    ValleyRegionGuide => new JArray(104),
                    ValleySoilCraftGuide => new JArray(1, 201, 205),
                    ValleyPlotGuide or ValleyMissingPlotKitGuide => new JArray(1),
                    RefiningGuide or CharacterLevelGuide or MiningGuide or GrinderGuideGroup or OpenGrinderGuide or SemyonWeaponGuide or SubPacLoaderGuide or WulingSoilGuide => new JArray(),
                    _ => new JArray(67, 253),
                },
                ["keyStep"] = keyedGuide,
                ["closeCharacter"] = closeCharacter,
            };
            if (closeMissionId != null)
                route["closeMissionId"] = closeMissionId;
            if (valleyPlot)
                route["valleyPlot"] = new JObject
                {
                    ["kitId"] = ValleyPlotKit,
                    ["count"] = 1,
                    ["requiresKit"] = groupId == ValleyPlotGuide,
                    ["closeAfterGuide"] = groupId == ValleyPlotGuide ? ValleyMissingPlotKitGuide : ValleyPlotGuide,
                    ["closeAfterQuest"] = "f1m10_q#12",
                };
            if (groupId == SubPacLoaderGuide) route["selectorItemId"] = "item_originium_ore";
            routes.Add(groupId, route);
        }

        private static bool HasValleyPlotGuidePath(JToken asset, string groupId, string name, JArray steps, int? start)
        {
            const string gameplay = "Beyond.Gameplay";
            var primary = groupId == ValleyPlotGuide;
            var controller = name == groupId + "_ct";
            var missionClose = !primary && name != groupId + "_mb";
            var origin = asset["$animestudio"];
            var info = asset["groupInfo"];
            if ((int?)origin?["classId"] != 114 || (string?)origin?["name"] != name ||
                (bool?)origin?["managedReferencesRegistryFullyDecoded"] != true || start != 3 ||
                (int?)info?["clientEndActionId"] != -1 || (int?)info?["needFlushSync"] != 0 ||
                asset["references"]?["RefIds"] is not JArray references)
                return false;
            var indexed = references.ToDictionary(row => (long)row["rid"]!);
            var begin = Ref(info?["startCondition"]);
            var close = Ref(info?["closeCondition"]);
            if (!Combined(begin, "{0}and{1}", 2, out var startRules) ||
                !Backpack(Ref(startRules[0]), primary ? 3 : 4) ||
                !MainGuideRule(Ref(startRules[1]), "InMainHud", gameplay) ||
                !Combined(close, missionClose ? "{0}or{1}or{2}" : "{0}or{1}", missionClose ? 3 : 2, out var closeRules))
                return false;
            var other = Ref(closeRules[0]);
            var quest = Ref(closeRules[1]);
            if (!MainGuideRule(other, "CheckGuideGroupComplete", gameplay) || (int?)Constant(other, "_completeType") != 0 ||
                (string?)Constant(other, "_guideGroupId") != (primary ? ValleyMissingPlotKitGuide : ValleyPlotGuide) ||
                !MainGuideRule(quest, "CheckQuestState", gameplay) || (string?)Constant(quest, "_questId") != "f1m10_q#12" ||
                (int?)Constant(quest, "_comparer") != 0 || (int?)Constant(quest, "_targetQuestState") != 3)
                return false;
            if (!primary)
            {
                if (missionClose)
                {
                    var mission = Ref(closeRules[2]);
                    if (!MainGuideRule(mission, "CheckMissionState", gameplay) || (string?)Constant(mission, "_missionId") != "f1m10" ||
                        (int?)Constant(mission, "_comparer") != 0 || (int?)Constant(mission, "_targetMissionState") != 3)
                        return false;
                }
                return steps.Count == (controller ? 3 : 2) && (int?)steps.Last?["nextStepId"] == -1;
            }

            return steps.Count == (controller ? 6 : 5) &&
                asset["branchInfos"]?["_valueData"] is JArray { Count: 1 } branches &&
                (int?)branches[0]["id"] == (controller ? 11 : 7) &&
                (int?)branches[0]["nextStepIfTrueId"] == (controller ? 12 : 8) &&
                (int?)branches[0]["nextStepIfFalseId"] == (controller ? 16 : 12) &&
                Backpack(Ref(branches[0]["branchCondition"]), 3);

            JToken? Ref(JToken? handle) => (long?)handle?["rid"] is long id ? indexed.GetValueOrDefault(id) : null;
            static bool Combined(JToken? row, string expression, int count, out JArray conditions)
            {
                conditions = (row?["data"]?["subConditions"] as JArray)!;
                return MainGuideRule(row, "CombineCondition", gameplay) &&
                    (string?)row?["data"]?["conditionEvalString"] == expression && conditions?.Count == count;
            }
            static bool Backpack(JToken? row, int comparison) =>
                MainGuideRule(row, "PlayerHasItemInItemBag", gameplay) &&
                (string?)Constant(row, "_itemId") == ValleyPlotKit &&
                (int?)Constant(row, "_compareOperator") == comparison &&
                (int?)Constant(row, "_targetItemCount") == 1;
        }

        private static bool HasValleySoilCraftPath(JToken asset, string name, JArray steps, int? start)
        {
            var controller = name == ValleySoilCraftGuide + "_ct";
            var authoredPath = name switch
            {
                ValleySoilCraftGuide => 5301123921180673835L,
                ValleySoilCraftGuide + "_mb" => -2001364067791743660L,
                _ => -5572916347302113784L,
            };
            var origin = asset["$animestudio"];
            var group = asset["groupInfo"];
            if ((long?)origin?["pathId"] != authoredPath || (int?)origin?["classId"] != 114 ||
                (string?)origin?["name"] != name || (long?)group?["startCondition"]?["rid"] != -2 ||
                (long?)group?["closeCondition"]?["rid"] != -2 || (int?)group?["clientEndActionId"] != -1 ||
                (int?)group?["needFlushSync"] != 0 || asset["branchInfos"]?["_valueData"] is not JArray { Count: 0 })
                return false;

            int[] ids = controller ? [2, 3, 7, 8, 9, 10, 11] : [1, 2, 3, 4, 5, 6];
            string[] highlights = ["ManualCraftBtn", "Tab_ManualArableField", "CraftContent", "Craft_handwork_port_soil_sp_2", "BottomBtn"];
            if (start != ids[0] || steps.Count != ids.Length)
                return false;
            var indexed = steps.ToDictionary(step => (int)step["id"]!);
            for (int i = 0; i < ids.Length; i++)
            {
                if (!indexed.TryGetValue(ids[i], out var step) ||
                    (int?)step["nextStepId"] != (i + 1 == ids.Length ? -1 : ids[i + 1]) ||
                    (int?)step["type"] != 1 || (long?)step["startCondition"]?["rid"] != -2)
                    return false;
                if (i >= ids.Length - highlights.Length &&
                    !((JArray)step["uiHighlightInfos"]!).Any(node =>
                        ((string?)node["path"])?.EndsWith("/" + highlights[i - (ids.Length - highlights.Length)], StringComparison.Ordinal) == true))
                    return false;
                if (!controller && (long?)step["finishCondition"]?["rid"] != -2)
                    return false;
            }
            if ((string?)indexed[ids[^5]]["waitPanelOpenName"] != "Inventory" ||
                (string?)indexed[ids[^4]]["waitPanelOpenName"] != "ManualCraft")
                return false;
            if (!controller)
                return true;

            var final = indexed[ids[^1]];
            var finish = (long?)final["finishCondition"]?["rid"];
            var rules = asset["references"]?["RefIds"] as JArray;
            var action = rules?.SingleOrDefault(row => (long?)row["rid"] == finish);
            return (string?)final["enableActionId"] == "make_craft" &&
                MainGuideRule(action, "OnPlayerActionTriggerOnly", "Beyond.Gameplay.Conditions") &&
                (string?)Constant(action, "_actionId") == "make_craft";
        }

        private static bool IsWulingSoilGuide(JToken asset, JArray steps, JToken? step, long? closeRid)
        {
            var origin = asset["$animestudio"];
            var group = asset["groupInfo"];
            return (long?)origin?["pathId"] == -5591479189357288872L &&
                (int?)origin["classId"] == 114 && (bool?)origin["managedReferencesRegistryFullyDecoded"] == true &&
                (long?)group?["startCondition"]?["rid"] == -2 && closeRid == -2 &&
                (int?)group["clientEndActionId"] == -1 && (int?)group["needFlushSync"] == 0 &&
                asset["branchInfos"]?["_keyData"] is JArray { Count: 0 } &&
                asset["branchInfos"]?["_valueData"] is JArray { Count: 0 } &&
                steps.Count == 1 && (int?)step?["id"] == 1 && (int?)step["nextStepId"] == -1 &&
                (int?)step["type"] == 2 && (long?)step["startCondition"]?["rid"] == -2 &&
                (long?)step["finishCondition"]?["rid"] == -2 &&
                (int?)step["startActionId"] == -1 && (int?)step["endActionId"] == -1 &&
                (string?)step["waitPanelOpenName"] == "" && step["mediaInfos"] is JArray { Count: 2 } media &&
                (string?)media[0]["titleTxtId"] == "guide_text_soil_liquid_plant_title_1" &&
                (string?)media[1]["titleTxtId"] == "guide_text_soil_liquid_plant_title_2";
        }

        private static bool HasSubPacLoaderPath(JToken asset, string name, JArray steps, JArray references, int? start, JToken? rule)
        {
            var controller = name == SubPacLoaderGuide + "_ct";
            var origin = asset["$animestudio"];
            if ((long?)origin?["pathId"] != (controller ? 7059847054828096149L : -6056366348461270149L) ||
                (int?)origin?["classId"] != 114 || (string?)origin?["name"] != name ||
                (bool?)origin?["managedReferencesRegistryFullyDecoded"] != true || start != 2 ||
                (int?)asset["groupInfo"]?["clientEndActionId"] != -1 || (int?)asset["groupInfo"]?["needFlushSync"] != 0 ||
                asset["branchInfos"]?["_keyData"] is not JArray { Count: 0 } || asset["branchInfos"]?["_valueData"] is not JArray { Count: 0 } ||
                !MainGuideRule(rule, "OnUIPanelOpen", "Beyond.Gameplay.Conditions") ||
                (string?)Constant(rule, "_panelId") != "FacUnloader" || (int?)Constant(rule, "_needWaitAnimation") != 0 ||
                (string?)Constant(rule, "_topPhaseId") != "" || steps.Count != 4)
                return false;

            string[] panels = ["FacUnloader", "FacUnloaderSelect", "", ""];
            string[] actions = ["fac_valve_switch_select_item", "navigation_target_click", "", "common_cancel"];
            for (var i = 0; i < steps.Count; ++i)
            {
                var step = steps[i];
                var action = controller ? actions[i] : "";
                if ((int?)step["id"] != i + 2 || (int?)step["nextStepId"] != (i == 3 ? -1 : i + 3) ||
                    (int?)step["isKeyStep"] != (i == 1 ? 1 : 0) || (string?)step["waitPanelOpenName"] != panels[i] ||
                    (long?)step["startCondition"]?["rid"] != -2 || (string?)step["enableActionId"] != action ||
                    (int?)step["endActionId"] != (i == 3 ? 6 : -1))
                    return false;
                var finishRid = (long?)step["finishCondition"]?["rid"];
                if (action.Length == 0)
                {
                    if (finishRid != -2) return false;
                }
                else
                {
                    var finish = references.SingleOrDefault(r => (long?)r["rid"] == finishRid);
                    if (!MainGuideRule(finish, "OnPlayerActionTriggerOnly", "Beyond.Gameplay.Conditions") ||
                        (string?)Constant(finish, "_actionId") != action)
                        return false;
                }
            }
            return (string?)Only(steps[1]["uiHighlightInfos"])?["path"] ==
                "FacUnloaderSelectPanel/Depot/Content/DepotContent/ItemList/Container/Item_item_originium_ore";
        }

        private static bool HasBridgeAdventureGuidePath(JToken asset, string name, JArray steps, int? start)
        {
            var controller = name == BridgeAdventureGuide + "_ct";
            var pathId = name switch
            {
                BridgeAdventureGuide => 5462951357912086646L,
                BridgeAdventureGuide + "_ct" => -4778770162241331762L,
                BridgeAdventureGuide + "_mb" => -4893726404770815477L,
                _ => 0L,
            };
            var origin = asset["$animestudio"];
            int[] route = controller ? [3, 4, 8, 9, 10, 11, 12, 13, 14, 15] : [2, 3, 4, 5, 6, 7, 8, 9, 10];
            if (pathId == 0 || (long?)origin?["pathId"] != pathId || (int?)origin["classId"] != 114 ||
                (string?)origin["name"] != name || (bool?)origin["managedReferencesRegistryFullyDecoded"] != true || start != route[0] ||
                (int?)asset["groupInfo"]?["clientEndActionId"] != -1 || asset["branchInfos"]?["_valueData"] is not JArray { Count: 0 } ||
                asset["branchInfos"]?["_keyData"] is not JArray { Count: 0 } || steps.Count != route.Length ||
                asset["stepInfos"]?["_keyData"] is not JArray keys || !keys.Values<int>().SequenceEqual(route))
                return false;
            for (var index = 0; index < route.Length; index++)
            {
                var id = route[index];
                var panel = id == (controller ? 8 : 3) ? "AdventureBook" :
                    id == (controller ? 12 : 7) ? "AdventureDaily" : id == route[^1] ? "AdventureTraining" : "";
                if ((int?)steps[index]["id"] != id || (int?)steps[index]["nextStepId"] != (index + 1 < route.Length ? route[index + 1] : -1) ||
                    (string?)steps[index]["waitPanelOpenName"] != panel)
                    return false;
            }
            return true;
        }

        internal static bool HasMiningGuidePath(JToken asset, string name, JArray steps, int? start)
        {
            var origin = asset["$animestudio"];
            var pathId = name == MiningGuide ? 7425206478326157550L : -2567444904837006748L;
            if (start != 5 || (long?)origin?["pathId"] != pathId || (string?)origin["name"] != name ||
                (int?)origin["classId"] != 114 || (bool?)origin["managedReferencesRegistryFullyDecoded"] != true ||
                asset["branchInfos"]?["_keyData"] is not JArray { Count: 0 } || asset["branchInfos"]?["_valueData"] is not JArray { Count: 0 } ||
                asset["stepInfos"]?["_keyData"] is not JArray keys || !keys.Values<int>().SequenceEqual(new[] { 5, 6, 7, 8 }) || steps.Count != 4)
                return false;

            string[] paths = ["FacMinerPanel/Right/Content", "FacMinerPanel/Right/Content/OutCacheRepository",
                "FacMinerPanel/Right/BottomNodes/FunctionBtn/GainBtn"];
            for (var index = 0; index < paths.Length; index++)
            {
                var step = steps[index];
                if (!Step(step, index + 5, index + 6, 1, index == 2 ? 1 : 0) ||
                    step["uiHighlightInfos"] is not JArray { Count: 1 } highlights || (string?)highlights[0]["path"] != paths[index])
                    return false;
            }
            return (string?)steps[0]["waitPanelOpenName"] == "FacMiner" && Step(steps[3], 8, -1, 2, 0) &&
                steps[3]["mediaInfos"] is JArray { Count: 1 } media && (int?)media[0]["type"] == 1 &&
                (string?)media[0]["videoPath"] == "sketch_guide_video_open_miner_1";

            static bool Step(JToken row, int id, int next, int type, int key) => (int?)row["id"] == id &&
                (int?)row["nextStepId"] == next && (int?)row["type"] == type && (int?)row["isKeyStep"] == key &&
                (long?)row["startCondition"]?["rid"] == -2 && (long?)row["finishCondition"]?["rid"] == -2 &&
                (int?)row["startActionId"] == -1 && (int?)row["endActionId"] == -1;
        }

        private static bool RuleIs(JToken? rule, string name, string nameSpace) =>
            (string?)rule?["type"]?["class"] == name && (string?)rule?["type"]?["ns"] == nameSpace &&
            (string?)rule?["type"]?["asm"] == "Gameplay.Beyond" && (bool?)rule?["data"]?["exactTypeTreeDecoded"] == true;

        private static bool MainGuideRule(JToken? rule, string name, string nameSpace) => RuleIs(rule, name, nameSpace) &&
            (int?)rule?["data"]?["useCurrentScope"] == 0 && (int?)rule["data"]?["scopeMask"] == 1 &&
            (int?)rule["data"]?["useGraphScope"] == 1;

        private static bool HasValleyRegionGuidePath(JToken asset, string name, JArray steps, JArray references, int? start, JToken? rule)
        {
            const string gameplay = "Beyond.Gameplay";
            bool controller = name == ValleyRegionGuide + "_ct";
            if (!MainGuideRule(rule, "CombineCondition", gameplay) ||
                (string?)rule?["data"]?["conditionEvalString"] != "{0} and {1}" ||
                rule?["data"]?["subConditions"] is not JArray { Count: 2 } startParts ||
                asset["branchInfos"]?["_valueData"] is not JArray { Count: 1 } branches)
                return false;
            var panel = Ref(startParts[0]);
            var maps = Ref(startParts[1]);
            if (!MainGuideRule(panel, "OnUIPanelOpen", gameplay + ".Conditions") ||
                (string?)Constant(panel, "_panelId") != "FacRegionUpgrade" ||
                (int?)Constant(panel, "_needWaitAnimation") != 1 ||
                !MainGuideRule(maps, "CombineCondition", gameplay) ||
                (string?)maps?["data"]?["conditionEvalString"] != "{0} or {1} or {2} or {3}" ||
                maps?["data"]?["subConditions"] is not JArray { Count: 4 } mapParts)
                return false;
            var mapRules = mapParts.Select(Ref).ToArray();
            if (mapRules.Any(map => !MainGuideRule(map, "CheckPlayerInMap", gameplay)) ||
                !mapRules.Select(map => (string?)Constant(map, "_mapId")).OrderBy(id => id, StringComparer.Ordinal)
                    .SequenceEqual(new[] { "map01_lv001", "map01_lv002", "map01_lv005", "map01_lv007" }))
                return false;
            var branch = branches[0];
            var branchRule = Ref(branch["branchCondition"]);
            if (!MainGuideRule(branchRule, "CombineCondition", gameplay) ||
                (string?)branchRule?["data"]?["conditionEvalString"] != "{0} and  not{1}" ||
                branchRule?["data"]?["subConditions"] is not JArray { Count: 2 } branchParts)
                return false;
            var valley = Ref(branchParts[0]);
            var skipped = Ref(branchParts[1]);
            if (!MainGuideRule(valley, "CheckPlayerInMap", gameplay) || (string?)Constant(valley, "_mapId") != "map01_lv001" ||
                !MainGuideRule(skipped, "CheckGuideGroupComplete", gameplay) || (int?)Constant(skipped, "_completeType") != 0 ||
                (string?)Constant(skipped, "_guideGroupId") != "guide_group_fac_region_levelup_skipchapter")
                return false;
            int branchId = controller ? 10 : 5;
            return start == branchId - 2 && (int?)branch["id"] == branchId &&
                Path(new[] { branchId - 2, branchId - 1, branchId }) &&
                (int?)branch["nextStepIfTrueId"] == (controller ? 11 : 6) &&
                (int?)branch["nextStepIfFalseId"] == (controller ? 15 : 13) &&
                (controller
                    ? Path(new[] { 11, 12, 13, 14, 1, 2, 3, -1 }) && Path(new[] { 15, 16, 17, 18, 19, -1 }) &&
                        PanelTail(1, 2, 3) && PanelTail(17, 18, 19)
                    : Path(new[] { 6, 7, 8, 9, 10, 11, 12, -1 }) && Path(new[] { 13, 14, 15, 16, 17, -1 }) &&
                        PanelTail(10, 11, 12) && PanelTail(15, 16, 17));

            JToken? Ref(JToken? handle) => references.SingleOrDefault(row => (long?)row["rid"] == (long?)handle?["rid"]);
            JToken? Step(int id) => steps.SingleOrDefault(step => (int?)step["id"] == id);
            bool Path(int[] ids) => ids.Zip(ids.Skip(1)).All(pair =>
                (int?)Step(pair.First)?["nextStepId"] == pair.Second);
            bool PanelTail(int button, int panelStep, int finish) =>
                HasHighlight(button, "/BusLockNode/TechTreeBtn") &&
                (string?)Step(panelStep)?["waitPanelOpenName"] == "FacTechTree" &&
                HasHighlight(finish, "/DetailNode/RelativeBtn") &&
                (!controller || (Action(button, "fac_region_upgrade_goto_tech_tree") && Action(finish, "tech_tree_detail_related_blackbox")));
            bool HasHighlight(int id, string suffix) =>
                Step(id)?["uiHighlightInfos"] is JArray highlights && highlights.Any(highlight =>
                    ((string?)highlight["path"])?.EndsWith(suffix, StringComparison.Ordinal) == true);
            bool Action(int id, string action)
            {
                var finish = Ref(Step(id)?["finishCondition"]);
                return MainGuideRule(finish, "OnPlayerActionTriggerOnly", gameplay + ".Conditions") &&
                    (string?)Constant(finish, "_actionId") == action;
            }
        }

        private static JToken? Constant(JToken? rule, string field)
        {
            var param = rule?["data"]?[field];
            return (int?)param?["paramSource"] == 0 ? param?["constValue"] : null;
        }

        private static bool HasCharacterLevelGuidePath(JToken asset, string name, JArray steps, JArray references, int? start)
        {
            const string gameplay = "Beyond.Gameplay";
            const string conditions = gameplay + ".Conditions";
            var controller = name == CharacterLevelGuide + "_ct";
            int[] approach = controller ? [3, 4, 5, 9, 10, 11, 12] : [3, 4, 5, 6, 7, 8];
            int[] upgrade = controller ? [13, 14, 15, 16, -1] : [9, 10, 11, 12, -1];
            int[] breakthrough = controller ? [17, 18, 19, -1] : [13, 14, 15, -1];
            var expectedIds = approach[..^1].Concat(upgrade[..^1]).Concat(breakthrough[..^1]);
            var origin = asset["$animestudio"];
            if (start != approach[0] || (int?)origin?["classId"] != 114 || (string?)origin["name"] != name ||
                (bool?)origin["managedReferencesRegistryFullyDecoded"] != true ||
                asset["stepInfos"]?["_keyData"] is not JArray keys || !keys.Values<int>().SequenceEqual(expectedIds) ||
                !steps.Select(step => (int?)step["id"]).SequenceEqual(expectedIds.Select(id => (int?)id)) ||
                asset["branchInfos"]?["_keyData"] is not JArray { Count: 1 } branchKeys || (int?)branchKeys[0] != approach[^1] ||
                asset["branchInfos"]?["_valueData"] is not JArray { Count: 1 } branches)
                return false;
            var branch = branches[0];
            if ((int?)branch["id"] != approach[^1] || (int?)branch["nextStepIfTrueId"] != upgrade[0] ||
                (int?)branch["nextStepIfFalseId"] != breakthrough[0] ||
                !MainGuideRule(Ref(branch["branchCondition"]), "CheckInCharInfoUpgradePanel", gameplay))
                return false;

            var byId = steps.ToDictionary(step => (int)step["id"]!);
            if (!Path(approach) || !Path(upgrade) || !Path(breakthrough))
                return false;
            foreach (var (id, step) in byId)
            {
                if ((string?)step["waitPanelOpenName"] != (id == approach[^2] ? "CharUpgrade" : ""))
                    return false;
                var finish = step["finishCondition"];
                var uiRule = controller ? id switch
                {
                    4 => ("OnPlayerActionTriggerOnly", "_actionId", "common_open_quick_menu_start"),
                    5 => ("OnQuickMenuSystemHover", "_systemId", "character"),
                    10 => ("OnPlayerActionTriggerOnly", "_actionId", "navigation_target_click"),
                    _ => default,
                } : default;
                if (uiRule.Item1 == null ? (long?)finish?["rid"] != -2 : !MatchesUiRule(finish, uiRule))
                    return false;
            }
            return true;

            JToken? Ref(JToken? handle) => references.SingleOrDefault(row => (long?)row["rid"] == (long?)handle?["rid"]);
            bool Path(int[] ids) => ids.Zip(ids.Skip(1)).All(pair => (int?)byId[pair.First]["nextStepId"] == pair.Second);
            bool MatchesUiRule(JToken? handle, (string Type, string Field, string Value) expected)
            {
                var rule = Ref(handle);
                return MainGuideRule(rule, expected.Type, conditions) && (string?)Constant(rule, expected.Field) == expected.Value;
            }
        }

        private static bool HasRefiningGuidePath(JToken asset, string name, JArray steps, JArray references, int? start, JToken? rule)
        {
            const string gameplay = "Beyond.Gameplay";
            const string conditions = gameplay + ".Conditions";
            const string ore = "item_originium_ore";
            var origin = asset["$animestudio"];
            var pathId = name == RefiningGuide ? 6983125943294637805L : -6259381569584525659L;
            if ((long?)origin?["pathId"] != pathId || (int?)origin["classId"] != 114 || (string?)origin["name"] != name ||
                (bool?)origin["managedReferencesRegistryFullyDecoded"] != true || start != 3 ||
                !MainRule(rule, "OnBuildingPanelOpen", conditions) ||
                (string?)Constant(rule, "_buildingId") != "furnance_1" || (int?)Constant(rule, "_needWaitAnimation") != 0 ||
                asset["stepInfos"]?["_keyData"] is not JArray keys || !keys.Values<int>().SequenceEqual(steps.Select(step => (int)step["id"]!)) ||
                !steps.Where(step => (int?)step["isKeyStep"] == 1).Select(step => (int)step["id"]!).SequenceEqual(new[] { 10, 18, 25 }) ||
                asset["branchInfos"]?["_keyData"] is not JArray branchKeys || !branchKeys.Values<int>().SequenceEqual(new[] { 7, 9 }) ||
                asset["branchInfos"]?["_valueData"] is not JArray { Count: 2 } branches)
                return false;

            var total = Branch(7, 8, 24);
            var bag = Branch(9, 10, 16);
            return MainRule(total, "PlayerHasItem", gameplay) && (string?)Constant(total, "_itemId") == ore &&
                (int?)Constant(total, "_comparer") == 3 && (int?)Constant(total, "_progressToCompare") == 1 &&
                MainRule(bag, "PlayerHasItemInItemBag", gameplay) && (string?)Constant(bag, "_itemId") == ore &&
                (int?)Constant(bag, "_compareOperator") == 3 && (int?)Constant(bag, "_targetItemCount") == 1 &&
                Path(3, 6, 7) && Path(8, 9) && Path(10, 12, 13, 14, 15, -1) && Path(16, 17, 18, 20, 21, 22, 23, -1) &&
                Path(24, 25, 27, -1) && CacheKey(10) && CacheKey(18) && (long?)Step(25)?["finishCondition"]?["rid"] == -2;

            JToken? Ref(JToken? handle) => references.SingleOrDefault(row => (long?)row["rid"] == (long?)handle?["rid"]);
            JToken? Step(int id) => steps.SingleOrDefault(step => (int?)step["id"] == id);
            bool Path(params int[] ids) =>
                ids.Take(ids.Length - 1).Select((id, index) => (int?)Step(id)?["nextStepId"] == ids[index + 1]).All(valid => valid);

            JToken? Branch(int id, int yes, int no)
            {
                var branch = branches.SingleOrDefault(entry => (int?)entry["id"] == id);
                return (int?)branch?["nextStepIfTrueId"] == yes && (int?)branch["nextStepIfFalseId"] == no
                    ? Ref(branch["branchCondition"]) : null;
            }

            bool CacheKey(int step)
            {
                var finish = Ref(Step(step)?["finishCondition"]);
                return MainRule(finish, "CombineCondition", gameplay) && (string?)finish?["data"]?["conditionEvalString"] == "{0}or{1}" &&
                    finish?["data"]?["subConditions"] is JArray { Count: 2 } alternatives &&
                    Cache(Ref(alternatives[0]), ore, true) && Cache(Ref(alternatives[1]), "item_crystal_shell", false);
            }

            static bool Cache(JToken? cache, string item, bool input) =>
                MainRule(cache, "OnFacCurMachineCacheAddItem", conditions) &&
                (string?)Constant(cache, "_itemId") == item && (int?)Constant(cache, "_num") == 5 &&
                (int?)Constant(cache, "_isIn") == (input ? 1 : 0);

            static bool MainRule(JToken? reference, string type, string ns) => RuleIs(reference, type, ns) &&
                (int?)reference?["data"]?["useCurrentScope"] == 0 && (int?)reference["data"]?["scopeMask"] == 1 &&
                (int?)reference["data"]?["useGraphScope"] == 1;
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

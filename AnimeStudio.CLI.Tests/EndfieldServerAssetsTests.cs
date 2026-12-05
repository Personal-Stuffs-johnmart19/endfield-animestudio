using System;
using System.IO;
using System.Linq;
using AnimeStudio.CLI;
using Newtonsoft.Json.Linq;

/// <summary>export-server-assets on a synthetic platform folder: declared types drive the conversion, configs merge.</summary>
internal static class EndfieldServerAssetsTests
{
    private static void TestEnemyPlacements(string root)
    {
        var json = Path.Combine(root, "enemy-placements");
        var registry = Path.Combine(json, "GameplayConfig", "WorldEntityRegistry.json");
        Write(registry, """
            {"worldEntityBriefInfos":{"2100000001":{"entityType":16,"detailId":"enemy_a"},"2100000002":{"entityType":16,"detailId":"enemy_b"}}}
            """);
        var main = Path.Combine(json, "LevelData", "sample", "sample_lv_data.json");
        var sub = Path.Combine(json, "LevelData", "sample", "sample_lv_data_sub_mission.json");
        Write(main, """
            {"levelIdNum":21,"enemies":[{"levelLogicId":2100000001,"entityDataIdKey":"enemy_a","createState":0,"level":15}]}
            """);
        Write(sub, """
            {"$root":"LevelData","data":{"levelIdNum":21,"enemies":[{"levelLogicId":2100000002,"entityDataIdKey":"enemy_b","createState":1,"level":80}]}}
            """);
        var rows = (JObject)EndfieldServerAssets.EnemyPlacements(json)["enemies"]!;
        Expect(rows.Count == 2, "enemy placements include sublevels");
        Expect((int?)rows["2100000001"]?["level"] == 15, "enemy placement keeps the authored level");
        Expect((int?)rows["2100000002"]?["createState"] == 1, "enemy placement keeps its initial create state");
        File.Copy(main, sub, true);
        Expect(Throws(() => EndfieldServerAssets.EnemyPlacements(json)), "duplicate enemy placements fail");
        File.Delete(sub);
        Expect(Throws(() => EndfieldServerAssets.EnemyPlacements(json)), "unmatched enemy registry rows fail");
    }

    public static void Run()
    {
        var root = Path.Combine(Path.GetTempPath(), "animestudio-server-assets-" + Guid.NewGuid().ToString("N"));
        try
        {
            var platform = Path.Combine(root, "pc");
            var server = Path.Combine(root, "server");
            WriteFixture(platform);
            TestQuestGuideRoutes(root, platform);
            TestValleyMapGuideRoute(root);
            TestDoodadHarvest(root);
            TestEnemyPlacements(root);
            TestFactoryLiquidBodies(root);
            TestFactoryPlots(root);
            TestQuestArrivals(root);
            TestValleyMaymay(root);
            TestValleySemyon(root);
            TestValleyAndreHandoff(root);
            TestValleyQinHandoff(root);
            TestValleyCommRepair(root);
            TestValleyCommFinale(root);
            TestValleyBridgeEncounter(root);
            TestValleyBridgeAftermath(root);
            TestValleyBridgeWave(root);
            TestValleyBridgeReturn(root);
            TestValleyBridgeInspection(root);
            TestValleyBridgeSurveyArrival(root);
            TestValleyBridgePower(root);
            TestValleyPassGrid(root);
            TestValleyPassRoadCount(root);
            TestValleyPassShelterChoices();
            TestValleyCampFightCount(root);
            TestValleyCampOutpostPrerequisite(root);
            TestValleySubPacPrerequisite(root);
            TestValleyBridgeRadioScript();
            TestValleyBridgeSwitchPower();
            TestRefiningDialogue(root);
            TestRefiningReturn(root);
            TestOrigocrustTurnIn();
            TestDirectorMessage();
            TestRefiningHandoffCallback();
            TestRefiningTravel();
            TestValleyBppcGate(root);
            TestValleyBppcArrival(root);
            TestValleyBppcInvestigation(root);
            TestValleyBppcCombat(root);
            TestValleyBppcCrew(root);
            TestValleyBppcAmbushActors();
            TestRefiningPlacement(root);
            TestValleyMining(root);
            TestGrinderPlacement();
            TestGrinderGuide();
            TestOpenGrinderGuide();
            TestRefiningProduction(root);
            TestRefiningGuide(root);
            TestMiningGuide();
            Write(Path.Combine(server, "assets", "tables", "FixtureTable.json"), "[]");
            Write(Path.Combine(server, "assets", "configs", "HandMade.json"), "{\"keep\":true}");
            // The server's code declares StageTable (a root struct with one field it lacks) and FixtureConst (a config).
            Write(Path.Combine(server, "gamesv", "src", "Assets", "Tables", "StageData.zig"),
                "pub const file = \"StageTable.json\";\n\nstage: i32,\nmissing: u32,\noptional: ?u32 = null,\n\ntest {}\n");
            Write(Path.Combine(server, "gamesv", "src", "Assets", "configs", "FixtureConst.zig"), "pub const file = \"FixtureConst.json\";\n\ntotalBagSlotNum: u32,\n");

            var declarations = EndfieldServerAssets.Declarations(server);
            Expect(declarations.Select(d => (d.Name, d.IsConfig)).SequenceEqual(new[] { ("FixtureConst", true), ("StageTable", false) }), "declared tables and configs are found");
            Expect(declarations[1].Fields.SequenceEqual(new[] { "stage", "missing" }), "fields with defaults aren't required");

            var result = EndfieldServerAssets.Export(platform, server, Array.Empty<string>(), new[] { "TeleportValidationDataTable", "LevelConfigTable", "NpcProxyDefinitions", "MissionGuideBindings", "LevelScriptVolumes", "SnsDialogGraph", "ChapterSkipRoutes", "DialogContracts", "EquipmentTurnInRoutes", "ValleyPacPlacement", "ValleyRelayTutorial" });
            var equipment = JObject.Parse(File.ReadAllText(Path.Combine(server, "assets", "configs", "EquipmentTurnInRoutes.json")));
            Expect(equipment["routes"] is JObject { Count: 0 }, "equipment route export has an empty map for a version without equipment hand-ins");
            var pac = JObject.Parse(File.ReadAllText(Path.Combine(server, "assets", "configs", "ValleyPacPlacement.json")));
            Expect(pac["placement"]?.Type == JTokenType.Null, "Valley PAC export has no route if the mission is absent");
            var relay = JObject.Parse(File.ReadAllText(Path.Combine(server, "assets", "configs", "ValleyRelayTutorial.json")));
            Expect(relay["tutorial"]?.Type == JTokenType.Null, "Valley relay tutorial export allows a release without Valley Reboot");
            Expect(result.Tables.SequenceEqual(new[] { "FixtureTable", "StageTable" }), "existing and declared tables are written");
            Expect(result.Added.SequenceEqual(new[] { "FixtureConst", "StageTable" }), "declared files that weren't there are reported");

            var report = EndfieldServerAssets.Check(server);
            Expect(report.Problems.SequenceEqual(new[] { "assets/tables/StageTable.json: 'missing' is missing from 1 of 1 rows" }), "a missing required field is reported");
            Expect(report.Unread.Contains("assets/tables/FixtureTable.json") && !report.Unread.Contains("assets/tables/StageTable.json"), "files no code reads are listed");
            Expect(EndfieldServerAssets.Export(platform, server, Array.Empty<string>(), Array.Empty<string>(), declared: false).Added.Count == 0, "--no-declared adds nothing");
            Expect(result.Kept.SequenceEqual(new[] { "assets/configs/HandMade.json" }), "a config without a recipe is kept and reported");

            var table = JArray.Parse(File.ReadAllText(Path.Combine(server, "assets", "tables", "FixtureTable.json")));
            var row = (JObject)table.Single();
            Expect((string)row["Key"]! == "chr_a", "a string-keyed root map becomes a Key/Value list");
            var value = (JObject)row["Value"]!;
            Expect((string)value["name"]! == "Alpha" && (string)value["noName"]! == "", "I18nText resolves to English; id 0 is empty");
            Expect(value["scale"]!.ToString(Newtonsoft.Json.Formatting.None) == "0.33", "float fields are written as shortest binary32 text");
            Expect(value["precise"]!.ToString(Newtonsoft.Json.Formatting.None) == "0.33000001311302185", "double fields keep their value");
            var levels = (JArray)value["levels"]!;
            Expect(levels[0]["Key"]!.Type == JTokenType.Integer && (int)levels[0]["Key"]! == 2 && (string)levels[0]["Value"]![0]! == "Beta",
                "a map<int,array<I18nText>> field keeps integer keys and converts its values");
            Expect(((JArray)value["empty"]!).Count == 0, "an empty map is an empty list");
            Expect((string)value["extra"]! == "kept", "an undeclared field is copied");

            var stages = JArray.Parse(File.ReadAllText(Path.Combine(server, "assets", "tables", "StageTable.json")));
            Expect(stages[0]["Key"]!.Type == JTokenType.Integer, "an int-keyed root map keeps integer keys");

            var teleports = (JObject)JObject.Parse(File.ReadAllText(Path.Combine(server, "assets", "configs", "TeleportValidationDataTable.json")))["teleportValidationDatas"]!;
            Expect(teleports.Properties().Select(p => p.Name).SequenceEqual(new[] { "TpForGd_a", "TpForLs_b" }), "object and pair-list teleport tables merge");
            var levelsConfig = JObject.Parse(File.ReadAllText(Path.Combine(server, "assets", "configs", "LevelConfigTable.json")));
            Expect(levelsConfig.Properties().Select(p => p.Name).SequenceEqual(new[] { "map01", "map02" }) && (int)levelsConfig["map02"]!["m_idNum"]! == 2,
                "level configs are unwrapped and keyed by m_id");
            Expect(File.ReadAllText(Path.Combine(server, "assets", "configs", "HandMade.json")) == "{\"keep\":true}", "the kept config is untouched");
            var interactives = EndfieldServerAssets.InteractiveTemplates(Path.Combine(platform, "files", "JsonData", "Data", "Json", "Interactive", "InteractiveData"));
            Expect(interactives.Properties().Select(p => p.Name).SequenceEqual(new[] { "int_camp", "int_camp_small", "int_chest" }), "interactive templates and their variants are listed");
            var saved = (JObject)interactives["int_camp_small"]!["saveProperties"]![0]!;
            Expect((string)saved["key"]! == "state" && (int)saved["id"]! == 1 && (int)saved["type"]! == 3 && (long)saved["default"]! == 0, "a variant has its base's saved properties");
            Expect((long)interactives["int_chest"]!["saveProperties"]![0]!["default"]! == 1, "saved defaults keep their raw value");
            var levelData = Path.Combine(platform, "files", "JsonData", "Data", "Json", "LevelData");
            var rewards = (JObject)EndfieldServerAssets.InteractiveRewards(levelData)["rewardIds"]!;
            Expect(rewards.Count == 1 && (string)rewards["100010036"]! == "reward_chest_36", "placed interactives' reward_id are keyed by levelLogicId");
            Write(Path.Combine(levelData, "map01", "map01_lv_data_sub_02.json"), """
                {"$root": "Beyond_Gameplay_LevelData", "data": {"interactives": [{"levelLogicId": 100010036, "properties": [{"key": "reward_id", "value": {"type": 7, "valueArray": [{"valueString": "other"}]}}]}]}}
                """);
            Expect(Throws(() => EndfieldServerAssets.InteractiveRewards(levelData)), "an instance naming two rewards fails");
            File.Delete(Path.Combine(levelData, "map01", "map01_lv_data_sub_02.json"));
            var chestPath = Path.Combine(levelData, "map02_lv001", "map02_lv001_lv_data_sub_01.json");
            var chestLevel = JObject.Parse("""
                {"$root":"Beyond_Gameplay_LevelData","data":{"interactives":[{
                  "levelLogicId":10100023213,"entityDataIdKey":"int_trchest_equip","createState":0,
                  "belongLevelScriptId":0,"dependencyGroupId":0,"isClientOnly":false,
                  "progressLockCondition":{"$type":"Beyond_Gameplay_SimpleConditionCheckQuestState","compareOperator":0,"compareTarget":3,"questId":"e5m1_q#4"},
                  "properties":[{"key":"reward_id","value":{"type":7,"valueArray":[{"valueString":"reward_gear"}]}}]
                }]}}
                """);
            Write(chestPath, chestLevel.ToString());
            var chestRewards = EndfieldServerAssets.InteractiveRewards(levelData);
            Expect((string)chestRewards["questLocks"]!["10100023213"]!["questId"]! == "e5m1_q#4", "gear chest retains its authored quest lock");
            chestLevel["data"]!["interactives"]![0]!["progressLockCondition"]!["compareOperator"] = 1;
            Write(chestPath, chestLevel.ToString());
            Expect(Throws(() => EndfieldServerAssets.InteractiveRewards(levelData)), "changed gear chest admission fails export");
            File.Delete(chestPath);
            var jingyuPath = Path.Combine(levelData, "map02_lv002", "map02_lv002_lv_data_sub_01.json");
            var jingyuActors = new JArray();
            foreach (var fixture in new[]
            {
                (22800010001L, "int_trchest_common", 0, 0),
                (22800010002L, "int_trchest_common_high", 0, 0),
                (22800010003L, "int_trchest_common_gorgeous", 1, 0),
                (22800010004L, "int_collection_common", 0, 0),
                (22800010005L, "int_trchest_common_high", 0, 1),
            })
            {
                var actor = (JObject)chestLevel["data"]!["interactives"]![0]!.DeepClone();
                actor["levelLogicId"] = fixture.Item1;
                actor["entityDataIdKey"] = fixture.Item2;
                actor["createState"] = fixture.Item3;
                actor["isLocked"] = false;
                actor["progressLockCondition"]!["compareOperator"] = fixture.Item4;
                actor["progressLockCondition"]!["questId"] = "e5m3_q#3";
                jingyuActors.Add(actor);
            }
            Write(jingyuPath, new JObject { ["$root"] = "Beyond_Gameplay_LevelData", ["data"] = new JObject { ["interactives"] = jingyuActors } }.ToString());
            var scriptPath = Path.Combine(levelData, "map02_lv002", "map02_lv002_lv_data_sub_02.json");
            Write(scriptPath, """{"$root":"Beyond_Gameplay_LevelData","data":{"levelScripts":[{"refWorldEntityIdList":[22800010002]}]}}""");
            var jingyuRewards = EndfieldServerAssets.InteractiveRewards(levelData);
            var locks = (JObject)jingyuRewards["questLocks"]!;
            Expect(locks.Count == 1 && (string)locks["22800010001"]!["missionId"]! == "e5m3" &&
                (string)locks["22800010001"]!["questId"]! == "e5m3_q#3", "only direct ordinary Jingyu chests get the authored gate");
            Expect(((JObject)jingyuRewards["rewardIds"]!).Count == 6, "excluded actors retain their existing reward bindings");
            File.Delete(jingyuPath);
            File.Delete(scriptPath);
            var valleyPath = Path.Combine(levelData, "map01_lv003", "map01_lv003_lv_data_sub_01.json");
            var valleyActor = (JObject)jingyuActors[0]!.DeepClone();
            valleyActor["levelLogicId"] = 300001877;
            valleyActor["progressLockCondition"] = JObject.Parse("""
                {"$type":"Beyond_Gameplay_SimpleConditionCheckMissionState","compareOperator":0,"compareTarget":3,"missionId":"e1m9"}
                """);
            var scriptedActor = (JObject)valleyActor.DeepClone();
            scriptedActor["levelLogicId"] = 300140001;
            var earlierState = (JObject)valleyActor.DeepClone();
            earlierState["levelLogicId"] = 300001879;
            earlierState["progressLockCondition"]!["compareTarget"] = 2;
            Write(valleyPath, new JObject
            {
                ["$root"] = "Beyond_Gameplay_LevelData",
                ["data"] = new JObject
                {
                    ["interactives"] = new JArray(valleyActor, scriptedActor, earlierState),
                    ["levelScripts"] = JArray.Parse("""[{"refWorldEntityIdList":[300140001]}]""")
                }
            }.ToString());
            var valleyRewards = EndfieldServerAssets.InteractiveRewards(levelData);
            var missionLocks = (JObject)valleyRewards["missionLocks"]!;
            Expect(missionLocks.Count == 1 && (string)missionLocks["300001877"]! == "e1m9",
                "only the direct scene 3 chest with an exact mission completion predicate is gated");
            Expect(((JObject)valleyRewards["rewardIds"]!).Count == 4, "scripted and other states keep their reward bindings");
            var wulingPath = Path.Combine(levelData, "map02_lv003", "map02_lv003_lv_data_sub_01.json");
            var wulingActor = (JObject)valleyActor.DeepClone();
            wulingActor["levelLogicId"] = 23300000044;
            wulingActor["progressLockCondition"]!["missionId"] = "e7m1";
            var wulingScripted = (JObject)wulingActor.DeepClone();
            wulingScripted["levelLogicId"] = 23300000327;
            var wulingOtherFamily = (JObject)wulingActor.DeepClone();
            wulingOtherFamily["levelLogicId"] = 23300000046;
            wulingOtherFamily["progressLockCondition"]!["missionId"] = "e7m2";
            Write(wulingPath, new JObject
            {
                ["$root"] = "Beyond_Gameplay_LevelData",
                ["data"] = new JObject
                {
                    ["interactives"] = new JArray(wulingActor, wulingScripted, wulingOtherFamily),
                    ["levelScripts"] = JArray.Parse("""[{"refWorldEntityIdList":[23300000327]}]""")
                }
            }.ToString());
            var both = (JObject)EndfieldServerAssets.InteractiveRewards(levelData)["missionLocks"]!;
            Expect(both.Count == 2 && (string)both["300001877"]! == "e1m9" && (string)both["23300000044"]! == "e7m1",
                "the two audited mission families retain separate authored missions without scripted or other chests");
            var valleyOutpostPath = Path.Combine(levelData, "map01_lv007", "map01_lv007_lv_data_sub_01.json");
            var outpostActors = new JArray();
            foreach (var (id, requiredMission) in new[] { (2800001460L, "e2m8d5"), (2800220007L, "e3m3"), (2800001461L, "e11m1") })
            {
                var actor = (JObject)valleyActor.DeepClone();
                actor["levelLogicId"] = id;
                actor["progressLockCondition"]!["missionId"] = requiredMission;
                outpostActors.Add(actor);
            }
            Write(valleyOutpostPath, new JObject
            {
                ["$root"] = "Beyond_Gameplay_LevelData",
                ["data"] = new JObject { ["interactives"] = outpostActors }
            }.ToString());
            var outpost = (JObject)EndfieldServerAssets.InteractiveRewards(levelData)["missionLocks"]!;
            Expect(outpost.Count == 4 && (string)outpost["2800001460"]! == "e2m8d5" &&
                (string)outpost["2800220007"]! == "e3m3" && outpost["2800001461"] == null,
                "separate audited missions can gate chests in the same scene, without admitting another scene's mission");
            File.Delete(valleyOutpostPath);
            var valleyOpeningPath = Path.Combine(levelData, "map01_lv001", "map01_lv001_lv_data_sub_01.json");
            var oldDamPath = Path.Combine(levelData, "map02_lv008", "map02_lv008_lv_data_sub_01.json");
            var firstStoryChest = (JObject)jingyuActors[0]!.DeepClone();
            firstStoryChest["levelLogicId"] = 2100010036UL;
            firstStoryChest["progressLockCondition"]!["questId"] = "e1m1_q#46";
            var damStoryChest = (JObject)firstStoryChest.DeepClone();
            damStoryChest["levelLogicId"] = 23100240105UL;
            var damMissionChest = (JObject)valleyActor.DeepClone();
            damMissionChest["levelLogicId"] = 23100240224UL;
            damMissionChest["progressLockCondition"]!["missionId"] = "e11m1";
            Write(valleyOpeningPath, new JObject
            {
                ["$root"] = "Beyond_Gameplay_LevelData",
                ["data"] = new JObject { ["interactives"] = new JArray(firstStoryChest) }
            }.ToString());
            Write(oldDamPath, new JObject
            {
                ["$root"] = "Beyond_Gameplay_LevelData",
                ["data"] = new JObject { ["interactives"] = new JArray(damStoryChest, damMissionChest) }
            }.ToString());
            var openingLocks = EndfieldServerAssets.InteractiveRewards(levelData);
            var openingQuests = (JObject)openingLocks["questLocks"]!;
            Expect(openingQuests.Count == 2 && (string)openingQuests["2100010036"]!["questId"]! == "e1m1_q#46" &&
                (string)openingQuests["23100240105"]!["questId"]! == "e1m1_q#46" &&
                (string)openingLocks["missionLocks"]!["23100240224"]! == "e11m1",
                "both opening quest scopes retain exact predicates alongside a different Old Dam mission lock");
            File.Delete(valleyOpeningPath);
            File.Delete(oldDamPath);
            var valleyPassPath = Path.Combine(levelData, "map01_lv006", "map01_lv006_lv_data_sub_01.json");
            var valleyPassActors = new JArray();
            foreach (var (id, questId, createState) in new[]
            {
                (3500021873L, "e2m5d5_q#13", 0),
                (3500021874L, "e2m5d5_q#2", 0),
                (3500021875L, "e2m5d5_q#13", 1),
            })
            {
                var actor = (JObject)jingyuActors[0]!.DeepClone();
                actor["levelLogicId"] = id;
                actor["createState"] = createState;
                actor["progressLockCondition"]!["questId"] = questId;
                valleyPassActors.Add(actor);
            }
            Write(valleyPassPath, new JObject
            {
                ["$root"] = "Beyond_Gameplay_LevelData",
                ["data"] = new JObject { ["interactives"] = valleyPassActors }
            }.ToString());
            var passQuests = (JObject)EndfieldServerAssets.InteractiveRewards(levelData)["questLocks"]!;
            Expect(passQuests.Count == 1 && (string)passQuests["3500021873"]!["missionId"]! == "e2m5d5" &&
                (string)passQuests["3500021873"]!["questId"]! == "e2m5d5_q#13",
                "the audited Valley Pass quest is exported without other quests or disabled actors");
            File.Delete(valleyPassPath);
            var levelJsonDir = Path.GetDirectoryName(levelData)!;
            var coreScopePath = Path.Combine(levelJsonDir, "LevelConfig", "map02_lv001.json");
            var coreOwnerPath = Path.Combine(levelJsonDir, "MissionRuntimeAsset", "e5m1.json");
            Write(coreScopePath, """{"m_idNum":101,"m_scope":1,"m_isSeamless":true,"m_isDimensionLevel":false}""");
            Write(coreOwnerPath, """{"missionId":"e5m1","questDic":{"e5m1_q#4":{}}}""");
            var coreActors = new JArray();
            foreach (var (actorId, questName) in new[] { (10100020762UL, "e5m1_q#4"), (10100020763UL, "e5m1_q#4"), (10100020764UL, "e5m1_q#missing") })
            {
                var actor = (JObject)jingyuActors[0]!.DeepClone();
                actor["levelLogicId"] = actorId;
                actor["progressLockCondition"]!["questId"] = questName;
                coreActors.Add(actor);
            }
            Write(chestPath, new JObject { ["data"] = new JObject { ["interactives"] = coreActors }, ["$root"] = "Beyond_Gameplay_LevelData" }.ToString());
            var crossScopeScriptPath = Path.Combine(levelData, "map01", "map01_lv_data_sub_02.json");
            Write(crossScopeScriptPath, """{"levelScripts":[{"refWorldEntityIdList":[10100020763]}]}""");
            var coreExport = EndfieldServerAssets.InteractiveRewards(levelData);
            var coreLocks = (JObject)coreExport["questLocks"]!;
            Expect(coreLocks.Count == 1 && (string)coreLocks["10100020762"]!["missionId"]! == "e5m1" &&
                (string)coreLocks["10100020762"]!["questId"]! == "e5m1_q#4",
                "bulk quest placement export requires the actual authored owner and excludes cross-level script references");
            var coreRewardIds = (JObject)coreExport["rewardIds"]!;
            Expect((string?)coreRewardIds["10100020762"] == (string?)coreActors[0]!["properties"]![0]!["value"]!["valueArray"]![0]!["valueString"] &&
                coreRewardIds.ContainsKey("10100020763") && coreRewardIds.ContainsKey("10100020764"),
                "all three fixture actors retain their reward bindings independently of other scenes");
            File.Delete(crossScopeScriptPath);
            File.Delete(chestPath);
            File.Delete(coreOwnerPath);
            File.Delete(coreScopePath);
            File.Delete(wulingPath);
            File.Delete(valleyPath);
            var missions = (JObject)EndfieldServerAssets.MissionDefinitions(Path.Combine(platform, "files", "JsonData", "Data", "Json", "MissionRuntimeAsset"))["missions"]!;
            var mission = (JObject)missions["x1m1"]!;
            Expect(missions.Count == 1 && (int)mission["acceptMode"]! == 3 && (string)mission["acceptLevelId"]! == "map02" && (string)mission["rewardId"]! == "reward_mission_x1m1",
                "a mission takes its accept mode and accept level from its meta file");
            var quests = (JArray)mission["quests"]!;
            var first = (JObject)quests[0]!["objectives"]![0]!;
            Expect((string)quests[0]!["id"]! == "x1m1_q#1" && (string)first["id"]! == "aa" && (long)first["target"]! == 3 && (bool)first["server"]!,
                "a server placeholder objective keeps its id and target");
            var second = (JObject)quests[1]!["objectives"]![0]!;
            Expect((string)quests[1]!["prev"]![0]! == "x1m1_q#1" && (long)second["target"]! == 1 && !(bool)second["server"]! && (string)second["subIds"]![0]! == "cc",
                "a combined objective lists its nested conditions and defaults to target 1");
            Expect((string)mission["acceptDialogId"]! == "dlg_x1m1_1" && (int)mission["acceptFinishId"]! == 2, "an NPC mission keeps its accept dialog");
            var guides = JObject.Parse(File.ReadAllText(Path.Combine(server, "assets", "configs", "MissionGuideBindings.json")));
            var hook = guides["hooks"]!.Single();
            Expect((string)hook["questId"]! == "x1m1_q#1" && (int)hook["trigger"]! == 2 && (int)hook["rootActionId"]! == 8 &&
                (int)hook["actionId"]! == 9 && (bool)hook["startsGuide"]! && (string)hook["groupId"]! == "guide_fixture",
                "a guide action linked from a quest hook keeps its root, action, trigger and group");
            var guideCondition = guides["objectives"]!.Single();
            Expect((string)guideCondition["objectiveId"]! == "bb" && (string)guideCondition["conditionId"]! == "cc" &&
                (string)guideCondition["groupId"]! == "guide_fixture" && (int)guideCondition["completeType"]! == 0,
                "a nested guide condition keeps its own ID and the containing objective ID");
            var dialogs = EndfieldServerAssets.DialogIds(Path.Combine(platform, "files", "JsonData", "Data", "Json", "GameplayConfig", "DialogIdTable.json"));
            Expect((int)dialogs["dialogs"]!["dlg_x1m1_1"]! == 8 && (int)dialogs["options"]!["option_dlg_x1m1_1_1_001"]! == 3, "dialog and option numbers are kept");
            var contracts = JObject.Parse(File.ReadAllText(Path.Combine(server, "assets", "configs", "DialogContracts.json")));
            var contract = contracts["dialogs"]!["8"]!;
            Expect(contract["finishes"]!.Values<int>().SequenceEqual(new[] { 0, 1 }) && contract["options"]!.Values<int>().SequenceEqual(new[] { 3 }),
                "dialog ownership includes managed default finishes and explicit nested-dialog finishes");
            Expect((string)contract["submissions"]![0]!["submitId"]! == "submit_fixture" && (string)contract["submissions"]![0]!["questId"]! == "x1m1_q#2" &&
                (string)contracts["unresolved"]![0]!["dialogId"]! == "dlg_missing", "the manifest binds submissions and exposes missing graph coverage");
            var scripts = (JObject)EndfieldServerAssets.LevelScripts(levelData)["scripts"]!;
            Expect(scripts.Count == 1 && (int)scripts["100010002"]!["levelIdNum"]! == 1 && (int)scripts["100010002"]!["maxStage"]! == 2 && (int)scripts["100010002"]!["properties"]!["is_open"]! == 6,
                "level scripts keep their level, stages and property ids");
            var volumes = JObject.Parse(File.ReadAllText(Path.Combine(server, "assets", "configs", "LevelScriptVolumes.json")));
            Expect((int)volumes["scripts"]!["100010002"]!["80001"]! == 0 && (int)volumes["scripts"]!["100010002"]!["80002"]! == 1,
                "level-script volumes keep both unlimited and one-time entries in the same script");
            var sns = JObject.Parse(File.ReadAllText(Path.Combine(server, "assets", "configs", "SnsDialogGraph.json")));
            var node = sns["dialogs"]!["sns_fixture"]!["nodes"]!["1"]!;
            Expect((int)sns["startContentId"]! == 1 && (int)node["choices"]!["5"]! == -1 && node["content"] == null,
                "SNS branch targets use numeric choices and omit presentation text");
            var binding = sns["bindings"]!.Single();
            Expect((string)binding["questId"]! == "x1m1_q#1" && (string)binding["conditionId"]! == "aa" &&
                (string)binding["levelId"]! == "map01" && (string)binding["dialogId"]! == "sns_fixture", "SNS objective attribution is preserved");
            var routes = JObject.Parse(File.ReadAllText(Path.Combine(server, "assets", "configs", "ChapterSkipRoutes.json")));
            var skip = routes["routes"]!["skip_fixture"]!;
            Expect((string)skip["missionId"]! == "x1m1" && (int)skip["chapterMask"]! == 2 &&
                (string)skip["buildings"]!["facility_fixture"]! == "domain_fixture", "chapter skip joins its destination mask and facility restriction");
            Expect((string)skip["rewardId"]! == "" && (string)skip["previewRewardId"]! == "preview_fixture" &&
                (int)skip["conditions"]![0]!["parameters"]![2]!["valueIntList"]![0]! == 3 && (string)skip["timeRanges"]![0]!["openTime"]! == "2026/7/16 7:00:00",
                "chapter skip preserves the prerequisite, the authored clock and the separate reward preview");
            var constant = JObject.Parse(File.ReadAllText(Path.Combine(server, "assets", "configs", "FixtureConst.json")));
            Expect((int)constant["totalBagSlotNum"]! == 35 && (string)constant["title"]! == "Alpha", "a root-bean table is written as a config object");

            var proxyConfig = JObject.Parse(File.ReadAllText(Path.Combine(server, "assets", "configs", "NpcProxyDefinitions.json")));
            var proxies = (JObject)proxyConfig["proxies"]!;
            Expect(proxies.Properties().Select(p => p.Name).SequenceEqual(new[] { "npc_identity", "npc_placed" }),
                "NPC proxy identities are sorted by authored ID");
            Expect((int)proxies["npc_identity"]!["proxyNumId"]! == 9 && proxies["npc_identity"]!["placement"] == null,
                "an identity with no placement keeps its numeric ID and has no placement");
            var placed = (JObject)proxies["npc_placed"]!;
            Expect((string)placed["placement"]!["levelId"]! == "map01" &&
                placed["dialogueVariants"]!.Select(row => (string)row["dialogId"]!).SequenceEqual(new[] { "dlg_second", "dlg_first" }),
                "the placement joins by proxy ID and dialogue variants keep their authored order");
            var extraPath = Path.Combine(platform, "files", "JsonData", "Data", "Json", "GameplayConfig", "NpcProxyExDataTable.json");
            var extra = JObject.Parse(File.ReadAllText(extraPath));
            var original = extra.ToString();
            extra["proxyNumId2Str"]!["11"] = "npc_placed";
            Write(extraPath, extra.ToString());
            Expect(Throws(() => EndfieldServerAssets.NpcProxyDefinitions(Path.GetDirectoryName(extraPath)!)),
                "multiple numbers for one NPC proxy are rejected");
            Write(extraPath, original);

            // A table the export does not have fails the run before anything is replaced.
            var before = File.ReadAllText(Path.Combine(server, "assets", "tables", "FixtureTable.json"));
            File.Delete(Path.Combine(platform, "files", "Table", "Table", "StageTable.json"));
            Expect(Throws(() => EndfieldServerAssets.Export(platform, server, Array.Empty<string>(), Array.Empty<string>())), "a missing table fails");
            Expect(File.ReadAllText(Path.Combine(server, "assets", "tables", "FixtureTable.json")) == before, "a failed run replaces nothing");
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

    /// <summary>A platform folder with two tables, their schemas, the English text table and three JsonData configs.</summary>
    private static void TestQuestGuideRoutes(string root, string platform)
    {
        var source = Path.Combine(root, "mission-fixture");
        var guideAssets = Path.Combine(root, "converted-guide-fixture");
        var server = Path.Combine(root, "guide-server");
        var missions = Path.Combine(platform, "files", "JsonData", "Data", "Json", "MissionRuntimeAsset");
        Expect(EndfieldServerAssets.QuestGuideRoutes(source, guideAssets)["routes"] is JObject { Count: 0 }, "older releases can omit the guide quest");
        Write(Path.Combine(missions, "f1m20.json"), """
            {"missionId":"f1m20","levelId":"fixture", "questDic":{"f1m20_q#5":{},
              "f1m20_q#3":{"prevQuestIdList":["f1m20_q#5"],"rewardId":"","objectiveConditionNum":1,"objectiveList":[{"condition":{
                "$type":"Beyond.Gameplay.CheckGuideGroupComplete, Gameplay.Beyond","uniqueId":"guide_fixture",
                "_guideGroupId":{"constValue":"guide_group_equip_enhance"},"_completeType":{"constValue":0}
              }}]}}}
            """);
        const string guide = """
            {"m_Name":"guide_group_equip_enhance","guideScope":1,
              "groupInfo":{"id":"guide_group_equip_enhance","clientOnly":0,"type":1,"autoAcceptWhenComplete":0,
                "startStepNodeId":2,"startCondition":{"rid":7},"closeCondition":{"rid":-2},"autoCloseCondition":{"rid":-2}},
              "stepInfos":{"_valueData":[{"id":2,"isKeyStep":0,"waitPanelOpenName":"EquipTech"}]},
              "references":{"RefIds":[{"rid":7,"type":{"class":"OnUIPanelOpen","ns":"Beyond.Gameplay.Conditions","asm":"Gameplay.Beyond"},
                "data":{"exactTypeTreeDecoded":true,"_panelId":{"paramSource":0,"constValue":"EquipTech"}}}]}}
            """;
        var asset = Path.Combine(guideAssets, "guide_group_equip_enhance_p01.json");
        Write(asset, guide);
        var controller = Path.Combine(guideAssets, "guide_group_equip_enhance_ct_p02.json");
        var controllerGuide = guide.Replace("\"m_Name\":\"guide_group_equip_enhance\"", "\"m_Name\":\"guide_group_equip_enhance_ct\"");
        Expect(Throws(() => EndfieldServerAssets.QuestGuideRoutes(missions, guideAssets)), "a missing controller asset blocks guide publication");
        Write(controller, controllerGuide);
        EndfieldServerAssets.Export(platform, server, Array.Empty<string>(), new[] { "QuestGuideRoutes" }, guideAssets: guideAssets);
        var result = JObject.Parse(File.ReadAllText(Path.Combine(server, "assets", "configs", "QuestGuideRoutes.json")));
        var route = result["routes"]!["guide_group_equip_enhance"]!;
        Expect((string)route["conditionId"]! == "guide_fixture" && (string)route["predecessor"]! == "f1m20_q#5",
            "guide route uses the authored condition and predecessor");
        Write(controller, controllerGuide.Replace("\"isKeyStep\":0", "\"isKeyStep\":1"));
        Expect(Throws(() => EndfieldServerAssets.QuestGuideRoutes(missions, guideAssets)), "unsupported controller key step blocks guide publication");
        File.Delete(Path.Combine(missions, "f1m20.json"));

        Write(Path.Combine(missions, "e1m1.json"), """
            {"missionId":"e1m1","levelId":"fixture","questDic":{"e1m1_q#39":{},
              "e1m1_q#42":{"prevQuestIdList":["e1m1_q#39"],"rewardId":"","objectiveConditionNum":1,"objectiveList":[{"condition":{
                "$type":"Beyond.Gameplay.CheckGuideGroupComplete, Gameplay.Beyond","uniqueId":"team_fixture",
                "_guideGroupId":{"constValue":"guide_group_team"},"_completeType":{"constValue":0}
              }}]}}}
            """);
        const string teamGuide = """
            {"m_Name":"guide_group_team","guideScope":1,
              "groupInfo":{"id":"guide_group_team","clientOnly":0,"type":1,"autoAcceptWhenComplete":0,
                "startStepNodeId":2,"startCondition":{"rid":7},"closeCondition":{"rid":8},"autoCloseCondition":{"rid":-2}},
              "stepInfos":{"_valueData":[{"id":2,"nextStepId":3,"isKeyStep":0},{"id":3,"nextStepId":-1,"isKeyStep":1}]},
              "branchInfos":{"_valueData":[]},
              "references":{"RefIds":[{"rid":7,"type":{"class":"InMainHud","ns":"Beyond.Gameplay","asm":"Gameplay.Beyond"},
                "data":{"exactTypeTreeDecoded":true}},{"rid":8,"type":{"class":"CheckCharInMainTeam","ns":"Beyond.Gameplay","asm":"Gameplay.Beyond"},
                "data":{"exactTypeTreeDecoded":true,"_charId":{"paramSource":0,"constValue":"fixture_char"}}}]}}
            """;
        foreach (var variant in new[] { "", "_ct", "_mb" })
            Write(Path.Combine(guideAssets, $"guide_group_team{variant}_p03.json"),
                teamGuide.Replace("\"m_Name\":\"guide_group_team\"", $"\"m_Name\":\"guide_group_team{variant}\""));
        var teamRoute = EndfieldServerAssets.QuestGuideRoutes(missions, guideAssets)["routes"]!["guide_group_team"]!;
        Expect((bool)teamRoute["keyStep"]! && (string)teamRoute["closeCharacter"]! == "fixture_char",
            "the Team route carries its key step and current-team close condition");
        Write(Path.Combine(guideAssets, "guide_group_team_p03.json"), teamGuide.Replace("\"nextStepId\":3", "\"nextStepId\":-1"));
        Expect(Throws(() => EndfieldServerAssets.QuestGuideRoutes(missions, guideAssets)), "a step graph cannot bypass its exported key step");
        File.Delete(Path.Combine(missions, "e1m1.json"));
    }

    private static void TestValleyMapGuideRoute(string root)
    {
        var missions = Path.Combine(root, "valley-map-missions");
        var guideAssets = Path.Combine(root, "valley-map-guides");
        Write(Path.Combine(missions, "e1m2.json"), """
            {"missionId":"e1m2","levelId":"map01_lv001","mainPathQuests":["e1m2_q#15","e1m2_q#24"],
              "questDic":{"e1m2_q#15":{},"e1m2_q#24":{"prevQuestIdList":["e1m2_q#15"],"rewardId":"","objectiveConditionNum":1,
                "objectiveList":[{"condition":{"$type":"Beyond.Gameplay.CheckGuideGroupComplete, Gameplay.Beyond",
                "uniqueId":"e65bd433","_guideGroupId":{"constValue":"guide_group_map"},"_completeType":{"constValue":0}}}]}}}
            """);
        const string guide = """
            {"m_Name":"guide_group_map","guideScope":1,
              "groupInfo":{"id":"guide_group_map","type":1,"clientOnly":0,"autoAcceptWhenComplete":0,"startStepNodeId":2,
                "startCondition":{"rid":1},"closeCondition":{"rid":2},"autoCloseCondition":{"rid":-2}},
              "stepInfos":{"_keyData":[2,3,4,5,6,7,8,10,11,12,14,15],"_valueData":[
                {"id":2,"nextStepId":3,"isKeyStep":0},
                {"id":3,"nextStepId":4,"isKeyStep":0,"waitPanelOpenName":"Watch"},
                {"id":4,"nextStepId":5,"isKeyStep":0},
                {"id":5,"nextStepId":6,"isKeyStep":0},
                {"id":6,"nextStepId":7,"isKeyStep":0},
                {"id":7,"nextStepId":8,"isKeyStep":0,"waitPanelOpenName":"RegionMap3D"},
                {"id":8,"nextStepId":9,"isKeyStep":1,"waitPanelOpenName":"Map"},
                {"id":10,"nextStepId":11,"isKeyStep":0},
                {"id":11,"nextStepId":12,"isKeyStep":0,"startActionId":13},
                {"id":12,"nextStepId":-1,"isKeyStep":0,"uiHighlightInfos":[
                  {"path":"MapMarkDetailHubPanel/MapMarkDetailCommon/RightNode/Layout/BtnGroup/BigBtn"}]},
                {"id":14,"nextStepId":15,"isKeyStep":0,"startActionId":16},
                {"id":15,"nextStepId":-1,"isKeyStep":0,"uiHighlightInfos":[
                  {"path":"MapMarkDetailHubPanel/MapMarkDetailCommon/RightNode/Layout/BtnGroup/BigBtn"}]}]},
              "branchInfos":{"_keyData":[9],"_valueData":[{"id":9,"nextStepIfTrueId":10,"nextStepIfFalseId":14,"branchCondition":{"rid":3}}]},
              "dataMap":{"actionList":[{"rid":4},{"rid":5}]},
              "references":{"RefIds":[
                {"rid":1,"type":{"class":"InMainHud","ns":"Beyond.Gameplay","asm":"Gameplay.Beyond"},"data":{"exactTypeTreeDecoded":true}},
                {"rid":2,"type":{"class":"CheckMissionState","ns":"Beyond.Gameplay","asm":"Gameplay.Beyond"},
                  "data":{"exactTypeTreeDecoded":true,"_missionId":{"paramSource":0,"constValue":"e1m2"},
                    "_comparer":{"paramSource":0,"constValue":0},"_targetMissionState":{"paramSource":0,"constValue":3}}},
                {"rid":3,"type":{"class":"CheckMapMissionTrackingState","ns":"Beyond.Gameplay.Conditions","asm":"Gameplay.Beyond"},
                  "data":{"exactTypeTreeDecoded":true,"_targetLevelId":{"paramSource":0,"constValue":"map01_lv001"}}},
                {"rid":4,"type":{"class":"SelectMapMark","ns":"Beyond.Gameplay.Actions","asm":"Gameplay.Beyond"},
                  "data":{"exactTypeTreeDecoded":true,"_ID":13,"_nextID":-1,"_markInstId":{"paramSource":0,"constValue":"fac_mark_domain_1_hub"}}},
                {"rid":5,"type":{"class":"SelectMapMark","ns":"Beyond.Gameplay.Actions","asm":"Gameplay.Beyond"},
                  "data":{"exactTypeTreeDecoded":true,"_ID":16,"_nextID":-1,"_markInstId":{"paramSource":0,"constValue":"fac_mark_domain_1_hub"}}}]}}
            """;
        foreach (var variant in new[] { "", "_ct", "_mb" })
            Write(Path.Combine(guideAssets, $"guide_group_map{variant}_p01.json"),
                guide.Replace("\"m_Name\":\"guide_group_map\"", $"\"m_Name\":\"guide_group_map{variant}\""));
        var route = EndfieldServerAssets.QuestGuideRoutes(missions, guideAssets)["routes"]!["guide_group_map"]!;
        Expect((string?)route["conditionId"] == "e65bd433" && (string?)route["predecessor"] == "e1m2_q#15" &&
            (bool?)route["keyStep"] == true && route["requiredSystems"]!.Values<int>().SequenceEqual(new[] { 0, 2 }) &&
            (string?)route["closeCharacter"] == null, "the Map route has the authored quest, UI gates, and key step");

        var variantPath = Path.Combine(guideAssets, "guide_group_map_p01.json");
        Write(variantPath, guide.Replace("\"nextStepId\":8", "\"nextStepId\":9"));
        Expect(Throws(() => EndfieldServerAssets.QuestGuideRoutes(missions, guideAssets)), "Map cannot bypass its key step");
        Write(variantPath, guide.Replace("\"startActionId\":16", "\"startActionId\":-1"));
        Expect(Throws(() => EndfieldServerAssets.QuestGuideRoutes(missions, guideAssets)), "both Map branches select the PAC marker");
        Write(variantPath, guide.Replace("\"constValue\":3", "\"constValue\":2"));
        Expect(Throws(() => EndfieldServerAssets.QuestGuideRoutes(missions, guideAssets)), "Map cannot close while Valley reboot is processing");
    }

    internal static void WriteFixture(string platform)
    {
        var tables = Path.Combine(platform, "files", "Table", "Table");
        var schemas = Path.Combine(platform, "tables", "schemas");
        var json = Path.Combine(platform, "files", "JsonData", "Data", "Json");
        Write(Path.Combine(tables, "I18nTextTable_EN.json"), "{\"11\":\"Alpha\",\"-12\":\"Beta\"}");
        Write(Path.Combine(tables, "FixtureTable.json"), """
            {"chr_a": {"empty": {}, "extra": "kept", "levels": {"2": [{"id": -12, "text": ""}]}, "name": {"id": 11, "text": ""},
              "noName": {"id": 0, "text": ""}, "precise": 0.33000001311302185, "scale": 0.33000001311302185}}
            """);
        Write(Path.Combine(schemas, "FixtureTable.json"), """
            {"table": "FixtureTable", "root": {"name": "FixtureTable", "type": "map", "key": "string", "value": "Row"},
             "beans": [{"name": "I18nText", "fields": [{"name": "id", "type": "long"}, {"name": "text", "type": "string"}]},
                       {"name": "Row", "fields": [{"name": "empty", "type": "map<string,int>"}, {"name": "levels", "type": "map<int,array<I18nText>>"},
                        {"name": "name", "type": "I18nText"}, {"name": "noName", "type": "I18nText"}, {"name": "precise", "type": "double"},
                        {"name": "scale", "type": "float"}]}], "enums": []}
            """);
        Write(Path.Combine(tables, "StageTable.json"), "{\"7\": {\"stage\": 7}}");
        Write(Path.Combine(tables, "FixtureConst.json"), "{\"title\": {\"id\": 11, \"text\": \"\"}, \"totalBagSlotNum\": 35}");
        Write(Path.Combine(tables, "SNSConst.json"), """{"snsDialogStartContentId":1}""");
        Write(Path.Combine(tables, "SNSDialogValidMapTable.json"), "{}");
        Write(Path.Combine(tables, "SNSChatTable.json"), """{"chat":{"chatId":"chat","chatType":1}}""");
        Write(Path.Combine(tables, "StrIdNumTable.json"), """{"sns_dialog_option_id":{"dic":{"choose":5}}}""");
        Write(Path.Combine(tables, "SNSDialogOptionTable.json"), """{"choose":{"optionId":"choose","optionNextContentId":-1,"optionNPCCount":0,"optionNPCIds":[]}}""");
        Write(Path.Combine(tables, "SNSDialogTable.json"), """
            {"sns_fixture":{"dialogId":"sns_fixture","chatId":"chat","dialogType":1,"noticeType":1,"relatedMissionId":"x1m1","topicId":"","skipToFirstOption":false,
             "dialogContentData":{"1":{"content":"example","contentId":1,"nextContentId":0,"isEnd":false,"dialogOptionIds":["choose"],"optionType":1,"contentType":1,
             "linkMissionId":"","linkRewardId":"","contentParams":"","contentParam":[]},"-1":{"contentId":-1,"nextContentId":0,"isEnd":true,
             "dialogOptionIds":[],"optionType":0,"contentType":1,"linkMissionId":"","linkRewardId":"","contentParams":"","contentParam":[]}}}}
            """);
        Write(Path.Combine(tables, "EquipTable.json"), "{}");
        Write(Path.Combine(tables, "SubmitItem.json"), "{}");
        Write(Path.Combine(tables, "SkipChapterTable.json"), """
            {"skip_fixture":{"skipChapterConfigId":"skip_fixture","bindActivityId":"activity_fixture","missionId":"x1m1","bindDlgId":"dlg_fixture","rewardId":""}}
            """);
        Write(Path.Combine(tables, "ActivitySkipChapterTable.json"), """{"activity_fixture":{"skipChapterConfigId":"skip_fixture"}}""");
        Write(Path.Combine(tables, "ActivityTable.json"), """
            {"activity_fixture":{"id":"activity_fixture","type":44,"timeId":"time_fixture","rewardId":"preview_fixture","conditions":[
             {"conditionId":"gate","conditionType":19,"compareOperator":3,"progressToCompare":1,
              "parameters":[{"valueStringList":["previous"]},{"valueIntList":[0]},{"valueIntList":[3]}]}]}}
            """);
        Write(Path.Combine(tables, "TimeRangeTable.json"), """{"time_fixture":{"timeRangeList":[{"openTime":"2026/7/16 7:00:00","closeTime":""}]}}""");
        Write(Path.Combine(tables, "SkipChapterFactoryTable.json"), """{"skip_fixture":{"list":["facility_fixture"]}}""");
        Write(Path.Combine(tables, "SkipChapterFactoryBuildingTable.json"), """{"facility_fixture":{"buildingId":"facility_fixture","skipInvalidDomain":"domain_fixture"}}""");
        Write(Path.Combine(schemas, "FixtureConst.json"), """
            {"table": "FixtureConst", "root": {"name": "FixtureConst", "type": "bean", "value": "FixtureConst"},
             "beans": [{"name": "FixtureConst", "fields": [{"name": "title", "type": "I18nText"}, {"name": "totalBagSlotNum", "type": "int"}]}], "enums": []}
            """);
        Write(Path.Combine(schemas, "StageTable.json"), """
            {"table": "StageTable", "root": {"name": "StageTable", "type": "map", "key": "int", "value": "Stage"},
             "beans": [{"name": "Stage", "fields": [{"name": "stage", "type": "int"}]}], "enums": []}
            """);
        Write(Path.Combine(json, "GameplayConfig", "GuideTeleportValidationDataTable.json"),
            "{\"$root\": \"Beyond_Gameplay_TeleportValidationDataTable\", \"data\": {\"teleportValidationDatas\": [[\"TpForGd_a\", {\"id\": \"TpForGd_a\"}]]}}");
        Write(Path.Combine(json, "GameplayConfig", "LevelScriptTeleportValidationDataTable.json"),
            "{\"teleportValidationDatas\": {\"TpForLs_b\": {\"id\": \"TpForLs_b\"}}}");
        Write(Path.Combine(json, "Interactive", "InteractiveData", "data_int_camp.json"), """
            {"$root": "Beyond_Gameplay_InteractiveTemplateData", "data": {"id": "int_camp", "propertyKeyToIdMap": [["state", 1], ["position", 9]],
              "saveProperties": [{"key": "state", "value": {"type": 3, "valueArray": [{"valueBit64": 0, "valueString": null}]}}],
              "templateVariant": [["int_camp_small", {}], ["int_chest", {}]]}}
            """);
        Write(Path.Combine(json, "Interactive", "InteractiveData", "data_int_chest.json"), """
            {"$root": "Beyond_Gameplay_InteractiveTemplateData", "data": {"id": "int_chest", "propertyKeyToIdMap": [["opened", 4]],
              "saveProperties": [{"key": "opened", "value": {"type": 1, "valueArray": [{"valueBit64": 1, "valueString": null}]}}], "templateVariant": []}}
            """);
        Write(Path.Combine(json, "LevelData", "map01", "map01_lv_data.json"), """
            {"$root": "Beyond_Gameplay_LevelData", "data": {"levelIdNum": 1,
              "levelScriptBriefDataDict": [[100010002, {"levelScriptType": 1, "maxStage": 2, "propertyIdToKeyMap": [[6, "is_open"]], "scriptId": 100010002}]],
              "interactives": [
              {"levelLogicId": 100000031, "entityDataIdKey": "int_camp", "properties": [{"key": "position", "value": {"type": 11, "valueArray": []}}]},
              {"levelLogicId": 100010036, "entityDataIdKey": "int_chest", "properties": [{"key": "reward_id", "value": {"type": 7, "valueArray": [{"valueBit64": 0, "valueString": "reward_chest_36"}]}}]}]}}
            """);
        Write(Path.Combine(json, "LevelData", "map01", "map01_lv_data_sub_01.json"), """
            {"$root": "Beyond_Gameplay_LevelData", "data": {"interactives": [
              {"levelLogicId": 100010036, "entityDataIdKey": "int_chest", "properties": [{"key": "reward_id", "value": {"type": 7, "valueArray": [{"valueBit64": 0, "valueString": "reward_chest_36"}]}}]}]}}
            """);
        Write(Path.Combine(json, "MissionRuntimeAsset", "x1m1.json"), """
            {"missionId": "x1m1", "missionType": 7, "levelId": "map01", "missionChapterBitmask": 2, "rewardId": "reward_mission_x1m1", "mainPathQuests": ["x1m1_q#1", "x1m1_q#2"],
             "clientActionMapKey": [{"questId":"x1m1_q#1","action":2}], "clientActionMapValue": [8],
             "actionMapRaw": {"dataMap":{"actionList":[{"_ID":8,"_nextID":9},{"_ID":9,
               "$type":"Beyond.Gameplay.Actions.ManuallyStartGuideGroup, Gameplay.Beyond","_groupId":{"constValue":"guide_fixture"}}]}}, "questDic": {
              "x1m1_q#1": {"questId": "x1m1_q#1", "prevQuestIdList": [], "objectiveConditionNum": 1, "rewardId": "",
                "objectiveList": [{"condition": {"$type": "Beyond.Gameplay.GameConditionServerPlaceHolder, Gameplay.Beyond", "uniqueId": "aa", "_progressToCompare": {"constValue": 3}},
                  "trackingInfoList":[{"$type":"Beyond.Gameplay.SnsTrackingInfo, Gameplay.Beyond","snsDialogId":"sns_fixture"}]}]},
              "x1m1_q#2": {"questId": "x1m1_q#2", "prevQuestIdList": ["x1m1_q#1"], "objectiveConditionNum": 1, "rewardId": "reward_q2",
                "objectiveList": [{"condition": {"$type": "Beyond.Gameplay.CombineCondition, Gameplay.Beyond", "uniqueId": "bb",
                  "subConditions": [{"$type": "Beyond.Gameplay.CheckGuideGroupComplete, Gameplay.Beyond", "uniqueId": "cc",
                    "_guideGroupId":{"constValue":"guide_fixture"},"_completeType":{"constValue":0}}]}}]}}}
            """);
        Write(Path.Combine(json, "MissionRuntimeAsset", "x1m1_meta.json"), """
            {"missionId": "x1m1", "acceptMode": {"mode": 3, "modeInfo": {"levelId": "map02", "dialogId": "dlg_x1m1_1", "finishId": 2}, "levelId": "map01", "missionType": 7}}
            """);
        Write(Path.Combine(json, "LevelScriptData", "map01", "100010002.json"), """
            {"$root":"Beyond_Gameplay_LevelScriptData","data":{"scriptId":100010002,
             "triggerVolumes":[[80001,{"slotId":80001,"triggerCountLimit":0}],[80002,{"slotId":80002,"triggerCountLimit":1}]]}}
            """);
        Write(Path.Combine(json, "GameplayConfig", "NpcProxyTable.json"), """
            {"dataTable": {"npc_placed": {"proxyId": "npc_placed", "levelId": "map01", "levelLogicId": 0,
               "createState": 1, "controlByLevelScript": false}}}
            """);
        Write(Path.Combine(json, "GameplayConfig", "NpcProxyExDataTable.json"), """
            {"proxyNumId2Str": {"10":"npc_placed","9":"npc_identity"},
             "proxyInfoData": {"npc_identity":{"npcId":"npc_a","mapId":"map","npcProxyType":0},
                               "npc_placed":{"npcId":"npc_b","mapId":"map","npcProxyType":0}},
             "data":{"npc_identity":[],"npc_placed":[{"dialogId":"dlg_second","missionId":"x1m1"},{"dialogId":"dlg_first"}]}}
            """);
        Write(Path.Combine(json, "GameplayConfig", "DialogIdTable.json"), """
            {"$root": "Beyond_Gameplay_DialogIdTable", "data": {"dialogBriefInfo": [["dlg_x1m1_1",{"dialogType":1}]], "dialogStrToNum": [["dlg_x1m1_1", 8],["dlg_missing",9]],
             "dialogOptionStrToNum": [["option_dlg_x1m1_1_1_001", 3]], "dialogNumToStr": [], "dialogOptionNumToStr": []}}
            """);
        const string relativeDialog = "decoded-dialogue/chunk/dlg_x1m1_1.json";
        var graphFile = Path.Combine(platform, "story", relativeDialog);
        Write(graphFile, """
            {"type":"Beyond.Gameplay.DialogTree","derivedData":{"_dialogType":1},"nodes":[
             {"$type":"Beyond.Gameplay.DialogTreeFinishNode"},{"$type":"Beyond.Gameplay.DialogTreeDialogNode","finishId":1},
             {"$type":"Beyond.Gameplay.DialogTreeOptionNode","_normalOptions":[{"_optionId":"option_dlg_x1m1_1_1_001"}]},
             {"$type":"Beyond.Gameplay.DialogTreeOpenUINode","$id":"4","_actionData":{"$type":"Beyond.Gameplay.DialogOpenUIAction",
               "param":"{\"submitId\":\"submit_fixture\",\"questId\":\"x1m1_q#2\"}"}}]}
            """);
        var bytes = File.ReadAllBytes(graphFile);
        Write(Path.Combine(platform, "story", "dialogue-graphs.jsonl"), new JObject
        {
            ["asset_name"] = "dlg_x1m1_1", ["graph"] = relativeDialog, ["graph_bytes"] = bytes.Length, ["node_count"] = 4,
            ["graph_sha256"] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)),
        }.ToString(Newtonsoft.Json.Formatting.None) + "\n");
        Write(Path.Combine(json, "LevelConfig", "b.json"), "{\"$root\": \"Beyond_Gameplay_LevelConfig\", \"data\": {\"m_id\": \"map02\", \"m_idNum\": 2}}");
        Write(Path.Combine(json, "LevelConfig", "a.json"), "{\"$root\": \"Beyond_Gameplay_LevelConfig\", \"data\": {\"m_id\": \"map01\", \"m_idNum\": 1}}");
    }


    private static void TestFactoryPlots(string root)
    {
        var source = Path.Combine(root, "factory-plots");
        var tables = Path.Combine(source, "tables");
        var chapters = Path.Combine(source, "LevelGenForRuntime", "FactoryChapterSimpleData");
        var levels = Path.Combine(source, "LevelConfig");
        var maps = Path.Combine(source, "MapConfig");
        foreach (var directory in new[] { tables, chapters, levels, maps })
            Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(tables, "DomainDataTable.json"), """{"domain_test":{"levelGroup":["test_level"]}}""");
        File.WriteAllText(Path.Combine(tables, "FactoryMainRegionTable.json"), """{"test_level":{"list":[{"id":"test_level","index":0,"requireHubBuildingId":"test_hub"}]}}""");
        File.WriteAllText(Path.Combine(tables, "FactoryRegionTable.json"), """{"region_test":{"levelId":"test_level"}}""");
        File.WriteAllText(Path.Combine(tables, "FactoryBuildingTable.json"), """{"test_hub":{"id":"test_hub"}}""");
        File.WriteAllText(Path.Combine(levels, "test_level.json"), """{"m_id":"test_level","m_idNum":7,"m_mapIdStr":"test_map","m_scope":1}""");
        var mapFile = Path.Combine(maps, "test_map.json");
        var mapData = """{"mapIdStr":"test_map","mapId":85,"domainName":"domain_test","levelStrIds":["test_level"]}""";
        File.WriteAllText(mapFile, mapData);
        var chapterFile = Path.Combine(chapters, "FactoryChapterSimpleData_domain_test.json");
        File.WriteAllText(chapterFile, """
            {"$root":"sample","data":{"subScenes":[[700010000,{"levelId":"test_level","regions":[{"regionId":"region_test","areas":[
                {"index":0,"isMain":true,"coreRegionHeight":3.25,"levelCnt":2,"levelData":[
                    {"level":1,"levelBounds":[{"start":{"x":-6,"y":3,"z":11},"size":{"x":5,"y":7,"z":9}}]},
                    {"level":2,"levelBounds":[{"start":{"x":-8,"y":3,"z":8},"size":{"x":11,"y":7,"z":15}}]}
                ]}
            ],"cropPanels":[
                {"index":1,"isMain":false,"coreRegionHeight":3.25,"maxCnt":20,"levelCnt":1,"levelData":[
                    {"level":1,"levelBounds":[{"start":{"x":-6,"y":3,"z":11},"size":{"x":5,"y":7,"z":9}}]}
                ]}
            ]}]}]]}}
            """);
        var plots = EndfieldServerAssets.FactoryPlots(tables, source)["plots"]!.ToArray();
        var plot = plots[0];
        Expect((string?)plots[1]["kind"] == "crop" && (int?)plots[1]["maxCount"] == 20,
            "crop plots retain the authored growth plot limit");
        var chapterData = File.ReadAllText(chapterFile);
        File.WriteAllText(chapterFile, chapterData.Replace("maxCnt\":20", "maxCnt\":0", StringComparison.Ordinal));
        Expect(Throws(() => EndfieldServerAssets.FactoryPlots(tables, source)), "crop plots reject missing or empty capacity");
        File.WriteAllText(chapterFile, chapterData);
        Expect((int?)plot["sceneId"] == 7 && (int?)plot["mapId"] == 85 && (string?)plot["chapterId"] == "domain_test",
            "plots retain distinct level, factory map and chapter identities");
        Expect((string?)plot["kind"] == "main" && (string?)plot["requiredHub"] == "test_hub" &&
            (int?)plot["tiers"]?[0]?[0]?["start"]?[2] == 11 && (int?)plot["tiers"]?[1]?[0]?["size"]?[0] == 11,
            "plot output preserves the exact hub requirement and both authored tiers");
        File.WriteAllText(mapFile, mapData.Replace("domain_test", "wrong_domain", StringComparison.Ordinal));
        Expect(Throws(() => EndfieldServerAssets.FactoryPlots(tables, source)), "plot extraction rejects another chapter's map");
    }

    private static void TestFactoryLiquidBodies(string root)
    {
        var source = Path.Combine(root, "liquid-bodies");
        var tables = Path.Combine(source, "tables");
        var chapters = Path.Combine(source, "LevelGenForRuntime", "FactoryChapterSimpleData");
        var levels = Path.Combine(source, "LevelData", "synthetic_level");
        Directory.CreateDirectory(tables);
        Directory.CreateDirectory(chapters);
        Directory.CreateDirectory(levels);
        Directory.CreateDirectory(Path.Combine(source, "LevelConfig"));
        Directory.CreateDirectory(Path.Combine(source, "MapConfig"));
        File.WriteAllText(Path.Combine(source, "LevelConfig", "synthetic_level.json"),
            """{"m_idNum":7,"m_mapIdStr":"synthetic_map"}""");
        File.WriteAllText(Path.Combine(source, "MapConfig", "synthetic_map.json"),
            """{"mapId":85,"mapIdStr":"synthetic_map"}""");
        File.WriteAllText(Path.Combine(tables, "LiquidTable.json"), """{"water":{"id":"water"},"acid":{"id":"acid"}}""");
        File.WriteAllText(Path.Combine(chapters, "FactoryChapterSimpleData_domain_test.json"),
            """{"$root":"test","data":{"subScenes":[[700010000,{"levelId":"synthetic_level"}]]}}""");

        var layer = JObject.Parse("""
            {"levelIdNum":7,"sceneId":"synthetic_level","waterVolumes":[{
              "id":700010002,"isInfinite":true,"isPrototype":false,"amountCurrent":100,"amountMax":100,
              "waterItemType":"acid","parentId":0,"intContainedWater":false,"heightMax":3,
              "pivot":{"x":1,"y":2,"z":3},"obbCenter":{"x":1,"y":3,"z":3},
              "obbSize":{"x":4,"y":3,"z":4},"obbRotation":{"x":0,"y":0,"z":0,"w":1},
              "points":[{"x":-1,"y":2,"z":1},{"x":3,"y":2,"z":1},{"x":1,"y":2,"z":5}]
            }]}
            """);
        var rows = (JArray)layer["waterVolumes"]!;
        var finite = (JObject)rows[0].DeepClone();
        finite["id"] = 700010001;
        finite["isInfinite"] = false;
        finite["amountCurrent"] = 25;
        finite["waterItemType"] = "water";
        rows.Add(finite);
        var prototype = (JObject)finite.DeepClone();
        prototype["id"] = 700010003;
        prototype["isPrototype"] = true;
        rows.Add(prototype);
        var layerPath = Path.Combine(levels, "test.json");
        File.WriteAllText(layerPath, layer.ToString());
        var exported = (JArray)EndfieldServerAssets.FactoryLiquidBodies(tables, source)["bodies"]!;
        if (exported.Count != 3 || (ulong?)exported[0]["id"] != 700010001 ||
            (int?)exported[0]["amountCurrent"] != 25 || (bool?)exported[0]["isInfinite"] != false ||
            (bool?)exported[1]["isInfinite"] != true || (string?)exported[1]["liquidId"] != "acid" ||
            (ulong?)exported[1]["layerId"] != 700010000 || (string?)exported[1]["chapterId"] != "domain_test" ||
            (int?)exported[1]["mapId"] != 85 ||
            (float?)exported[1]["obbRotation"]?[3] != 1 || (bool?)exported[2]["isPrototype"] != true)
            throw new Exception("The liquid body export lost authored ownership, capacity or geometry.");

        finite["id"] = rows[0]["id"]!.DeepClone();
        File.WriteAllText(layerPath, layer.ToString());
        try
        {
            EndfieldServerAssets.FactoryLiquidBodies(tables, source);
            throw new Exception("The liquid body export accepted duplicate authored IDs.");
        }
        catch (InvalidDataException error) when (error.Message.Contains("duplicate liquid body ID", StringComparison.Ordinal))
        {
        }
    }

    private static void TestDoodadHarvest(string root)
    {
        var json = Path.Combine(root, "harvest", "json");
        var tables = Path.Combine(root, "harvest", "tables");
        Expect(EndfieldServerAssets.DoodadHarvest(json, tables)["clusters"] is JObject { Count: 0 }, "a corpus without authored ore locations exports no clusters");

        Write(Path.Combine(json, "LevelConfig/map01_lv001.json"),
            """{"m_id":"map01_lv001","m_idNum":21,"m_scope":1,"m_isDimensionLevel":false}""");
        Write(Path.Combine(json, "MissionRuntimeAsset/e1m1.json"),
            """{"missionId":"e1m1","levelId":"map01_lv001","questDic":{"e1m1_q#46":{"questId":"e1m1_q#46"}},"mainPathQuests":["e1m1_q#46"]}""");
        Write(Path.Combine(json, "Interactive/InteractiveTable.json"), """
            {"coreTemplatePathDict":{"int_doodad_common":"Data/Json/Interactive/InteractiveData/data_int_doodad_common.json"},
             "interactiveDataDict":{
                 "int_doodad_ore_cluster_originium":{"templateId":"int_doodad_common"},
                 "int_doodad_ore_cluster_quartz":{"templateId":"int_doodad_common"},
                 "int_doodad_ore_cluster_copper":{"templateId":"int_doodad_common"}}}
            """);
        Write(Path.Combine(json, "Interactive/InteractiveData/data_int_doodad_common.json"), """
            {"id":"int_doodad_common","propertyKeyToIdMap":[["hp_ratio",2],["state",5],["next_refresh_time",9]],
             "saveProperties":[
                 {"key":"hp_ratio","value":{"type":3,"valueArray":[{"valueBit64":10000}]}},
                 {"key":"state","value":{"type":3,"valueArray":[{"valueBit64":0}]}},
                 {"key":"next_refresh_time","value":{"type":26,"valueArray":[{"valueBit64":0}]}}],
             "templateVariant":[
                 ["int_doodad_ore_cluster_originium",{"diffProperties":[{"key":"doodad_id","value":{"type":7,"valueArray":[{"valueString":"picks_originium_ore_cluster_1"}]}}]}],
                 ["int_doodad_ore_cluster_quartz",{"diffProperties":[{"key":"doodad_id","value":{"type":7,"valueArray":[{"valueString":"picks_quartz_sand_cluster_1"}]}}]}],
                 ["int_doodad_ore_cluster_copper",{"diffProperties":[{"key":"doodad_id","value":{"type":7,"valueArray":[{"valueString":"picks_copper_ore_cluster_1"}]}}]}]]}
            """);

        Write(Path.Combine(tables, "DoodadGeneralTable.json"), """
            {"picks_originium_ore_cluster_1":{"id":"picks_originium_ore_cluster_1","isBreakable":true,"isPickable":false,"breakCount":1,"upgradeSource":0,"maxHp":100,"breakedDropRewardId":["reward_doodad_originium_ore"]},
             "picks_quartz_sand_cluster_1":{"id":"picks_quartz_sand_cluster_1","isBreakable":true,"isPickable":false,"breakCount":1,"upgradeSource":0,"maxHp":150,"breakedDropRewardId":["reward_doodad_quartz_sand"]},
             "picks_copper_ore_cluster_1":{"id":"picks_copper_ore_cluster_1","isBreakable":true,"isPickable":false,"breakCount":1,"upgradeSource":0,"maxHp":300,"breakedDropRewardId":["reward_doodad_copper_ore"]}}
            """);
        var rewardPath = Path.Combine(tables, "RewardTable.json");
        const string rewards = """
            {"reward_doodad_originium_ore":{"rewardId":"reward_doodad_originium_ore","itemBundles":[{"id":"item_originium_ore","count":2}],"probItemBundles":[]},
             "reward_doodad_quartz_sand":{"rewardId":"reward_doodad_quartz_sand","itemBundles":[{"id":"item_quartz_sand","count":2}],"probItemBundles":[]},
             "reward_doodad_copper_ore":{"rewardId":"reward_doodad_copper_ore","itemBundles":[{"id":"item_copper_ore","count":2}],"probItemBundles":[]}}
            """;
        Write(rewardPath, rewards);
        Write(Path.Combine(json, "LevelGenForRuntime/DoodadGroupTable.json"),
            """{"2100030000":[{"doodadGroupId":2100030020,"centerId":2100030021,"outerId":[2100030022],"childDoodadIds":{"2100030022":"picks_originium_ore_cluster_1"}}]}""");

        const string originium = "int_doodad_ore_cluster_originium";
        const string quartz = "int_doodad_ore_cluster_quartz";
        var actors = new JArray(Actor(2100030023, originium), Actor(2100030022, originium), Actor(2100020024, quartz));
        var overridden = Actor(2100030025, originium);
        overridden["properties"] = JArray.Parse("""[{"key":"state","value":{"type":3,"valueArray":[{"valueBit64":1}]}}]""");
        actors.Add(overridden);
        var gated = Actor(2100030026, quartz);
        gated["progressLockCondition"]!["compareTarget"] = 2;
        actors.Add(gated);
        Write(Path.Combine(json, "LevelData/map01_lv001/layer.json"), new JObject
        {
            ["levelIdNum"] = 21, ["sceneId"] = "map01_lv001", ["interactives"] = actors,
        }.ToString());
        const string copper = "int_doodad_ore_cluster_copper";
        var standalone = Actor(23400070271, copper);
        standalone["progressLockCondition"]!["questId"] = "e8m1_q#2";
        var grouped = Actor(23400070272, copper);
        grouped["progressLockCondition"]!["questId"] = "e8m1_q#2";
        var wrongQuest = Actor(23400070273, copper);
        wrongQuest["progressLockCondition"]!["questId"] = "e8m1_q#3";
        Write(Path.Combine(json, "LevelConfig/map02_lv004.json"),
            """{"m_id":"map02_lv004","m_idNum":234,"m_scope":1,"m_isDimensionLevel":false}""");
        Write(Path.Combine(json, "MissionRuntimeAsset/e8m1.json"),
            """{"missionId":"e8m1","levelId":"map02_lv004","questDic":{"e8m1_q#2":{"questId":"e8m1_q#2"}},"mainPathQuests":["e8m1_q#2"]}""");
        Write(Path.Combine(json, "LevelData/map02_lv004/actors.json"), new JObject
        {
            ["levelIdNum"] = 234, ["sceneId"] = "map02_lv004",
            ["interactives"] = new JArray(standalone, grouped, wrongQuest),
        }.ToString());
        Write(Path.Combine(json, "LevelData/map02_lv004/groups.json"),
            """{"doodadGroup":[{"centerId":23400070270,"outerId":[23400070272]}]}""");
        Write(Path.Combine(json, "GameplayConfig/WorldEntityRegistry.json"), """
            {"worldEntityBriefInfos":{
                "2100030023":{"entityType":32,"detailId":"int_doodad_ore_cluster_originium","position":{"x":1,"y":2,"z":3.0002}},
                "2100020024":{"entityType":32,"detailId":"int_doodad_ore_cluster_quartz","position":{"x":1,"y":2,"z":3}},
                "23400070271":{"entityType":32,"detailId":"int_doodad_ore_cluster_copper","position":{"x":1,"y":2,"z":3}}}}
            """);

        var clusters = (JObject)EndfieldServerAssets.DoodadHarvest(json, tables)["clusters"]!;
        Expect(clusters.Properties().Select(p => p.Name).SequenceEqual(new[] { "2100020024", "2100030023", "23400070271" }),
            "ore export excludes group members, instance overrides and unsupported quest gates");
        Expect((string?)clusters["2100030023"]?["rewardId"] == "reward_doodad_originium_ore" &&
            (string?)clusters["2100020024"]?["rewardId"] == "reward_doodad_quartz_sand" &&
            (string?)clusters["2100020024"]?["templateId"] == quartz &&
            (string?)clusters["2100030023"]?["missionId"] == "e1m1" &&
            (string?)clusters["2100030023"]?["questId"] == "e1m1_q#46", "ore export keeps the verified reward chain and quest");
        Expect((string?)clusters["23400070271"]?["rewardId"] == "reward_doodad_copper_ore" &&
            (string?)clusters["23400070271"]?["missionId"] == "e8m1" &&
            (string?)clusters["23400070271"]?["questId"] == "e8m1_q#2",
            "Wuling copper keeps its authored quest and reward and excludes a group in another layer");
        Write(rewardPath, rewards.Replace("\"count\":2", "\"count\":1", StringComparison.Ordinal));
        Expect(Throws(() => EndfieldServerAssets.DoodadHarvest(json, tables)), "a changed fixed reward fails preflight");

        static JObject Actor(long id, string template)
        {
            var actor = JObject.Parse("""
                {"entityType":32,"createState":0,"belongLevelScriptId":0,"dependencyGroupId":0,"isClientOnly":false,"isLocked":false,
                 "position":{"x":1,"y":2,"z":3},"properties":[],
                 "componentProperties":[[0,[{"key":"check_angle_offset","value":{"type":5,"valueArray":[{"valueBit64":0}]}}]]],
                 "progressLockCondition":{"$type":"Beyond_Gameplay_SimpleConditionCheckQuestState","compareOperator":0,"compareTarget":3,"questId":"e1m1_q#46"}}
                """);
            actor["levelLogicId"] = id;
            actor["entityDataIdKey"] = template;
            return actor;
        }
    }

    private static void TestQuestArrivals(string root)
    {
        var json = Path.Combine(root, "arrival-json");
        Expect(EndfieldServerAssets.QuestArrivals(json)["routes"] is JObject { Count: 0 }, "a version without e1m3 exports no arrivals");
        var mission = JObject.Parse("""{"missionId":"e1m3","levelId":"map01_lv001","questDic":{}}""");
        var bounds = JObject.Parse("""{"m_areas":{"21":{}}}""");
        foreach (var (quest, previous, area, kind) in new[]
        {
            (51, 40, "e1m3_001", 1), (2, 3, "e1m3_007", 2), (10, 67, "e1m3_004", 1),
        })
        {
            var id = $"e1m3_q#{quest}";
            var definition = JObject.Parse("""
                {"overrideLevelId":false,"rewardId":"","objectiveConditionNum":1,"objectiveList":[{"condition":{
                  "$type":"Beyond.Gameplay.ReachDestination, Gameplay.Beyond","scopeMask":1,"useGraphScope":true,
                  "useCurrentScope":false,"_mapId":{"constValue":"map01_lv001"},"_areaId":{}}}]}
                """);
            definition["questId"] = id;
            definition["prevQuestIdList"] = new JArray($"e1m3_q#{previous}");
            definition["objectiveList"]![0]!["condition"]!["uniqueId"] = $"test_{quest}";
            definition["objectiveList"]![0]!["condition"]!["_areaId"]!["constValue"] = area;
            mission["questDic"]![id] = definition;
            var placed = JObject.Parse("""
                {"subDataParentId":2100130000,"activeOnTravelLine":false,"shape":{"position":{"x":1,"y":2,"z":3},
                 "eulerAngles":{"x":0,"y":0,"z":0},"size":{"x":2,"y":4,"z":6},"radius":8}}
                """);
            placed["missionAreaId"] = area;
            placed["shape"]!["type"] = kind;
            bounds["m_areas"]!["21"]![area] = placed;
        }
        Write(Path.Combine(json, "MissionRuntimeAsset", "e1m3.json"), mission.ToString());
        Write(Path.Combine(json, "LevelConfig", "map01_lv001.json"),
            """{"m_id":"map01_lv001","m_scope":1,"m_isDimensionLevel":false,"m_idNum":21}""");
        Write(Path.Combine(json, "LevelData", "map01_lv001", "map01_lv001_lv_data_sub_e1m3.json"),
            """{"sceneId":"map01_lv001","levelIdNum":21}""");
        var table = Path.Combine(json, "GameplayConfig", "MissionAreaTable.json");
        Write(table, bounds.ToString());
        var routes = EndfieldServerAssets.QuestArrivals(json)["routes"]!;
        Expect(routes["e1m3_q#51"]!["bounds"]!["box"]!.Values<float>().SequenceEqual(new[] { 1f, 2f, 3f }) &&
            (float?)routes["e1m3_q#2"]!["bounds"]!["sphere"] == 8, "the arrival export distinguishes box half extents from sphere radius");
        Expect((string?)routes["e1m3_q#10"]!["conditionId"] == "test_10" &&
            routes["e1m3_q#10"]!["bounds"]!["box"]!.Values<float>().SequenceEqual(new[] { 1f, 2f, 3f }),
            "the movement checkpoint after the Refining Unit travel uses its authored box");
        Expect(routes["e1m3_q#54"] == null, "partial Valley corpora can omit the return to Andre");

        var returnQuest = mission["questDic"]!["e1m3_q#51"]!.DeepClone();
        returnQuest["questId"] = "e1m3_q#54";
        returnQuest["prevQuestIdList"]![0] = "e1m3_q#15";
        returnQuest["objectiveList"]![0]!["condition"]!["uniqueId"] = "019c6b51";
        mission["questDic"]!["e1m3_q#54"] = returnQuest;

        var afterReturn = mission["questDic"]!["e1m3_q#2"]!.DeepClone();
        afterReturn["questId"] = "e1m3_q#18";
        afterReturn["prevQuestIdList"]![0] = "e1m3_q#17";
        afterReturn["objectiveList"]![0]!["condition"]!["uniqueId"] = "5c93a906";
        mission["questDic"]!["e1m3_q#18"] = afterReturn;
        Write(Path.Combine(json, "MissionRuntimeAsset", "e1m3.json"), mission.ToString());
        var afterRoute = EndfieldServerAssets.QuestArrivals(json)["routes"]!["e1m3_q#18"]!;
        Expect((string?)afterRoute["conditionId"] == "5c93a906" && (float?)afterRoute["bounds"]!["sphere"] == 8,
            "the post-dialogue objective reuses the authored sphere with its own condition");
        var afterMining = returnQuest.DeepClone();
        afterMining["questId"] = "e1m3_q#56";
        afterMining["prevQuestIdList"]![0] = "e1m3_q#20";
        afterMining["objectiveList"]![0]!["condition"]!["uniqueId"] = "2c18b8ee";
        afterMining["objectiveList"]![0]!["condition"]!["_areaId"]!["constValue"] = "e1m3_020";
        mission["questDic"]!["e1m3_q#56"] = afterMining;
        var miningArrivalArea = bounds["m_areas"]!["21"]!["e1m3_001"]!.DeepClone();
        miningArrivalArea["missionAreaId"] = "e1m3_020";
        miningArrivalArea["shape"]!["position"]!["x"] = -378.5f;
        bounds["m_areas"]!["21"]!["e1m3_020"] = miningArrivalArea;
        Write(Path.Combine(json, "MissionRuntimeAsset", "e1m3.json"), mission.ToString());
        Write(table, bounds.ToString());
        var miningArrival = EndfieldServerAssets.QuestArrivals(json)["routes"]!["e1m3_q#56"]!;
        Expect((string?)miningArrival["conditionId"] == "2c18b8ee" && (float?)miningArrival["center"]![0] == -378.5f,
            "the post-collection objective uses its own arrival area");
        var returnRoute = EndfieldServerAssets.QuestArrivals(json)["routes"]!["e1m3_q#54"]!;
        Expect((string?)returnRoute["conditionId"] == "019c6b51" && (int?)returnRoute["sceneId"] == 21 &&
            JToken.DeepEquals(returnRoute["bounds"], routes["e1m3_q#51"]!["bounds"]),
            "returning to Andre reuses the authored box with its own arrival condition");
        returnQuest["prevQuestIdList"]![0] = "e1m3_q#69";
        Write(Path.Combine(json, "MissionRuntimeAsset", "e1m3.json"), mission.ToString());
        Expect(Throws(() => EndfieldServerAssets.QuestArrivals(json)), "returning to Andre requires the rear ambush objective");
        returnQuest["prevQuestIdList"]![0] = "e1m3_q#15";

        var next = mission["questDic"]!["e1m3_q#10"]!;
        next["prevQuestIdList"]![0] = "e1m3_q#72";
        Write(Path.Combine(json, "MissionRuntimeAsset", "e1m3.json"), mission.ToString());
        Expect(Throws(() => EndfieldServerAssets.QuestArrivals(json)), "movement must follow the arrival bridge");
        next["prevQuestIdList"]![0] = "e1m3_q#67";
        Write(Path.Combine(json, "MissionRuntimeAsset", "e1m3.json"), mission.ToString());
        bounds["m_areas"]!["21"]!["e1m3_001"]!["shape"]!["eulerAngles"]!["y"] = 35;
        Write(table, bounds.ToString());
        Expect(Throws(() => EndfieldServerAssets.QuestArrivals(json)), "a rotated arrival box requires a different binding");
        bounds["m_areas"]!["21"]!["e1m3_001"]!["shape"]!["eulerAngles"]!["y"] = 0;

        foreach (var (questId, predecessor, areaId, conditionId, yaw) in new[]
        {
            ("e1m3_q#26", "e1m3_q#75", "e1m3_010", "375884fa", 19.973711f),
            ("e1m3_q#29", "e1m3_q#28", "e1m3_012", "53610ee3", 20.97498f),
            ("e1m3_q#39", "e1m3_q#66", "e1m3_014", "7a7ac529", 0f),
            ("e1m3_q#42", "e1m3_q#38", "e1m3_016", "1b764a9b", 0f),
        })
        {
            var quest = returnQuest.DeepClone();
            quest["questId"] = questId;
            quest["prevQuestIdList"]![0] = predecessor;
            var objective = quest["objectiveList"]![0]!["condition"]!;
            objective["uniqueId"] = conditionId;
            objective["_areaId"]!["constValue"] = areaId;
            mission["questDic"]![questId] = quest;
            var area = bounds["m_areas"]!["21"]!["e1m3_001"]!.DeepClone();
            area["missionAreaId"] = areaId;
            area["shape"]!["eulerAngles"]!["y"] = yaw;
            bounds["m_areas"]!["21"]![areaId] = area;
        }
        Write(Path.Combine(json, "MissionRuntimeAsset", "e1m3.json"), mission.ToString());
        Write(table, bounds.ToString());
        var maymay = EndfieldServerAssets.QuestArrivals(json)["routes"]!;
        var approach = maymay["e1m3_q#26"]?["bounds"]?["orientedBox"];
        var beyondRocks = maymay["e1m3_q#29"]?["bounds"]?["orientedBox"];
        Expect((float?)approach?["yaw"] == 19.973711f && (float?)beyondRocks?["yaw"] == 20.97498f &&
            approach?["half"]?.Values<float>().SequenceEqual(new[] { 1f, 2f, 3f }) == true &&
            JToken.DeepEquals(maymay["e1m3_q#51"], routes["e1m3_q#51"]), "the Maymay arrival boxes retain distinct authored yaw and prior boxes are unchanged");
        var basement = maymay["e1m3_q#39"];
        Expect((string?)basement?["conditionId"] == "7a7ac529" && basement["bounds"]?["box"]?.Values<float>().SequenceEqual(new[] { 1f, 2f, 3f }) == true,
            "the basement arrival binds its own quest to the authored axis-aligned area");
        var commStation = maymay["e1m3_q#42"];
        Expect((string?)commStation?["conditionId"] == "1b764a9b" && commStation["bounds"]?["box"]?.Values<float>().SequenceEqual(new[] { 1f, 2f, 3f }) == true,
            "the comm station arrival binds the authored axis-aligned area after the basement bridge");
        var commQuest = mission["questDic"]!["e1m3_q#42"]!;
        commQuest["prevQuestIdList"]![0] = "e1m3_q#22";
        Write(Path.Combine(json, "MissionRuntimeAsset", "e1m3.json"), mission.ToString());
        Expect(Throws(() => EndfieldServerAssets.QuestArrivals(json)), "the comm station arrival follows q38 after the basement handoff");
        commQuest["prevQuestIdList"]![0] = "e1m3_q#38";
        Write(Path.Combine(json, "MissionRuntimeAsset", "e1m3.json"), mission.ToString());
        bounds["m_areas"]!["21"]!["e1m3_012"]!["shape"]!["eulerAngles"]!["x"] = 12;
        Write(table, bounds.ToString());
        Expect(Throws(() => EndfieldServerAssets.QuestArrivals(json)), "the yaw-only arrival cannot drop authored pitch");
    }

    private static void TestValleyMaymay(string root)
    {
        var json = Path.Combine(root, "maymay-json");
        Expect(EndfieldServerAssets.ValleyMaymay(root, json, root)["route"]?.Type == JTokenType.Null,
            "a source without Valley quests exports an empty Maymay route");
        var file = Path.Combine(json, "MissionRuntimeAsset", "e1m3.json");
        Write(file, """{"questDic":{"e1m3_q#9":{}},"mainPathQuests":["e1m3_q#9"]}""");
        Expect(EndfieldServerAssets.ValleyMaymay(root, json, root)["route"]?.Type == JTokenType.Null,
            "an older Valley fixture omits the absent Maymay route");
        Write(file, """{"questDic":{"e1m3_q#26":{}},"mainPathQuests":["e1m3_q#26"]}""");
        Expect(Throws(() => EndfieldServerAssets.ValleyMaymay(root, json, root)), "a partially decoded Maymay route reports the missing quest sequence");

        const string prefix = "Beyond.Gameplay.Dialog";
        string[] types = ["TreeIfNode", "TreeTrunkNode", "TreeTrunkNode", "TreeOpenUINode", "TransitionNode", "TreeTrunkNode",
            "TreeTrunkNode", "TreeTrunkNode", "TransitionNode", "TreeFinishNode", "TreeExActorNode", "TreeExActorNode",
            "TreeExActorNode", "TreeFinishNode", "TreeExSummaryNode"];
        (int From, int To)[] edges = [(0, 1), (0, 5), (1, 2), (1, 14), (2, 3), (3, 4), (3, 13), (4, 5),
            (5, 6), (5, 12), (6, 7), (7, 8), (7, 10), (7, 11), (8, 9)];
        var nodes = new JArray(types.Select((type, index) => new JObject { ["$id"] = index.ToString(), ["$type"] = prefix + type }));
        nodes[0]["_dialogIfData"] = JObject.Parse("""
            {"condition":{"$type":"Beyond.Gameplay.CheckQuestState","_questId":{"constValue":"e1m3_q#52"},
             "_targetQuestState":{"constValue":3},"_comparer":{}}}
            """);
        nodes[3]["_actionData"] = new JObject
        {
            ["$type"] = "Beyond.Gameplay.DialogOpenUIAction", ["actionEnum"] = 57,
            ["param"] = """{"submitId":"submit_e1m3_powder","questId":"e1m3_q#52"}""",
        };
        nodes[9]["finishId"] = 1;
        nodes[13]["finishId"] = 2;
        var graph = new JObject
        {
            ["derivedData"] = new JObject { ["_dialogType"] = 2 }, ["nodes"] = nodes,
            ["connections"] = new JArray(edges.Select(edge => new JObject
            {
                ["_sourceNode"] = new JObject { ["$ref"] = edge.From.ToString() },
                ["_targetNode"] = new JObject { ["$ref"] = edge.To.ToString() },
            })),
        };
        Expect(EndfieldServerAssets.MaymayDialogueFinishes(graph) == (1, 2),
            "Maymay's authored payment and prior-payment routes converge, while cancellation has its own finish");
        nodes[3]["_actionData"]!["syncSubmitToServerImmediately"] = true;
        Expect(Throws(() => EndfieldServerAssets.MaymayDialogueFinishes(graph)), "Maymay's bill is deferred until dialogue finish");
        nodes[3]["_actionData"]!["syncSubmitToServerImmediately"] = false;
        graph["connections"]![6]!["_targetNode"]!["$ref"] = "5";
        Expect(Throws(() => EndfieldServerAssets.MaymayDialogueFinishes(graph)), "cancel cannot enter the paid dialogue branch");

        Write(Path.Combine(json, "LevelScriptData", "map01_lv001", "2100130025.json"), """
            {"scriptId":2100130025,"interactives":[[40001,{"belongLevelScriptId":2100130025,"levelLogicId":0,
             "entityDataIdKey":"int_interact_bomb_spawner","entityType":32,"createState":0,"forceLoad":true,
             "isClientOnly":false,"isLocked":false,"progressLockCondition":null,
             "position":{"x":-56.212,"y":98.2,"z":-403.166},"rotation":{"x":0,"y":198.83,"z":0},
             "componentProperties":[[50,[{"key":"use_level_event_click","value":{"type":2,"valueArray":[{"valueBit64":0}]}}]]]}]]}
            """);
        var template = Path.Combine(json, "Interactive", "InteractiveData", "data_int_interact_bomb_spawner.json");
        var barrel = JObject.Parse("""
            {"id":"int_interact_bomb_spawner","configProperties":[{"key":"radius","value":{"type":5,"valueArray":[{"valueBit64":1106247680}]}}],
             "componentList":[{"$type":"Beyond_Gameplay_BombSpawnerComponentData","propertyList":[
               {"key":"maxDistance","value":{"type":5,"valueArray":[{"valueBit64":1106247680}]}},
               {"key":"bombTemplateId","value":{"type":7,"valueArray":[{"valueString":"abilityentity_interact_bomb"}]}},
               {"key":"bombSkillId","value":{"type":7,"valueArray":[{"valueString":"int_interact_bomb_spawn_abilityentity"}]}}
             ]}]}
            """);
        Write(template, barrel.ToString());
        var spawner = EndfieldServerAssets.MaymayBombSpawner(json, "map01_lv001");
        Expect((int?)spawner["slot"] == 40001 && (float?)spawner["carryRange"] == 30 && (float?)spawner["rotation"]?[1] == 198.83f,
            "the script-owned bomb barrel carries native range and authored rotation");
        barrel["configProperties"]![0]!["value"]!["valueArray"]![0]!["valueBit64"] = 1092616192;
        Write(template, barrel.ToString());
        Expect(Throws(() => EndfieldServerAssets.MaymayBombSpawner(json, "map01_lv001")), "an inconsistent bomb carry distance is rejected");
    }

    private static void TestValleySemyon(string root)
    {
        const string groupId = "shop_common_map01_lv001_3";
        const string shopId = groupId + "_1";
        const string sword = "wpn_sword_0008";
        const string other = "wpn_claym_0003";
        const string currency = "item_domain_tundra_coupon";
        var json = Path.Combine(root, "semyon-json");
        Expect(EndfieldServerAssets.ValleySemyon(root, json, root)["route"]?.Type == JTokenType.Null,
            "a source without the Valley mission exports an empty Semyon route");
        var mission = Path.Combine(json, "MissionRuntimeAsset", "e1m3.json");
        Write(mission, """{"questDic":{"e1m3_q#29":{}},"mainPathQuests":["e1m3_q#29"]}""");
        Expect(EndfieldServerAssets.ValleySemyon(root, json, root)["route"]?.Type == JTokenType.Null,
            "an older selection without Semyon's quests still exports an empty route");
        Write(mission, """{"questDic":{"e1m3_q#30":{}},"mainPathQuests":["e1m3_q#30"]}""");
        Expect(Throws(() => EndfieldServerAssets.ValleySemyon(root, json, root)), "a partial Semyon quest sequence reports missing authored objectives");

        var goods = new JObject { ["good-sword"] = Good("good-sword", "reward-sword", 0.5), ["good-other"] = Good("good-other", "reward-other", 1) };
        var rewards = new JObject { ["reward-sword"] = Reward("reward-sword", sword), ["reward-other"] = Reward("reward-other", other) };
        var tables = new Dictionary<string, JToken>
        {
            ["ShopGroupTable"] = new JObject { [groupId] = new JObject { ["shopGroupId"] = groupId, ["shopGroupType"] = 0,
                ["randGoodsBaseLimit"] = 0, ["randGoodsDailyAddLimit"] = 0, ["shopIds"] = new JArray(shopId),
                ["unlockConditions"] = new JArray(new JObject { ["conditionId"] = "unlock_map01_lv001_3_condition_1" }) } },
            ["ShopTable"] = new JObject { [shopId] = new JObject { ["shopId"] = shopId, ["shopGroupId"] = groupId, ["shopGroupNumber"] = 1,
                ["shopRefreshType"] = 0, ["shopRefreshCycleType"] = 0, ["isShowWhenLock"] = false, ["unlockConditions"] = new JArray(),
                ["shopGoodsIds"] = new JArray("good-other", "good-sword") } },
            ["ItemTable"] = new JObject { [currency] = Item(currency, 53), [sword] = Item(sword, 5), [other] = Item(other, 5) },
            ["ItemTypeTable"] = new JObject { ["53"] = new JObject { ["storageSpace"] = 1 } },
            ["ShopGoodsTable"] = goods, ["RewardTable"] = rewards,
            ["WeaponBasicTable"] = new JObject { [sword] = new JObject { ["weaponId"] = sword }, [other] = new JObject { ["weaponId"] = other } },
        };
        var stock = EndfieldServerAssets.SemyonShop(name => tables[name]);
        Expect(stock["goods"] is JArray { Count: 2 } rows && (string?)rows[0]["itemId"] == other && (string?)rows[1]["itemId"] == sword &&
            (int?)rows[1]["price"] == 100 && (float?)rows[1]["cnDiscount"] == 0.5f && (int?)rows[1]["limitRefreshType"] == 0,
            "Semyon's authored goods are exported in shop order with fixed rewards, base price and separate discount metadata");
        goods["good-sword"]!["unlockConditions"] = new JArray(new JObject { ["conditionId"] = "unowned-gate" });
        Expect(Throws(() => EndfieldServerAssets.SemyonShop(name => tables[name])), "a newly gated shop good cannot be emitted without its condition");
        goods["good-sword"]!["unlockConditions"] = new JArray();
        rewards["reward-sword"]!["probItemBundles"] = new JArray(new JObject { ["id"] = sword });
        Expect(Throws(() => EndfieldServerAssets.SemyonShop(name => tables[name])), "a random reward cannot replace a fixed shop weapon");

        const string optionsPrefix = "option_dlg_map01_lv001_env_10_1_";
        string[] types = ["TreeTrunkNode", "TreeOptionNode", "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TransitionNode",
            "TreeOpenUINode", "TreeFinishNode", "TreeFinishNode"];
        (int From, int To)[] edges = [(0, 1), (1, 2), (1, 5), (1, 8), (2, 3), (3, 4), (4, 1), (5, 6), (6, 7)];
        var nodes = new JArray(types.Select((type, index) => new JObject { ["$id"] = index.ToString(), ["$type"] = "Beyond.Gameplay.Dialog" + type }));
        nodes[1]["_canSkip"] = false;
        nodes[1]["_normalOptions"] = new JArray(Option("001", 58, 0, ""), Option("002", 59, 1, "trade"), Option("003", 60, 2, "exit"));
        nodes[6]["_actionData"] = new JObject { ["$type"] = "Beyond.Gameplay.DialogOpenUIAction", ["actionEnum"] = 57, ["panelType"] = 6,
            ["param"] = """{"shopGroupId":"shop_common_map01_lv001_3"}""" };
        nodes[7]["finishId"] = 1;
        var graph = new JObject { ["nodes"] = nodes, ["derivedData"] = new JObject { ["_dialogType"] = 1 },
            ["connections"] = new JArray(edges.Select(edge => new JObject { ["_sourceNode"] = new JObject { ["$ref"] = edge.From.ToString() },
                ["_targetNode"] = new JObject { ["$ref"] = edge.To.ToString() } })) };
        var numbers = new JObject { [optionsPrefix + "001"] = 4283, [optionsPrefix + "002"] = 4284, [optionsPrefix + "003"] = 4285 };
        var env = EndfieldServerAssets.SemyonEnvironmentDialogue(graph, numbers);
        Expect((int?)env["infoOption"] == 4283 && (int?)env["tradeFinishId"] == 1 && (int?)env["exitFinishId"] == 0,
            "the saved Semyon proxy retains the information loop and two distinct terminals");
        graph["connections"]![6]!["_targetNode"]!["$ref"] = "8";
        Expect(Throws(() => EndfieldServerAssets.SemyonEnvironmentDialogue(graph, numbers)), "the information option must loop back without finishing or opening the shop");

        static JObject Item(string id, int type) => new() { ["id"] = id, ["type"] = type };
        static JObject Good(string id, string reward, double discount) => new()
        {
            ["goodsId"] = id, ["shopId"] = shopId, ["moneyId"] = currency, ["price"] = 100, ["cnDiscount"] = discount,
            ["limitCount"] = 1, ["limitCountRefreshType"] = 0, ["isShowWhenLock"] = false, ["unlockConditions"] = new JArray(),
            ["weaponGachaPoolId"] = "", ["relatedWeaponGachPoolId"] = "", ["rewardId"] = reward,
        };
        static JObject Reward(string id, string item) => new()
        {
            ["rewardId"] = id, ["probItemBundles"] = new JArray(), ["itemBundles"] = new JArray(new JObject { ["id"] = item, ["count"] = 1 }),
        };
        static JObject Option(string suffix, int logic, int index, string icon) => new()
        {
            ["_optionId"] = optionsPrefix + suffix, ["logicId"] = logic, ["index"] = index, ["overrideOptionIconType"] = icon,
        };
    }

    private static void TestValleyAndreHandoff(string root)
    {
        var json = Path.Combine(root, "andre-handoff-json");
        Expect(EndfieldServerAssets.ValleyAndreHandoff(root, json, root)["route"]?.Type == JTokenType.Null,
            "a source without the Valley mission can omit Andre's basement handoff");
        var mission = Path.Combine(json, "MissionRuntimeAsset", "e1m3.json");
        Write(mission, """{"questDic":{"e1m3_q#39":{}},"mainPathQuests":["e1m3_q#39"]}""");
        Expect(EndfieldServerAssets.ValleyAndreHandoff(root, json, root)["route"]?.Type == JTokenType.Null,
            "a source without the authored basement dialogue objective can still export the arrival independently");
        Write(mission, """{"questDic":{"e1m3_q#22":{}},"mainPathQuests":["e1m3_q#22"]}""");
        Expect(Throws(() => EndfieldServerAssets.ValleyAndreHandoff(root, json, root)), "a partial basement objective diagnoses its missing predecessor");

        var script = new JObject { ["scriptId"] = 2100130027L, ["startType"] = 1 };
        var touch = Action("ScriptEvent_OnLeaderEnterTriggerVolume", 4, 5, false);
        touch["_filterMode"] = true;
        touch["_triggerTarget"] = 0;
        touch["_validate"] = Constant(true);
        touch["_triggerSlotIdFilter"] = Constant(80001);
        var first = WaitForDialog(5, 6, "dlg_e1m3_13");
        var remote = Action("PlayRemoteComm", 6, 7);
        remote["_remoteCommId"] = Constant("remotecomm_e1m3_3");
        var second = WaitForDialog(7, 8, "dlg_e1m3_13d5");
        var callback = Action("CallServer", 8, -1);
        callback["_uid"] = "ad503cc2";
        callback["_eventName"] = Constant("#ad503cc2");
        callback["_waitForCallback"] = true;
        callback["_useCustomEvent"] = false;
        callback["_withEventArgs"] = false;
        script["actionMap"] = new JObject { ["dataMap"] = new JObject { ["headerList"] = new JArray(touch),
            ["actionList"] = new JArray(first, remote, second, callback) } };
        Expect(EndfieldServerAssets.AndreHandoffActions(script, 2100130027, 80001) == ("remotecomm_e1m3_3", "#ad503cc2"),
            "the basement touch runs both waiting dialogues around the remote communication before the waiting callback");
        second["_nextID"] = -1;
        Expect(Throws(() => EndfieldServerAssets.AndreHandoffActions(script, 2100130027, 80001)), "the second dialogue must lead to the basement callback");
        second["_nextID"] = 8;
        callback["_withEventArgs"] = true;
        Expect(Throws(() => EndfieldServerAssets.AndreHandoffActions(script, 2100130027, 80001)), "the basement callback uses the authored argument-free request");

        const string option1 = "option_dlg_e1m3_13d5_1_001";
        const string option2 = "option_dlg_e1m3_13d5_1_002";
        string[] types = ["TreeTrunkNode", "TreeTrunkNode", "TransitionNode", "TreeOptionNode", "TransitionNode", "TreeTrunkNode",
            "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TreeFinishNode",
            "TreeExActorNode", "TreeExActorNode", "TransitionNode", "TreeTrunkNode", "TreeExActorNode", "TreeExSummaryNode"];
        (int From, int To)[] edges = [(0, 1), (0, 18), (1, 2), (2, 3), (3, 4), (3, 15), (4, 5), (5, 6), (5, 14),
            (6, 7), (7, 8), (8, 9), (9, 10), (10, 11), (10, 13), (11, 12), (15, 16), (16, 6), (16, 17)];
        var nodes = new JArray(types.Select((type, index) => new JObject { ["$id"] = index.ToString(), ["$type"] = "Beyond.Gameplay.Dialog" + type }));
        nodes[3]["_normalOptions"] = new JArray(new JObject { ["_optionId"] = option1, ["logicId"] = 17 },
            new JObject { ["_optionId"] = option2, ["logicId"] = 37, ["index"] = 1 });
        var graph = new JObject { ["nodes"] = nodes, ["derivedData"] = new JObject { ["_dialogType"] = 2 },
            ["connections"] = new JArray(edges.Select(edge => new JObject { ["_sourceNode"] = new JObject { ["$ref"] = edge.From.ToString() },
                ["_targetNode"] = new JObject { ["$ref"] = edge.To.ToString() } })) };
        var numbers = new JObject { [option1] = 257, [option2] = 241 };
        var (options, finish) = EndfieldServerAssets.AndreHandoffDialogue(graph, numbers, first: false);
        Expect(options.SequenceEqual(new[] { 257, 241 }) && finish == 0,
            "both alternative basement answers reach the same ordinary finish");
        graph["connections"]![17]!["_targetNode"]!["$ref"] = "3";
        Expect(Throws(() => EndfieldServerAssets.AndreHandoffDialogue(graph, numbers, first: false)),
            "the alternate answer must join the same dialogue finish instead of requiring another choice");

        static JObject Constant(JToken value) => new() { ["constValue"] = value, ["paramSource"] = 0 };
        static JObject Action(string type, int id, int next, bool current = true) => new()
        {
            ["$type"] = "Beyond_Gameplay_Actions_" + type, ["_ID"] = id, ["_nextID"] = next,
            ["scopeMask"] = 1, ["useCurrentScope"] = current, ["useGraphScope"] = true,
        };
        static JObject WaitForDialog(int id, int next, string name)
        {
            var action = Action("StartDialogAction", id, next);
            action["_dialogId"] = Constant(name);
            action["_shouldWaitForFinish"] = Constant(true);
            return action;
        }
    }

    private static void TestValleyQinHandoff(string root)
    {
        var json = Path.Combine(root, "qin-handoff-json");
        Expect(EndfieldServerAssets.ValleyQinHandoff(json, root)["route"]?.Type == JTokenType.Null,
            "a source without the Valley mission can omit the comm station introduction");
        var mission = Path.Combine(json, "MissionRuntimeAsset", "e1m3.json");
        Write(mission, """{"questDic":{"e1m3_q#42":{}},"mainPathQuests":["e1m3_q#42"]}""");
        Expect(EndfieldServerAssets.ValleyQinHandoff(json, root)["route"]?.Type == JTokenType.Null,
            "a selected source containing only the comm station arrival has no introduction binding");
        Write(mission, """{"questDic":{"e1m3_q#41":{}},"mainPathQuests":["e1m3_q#41"]}""");
        Expect(Throws(() => EndfieldServerAssets.ValleyQinHandoff(json, root)), "an incomplete introduction diagnoses its missing arrival predecessor");

        var script = JObject.Parse("""
            {"scriptId":2100130043,"startType":1,"actionMap":{"dataMap":{"headerList":[
              {"$type":"Beyond_Gameplay_Actions_ScriptEvent_OnLeaderEnterTriggerVolume","_ID":4,"_nextID":5,
               "scopeMask":1,"useCurrentScope":false,"useGraphScope":true,"_filterMode":true,"_triggerTarget":0,
               "_validate":{"paramSource":0,"constValue":true},"_triggerSlotIdFilter":{"paramSource":0,"constValue":80001}}
            ],"actionList":[
              {"$type":"Beyond_Gameplay_Actions_StartDialogAndTeleportAction","_ID":5,"_nextID":6,"_uid":"54772412",
               "scopeMask":1,"useCurrentScope":true,"useGraphScope":true,"levelIdStr":{"paramSource":1000},
               "position":{"paramSource":0,"constValue":{"x":-20.15401,"y":97.99737,"z":-373.6279}},
               "rotationEuler":{"paramSource":0,"constValue":{"x":0,"y":270,"z":0}},
               "teleportUIType":{"paramSource":0,"constValue":0},"teleportId":{"paramSource":0,"constValue":"TpForLs_2100130043_54772412"},
               "_dialogId":{"paramSource":0,"constValue":"dlg_e1m3_14"}},
              {"$type":"Beyond_Gameplay_Actions_CallServer","_ID":6,"_nextID":-1,"_uid":"8c31e97d",
               "scopeMask":1,"useCurrentScope":true,"useGraphScope":true,"_waitForCallback":true,"_useCustomEvent":false,
               "_withEventArgs":false,"_eventName":{"paramSource":0,"constValue":"#8c31e97d"}}
            ]}}}
            """);
        var (travel, id, terminal) = EndfieldServerAssets.CommIntroActions(script, 2100130043, 80001);
        var validation = JObject.Parse("""
            {"id":"TpForLs_2100130043_54772412","subDataParentId":2100130000,"sceneId":"map01_lv001","teleportReason":1002,
             "uiTypeOut":0,"deviation":0,"position":{"x":-20.15401,"y":97.99737,"z":-373.6279},
             "rotationEuler":{"x":0,"y":270,"z":0}}
            """);
        var landing = EndfieldServerAssets.CommIntroLanding(travel, validation, "map01_lv001", id);
        Expect(terminal == "#8c31e97d" && landing.Yaw == 270f && landing.Position.SequenceEqual(new[] { -20.15401f, 97.99737f, -373.6279f }),
            "the introduction projects its exact dialogue teleport and separate terminal event");
        validation["rotationEuler"]!["y"] = 0;
        Expect(Throws(() => EndfieldServerAssets.CommIntroLanding(travel, validation, "map01_lv001", id)), "the introduction does not accept a mismatched landing pose");
        script["actionMap"]!["dataMap"]!["actionList"]![1]!["_waitForCallback"] = false;
        Expect(Throws(() => EndfieldServerAssets.CommIntroActions(script, 2100130043, 80001)), "the introduction requires the authored waiting callback");
    }

    private static void TestValleyCommRepair(string root)
    {
        var json = Path.Combine(root, "comm-repair-json");
        var mission = Path.Combine(json, "MissionRuntimeAsset", "e1m3.json");
        Write(mission, """{"questDic":{"e1m3_q#41":{}},"mainPathQuests":["e1m3_q#41"]}""");
        Expect(EndfieldServerAssets.ValleyCommRepair(json)["route"]?.Type == JTokenType.Null,
            "a selected source containing only the introduction has no comm station repair binding");
        Write(mission, """{"questDic":{"e1m3_q#44":{}},"mainPathQuests":["e1m3_q#44"]}""");
        Expect(Throws(() => EndfieldServerAssets.ValleyCommRepair(json)), "a partial board objective diagnoses the missing repair bridge and introduction");

        var header = Action("ScriptEvent_OnCustomEvent", 43, 1, false);
        header["_triggerActiveDuring"] = 0;
        header["_triggerTarget"] = 0;
        header["_filterMode"] = false;
        header["_validate"] = Constant(true);
        header["_eventKey"] = Constant("#d7eee1d5");
        var getter = Action("GetterBool", 0, -1, false);
        getter["_value"] = new JObject { ["paramSource"] = 300, ["path"] = "comm_fixed" };
        var guard = Action("CheckBoolIfFalse", 1, 2);
        guard["_value"] = new JObject { ["paramSource"] = -1, ["idRef"] = 0 };
        var playback = Action("PlayCutsceneAction", 11, 12);
        playback["_cutsceneId"] = Constant("cutscene_e1m3_2");
        playback["_shouldWaitForFinish"] = Constant(true);
        var callback = Action("CallServer", 4, -1);
        callback["_uid"] = "04f62301";
        callback["_waitForCallback"] = true;
        callback["_withEventArgs"] = false;
        callback["_useCustomEvent"] = false;
        callback["_eventName"] = Constant("#04f62301");
        var actions = new JArray(guard, Action("StartLevelCustomPerformance", 2, 8), Action("BlackScreenFadeIn", 8, 9),
            Action("WaitForSeconds", 9, 10), Action("BlackScreenFadeOut", 10, 11), playback, Action("BlackScreenFadeIn", 12, 3),
            Action("ExitLevelCustomPerformance", 3, 4), callback);
        var script = new JObject { ["scriptId"] = 2100130002L, ["startType"] = 1,
            ["actionMap"] = new JObject { ["dataMap"] = new JObject { ["headerList"] = new JArray(header),
                ["getterList"] = new JArray(getter), ["actionList"] = actions } } };
        Expect(EndfieldServerAssets.CommRepairActions(script, 2100130002) == ("#d7eee1d5", "#04f62301", "cutscene_e1m3_2"),
            "the repair uses its authored cutscene and waiting terminal after the false property guard");
        playback["_shouldWaitForFinish"] = Constant(false);
        Expect(Throws(() => EndfieldServerAssets.CommRepairActions(script, 2100130002)), "the repair cannot complete before the authored cutscene finishes");

        static JObject Constant(JToken value) => new() { ["constValue"] = value, ["paramSource"] = 0 };
        static JObject Action(string type, int id, int next, bool current = true) => new()
        {
            ["$type"] = "Beyond_Gameplay_Actions_" + type, ["_ID"] = id, ["_nextID"] = next,
            ["scopeMask"] = 1, ["useCurrentScope"] = current, ["useGraphScope"] = true,
        };
    }

    private static void TestValleyCommFinale(string root)
    {
        var json = Path.Combine(root, "comm-finale-json");
        var guides = Path.Combine(root, "comm-finale-guides");
        var mission = Path.Combine(json, "MissionRuntimeAsset", "e1m3.json");
        Write(mission, """{"questDic":{"e1m3_q#45":{}},"mainPathQuests":["e1m3_q#45"]}""");
        Expect(EndfieldServerAssets.ValleyCommFinale(json, root, guides)["route"]?.Type == JTokenType.Null,
            "a selected source containing only the communications repair has no finale binding");
        Write(mission, """{"questDic":{"e1m3_q#46":{}},"mainPathQuests":["e1m3_q#46"]}""");
        Expect(Throws(() => EndfieldServerAssets.ValleyCommFinale(json, root, guides)), "a partial finale diagnoses its missing repair predecessor");
        Expect(EndfieldServerAssets.CommFinaleGuides(guides) == (null, null), "an absent guide corpus contributes no finale guide metadata");
        Write(mission, """
            {"missionId":"e1m3","levelId":"map01_lv001","scope":0,"mainPathQuests":["e1m3_q#45","e1m3_q#46"],
             "questDic":{"e1m3_q#45":{},"e1m3_q#46":{"questId":"e1m3_q#46","overrideLevelId":false,"rewardId":"",
              "objectiveConditionNum":1,"prevQuestIdList":["e1m3_q#45"],"objectiveList":[{"condition":{
               "$type":"Beyond.Gameplay.CheckTalkOptionFinish, Gameplay.Beyond","uniqueId":"cc968178","scopeMask":1,
               "useCurrentScope":false,"useGraphScope":true,"_dialogId":{"constValue":"dlg_e1m3_16"},"_finishId":{"constValue":-1}
             }}]}}}
            """);
        string? omission = null;
        Expect(EndfieldServerAssets.ValleyCommFinale(json, root, guides, message => omission = message)["route"]?.Type == JTokenType.Null &&
            omission?.Contains("q46 route omitted", StringComparison.Ordinal) == true,
            "a selected source with no converted guide corpus does not enable q46 and reports the omitted coverage");

        const string a = "option_dlg_e1m3_15_1_001";
        const string b = "option_dlg_e1m3_15_1_002";
        string[] types = ["TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TreeExActorNode",
            "TransitionNode", "TreeOptionNode", "TransitionNode", "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode",
            "TreeTrunkNode", "TreeFinishNode"];
        var nodes = new JArray(types.Select((type, index) => new JObject { ["$id"] = index.ToString(), ["$type"] = "Beyond.Gameplay.Dialog" + type }));
        nodes[7]["_normalOptions"] = new JArray(new JObject { ["_optionId"] = a, ["logicId"] = 44 },
            new JObject { ["_optionId"] = b, ["logicId"] = 969, ["index"] = 1 });
        (int From, int To)[] path = [(0, 1), (1, 2), (2, 3), (3, 4), (4, 5), (4, 6), (6, 7), (7, 8), (7, 8),
            (8, 9), (9, 10), (10, 11), (11, 12), (12, 13), (13, 14)];
        var links = new JArray(path.Select(edge => new JObject { ["_sourceNode"] = new JObject { ["$ref"] = edge.From.ToString() },
            ["_targetNode"] = new JObject { ["$ref"] = edge.To.ToString() } }));
        var graph = new JObject { ["nodes"] = nodes, ["connections"] = links, ["derivedData"] = new JObject { ["_dialogType"] = 2 } };
        var numbers = new JObject { [a] = 161, [b] = 70 };
        Expect(EndfieldServerAssets.CommFinaleOptions(graph, numbers, farewell: false).SequenceEqual(new[] { 161, 70 }),
            "the debrief retains two choices sharing one finish while auxiliary actor nodes remain visual");
        links.RemoveAt(8);
        Expect(Throws(() => EndfieldServerAssets.CommFinaleOptions(graph, numbers, farewell: false)),
            "the debrief does not export a choice after its authored edge is lost");
    }

    private static void TestValleyBridgeEncounter(string root)
    {
        var json = Path.Combine(root, "bridge-encounter-json");
        var mission = Path.Combine(json, "MissionRuntimeAsset", "e1m4.json");
        Expect(EndfieldServerAssets.ValleyBridgeEncounter(json)["route"]?.Type == JTokenType.Null,
            "a source without the Valley bridge mission has no encounter binding");
        Write(mission, """{"questDic":{"e1m4_q#3":{}},"mainPathQuests":["e1m4_q#3"]}""");
        Expect(Throws(() => EndfieldServerAssets.ValleyBridgeEncounter(json)), "a partial bridge mission cannot enable the encounter");

        const int scriptId = 2100170005;
        (int Slot, string Template, int Level)[] actors =
            [(30021, "eny_0018_lbtough", 14), (30028, "eny_0033_lbhunt", 12), (30029, "eny_0033_lbhunt", 12)];
        var position = new JObject { ["x"] = -540, ["y"] = 121, ["z"] = -165 };
        var rotation = new JObject { ["x"] = 0, ["y"] = 100, ["z"] = 0 };
        var group = new JArray(actors.Select(actor => new JObject { ["entityPtr"] = new JObject
            { ["logicId"] = scriptId, ["slotId"] = actor.Slot, ["useSlotId"] = true } }));
        var layer = new JObject { ["enemyGroup"] = new JArray(new JObject { ["groupId"] = 170002, ["slot"] = group }) };
        var script = new JObject { ["enemies"] = new JArray(actors.Select(actor => new JArray(actor.Slot, new JObject
        {
            ["belongLevelScriptId"] = scriptId, ["levelLogicId"] = 0, ["enemyGroupId"] = 170002, ["entityType"] = 16,
            ["createState"] = 1, ["level"] = actor.Level, ["respawnable"] = false, ["entityDataIdKey"] = actor.Template,
            ["position"] = position.DeepClone(), ["rotation"] = rotation.DeepClone(),
        }))) };
        var snapshots = new JArray(actors.Select(actor => new JObject { ["entityType"] = 16, ["detailId"] = actor.Template,
            ["position"] = position.DeepClone(), ["rotation"] = rotation.DeepClone() }));
        var registry = new JObject { ["m_scriptEntityIdList"] = new JArray(actors.Select(actor =>
            new JObject { ["scriptIdGlobal"] = scriptId, ["slotId"] = actor.Slot })), ["m_scriptEntityBriefInfo"] = snapshots };
        var result = EndfieldServerAssets.BridgeEncounterActors(script, layer, registry);
        Expect(result.Select(row => ((int)row["slotId"]!, (string)row["templateId"]!, (int)row["level"]!)).SequenceEqual(actors),
            "the bridge projection retains exactly the three group members and their authored levels");
        snapshots[1]["position"]!["x"] = -539;
        Expect(Throws(() => EndfieldServerAssets.BridgeEncounterActors(script, layer, registry)),
            "an enemy position outside registry rounding tolerance cannot be projected");
        snapshots[1]["position"]!["x"] = -540;
        group[1]["entityPtr"]!["logicId"] = 0;
        Expect(Throws(() => EndfieldServerAssets.BridgeEncounterActors(script, layer, registry)),
            "the bridge projection rejects a group member owned by another script");
    }

    private static void TestValleyBridgeAftermath(string root)
    {
        var json = Path.Combine(root, "bridge-aftermath-json");
        var mission = Path.Combine(json, "MissionRuntimeAsset", "e1m4.json");
        Write(mission, """{"questDic":{"e1m4_q#3":{}},"mainPathQuests":["e1m4_q#3"]}""");
        Expect(EndfieldServerAssets.ValleyBridgeAftermath(json)["route"]?.Type == JTokenType.Null,
            "a source with only the fixed bridge encounter leaves the aftermath disabled");
        Write(mission, """{"questDic":{"e1m4_q#12":{}},"mainPathQuests":["e1m4_q#12"]}""");
        Expect(Throws(() => EndfieldServerAssets.ValleyBridgeAftermath(json)),
            "an incomplete authored quest chain cannot enable the bridge aftermath");

        var properties = new JObject
        {
            ["propertyIdToKeyMap"] = new JArray(new JArray(1027, "TeleportPos"), new JArray(1028, "TeleportRot")),
            ["properties"] = new JArray(Vector("TeleportPos", -534.5f, 121f, -169.25f), Vector("TeleportRot", 0f, 105.625f, 0f)),
        };
        var (position, rotation) = EndfieldServerAssets.BridgeAftermathPose(properties);
        Expect(position.SequenceEqual(new[] { -534.5f, 121f, -169.25f }) && rotation.SequenceEqual(new[] { 0f, 105.625f, 0f }),
            "the aftermath uses both authored f32 vectors from the level script brief");
        properties["propertyIdToKeyMap"]![0]![0] = 1026;
        Expect(Throws(() => EndfieldServerAssets.BridgeAftermathPose(properties)),
            "the aftermath rejects a pose attached to a different property ID");

        static JObject Vector(string key, params float[] coordinates) => new()
        {
            ["key"] = key, ["value"] = new JObject { ["type"] = 11, ["valueArray"] =
                new JArray(coordinates.Select(value => new JObject { ["valueBit64"] = BitConverter.SingleToInt32Bits(value) })) },
        };
    }

    private static void TestValleyBridgeWave(string root)
    {
        var json = Path.Combine(root, "bridge-wave-json");
        var mission = Path.Combine(json, "MissionRuntimeAsset", "e1m4.json");
        Write(mission, """{"questDic":{"e1m4_q#12":{}},"mainPathQuests":["e1m4_q#12"]}""");
        Expect(EndfieldServerAssets.ValleyBridgeWave(json)["route"]?.Type == JTokenType.Null,
            "a source with only the bridge aftermath has no wave binding");
        Write(mission, """{"questDic":{"e1m4_q#13":{}},"mainPathQuests":["e1m4_q#13"]}""");
        Expect(Throws(() => EndfieldServerAssets.ValleyBridgeWave(json)),
            "a bridge wave without its authored quest prerequisites cannot be projected");

        (int Id, float Delay)[] slots = [(7, 0f), (11, 0.2f), (6, 0.1f), (12, 0.2f)];
        var actions = new JArray(slots.Select((slot, index) => new JArray(index + 1, new JObject
        {
            ["$type"] = "Beyond_Gameplay_SpawnerActions_SpawnMonsterFromTemplateV2", ["libraryKey"] = "E10A6545",
            ["actionId"] = slot.Id, ["routeId"] = slot.Id, ["timestamp"] = slot.Delay, ["spawnCount"] = 1, ["spawnInterval"] = 0f,
            ["defaultDisable"] = false, ["startPointInvalid"] = false, ["faceMainCharacter"] = true,
            ["randomizeRadius"] = 0f, ["randomizeEndPointRadius"] = 0f, ["position"] = Vec(index, 0, 0), ["rotation"] = Vec(0, 280, 0),
        })));
        var routes = new JArray(slots.Select(slot => new JArray(slot.Id, new JObject
        {
            ["routeId"] = slot.Id, ["patrolData"] = new JObject { ["actions"] = new JArray(new JObject { ["actionType"] = 1, ["position"] = Vec(14, 0, 0) }) },
        })));
        var group = new JObject { ["groupId"] = 2, ["groupMode"] = 1, ["timestamp"] = 0f, ["defaultDisable"] = false,
            ["limitGroupMaxCount"] = false, ["hasDeadlineBegin"] = false, ["actionMap"] = actions };
        var wave = new JObject { ["waveId"] = 1, ["waveMode"] = 0, ["timestamp"] = 0f, ["defaultDisable"] = false,
            ["isHidden"] = false, ["repeatable"] = false, ["hasDeadlineBegin"] = false, ["groupMap"] = new JArray { new JArray(1, group) } };
        var config = new JObject
        {
            ["configId"] = "sc_map01_lv001_2100170000", ["routeMap"] = routes, ["waveMap"] = new JArray { new JArray(1, wave) },
            ["enemyLibrary"] = new JArray(new JObject { ["key"] = "E10A6545", ["enemyId"] = "eny_0029_lbmob",
                ["enemyLevel"] = 12, ["forceToBattle"] = true }),
            ["settings"] = new JObject { ["autoComplete"] = true, ["enemyLevelUseLevelGrade"] = false, ["forbidDrop"] = true,
                ["noNavmeshMove"] = false, ["stopExploreMusic"] = true },
        };
        float[] anchor = [-525.56335f, 121.27989f, -171.99239f];
        var projected = EndfieldServerAssets.BridgeWaveEnemies(config, anchor, [0, 0, 0]);
        Expect(projected.Select(row => (int)row["actionId"]!).SequenceEqual(slots.Select(slot => slot.Id)) &&
            projected.All(row => (string?)row["libraryKey"] == "E10A6545" && row["position"]!.Values<float>().SequenceEqual(anchor)),
            "the wave projects four exact spawn mappings from one library and keeps the common anchor");
        group["groupId"] = 1;
        Expect(Throws(() => EndfieldServerAssets.BridgeWaveEnemies(config, anchor, [0, 0, 0])),
            "the wave rejects the dictionary group key in place of the real wire group ID");
        group["groupId"] = 2;
        config["settings"]!["forbidDrop"] = false;
        Expect(Throws(() => EndfieldServerAssets.BridgeWaveEnemies(config, anchor, [0, 0, 0])),
            "the wave rejects changes to the authored no-drop policy");

        static JObject Vec(float x, float y, float z) => new() { ["x"] = x, ["y"] = y, ["z"] = z };
    }

    private static void TestValleyBridgeReturn(string root)
    {
        var json = Path.Combine(root, "bridge-return-json");
        var mission = Path.Combine(json, "MissionRuntimeAsset", "e1m4.json");
        Write(mission, """{"questDic":{"e1m4_q#13":{}},"mainPathQuests":["e1m4_q#13"]}""");
        Expect(EndfieldServerAssets.ValleyBridgeReturn(json, root)["route"]?.Type == JTokenType.Null,
            "a source with only the bridge wave has no bridge return binding");
        Write(mission, """{"questDic":{"e1m4_q#22":{}},"mainPathQuests":["e1m4_q#22"]}""");
        Expect(Throws(() => EndfieldServerAssets.ValleyBridgeReturn(json, root)),
            "the stage-three bridge return requires its authored quest chain");

        const string option = "option_dlg_e1m4_3_1_001";
        string[] chain = ["0", "1", "2", "3", "4", "5", "6", "7", "10", "13", "14", "17", "21", "25", "29", "30"];
        var nodes = new JArray(chain.Select(id => new JObject { ["$id"] = id, ["$type"] = "Beyond.Gameplay.Dialog" + (id switch
        {
            "0" or "3" or "29" => "TransitionNode", "4" => "TreeOptionNode", "30" => "TreeFinishNode", _ => "TreeTrunkNode",
        }) }));
        nodes[4]["_normalOptions"] = new JArray(new JObject { ["_optionId"] = option, ["logicId"] = 34 });
        nodes.Add(new JObject { ["$id"] = "42", ["$type"] = "Beyond.Gameplay.DialogTreeExActorNode" });
        var links = new JArray(chain.Zip(chain.Skip(1)).Select(pair => Edge(pair.First, pair.Second)));
        links.Add(Edge("1", "42"));
        var graph = new JObject { ["nodes"] = nodes, ["connections"] = links, ["derivedData"] = new JObject { ["_dialogType"] = 2 } };
        var numbers = new JObject { [option] = 1414 };
        Expect(EndfieldServerAssets.BridgeReturnChoice(graph, numbers) == (1414, 0),
            "the rooted bridge return requires the exact option and finish with an auxiliary actor");
        links.Add(Edge("3", "30"));
        Expect(Throws(() => EndfieldServerAssets.BridgeReturnChoice(graph, numbers)),
            "the return dialogue cannot gain an alternate path that bypasses the required option");

        static JObject Edge(string source, string target) => new()
        {
            ["_sourceNode"] = new JObject { ["$ref"] = source }, ["_targetNode"] = new JObject { ["$ref"] = target },
        };
    }

    private static void TestValleyBridgeInspection(string root)
    {
        var json = Path.Combine(root, "bridge-inspection-json");
        var mission = Path.Combine(json, "MissionRuntimeAsset", "e1m4.json");
        Write(mission, """{"questDic":{"e1m4_q#22":{}},"mainPathQuests":["e1m4_q#22"]}""");
        Expect(EndfieldServerAssets.ValleyBridgeInspection(root, json, root)["route"]?.Type == JTokenType.Null,
            "a source with only the bridge return has no switch inspection route");
        Write(mission, """{"questDic":{"e1m4_q#2":{}},"mainPathQuests":["e1m4_q#2"]}""");
        Expect(Throws(() => EndfieldServerAssets.ValleyBridgeInspection(root, json, root)),
            "a switch inspection without the return predecessor cannot be projected");

        var repair = JObject.Parse("""
            {"questId":"e1m4_q#16","questType":0,"overrideLevelId":false,"rewardId":"","objectiveConditionNum":1,
             "prevQuestIdList":["e1m4_q#7","e1m4_q#2"],"objectiveList":[{"condition":{
               "$type":"Beyond.Gameplay.GameConditionServerPlaceHolder, Gameplay.Beyond","uniqueId":"b53c8baf",
               "scopeMask":1,"useCurrentScope":false,"useGraphScope":true,
               "_comparer":{"constValue":3},"_progressToCompare":{"constValue":2}}}]}
            """);
        var followUp = JObject.Parse("""
            {"questId":"e1m4_q#17","questType":0,"overrideLevelId":false,"rewardId":"","objectiveConditionNum":1,
             "prevQuestIdList":["e1m4_q#16"],"objectiveList":[{"condition":{
               "$type":"Beyond.Gameplay.GameConditionServerPlaceHolder, Gameplay.Beyond","uniqueId":"c841756e",
               "scopeMask":1,"useCurrentScope":false,"useGraphScope":true,
               "_comparer":{"constValue":3},"_progressToCompare":{"constValue":1}}}]}
            """);
        var binding = EndfieldServerAssets.BridgeSwitchRepair(repair, followUp);
        Expect(binding.Count == 3 && (string?)binding["questId"] == "e1m4_q#16" &&
            (string?)binding["conditionId"] == "b53c8baf" && (int?)binding["target"] == 2,
            "the bridge repair exports the authored two-step server condition");
        followUp["prevQuestIdList"]![0] = "e1m4_q#7";
        Expect(Throws(() => EndfieldServerAssets.BridgeSwitchRepair(repair, followUp)),
            "repair must precede the switch activation quest");
        followUp["prevQuestIdList"]![0] = "e1m4_q#16";
        EndfieldServerAssets.ValidateBridgeLoweringObjective(followUp);
        followUp["objectiveList"]![0]!["condition"]!["_progressToCompare"]!["constValue"] = 2;
        Expect(Throws(() => EndfieldServerAssets.ValidateBridgeLoweringObjective(followUp)),
            "bridge lowering requires its authored one-unit MAIN objective");
        followUp["objectiveList"]![0]!["condition"]!["_progressToCompare"]!["constValue"] = 1;
        followUp["objectiveList"]![0]!["condition"]!["scopeMask"] = 2;
        Expect(Throws(() => EndfieldServerAssets.ValidateBridgeLoweringObjective(followUp)),
            "bridge lowering rejects a dimension-scoped objective");
        repair["objectiveList"]![0]!["condition"]!["_comparer"]!["constValue"] = 0;
        Expect(Throws(() => EndfieldServerAssets.BridgeSwitchRepair(repair, followUp)),
            "a different comparer cannot replace the authored repair condition");
        repair["objectiveList"]![0]!["condition"]!["_comparer"]!["constValue"] = 3;
        repair["objectiveList"]![0]!["condition"]!["_progressToCompare"]!["constValue"] = 1;
        Expect(Throws(() => EndfieldServerAssets.BridgeSwitchRepair(repair, followUp)),
            "a one-step objective cannot replace the bridge repair condition");
        repair["objectiveList"]![0]!["condition"]!["_progressToCompare"]!["constValue"] = 2;
        ((JArray)repair["prevQuestIdList"]!).RemoveAt(0);
        Expect(Throws(() => EndfieldServerAssets.BridgeSwitchRepair(repair, followUp)),
            "the repair route requires both authored alternative predecessors");

        const string option = "option_dlg_e1m4_4_1_001";
        (string Id, string Type)[] controls = [("0", "TransitionNode"), ("1", "TreeTrunkNode"), ("5", "TreeOptionNode"),
            ("6", "TreeTrunkNode"), ("8", "TreeFinishNode")];
        var nodes = new JArray(controls.Select(node => new JObject { ["$id"] = node.Id, ["$type"] = "Beyond.Gameplay.Dialog" + node.Type }));
        nodes[2]["_normalOptions"] = new JArray(new JObject { ["_optionId"] = option, ["logicId"] = 1042 });
        var links = new JArray(controls.Zip(controls.Skip(1)).Select(pair => new JObject
        {
            ["_sourceNode"] = new JObject { ["$ref"] = pair.First.Id }, ["_targetNode"] = new JObject { ["$ref"] = pair.Second.Id },
        }));
        var graph = new JObject { ["nodes"] = nodes, ["connections"] = links, ["derivedData"] = new JObject { ["_dialogType"] = 2 } };
        var numbers = new JObject { [option] = 2105 };
        Expect(EndfieldServerAssets.BridgeSurveyChoice(graph, numbers) == (2105, 0),
            "the survey offers only the authored choice and finish");
        nodes[2]["_normalOptions"]![0]!["logicId"] = 1043;
        Expect(Throws(() => EndfieldServerAssets.BridgeSurveyChoice(graph, numbers)),
            "a different survey choice cannot substitute for the authored logic ID");
    }

    private static void TestValleyBridgeSurveyArrival(string root)
    {
        var json = Path.Combine(root, "bridge-survey-arrival-json");
        Write(Path.Combine(json, "MissionRuntimeAsset", "e1m4.json"), """
            {"missionId":"e1m4","levelId":"map01_lv001","scope":0,"questDic":{
              "e1m4_q#10":{"questId":"e1m4_q#10","questType":0,"overrideLevelId":false,"rewardId":"","objectiveConditionNum":1,
                "prevQuestIdList":["e1m4_q#2"],"objectiveList":[{}]},
              "e1m4_q#5":{"questId":"e1m4_q#5","questType":0,"overrideLevelId":false,"rewardId":"","objectiveConditionNum":1,
                "prevQuestIdList":["e1m4_q#10"],"objectiveList":[{"condition":{
                  "$type":"Beyond.Gameplay.CombineCondition, Gameplay.Beyond","uniqueId":"bb0cb6ef","scopeMask":1,
                  "useGraphScope":true,"useCurrentScope":false,"conditionEvalString":"{0}or{1}","subConditions":[
                    {"$type":"Beyond.Gameplay.ReachDestination, Gameplay.Beyond","uniqueId":"a0af44db","scopeMask":1,
                     "useGraphScope":true,"useCurrentScope":false,"_mapId":{"constValue":"map01_lv001"},"_areaId":{"constValue":"e1m4_5"}},
                    {"$type":"Beyond.Gameplay.CheckLevelScriptPropertyBool, Gameplay.Beyond","uniqueId":"56bbfbdf","scopeMask":1,
                     "useGraphScope":true,"useCurrentScope":false,"_mapId":{"constValue":"map01_lv001"},"_scriptId":{"constValue":{"scriptId":2100170003}},
                     "_key":{"constValue":"Check_HasPower"},"_value":{"constValue":true},"_comparer":{"constValue":0}}
                  ]}}]}
            }}
            """);
        Write(Path.Combine(json, "LevelConfig", "map01_lv001.json"),
            """{"m_id":"map01_lv001","m_idNum":21,"m_scope":1,"m_isDimensionLevel":false}""");
        Write(Path.Combine(json, "GameplayConfig", "MissionAreaTable.json"), """
            {"m_areas":{"21":{"e1m4_5":{"missionAreaId":"e1m4_5","subDataParentId":2100170000,"activeOnTravelLine":false,
              "shape":{"type":2,"radius":15,"position":{"x":-378.62,"y":121.33,"z":-171.91},
               "size":{"x":50,"y":8,"z":40},"eulerAngles":{"x":0,"y":20,"z":0}}}}}}
            """);
        var route = EndfieldServerAssets.QuestArrivals(json)["routes"]?["e1m4_q#5"];
        Expect((string?)route?["conditionId"] == "bb0cb6ef" && (float?)route["bounds"]?["sphere"] == 15f &&
            route["bounds"]?["box"] == null, "the q5 authored area owns the OR objective and uses its sphere without box yaw");
    }

    private static void TestValleyPassGrid(string root)
    {
        var json = Path.Combine(root, "pre-valley-pass");
        Expect(EndfieldServerAssets.ValleyPassEntry(json, root)["route"]?.Type == JTokenType.Null,
            "a version without the Valley Pass mission exports no entry route");
        var map = JObject.Parse("""
            {"mapIdStr":"map01","sideGridNum":3,"levelIds":[0,21,0,0,2,0,0,0,0]}
            """);
        var (side, levels) = EndfieldServerAssets.ValleyPassGrid(map);
        Expect(side == 3 && levels.SequenceEqual(new[] { 0, 21, 0, 0, 2, 0, 0, 0, 0 }),
            "the Valley Pass export preserves the whole authored grid with a cardinal boundary");
        map["levelIds"] = new JArray(0, 0, 21, 2, 0, 0, 0, 0, 0);
        Expect(Throws(() => EndfieldServerAssets.ValleyPassGrid(map)),
            "the final cell of a row is not adjacent to the first cell of the following row");
        map["sideGridNum"] = 65;
        map["levelIds"] = new JArray(Enumerable.Range(0, 65 * 65).Select(i => i == 0 ? 21 : i == 1 ? 2 : 0));
        Expect(Throws(() => EndfieldServerAssets.ValleyPassGrid(map)), "the server and exporter share the same grid size limit");
    }

    private static void TestValleyPassRoadCount(string root)
    {
        var json = Path.Combine(root, "valley-pass-missions");
        Directory.CreateDirectory(json);
        Expect(EndfieldServerAssets.ValleyPassRoad(root, json, root)["route"]?.Type == JTokenType.Null,
            "a version without the Valley Pass mission exports no road route");
        var mission = JObject.Parse("""
            {"missionId":"e1m5","questDic":{"e1m5_q#6":{"objectiveList":[{"condition":{
                "$type":"Beyond.Gameplay.CheckMonsterKilled, Gameplay.Beyond", "uniqueId":"f9195a66", "useCurrentScope":false,
                "scopeMask":1, "useGraphScope":true, "_sceneId":{"constValue":"map01_lv002"}, "needKillAll":false,
                "_enemyIds":{"constValue":[
                    {"useSlotId":false,"logicId":200001258,"slotId":0}, {"useSlotId":false,"logicId":200001627,"slotId":0},
                    {"useSlotId":false,"logicId":200001554,"slotId":0}, {"useSlotId":false,"logicId":200001557,"slotId":0}
                ]}, "_targetValue":{"constValue":4}, "_comparer":{"constValue":3}
            }}]}}}
            """);
        var missionPath = Path.Combine(json, "e1m5.json");
        File.WriteAllText(missionPath, mission.ToString());
        var output = EndfieldServerAssets.MissionDefinitions(json);
        Expect((long?)output["missions"]?["e1m5"]?["quests"]?[0]?["objectives"]?[0]?["target"] == 4,
            "the authored four-kill target overrides the default completion count for the Valley Pass road encounter");
        var condition = mission["questDic"]!["e1m5_q#6"]!["objectiveList"]![0]!["condition"]!;
        condition["_comparer"]!["constValue"] = 0;
        File.WriteAllText(missionPath, mission.ToString());
        Expect(Throws(() => EndfieldServerAssets.MissionDefinitions(json)), "the Valley Pass encounter rejects an unverified kill comparator");
        condition["_comparer"]!["constValue"] = 3;
        condition["_enemyIds"]!["constValue"]![2]!["logicId"] = 200001555;
        File.WriteAllText(missionPath, mission.ToString());
        Expect(Throws(() => EndfieldServerAssets.MissionDefinitions(json)), "the Valley Pass encounter rejects an unrelated enemy ID");

        condition["_enemyIds"]!["constValue"]![2]!["logicId"] = 200001554;
        var second = mission["questDic"]!["e1m5_q#6"]!.DeepClone();
        var secondCondition = second["objectiveList"]![0]!["condition"]!;
        secondCondition["uniqueId"] = "372c2cd2";
        secondCondition["_targetValue"]!["constValue"] = 5;
        secondCondition["_enemyIds"]!["constValue"] = new JArray(new[] { 200001306, 200001307, 200001271, 200001272, 200001354 }
            .Select(id => new JObject { ["useSlotId"] = false, ["logicId"] = id, ["slotId"] = 0 }));
        mission["questDic"]!["e1m5_q#8"] = second;
        File.WriteAllText(missionPath, mission.ToString());
        var objectives = EndfieldServerAssets.MissionDefinitions(json)["missions"]!["e1m5"]!["quests"]!;
        Expect(objectives.Select(q => (long)q["objectives"]![0]!["target"]!).SequenceEqual(new long[] { 4, 5 }),
            "the two Valley Pass encounters keep their separate authored kill counts");
        secondCondition["_targetValue"]!["constValue"] = 4;
        File.WriteAllText(missionPath, mission.ToString());
        Expect(Throws(() => EndfieldServerAssets.MissionDefinitions(json)), "the second encounter rejects a four-kill target");
    }

    private static void TestValleyPassShelterChoices()
    {
        var paths = EndfieldServerAssets.ValleyPassShelterOptions([229, 230, 2065], [231, 2066], [1168, 2067], [2068, 2069]);
        var formatted = paths.Select(path => string.Join(",", path.Values<int>())).ToArray();
        Expect(paths.Count == 40 && formatted.Distinct().Count() == 40,
            "the shelter export enumerates every distinct normalized route through Soth's dialogue");
        Expect(paths.Count(path => path.Count() == 4) == 8 && paths.Count(path => path.Count() == 5) == 16 &&
            paths.Count(path => path.Count() == 6) == 16,
            "Soth's optional loops produce the distinct empty, single and ordered two-choice prefixes");
        Expect(formatted.Contains("2065,231,1168,2068") && formatted.Contains("229,230,2065,2066,2067,2069") &&
            formatted.Contains("230,229,2065,2066,2067,2069") && !formatted.Contains("229,230,229,2065,2066,2067,2069"),
            "the normalized finish list keeps the final occurrence of each optional question");
    }

    private static void TestValleyCampFightCount(string root)
    {
        var json = Path.Combine(root, "valley-camp");
        Expect(EndfieldServerAssets.ValleyCampBriefing(root, json, root)["route"]?.Type == JTokenType.Null,
            "a version without the Valley Camp mission exports no briefing route");
        Directory.CreateDirectory(json);
        var path = Path.Combine(json, "e1m6.json");
        var mission = JObject.Parse("""
            {"missionId":"e1m6","questDic":{"e1m6_q#2":{"objectiveList":[{"condition":{
              "$type":"Beyond.Gameplay.CheckMonsterKilled, Gameplay.Beyond", "uniqueId":"c96bf77e", "_sceneId":{"constValue":"map01_lv002"},
              "scopeMask":1,"useCurrentScope":false,"useGraphScope":true,"needKillAll":true,
              "_targetValue":{"constValue":7},"_comparer":{"constValue":3}
            }}]}}}
            """);
        var condition = mission["questDic"]!["e1m6_q#2"]!["objectiveList"]![0]!["condition"]!;
        var enemies = new JArray(new[] { 200001402, 200001403, 200001404, 200001621, 200001622, 200001623, 200001624 }
            .Select(id => new JObject { ["useSlotId"] = false, ["logicId"] = id, ["slotId"] = 0 }));
        condition["_enemyIds"] = new JObject { ["constValue"] = enemies };
        File.WriteAllText(path, mission.ToString());
        var quests = EndfieldServerAssets.MissionDefinitions(json)["missions"]!["e1m6"]!["quests"]!;
        Expect((long?)quests[0]?["objectives"]?[0]?["target"] == 7,
            "the Valley Camp fight mission uses its authored seven-monster target");
        condition["needKillAll"] = false;
        File.WriteAllText(path, mission.ToString());
        Expect(Throws(() => EndfieldServerAssets.MissionDefinitions(json)), "the Valley Camp fight requires its authored kill-all rule");
        condition["needKillAll"] = true;
        enemies[6]!["logicId"] = 200001625;
        File.WriteAllText(path, mission.ToString());
        Expect(Throws(() => EndfieldServerAssets.MissionDefinitions(json)), "the Valley Camp fight rejects a different base-scene placement");
    }

    private static void TestValleyCampOutpostPrerequisite(string root)
    {
        var json = Path.Combine(root, "valley-camp-outpost");
        Expect(EndfieldServerAssets.ValleyCampOutpost(json, root) == null, "a version without the Valley Camp mission exports no outpost route");
        var dir = Path.Combine(json, "MissionRuntimeAsset");
        Directory.CreateDirectory(dir);
        var mission = JObject.Parse("""
            {"missionId":"e1m6","missionType":0,"scope":0,"missionChapterBitmask":1,"levelId":"map01_lv002",
             "mainPathQuests":["e1m6_q#0d5","e1m6_q#1","e1m6_q#2","e1m6_q#2d7"],"questDic":{
               "e1m6_q#2":{"questId":"e1m6_q#2","questType":0,"overrideLevelId":false,"rewardId":"",
                 "objectiveConditionNum":1,"objectiveList":[{}],"prevQuestIdList":["e1m6_q#1"]},
               "e1m6_q#2d7":{"questId":"e1m6_q#2d7","questType":0,"overrideLevelId":false,"rewardId":"",
                 "objectiveConditionNum":1,"objectiveList":[{}],"prevQuestIdList":["e1m6_q#1"]}
             }}
            """);
        File.WriteAllText(Path.Combine(dir, "e1m6.json"), mission.ToString());
        Expect(Throws(() => EndfieldServerAssets.ValleyCampOutpost(json, root)),
            "the Valley Camp outpost cannot use the briefing quest in place of the seven-enemy encounter");
    }

    private static void TestValleySubPacPrerequisite(string root)
    {
        var json = Path.Combine(root, "valley-subpac");
        Expect(EndfieldServerAssets.ValleySubPac(root, json, root, root)["route"]?.Type == JTokenType.Null,
            "a version without the Valley Camp mission exports no Sub-PAC route");
        var dir = Path.Combine(json, "MissionRuntimeAsset");
        Directory.CreateDirectory(dir);
        var mission = JObject.Parse("""
            {"missionId":"e1m6","missionType":0,"scope":0,"missionChapterBitmask":1,"levelId":"map01_lv002",
             "mainPathQuests":["e1m6_q#0d5","e1m6_q#1","e1m6_q#2","e1m6_q#2d7","e1m6_q#2d1","e1m6_q#2d3"],"questDic":{
               "e1m6_q#2d7":{"questId":"e1m6_q#2d7","questType":0,"overrideLevelId":false,"rewardId":"",
                 "objectiveConditionNum":1,"objectiveList":[{}],"prevQuestIdList":["e1m6_q#2"]},
               "e1m6_q#2d1":{"questId":"e1m6_q#2d1","questType":0,"overrideLevelId":false,"rewardId":"",
                 "objectiveConditionNum":1,"objectiveList":[{}],"prevQuestIdList":["e1m6_q#2d7"]},
               "e1m6_q#2d3":{"questId":"e1m6_q#2d3","questType":0,"overrideLevelId":false,"rewardId":"",
                 "objectiveConditionNum":1,"objectiveList":[{}],"prevQuestIdList":["e1m6_q#2d7"]}
             }}
            """);
        File.WriteAllText(Path.Combine(dir, "e1m6.json"), mission.ToString());
        Expect(Throws(() => EndfieldServerAssets.ValleySubPac(root, json, root, root)), "the Valley Sub-PAC cinematic cannot bypass its beacon quest");
    }

    private static void TestValleyBridgePower(string root)
    {
        var json = Path.Combine(root, "bridge-power-json");
        var mission = Path.Combine(json, "MissionRuntimeAsset", "e1m4.json");
        Write(mission, """{"questDic":{"e1m4_q#11":{}},"mainPathQuests":[]}""");
        Expect(EndfieldServerAssets.ValleyBridgePower(root, json)["route"]?.Type == JTokenType.Null,
            "the empty bridge introduction alone has no power objective bindings");
        Write(mission, """{"questDic":{"e1m4_q#9":{}},"mainPathQuests":[]}""");
        Expect(Throws(() => EndfieldServerAssets.ValleyBridgePower(root, json)),
            "a relay objective without its complete bridge quest chain cannot be projected");

        var area = JObject.Parse("""
            {"missionAreaId":"Power_pole_2_radio","subDataParentId":2100170000,"activeOnTravelLine":false,
             "shape":{"type":1,"position":{"x":-483.6,"y":121.33,"z":-161.9},"size":{"x":130,"y":40,"z":100},
              "eulerAngles":{"x":0,"y":2.984129,"z":0},"radius":0}}
            """);
        var (center, half, yaw) = EndfieldServerAssets.BridgePowerArea(area, "Power_pole_2_radio");
        Expect(center.SequenceEqual(new[] { -483.6f, 121.33f, -161.9f }) && half.SequenceEqual(new[] { 65f, 20f, 50f }) &&
            yaw == 2.984129f, "bridge relay placement keeps the oriented box's exact center, half extents and yaw");
        area["shape"]!["eulerAngles"]!["z"] = 1;
        Expect(Throws(() => EndfieldServerAssets.BridgePowerArea(area, "Power_pole_2_radio")),
            "a tilted bridge relay box cannot be represented by the yaw-only export");

        float[] target = [-538, 121, -157];
        float[] portCenter = [-537.963f, 121.33f, -156.801f];
        float[] portHalf = [5f, 25f, 5f];
        const float portYaw = 2.18823433f;
        int[] size = [2, 4, 2];
        var position = EndfieldServerAssets.BridgePortOrigin(target, [0, 0, 0], size, portCenter, portHalf, portYaw);
        Expect(position.SequenceEqual(new[] { -539, 121, -158 }),
            "the Electric Nexus origin keeps the authored target as the ground center of its two-by-two footprint");
        Expect(Throws(() => EndfieldServerAssets.BridgePortOrigin([-537.75f, 121, -157], [0, 0, 0], size, portCenter, portHalf, portYaw)),
            "the Electric Nexus cannot silently round a fractional grid origin");
        Expect(Throws(() => EndfieldServerAssets.BridgePortOrigin([-527, 121, -157], [0, 0, 0], size, portCenter, portHalf, portYaw)),
            "a foreign Electric Nexus target cannot bind the bridge port quest");
    }

    private static void TestValleyBridgeSwitchPower()
    {
        var template = JObject.Parse("""
            {
                "id": "int_switch_electric",
                "propertyIdToKeyMap": [[16, "has_power"]],
                "propertyKeyToIdMap": [["has_power", 16]],
                "saveProperties": [{"key": "has_power", "value": {"type": 1, "valueArray": [{"valueBit64": 0}]}}],
                "componentList": [{
                    "$type": "Beyond_Gameplay_Core_GameplayElectricityNodeComponentData",
                    "propertyList": [
                        {"key": "type", "value": {"type": 3, "valueArray": [{"valueBit64": 2}]}},
                        {"key": "power_generated", "value": {"type": 1, "valueArray": [{"valueBit64": 0}]}},
                        {"key": "connected_node_list", "value": {"type": 14, "valueArray": []}}
                    ]
                }]
            }
            """);
        var actor = JObject.Parse("""
            {
                "levelLogicId": 2100021144,
                "entityDataIdKey": "int_switch_electric",
                "properties": [{"key": "has_power", "value": {"type": 1, "valueArray": [{"valueBit64": 0}]}}],
                "componentProperties": [[0, [{"key": "check_angle_offset"}]]]
            }
            """);
        var power = EndfieldServerAssets.BridgeSwitchPower(template, actor);
        Expect((string?)power["questId"] == "e1m4_q#7" && (string?)power["conditionId"] == "4e3e1d62" &&
            (string?)power["predecessor"] == "e1m4_q#6" && (int?)power["actorPowerPropertyId"] == 16,
            "bridge switch power exports its authored q7 dependency and actor property");

        actor["properties"]![0]!["value"]!["valueArray"]![0]!["valueBit64"] = 1;
        Expect(Throws(() => EndfieldServerAssets.BridgeSwitchPower(template, actor)), "bridge switch rejects a changed actor power default");
        actor["properties"]![0]!["value"]!["valueArray"]![0]!["valueBit64"] = 0;
        template["propertyKeyToIdMap"]![0]![1] = 17;
        Expect(Throws(() => EndfieldServerAssets.BridgeSwitchPower(template, actor)), "bridge switch rejects a mismatched property map");
        template["propertyKeyToIdMap"]![0]![1] = 16;
        ((JArray)template["componentList"]![0]!["propertyList"]![2]!["value"]!["valueArray"]!).Add(new JObject { ["valueBit64"] = 2100391053L });
        Expect(Throws(() => EndfieldServerAssets.BridgeSwitchPower(template, actor)), "bridge switch rejects a newly authored circuit edge");
    }

    private static void TestValleyBridgeRadioScript()
    {
        var script = JObject.Parse("""
            {"scriptId":2100170012,"levelScriptType":0,"startType":1,"endType":1,"startShapeList":null,
             "triggerVolumes":[],"allowStartOnTravelPole":false,
             "activeShapeList":[{"type":2,"radius":125,"offset":{"x":-467.4,"y":116.730743,"z":-178.3},
               "eulerAngles":{"x":0,"y":0,"z":0},"size":{"x":0,"y":0,"z":0}}],
             "actionMap":{"paramBlackboard":{"value":[]},"dataMap":{"getterList":[],
               "headerList":[{"$type":"Beyond_Gameplay_Actions_ScriptEvent_OnCustomEvent","_uid":"7439d82b",
                 "_ID":8,"_nextID":9,"scopeMask":1,"useCurrentScope":false,"useGraphScope":true,
                 "_triggerActiveDuring":0,"_triggerTarget":0,"_targetScript":null,"_eventArgsPtr":null,
                 "_filterLevel":0,"_filterMask":0,"_filterMode":false,"_priority":0}],
               "actionList":[{"$type":"Beyond_Gameplay_Actions_PlayRadio","_uid":"49103c38","_ID":9,"_nextID":-1,
                 "scopeMask":1,"useCurrentScope":true,"useGraphScope":true}]}},
             "taskMap":[["1de33fa7",{"taskType":0,"canBeTracked":false,"needManualCheck":false,
                "conditionDict":[["45e28015",{"objectiveEnum":0,"isMainObjective":true,
                  "condition":{"$type":"Beyond_Gameplay_CheckBuildingStateInArea","uniqueId":"45e28015",
                    "scopeMask":1,"useCurrentScope":true,"useGraphScope":true}}]]}]]}
            """);
        var brief = JObject.Parse("""
            {"propertyIdToKeyMap":[[1,"lt:p:1de33fa7:45e28015"],[1026,"lt:mp:1de33fa7:45e28015"]],
             "properties":[{"key":"lt:p:1de33fa7:45e28015","value":{"type":3,"valueArray":[{"valueBit64":0}]}},
                           {"key":"lt:mp:1de33fa7:45e28015","value":{"type":3,"valueArray":[{"valueBit64":1}]}}]}
            """);
        var graph = script["actionMap"]!["dataMap"]!;
        var header = graph["headerList"]![0]!;
        var action = graph["actionList"]![0]!;
        var objective = script["taskMap"]![0]![1]!["conditionDict"]![0]![1]!["condition"]!;
        static JObject Param(JToken value) => new()
        {
            ["constValue"] = value, ["idRef"] = -1, ["paramSource"] = 0, ["path"] = JValue.CreateNull(),
        };
        header["_validate"] = Param(true);
        header["_eventKey"] = Param("#7439d82b");
        action["_fromBegin"] = Param(true);
        action["_index"] = Param(-1);
        action["_noFlushAfterLoading"] = Param(false);
        action["_onlyOnce"] = Param(false);
        action["_radioId"] = Param("radio_e1m4_2");
        objective["_facBuildingId"] = Param("power_pole_2");
        objective["_facStateType"] = Param(1);
        objective["_targetAreaId"] = Param("Power_pole_2_radio");
        objective["_targetCount"] = Param(1);
        objective["_targetMapId"] = Param("map01_lv001");

        var decoded = EndfieldServerAssets.BridgeRadioScript(script, brief);
        Expect((ulong?)decoded["scriptId"] == 2100170012 && (string?)decoded["taskId"] == "1de33fa7" &&
            (string?)decoded["conditionId"] == "45e28015" && (string?)decoded["clientEvent"] == "#7439d82b" &&
            decoded["activeCenter"]?.Values<float>().SequenceEqual(new[] { -467.4f, 116.730743f, -178.3f }) == true &&
            (float?)decoded["activeRadius"] == 125f &&
            (int?)decoded["progressPropertyId"] == 1 && (int?)decoded["maxPropertyId"] == 1026,
            "bridge relay radio exports its authored active sphere, custom event and task properties");

        var mutations = new (string Path, JToken Value)[]
        {
            ("endType", 2),
            ("activeShapeList[0].offset.x", -466f),
            ("actionMap.dataMap.headerList[0].scopeMask", 2),
            ("actionMap.dataMap.headerList[0]._triggerActiveDuring", 1),
            ("actionMap.dataMap.headerList[0]._targetScript", new JObject()),
            ("actionMap.dataMap.headerList[0]._eventArgsPtr", new JObject()),
            ("actionMap.dataMap.headerList[0]._eventKey.idRef", 0),
            ("actionMap.dataMap.headerList[0]._eventKey.constValue", "#00000000"),
            ("actionMap.dataMap.actionList[0]._radioId.constValue", "radio_e1m4_3"),
            ("taskMap[0][1].conditionDict[0][1].condition._targetAreaId.constValue", "Power_port_1"),
        };
        foreach (var (path, value) in mutations)
        {
            var changed = script.DeepClone();
            changed.SelectToken(path, errorWhenNoMatch: true)!.Replace(value);
            Expect(Throws(() => EndfieldServerAssets.BridgeRadioScript(changed, brief)),
                $"bridge relay radio rejects a different authored {path}");
        }
        brief["propertyIdToKeyMap"]![1]![0] = 1027;
        Expect(Throws(() => EndfieldServerAssets.BridgeRadioScript(script, brief)),
            "bridge relay radio rejects a different max progress property");
    }

    private static void TestRefiningDialogue(string root)
    {
        var absent = EndfieldServerAssets.RefiningTutorial(root, Path.Combine(root, "no-refining-mission"), root);
        Expect(absent["tutorial"]?.Type == JTokenType.Null, "a source without e1m3 exports no Refining Unit tutorial");
        var graph = JObject.Parse("""
            {"nodes":[
              {"$id":"0","$type":"Beyond.Gameplay.DialogTreeTrunkNode"},
              {"$id":"1","$type":"Beyond.Gameplay.DialogTransitionNode"},
              {"$id":"2","$type":"Beyond.Gameplay.DialogTreeFinishNode","finishId":1},
              {"$id":"3","$type":"Beyond.Gameplay.DialogTreeExCameraNode"},
              {"$type":"Beyond.Gameplay.DialogTreeIfNode"},
              {"$id":"5","$type":"Beyond.Gameplay.DialogTreeFinishNode","finishId":2}
            ],"connections":[
              {"_sourceNode":{"$ref":"0"},"_targetNode":{"$ref":"1"}},
              {"_sourceNode":{"$ref":"0"},"_targetNode":{"$ref":"3"}},
              {"_sourceNode":{"$ref":"1"},"_targetNode":{"$ref":"2"}}
            ]}
            """);
        Expect(EndfieldServerAssets.RefiningDialogueFinish(graph, "intro") == 1,
            "decorations and detached finishes leave one playable Refining Unit dialogue finish");
        ((JObject)graph["nodes"]![2]!).Remove("finishId");
        Expect(EndfieldServerAssets.RefiningDialogueFinish(graph, "follow-up") == 0,
            "an authored finish with no ID uses the native zero default");
        const string eventName = "E1M3ShowSharedBuilding";
        Expect(Throws(() => EndfieldServerAssets.RefiningDialogueFinish(graph, "handoff", eventName)),
            "the handoff must have its authored prefinish event on the playable path");
        graph["nodes"]![1]!["_transitionData"] = JObject.Parse("""
            {"_actionGroups":[{"actions":[{"$type":"Beyond.Gameplay.DialogLevelEventActionData","eventName":"E1M3ShowSharedBuilding"}]}],"actions":[]}
            """);
        Expect(EndfieldServerAssets.RefiningDialogueFinish(graph, "handoff", eventName) == 0,
            "a rooted transition emits the handoff event before finish zero");
        ((JArray)graph["connections"]!).Add(JObject.Parse("""{"_sourceNode":{"$ref":"0"},"_targetNode":{"$ref":"5"}}"""));
        Expect(Throws(() => EndfieldServerAssets.RefiningDialogueFinish(graph, "ambiguous")), "a second playable branch fails preflight");
    }

    private static void TestRefiningReturn(string root)
    {
        var graph = JObject.Parse("""
            {"nodes":[
              {"$id":"0","$type":"Beyond.Gameplay.DialogTreeIfNode","_dialogIfData":{"condition":{
                "$type":"Beyond.Gameplay.CheckQuestState","_questId":{"constValue":"e1m3_q#43"},"_comparer":{},"_targetQuestState":{"constValue":3}}}},
              {"$id":"1","$type":"Beyond.Gameplay.DialogTreeTrunkNode"},
              {"$id":"2","$type":"Beyond.Gameplay.DialogTreeExSummaryNode"},
              {"$id":"3","$type":"Beyond.Gameplay.DialogTreeOpenUINode","_actionData":{"$type":"Beyond.Gameplay.DialogOpenUIAction",
                "actionEnum":57,"param":"{\"submitId\":\"submit_e1m3_fixtool\",\"questId\":\"e1m3_q#43\"}"}},
              {"$id":"4","$type":"Beyond.Gameplay.DialogTreeTrunkNode"},
              {"$id":"5","$type":"Beyond.Gameplay.DialogTreeTrunkNode"},
              {"$id":"6","$type":"Beyond.Gameplay.DialogTreeTrunkNode"},
              {"$id":"7","$type":"Beyond.Gameplay.DialogTreeTrunkNode"},
              {"$id":"8","$type":"Beyond.Gameplay.DialogTreeFinishNode"},
              {"$id":"9","$type":"Beyond.Gameplay.DialogTreeFinishNode","finishId":1}]}
            """);
        graph["connections"] = new JArray(new[]
        {
            ("0", "1"), ("0", "4"), ("1", "2"), ("1", "3"), ("3", "4"),
            ("3", "9"), ("4", "5"), ("5", "6"), ("6", "7"), ("7", "8"),
        }.Select(edge => new JObject
        {
            ["_sourceNode"] = new JObject { ["$ref"] = edge.Item1 },
            ["_targetNode"] = new JObject { ["$ref"] = edge.Item2 },
        }));
        Expect(EndfieldServerAssets.RefiningReturnDialogueFinish(graph) == 0, "the return dialogue success follows the exact submit or completed branch");
        graph["nodes"]![3]!["_actionData"]!["syncSubmitToServerImmediately"] = true;
        Expect(Throws(() => EndfieldServerAssets.RefiningReturnDialogueFinish(graph)), "the Prototype Parts submission belongs to the dialogue finish");
        graph["nodes"]![3]!["_actionData"]!["syncSubmitToServerImmediately"] = false;
        graph["nodes"]![9]!["finishId"] = 0;
        Expect(Throws(() => EndfieldServerAssets.RefiningReturnDialogueFinish(graph)), "the cancel branch cannot share the success finish");

        var tables = Path.Combine(root, "refining-return-tables");
        Write(Path.Combine(tables, "ItemTable.json"), """
            {"item_quest_e1m3_fixtool":{"id":"item_quest_e1m3_fixtool","type":13,"maxStackCount":1,"name":{"id":2}}}
            """);
        Write(Path.Combine(tables, "DialogSummaryTable.json"), """{"summary_e1m3_5_001":{"id":1}}""");
        Write(Path.Combine(tables, "I18nTextTable_EN.json"), """{"1":"The crew give you the Prototype parts and documents.","2":"Prototype Parts"}""");
        var submitPath = Path.Combine(tables, "SubmitItem.json");
        var submit = JObject.Parse("""
            {"submit_e1m3_fixtool":{"submitId":"submit_e1m3_fixtool","paramData":[{"type":1,"paramList":[
              {"realType":0,"valueType":0,"valueStringList":["item_quest_e1m3_fixtool"]},
              {"realType":0,"valueType":0,"valueIntList":[1]}]}]}}
            """);
        Write(submitPath, submit.ToString());
        var crew = JObject.Parse("""
            {"nodes":[{"$id":"0"},{"$id":"1","$type":"Beyond.Gameplay.DialogTreeExSummaryNode","_actionData":{"summaryId":"summary_e1m3_5_001"}}],
             "connections":[{"_sourceNode":{"$ref":"0"},"_targetNode":{"$ref":"1"}}]}
            """);
        Expect(EndfieldServerAssets.RefiningReturnParts(tables, crew) == ("item_quest_e1m3_fixtool", 1),
            "the crew summary identifies the source and the SubmitItem row supplies the quantity");
        submit["submit_e1m3_fixtool"]!["paramData"]![0]!["paramList"]![1]!["valueIntList"]![0] = 2;
        Write(submitPath, submit.ToString());
        Expect(Throws(() => EndfieldServerAssets.RefiningReturnParts(tables, crew)), "the Prototype Parts bill must match the mounted quest item quantity");
    }

    private static void TestOrigocrustTurnIn()
    {
        string[] types = ["TreeIfNode", "TreeOpenUINode", "TreeTrunkNode", "TreeOptionNode", "TransitionNode", "TreeTrunkNode",
            "TreeTrunkNode", "TreeTrunkNode", "TreeOptionNode", "TransitionNode", "TreeTrunkNode", "TreeTrunkNode", "TreeFinishNode",
            "TreeExActorNode", "TreeExActorNode", "TreeExActorNode", "TreeExActorNode", "TreeExActorNode", "TreeExActorNode",
            "TreeExActorNode", "TreeExActorNode", "TreeFinishNode"];
        var nodes = new JArray(types.Select((type, index) => new JObject
        {
            ["$id"] = index.ToString(System.Globalization.CultureInfo.InvariantCulture), ["$type"] = "Beyond.Gameplay.Dialog" + type,
        }));
        nodes[0]["_dialogIfData"] = JObject.Parse("""
            {"condition":{"$type":"Beyond.Gameplay.CheckQuestState","_questId":{"constValue":"e1m3_q#61"},"_comparer":{},"_targetQuestState":{"constValue":3}}}
            """);
        nodes[1]["_actionData"] = JObject.Parse("""
            {"$type":"Beyond.Gameplay.DialogOpenUIAction","actionEnum":57,"param":"{\"submitId\":\"submit_e1m3_crystalshell2\",\"questId\":\"e1m3_q#61\"}"}
            """);
        nodes[3]["_normalOptions"] = JArray.Parse("""[{"_optionId":"option_dlg_e1m3_7_1_001","logicId":41},{"_optionId":"option_dlg_e1m3_7_1_002","logicId":42,"index":1}]""");
        nodes[8]["_normalOptions"] = JArray.Parse("""[{"_optionId":"option_dlg_e1m3_7_2_001","logicId":43}]""");
        nodes[21]["finishId"] = 1;
        (int, int)[] edges = [(0,1),(0,2),(1,2),(1,21),(2,3),(2,18),(2,19),(2,20),(3,4),(3,4),(4,5),(5,6),
            (6,7),(6,15),(6,16),(6,17),(7,8),(8,9),(9,10),(10,11),(11,12),(11,13),(11,14)];
        var graph = new JObject
        {
            ["nodes"] = nodes,
            ["connections"] = new JArray(edges.Select(edge => new JObject
            {
                ["_sourceNode"] = new JObject { ["$ref"] = edge.Item1.ToString(System.Globalization.CultureInfo.InvariantCulture) },
                ["_targetNode"] = new JObject { ["$ref"] = edge.Item2.ToString(System.Globalization.CultureInfo.InvariantCulture) },
            })),
        };
        var options = JObject.Parse("""{"option_dlg_e1m3_7_1_001":2372,"option_dlg_e1m3_7_1_002":2373,"option_dlg_e1m3_7_2_001":2374}""");
        Expect(EndfieldServerAssets.OrigocrustDialogueFinish(graph, options) == 0, "Andre accepts either first choice followed by the authored second choice");
        graph["connections"]![2]!["_targetNode"]!["$ref"] = "12";
        Expect(Throws(() => EndfieldServerAssets.OrigocrustDialogueFinish(graph, options)), "a payment branch cannot bypass the two choices");
    }

    private static void TestDirectorMessage()
    {
        var script = JObject.Parse("""
            {"scriptId":2100130048,"startType":1,"endType":1,"triggerVolumes":[[80001,{
             "$type":"Beyond_Gameplay_LevelScriptTriggerVolumeDataForLeader","slotId":80001,"triggerCountLimit":1,
             "waitSrvRes":false,"triggerOnPole":false,"enterCheckOnGround":false,"usePointCheck":false,"exitShapeStartIndex":-1,
             "shapeList":[{"shapeType":1,"position":{"x":0,"y":0,"z":0},"rotation":{"x":0,"y":0,"z":0},"size":{"x":30,"y":10,"z":30}}]}]],
             "taskMap":[["5b66b06c",{"needManualCheck":false,"conditionDict":[["d26777ef",{"isMainObjective":true,"condition":{
              "$type":"Beyond_Gameplay_CheckTalkOptionFinish","uniqueId":"d26777ef","scopeMask":1,"useCurrentScope":false,"useGraphScope":true,
              "_dialogId":{"paramSource":0,"constValue":"dlg_e1m3_7"},"_finishId":{"paramSource":0,"constValue":0}}}]]}]]}
            """);
        var brief = JObject.Parse("""
            {"maxStage":2,"propertyIdToKeyMap":[[1,"lt:p:5b66b06c:d26777ef"],[1026,"lt:mp:5b66b06c:d26777ef"]],"properties":[
              {"key":"lt:p:5b66b06c:d26777ef","value":{"type":3,"valueArray":[{"valueBit64":0}]}},
              {"key":"lt:mp:5b66b06c:d26777ef","value":{"type":3,"valueArray":[{"valueBit64":1}]}}]}
            """);
        var headers = new JArray(Header(5, 6, "ScriptEvent_OnLeaderEnterTriggerVolume", true),
            Header(20, 21, "LevelEvent_OnTeleportFinish", false), Header(35, 36, "LevelEvent_OnDialogExit", true));
        headers[0]["_triggerSlotIdFilter"] = Const(80001);
        headers[1]["actionId"] = Const("91c0967c");
        headers[2]["_filteredDialogId"] = Const("dlg_e1m3_7");
        headers[2]["_filteredFinishId"] = Const(0);
        var actions = new JArray(Fade(36), Callback(37, "#9222d2d4"));
        var targets = new JObject();
        AddOutcome(6, "25eae239", "#41fe1c3f");
        AddOutcome(21, "ca0c03d3", "#e2e0953a");
        script["actionMap"] = new JObject { ["dataMap"] = new JObject { ["headerList"] = headers, ["actionList"] = actions } };
        var route = EndfieldServerAssets.DirectorMessageBindings(script, brief, targets, "map01_lv001");
        Expect((string?)route["touch"]?["terminalEvent"] == "#41fe1c3f" && (string?)route["arrival"]?["terminalEvent"] == "#e2e0953a" &&
            (string?)route["arrival"]?["validationId"] == "TpForLs_2100130048_ca0c03d3", "Director Qin's two authored branches each retain their own callback and validation ID");
        actions.Single(row => (int?)row["_ID"] == 32)["_waitForCallback"] = false;
        Expect(Throws(() => EndfieldServerAssets.DirectorMessageBindings(script, brief, targets, "map01_lv001")),
            "Director Qin's terminal action must wait for its callback");

        void AddOutcome(int id, string action, string terminal)
        {
            var position = new JObject { ["x"] = 1, ["y"] = 2, ["z"] = 3 };
            var rotation = new JObject { ["x"] = 0, ["y"] = 0, ["z"] = 0 };
            var target = $"TpForLs_2100130048_{action}";
            var travel = Node(id + 7, id + 8, "StartDialogAndTeleportAction");
            travel["_uid"] = action;
            travel["_dialogId"] = Const("dlg_e1m3_8");
            travel["levelIdStr"] = new JObject { ["paramSource"] = 1000 };
            travel["teleportUIType"] = Const(0);
            travel["teleportId"] = Const(target);
            travel["position"] = Const(position.DeepClone());
            travel["rotationEuler"] = Const(rotation.DeepClone());
            actions.Add(Fade(id));
            actions.Add(Node(id + 1, id + 2, "StartLevelCustomPerformance"));
            actions.Add(Node(id + 2, id + 3, "SetEnablePlayerMove", "_enable", false));
            actions.Add(Node(id + 3, id + 4, "WaitForSeconds", "_seconds", 0.2f));
            actions.Add(Node(id + 4, id + 5, "BlackScreenFadeOut"));
            actions.Add(Node(id + 5, id + 6, "WaitForSeconds", "_seconds", 0.3f));
            actions.Add(Node(id + 6, id + 7, "PlayRemoteComm", "_remoteCommId", "remotecomm_e1m3_2"));
            actions.Add(travel);
            actions.Add(Node(id + 8, id + 9, "SetEnablePlayerMove", "_enable", true));
            actions.Add(Node(id + 9, id + 10, "ExitLevelCustomPerformance"));
            actions.Add(Fade(id + 10));
            actions.Add(Callback(id + 11, terminal));
            targets[target] = new JObject
            {
                ["id"] = target, ["sceneId"] = "map01_lv001", ["teleportReason"] = 1002, ["uiTypeOut"] = 0,
                ["subDataParentId"] = 2100130000, ["position"] = position, ["rotationEuler"] = rotation,
            };
        }

        static JObject Const(JToken value) => new() { ["paramSource"] = 0, ["constValue"] = value };
        static JObject Node(int id, int next, string name, string? key = null, JToken? value = null)
        {
            var node = new JObject { ["_ID"] = id, ["_nextID"] = next, ["$type"] = "Beyond_Gameplay_Actions_" + name,
                ["scopeMask"] = 1, ["useCurrentScope"] = true, ["useGraphScope"] = true };
            if (key != null && value != null) node[key] = Const(value);
            return node;
        }
        static JObject Header(int id, int next, string name, bool filtered)
        {
            var node = Node(id, next, name, "_validate", true);
            node["useCurrentScope"] = false;
            node["_filterMode"] = filtered;
            node["_triggerTarget"] = 0;
            return node;
        }
        static JObject Fade(int id)
        {
            var node = Node(id, id + 1, "BlackScreenFadeIn", "_black", true);
            node["_blockInput"] = Const(true);
            node["_duration"] = Const(0);
            return node;
        }
        static JObject Callback(int id, string name)
        {
            var node = Node(id, -1, "CallServer", "_eventName", name);
            node["_uid"] = name[1..];
            node["_waitForCallback"] = true;
            node["_useCustomEvent"] = false;
            node["_withEventArgs"] = false;
            return node;
        }
    }

    private static void TestRefiningHandoffCallback()
    {
        var script = JObject.Parse("""
            {"scriptId":2100130038,"startType":1,"actionMap":{"dataMap":{
             "headerList":[{"$type":"Beyond_Gameplay_Actions_LevelEvent_OnCustomEvent","_ID":4,"_nextID":5,
               "scopeMask":1,"useCurrentScope":false,"useGraphScope":true,"_filterMode":false,
               "_validate":{"paramSource":-1,"idRef":3},"_eventKey":{"paramSource":0,"constValue":"E1M3ShowSharedBuilding"}}],
             "getterList":[{"$type":"Beyond_Gameplay_Actions_GetQuestState","_ID":2,"scopeMask":1,"useCurrentScope":false,
               "useGraphScope":true,"_questId":{"paramSource":0,"constValue":"e1m3_q#16"}},
               {"$type":"Beyond_Gameplay_Actions_CompareQuestState","_ID":3,"scopeMask":1,"useCurrentScope":false,"useGraphScope":true,
               "_comparer":{"paramSource":0,"constValue":0},"_valueA":{"paramSource":-1,"idRef":2},
               "_valueB":{"paramSource":0,"constValue":2}}],
             "actionList":[{"$type":"Beyond_Gameplay_Actions_CallServer","_ID":5,"_uid":"99b5a692","_nextID":-1,
               "scopeMask":1,"useCurrentScope":true,"useGraphScope":true,"_useCustomEvent":false,"_withEventArgs":false,
               "_waitForCallback":true,"_eventName":{"paramSource":0,"constValue":"#99b5a692"}}]}}}
            """);
        const string quest = "e1m3_q#16";
        var callback = EndfieldServerAssets.RefiningHandoffCallback(script, quest);
        Expect((ulong?)callback["scriptId"] == 2100130038 && (string?)callback["eventName"] == "#99b5a692",
            "the Refining Unit handoff exports the guarded no-args wait event");
        var actionMap = script["actionMap"]!["dataMap"]!;
        var guard = actionMap["getterList"]![1]!["_valueB"]!;
        guard["constValue"] = 3;
        Expect(Throws(() => EndfieldServerAssets.RefiningHandoffCallback(script, quest)), "a completed-state getter is not the prefinish guard");
        guard["constValue"] = 2;
        actionMap["actionList"]![0]!["_withEventArgs"] = true;
        Expect(Throws(() => EndfieldServerAssets.RefiningHandoffCallback(script, quest)), "a callback with event arguments fails preflight");
    }

    private static void TestRefiningTravel()
    {
        var script = JObject.Parse("""
            {"scriptId":2100130030,"startType":1,"actionMap":{"dataMap":{
              "headerList":[
                {"$type":"LevelEvent_OnDialogExit","_ID":42,"_nextID":43,"_filterMode":true,
                 "_validate":true,"_filteredDialogId":"dlg_e1m3_4","_filteredFinishId":-1},
                {"$type":"LevelEvent_OnTeleportFinish","_ID":22,"_nextID":23,"_filterMode":false,
                 "_validate":true,"actionId":"90e65373"}],
              "actionList":[
                {"$type":"BlackScreenFadeIn","_ID":43,"_nextID":44,"_black":true,"_blockInput":true},
                {"$type":"CallServer","_ID":44,"_nextID":-1,"_uid":"e6e4d087","_eventName":"#e6e4d087",
                 "_useCustomEvent":false,"_withEventArgs":false,"_waitForCallback":true},
                {"$type":"BlackScreenFadeIn","_ID":23,"_nextID":24,"_black":true,"_blockInput":true},
                {"$type":"StartLevelCustomPerformance","_ID":24,"_nextID":26},
                {"$type":"Split","_ID":26,"_nextID":-1,"_idList":[27,32]},
                {"$type":"ToggleClearScreenButRadio","_ID":27,"_nextID":-1},
                {"$type":"CallServer","_ID":32,"_nextID":-1,"_uid":"50706585","_eventName":"#50706585",
                 "_useCustomEvent":false,"_withEventArgs":false,"_waitForCallback":true}]}}}
            """);
        var map = script["actionMap"]!["dataMap"]!;
        var headers = (JArray)map["headerList"]!;
        var actions = (JArray)map["actionList"]!;
        foreach (var node in headers.Concat(actions))
        {
            var type = (string)node["$type"]!;
            node["$type"] = "Beyond_Gameplay_Actions_" + type;
            node["scopeMask"] = 1;
            node["useGraphScope"] = true;
            node["useCurrentScope"] = type is not ("Split" or "LevelEvent_OnDialogExit" or "LevelEvent_OnTeleportFinish");
            foreach (var field in new[] { "_validate", "_filteredDialogId", "_filteredFinishId", "actionId", "_black", "_blockInput", "_eventName" })
                if (node[field] is JToken value)
                    node[field] = new JObject { ["paramSource"] = 0, ["constValue"] = value.DeepClone() };
        }
        var poses = new JObject();
        const string prefix = "TpForGd_guide_group_open_shared_building_";
        foreach (var suffix in new[] { "17dfc373", "1f7fe839", "933d08ec" })
        {
            var id = prefix + suffix;
            poses[id] = JObject.Parse("""
                {"sceneId":"map01_lv001","teleportReason":1003,"subDataParentId":0,
                 "position":{"x":1,"y":2,"z":3},"rotationEuler":{"x":0,"y":0,"z":0}}
                """);
            poses[id]!["id"] = id;
        }
        var travel = Export();
        Expect((ulong?)travel["scriptId"] == 2100130030 && (string?)travel["exitEvent"] == "#e6e4d087" &&
            (string?)travel["arrivalEvent"] == "#50706585" && (string?)travel["arrivalAction"] == "90e65373" &&
            (string?)travel["landingValidationId"] == prefix + "17dfc373", "the Refining Unit travel export joins script and guide evidence");
        actions[4]["_idList"] = new JArray(27);
        Expect(Throws(() => Export()), "a detached arrival callback cannot authorize travel");
        actions[4]["_idList"] = new JArray(27, 32);
        poses[prefix + "933d08ec"]!["position"]!["x"] = 4;
        Expect(Throws(() => Export()), "all three candidate guide poses must coincide");

        JObject Export() => EndfieldServerAssets.RefiningTravel(script, "dlg_e1m3_4", "map01_lv001", poses,
            "e1m3_q#72", "19141eac", "e1m3_q#67");
    }

    private static void TestValleyBppcGate(string root)
    {
        const string level = "map01_lv001";
        const string access = "e1m3_q#10";
        const string repair = "e1m3_q#11";
        const string open = "e1m3_q#55";
        const string door = "int_fix_map01_lv001_destroyed_door";
        const string gateSwitch = "int_switch_lock";
        const ulong doorId = 2100021157;
        const ulong switchId = 2100021158;
        var json = Path.Combine(root, "bppc-gate-json");
        var tables = Path.Combine(root, "bppc-gate-tables");
        Expect(EndfieldServerAssets.ValleyBppcGate(tables, json)["gate"]?.Type == JTokenType.Null,
            "a release without the Valley mission exports no BPPC gate");
        var mission = new JObject
        {
            ["missionId"] = "e1m3", ["levelId"] = level, ["scope"] = 0, ["mainPathQuests"] = new JArray(access, repair, open),
            ["questDic"] = new JObject { [repair] = Quest(repair, "b8941d73", access, 21157), [open] = Quest(open, "2a415da4", repair, 21158) },
        };
        Write(Path.Combine(json, "MissionRuntimeAsset", "e1m3.json"), mission.ToString());
        Write(Path.Combine(json, "LevelConfig", level + ".json"),
            """{"m_id":"map01_lv001","m_idNum":21,"m_scope":1,"m_isDimensionLevel":false}""");
        var layer = new JObject { ["sceneId"] = level, ["levelIdNum"] = 21, ["interactives"] = new JArray(), ["interactiveLockData"] = new JArray() };
        var briefs = new JObject();
        foreach (var (id, templateId, radius, offset, positionX, lockType) in new[]
        {
            (doorId, door, 5f, 0f, 1f, 3), (switchId, gateSwitch, 1.2f, 0.2f, 2f, 1),
        })
        {
            var placed = JObject.Parse("""
                {"entityType":32,"createState":0,"isClientOnly":false,"isLocked":false,"properties":[],
                 "progressLockCondition":{"$type":"Beyond_Gameplay_SimpleConditionCheckQuestState","questId":"e1m3_q#10","compareOperator":0,"compareTarget":3}}
                """);
            placed["levelLogicId"] = id;
            placed["entityDataIdKey"] = templateId;
            placed["dependencyGroupId"] = doorId;
            placed["position"] = new JObject { ["x"] = positionX, ["y"] = 0, ["z"] = 0 };
            placed["rotation"] = new JObject { ["x"] = 0, ["y"] = 0, ["z"] = 0 };
            if (id == switchId)
                placed["componentProperties"] = new JArray
                {
                    new JArray(162, new JArray(Property("is_do_once", 1, 1), Property("target_list", 14, (long)doorId))),
                };
            ((JArray)layer["interactives"]!).Add(placed);
            ((JArray)layer["interactiveLockData"]!).Add(new JObject
            {
                ["logicIdGlobal"] = id,
                ["locks"] = new JArray(new JObject
                {
                    ["unlockType"] = lockType, ["skipSubmitBoard"] = false,
                    ["submitId"] = id == doorId ? new JValue("submit_e1m3_crystalshell") : JValue.CreateNull(),
                }),
            });
            briefs[id.ToString()] = new JObject
            {
                ["entityType"] = 32, ["detailId"] = templateId,
                ["position"] = placed["position"]!.DeepClone(), ["rotation"] = placed["rotation"]!.DeepClone(),
            };
            var components = new JArray(new JObject
            {
                ["$type"] = "Beyond_Gameplay_Core_TriggerObserverComponentData",
                ["propertyList"] = new JArray(Property("shape", 3, 2), Property("radius", 5, BitConverter.SingleToInt32Bits(radius)),
                    Property("center", 11, 0, BitConverter.SingleToInt32Bits(offset), 0)),
            });
            if (id == switchId)
                components.Add(new JObject { ["$type"] = "Beyond_Gameplay_Core_InteractiveSwitchLockComponentData" });
            var template = new JObject
            {
                ["id"] = templateId, ["propertyKeyToIdMap"] = new JObject { ["state"] = 2 },
                ["saveProperties"] = new JArray(Property("state", 3, 0)), ["componentList"] = components,
            };
            Write(Path.Combine(json, "Interactive", "InteractiveData", "data_" + templateId + ".json"), template.ToString());
        }
        var layerPath = Path.Combine(json, "LevelData", level, level + "_lv_data_sub_02.json");
        Write(layerPath, layer.ToString());
        Write(Path.Combine(json, "GameplayConfig", "WorldEntityRegistry.json"), new JObject { ["worldEntityBriefInfos"] = briefs }.ToString());
        var submit = JObject.Parse("""
            {"submit_e1m3_crystalshell":{"submitId":"submit_e1m3_crystalshell","paramData":[{"type":1,"paramList":[
              {"realType":0,"valueType":0,"valueStringList":["item_crystal_shell"]},{"realType":0,"valueType":0,"valueIntList":[5]}]}]}}
            """);
        var submitPath = Path.Combine(tables, "SubmitItem.json");
        Write(submitPath, submit.ToString());
        Write(Path.Combine(tables, "ItemTable.json"), """{"item_crystal_shell":{"id":"item_crystal_shell","type":8,"maxBackpackStackCount":50}}""");
        Write(Path.Combine(tables, "ItemTypeTable.json"), """{"8":{"itemType":8,"storageSpace":3}}""");

        var gate = EndfieldServerAssets.ValleyBppcGate(tables, json)["gate"]!;
        Expect((int?)gate["count"] == 5 && (ulong?)gate["door"]?["actorId"] == doorId &&
            (float?)gate["switchActor"]?["yOffset"] == 0.2f && (string?)gate["open"]?["predecessor"] == repair,
            "the BPPC binding exports the exact repair and switch connection, cost and observer offset");
        var target = (JArray)layer["interactives"]![1]!["componentProperties"]![0]![1]![1]!["value"]!["valueArray"]!;
        target.Add(new JObject { ["valueBit64"] = switchId });
        Write(layerPath, layer.ToString());
        Expect(Throws(() => EndfieldServerAssets.ValleyBppcGate(tables, json)), "a switch with extra targets cannot open the BPPC gate");
        target.RemoveAt(1);
        Write(layerPath, layer.ToString());
        submit["submit_e1m3_crystalshell"]!["paramData"]![0]!["paramList"]![1]!["valueIntList"]![0] = 4;
        Write(submitPath, submit.ToString());
        Expect(Throws(() => EndfieldServerAssets.ValleyBppcGate(tables, json)), "a changed payment fails the BPPC binding");

        static JObject Property(string key, int kind, params long[] raw) => new()
        {
            ["key"] = key, ["value"] = new JObject
            {
                ["type"] = kind, ["valueArray"] = new JArray(raw.Select(value => new JObject { ["valueBit64"] = value })),
            },
        };

        static JObject Quest(string id, string condition, string predecessor, int target) => new()
        {
            ["questId"] = id, ["objectiveConditionNum"] = 1, ["rewardId"] = "", ["overrideLevelId"] = false,
            ["prevQuestIdList"] = new JArray(predecessor), ["objectiveList"] = new JArray(new JObject
            {
                ["condition"] = new JObject
                {
                    ["$type"] = "Beyond.Gameplay.GameConditionServerPlaceHolder, Gameplay.Beyond",
                    ["uniqueId"] = condition, ["scopeMask"] = 1, ["useCurrentScope"] = false, ["useGraphScope"] = true,
                    ["_comparer"] = new JObject { ["constValue"] = 0 }, ["_progressToCompare"] = new JObject { ["constValue"] = 1 },
                },
                ["trackingInfoList"] = new JArray(new JObject
                {
                    ["$type"] = "Beyond.Gameplay.EntityTrackingInfo, Gameplay.Beyond", ["sceneId"] = "map01_lv001",
                    ["entityLogicId"] = target, ["trackScriptEntity"] = false, ["useFilterCondition"] = false,
                }),
            }),
        };
    }

    private static void TestValleyBppcArrival(string root)
    {
        const string name = "dlg_e1m3_4d5";
        const string choice = "option_dlg_e1m3_4d5_1_001";
        Expect(EndfieldServerAssets.ValleyBppcArrival(Path.Combine(root, "no-bppc-arrival"), root)["arrival"]?.Type == JTokenType.Null,
            "a release without the Valley mission exports no BPPC arrival");
        var graph = JObject.Parse("""
            {"nodes":[
              {"$id":"0","$type":"Beyond.Gameplay.DialogTransitionNode"},
              {"$id":"1","$type":"Beyond.Gameplay.DialogTreeOptionNode","_normalOptions":[{"_optionId":"option_dlg_e1m3_4d5_1_001","logicId":12}]},
              {"$id":"2","$type":"Beyond.Gameplay.DialogTreeFinishNode"},
              {"$id":"3","$type":"Beyond.Gameplay.DialogTreeExActorNode"}],
             "connections":[
              {"_sourceNode":{"$ref":"0"},"_targetNode":{"$ref":"1"}},
              {"_sourceNode":{"$ref":"1"},"_targetNode":{"$ref":"2"}},
              {"_sourceNode":{"$ref":"0"},"_targetNode":{"$ref":"3"}}]}
            """);
        Expect(EndfieldServerAssets.RefiningDialogueFinish(graph, name, requiredOption: choice) == 0,
            "the BPPC transition root reaches its named choice and default finish");
        graph["connections"]![0]!["_targetNode"]!["$ref"] = "2";
        Expect(Throws(() => EndfieldServerAssets.RefiningDialogueFinish(graph, name, requiredOption: choice)),
            "a detached choice cannot authorize the BPPC departure");
        graph["connections"]![0]!["_targetNode"]!["$ref"] = "1";
        var choices = (JArray)graph["nodes"]![1]!["_normalOptions"]!;
        choices.Add(new JObject { ["_optionId"] = "unexpected_choice", ["logicId"] = 20 });
        Expect(Throws(() => EndfieldServerAssets.RefiningDialogueFinish(graph, name, requiredOption: choice)),
            "an unhandled alternate choice invalidates the BPPC departure");
        choices.RemoveAt(1);
        graph["nodes"]![1]!["_canSkip"] = true;
        Expect(Throws(() => EndfieldServerAssets.RefiningDialogueFinish(graph, name, requiredOption: choice)),
            "a skippable choice cannot prove that BPPC departure uses the authored selection");

        var script = JObject.Parse("""
            {"scriptId":2100130032,"startType":1,
             "triggerVolumes":[[80001,{"$type":"Beyond_Gameplay_LevelScriptTriggerVolumeDataForLeader","slotId":80001,
              "triggerCountLimit":1,"waitSrvRes":false,"triggerOnPole":false,"shapeList":[{"shapeType":2,"radius":5,
                "position":{"x":1,"y":2,"z":3},"rotation":{"x":0,"y":0,"z":0}}]}]],
             "actionMap":{"dataMap":{"headerList":[
               {"$type":"ScriptEvent_OnLeaderEnterTriggerVolume","_ID":0,"_nextID":1,"_filterMode":true,"_validate":true,"_triggerSlotIdFilter":80001},
               {"$type":"LevelEvent_OnTeleportFinish","_ID":17,"_nextID":18,"_filterMode":false,"_validate":true,"actionId":"c1ef5ac9"}],
              "actionList":[
               {"$type":"BlackScreenFadeIn","_ID":1,"_nextID":2,"_duration":0.5},
               {"$type":"BlackScreenFadeOut","_ID":2,"_nextID":3,"_duration":0},
               {"$type":"PlayDialogAndHideSceneObjectAction","_ID":3,"_nextID":4,"_dialogId":"dlg_e1m3_4d5",
                "_hideInteractive":[{"logicId":2100021157,"slotId":0,"useSlotId":false}],"_hideSceneObject":[]},
               {"$type":"BlackScreenFadeIn","_ID":4,"_nextID":5,"_duration":0},
               {"$type":"CallServer","_ID":5,"_nextID":-1,"_uid":"1a5b5735","_eventName":"#1a5b5735"},
               {"$type":"BlackScreenFadeIn","_ID":18,"_nextID":19,"_duration":0},
               {"$type":"WaitForSeconds","_ID":19,"_nextID":20,"_seconds":0.2},
               {"$type":"BlackScreenFadeOut","_ID":20,"_nextID":21,"_duration":0.5},
               {"$type":"CallServer","_ID":21,"_nextID":-1,"_uid":"7efcd79f","_eventName":"#7efcd79f"}]}}}
            """);
        var map = script["actionMap"]!["dataMap"]!;
        var headers = (JArray)map["headerList"]!;
        var actions = (JArray)map["actionList"]!;
        foreach (var node in headers.Concat(actions))
        {
            var type = (string)node["$type"]!;
            node["$type"] = "Beyond_Gameplay_Actions_" + type;
            node["scopeMask"] = 1;
            node["useGraphScope"] = true;
            node["useCurrentScope"] = !headers.Contains(node);
            if (type is "BlackScreenFadeIn" or "BlackScreenFadeOut")
            {
                node["_black"] = true;
                node["_blockInput"] = true;
            }
            if (type == "CallServer")
            {
                node["_waitForCallback"] = true;
                node["_useCustomEvent"] = false;
                node["_withEventArgs"] = false;
            }
            foreach (var field in new[] { "_validate", "_triggerSlotIdFilter", "actionId", "_black", "_blockInput", "_duration",
                "_seconds", "_dialogId", "_hideInteractive", "_hideSceneObject", "_eventName" })
                if (node[field] is JToken value)
                    node[field] = new JObject { ["paramSource"] = 0, ["constValue"] = value.DeepClone() };
        }
        var (center, radius) = EndfieldServerAssets.BppcArrivalTrigger(script);
        Expect(radius == 5f && center.SequenceEqual(new[] { 1f, 2f, 3f }), "the BPPC arrival exports the exact leader sphere");
        actions[2]["_nextID"] = 5;
        Expect(Throws(() => EndfieldServerAssets.BppcArrivalTrigger(script)), "a departure that bypasses the post-dialogue fade fails the binding");
        actions[2]["_nextID"] = 4;
        script["triggerVolumes"]![0]![1]!["triggerCountLimit"] = 2;
        Expect(Throws(() => EndfieldServerAssets.BppcArrivalTrigger(script)), "a repeatable BPPC trigger fails the binding");
    }

    private static void TestValleyBppcAmbushActors()
    {
        const ulong scriptId = 2100130031;
        int[] slots = [30001, 30002, 30003, 30005, 30006, 30007, 30008];
        var source = new JArray();
        var identities = new JArray();
        var snapshots = new JArray();
        foreach (var slot in slots)
        {
            var template = slot switch { 30003 => "eny_0033_lbhunt", 30006 => "eny_0050_hound", _ => "eny_0029_lbmob" };
            var position = new JObject { ["x"] = -510f, ["y"] = 92f, ["z"] = -580f };
            var rotation = new JObject { ["x"] = 0f, ["y"] = 90f, ["z"] = 0f };
            source.Add(new JArray(slot, new JObject
            {
                ["belongLevelScriptId"] = scriptId, ["levelLogicId"] = 0, ["entityType"] = 16, ["createState"] = 1,
                ["level"] = 10, ["entityDataIdKey"] = template, ["position"] = position, ["rotation"] = rotation,
            }));
            identities.Add(new JObject { ["scriptIdGlobal"] = scriptId, ["slotId"] = slot });
            snapshots.Add(new JObject
            {
                ["entityType"] = 16, ["detailId"] = template, ["position"] = position.DeepClone(), ["rotation"] = rotation.DeepClone(),
            });
        }
        var script = new JObject { ["enemies"] = source };
        var registry = new JObject { ["m_scriptEntityIdList"] = identities, ["m_scriptEntityBriefInfo"] = snapshots };
        var exported = EndfieldServerAssets.AmbushEnemies(script, registry);
        Expect(exported.Select(row => (int)row["slotId"]!).SequenceEqual(slots) &&
            exported.All(row => row["objectId"] == null && row["battleInstId"] == null),
            "all authored ambush actors retain their slots without guessed wire IDs");
        snapshots[6]["position"]!["z"] = -584f;
        Expect(Throws(() => EndfieldServerAssets.AmbushEnemies(script, registry)), "a mismatched rear actor registry pose is rejected");
        snapshots[6]["position"]!["z"] = -580f;
        identities[6]["slotId"] = 30004;
        Expect(Throws(() => EndfieldServerAssets.AmbushEnemies(script, registry)), "an unscripted substitute cannot take the rear actor's slot");
    }

    private static void TestValleyBppcCrew(string root)
    {
        const string level = "map01_lv001";
        const string name = "dlg_e1m3_5";
        var json = Path.Combine(root, "bppc-crew", "json");
        var story = Path.Combine(root, "bppc-crew", "story");
        Expect(EndfieldServerAssets.ValleyBppcCrew(json, story)["crew"]?.Type == JTokenType.Null,
            "a release without the Valley mission exports no BPPC trapped-crew route");
        var missionFile = Path.Combine(json, "MissionRuntimeAsset", "e1m3.json");
        var mission = JObject.Parse("""
            {"missionId":"e1m3","levelId":"map01_lv001","scope":0,"mainPathQuests":["e1m3_q#57","e1m3_q#58","e1m3_q#73"],"questDic":{
              "e1m3_q#58":{"questId":"e1m3_q#58","overrideLevelId":false,"rewardId":"","objectiveConditionNum":1,
                "prevQuestIdList":["e1m3_q#57"],"objectiveList":[{"description":{"key":"objective_e1m3_12d5_001"},"condition":{
                  "$type":"Beyond.Gameplay.GameConditionServerPlaceHolder, Gameplay.Beyond","uniqueId":"d9b24c8b","scopeMask":1,
                  "useCurrentScope":false,"useGraphScope":true,"_comparer":{"constValue":0},"_progressToCompare":{"constValue":1}}}]},
              "e1m3_q#73":{"questId":"e1m3_q#73","prevQuestIdList":["e1m3_q#58"]}}}
            """);
        Write(missionFile, mission.ToString());
        Write(Path.Combine(json, "LevelConfig", level + ".json"),
            """{"m_id":"map01_lv001","m_idNum":21,"m_scope":1,"m_isDimensionLevel":false}""");
        Write(Path.Combine(json, "LevelData", level, level + "_lv_data_sub_e1m3.json"), """
            {"sceneId":"map01_lv001","levelIdNum":21,"levelScriptBriefDataDict":[[2100130042,{"scriptId":2100130042,"levelScriptType":1}]]}
            """);
        var scriptFile = Path.Combine(json, "LevelScriptData", level, "2100130042.json");
        var script = JObject.Parse("""
            {"scriptId":2100130042,"startType":1,"endType":1,"triggerVolumes":[[80001,{
              "$type":"Beyond_Gameplay_LevelScriptTriggerVolumeDataForLeader","slotId":80001,"triggerCountLimit":1,"waitSrvRes":false,
              "triggerOnPole":false,"enterCheckOnGround":false,"usePointCheck":false,"exitShapeStartIndex":-1,
              "shapeList":[{"shapeType":1,"position":{"x":1,"y":2,"z":3},"rotation":{"x":0,"y":0,"z":0},"size":{"x":20,"y":5,"z":15}}]}]],
             "actionMap":{"dataMap":{"headerList":[
              {"$type":"ScriptEvent_OnLeaderEnterTriggerVolume","_nextID":5,"_filterMode":true,"_validate":true,"_triggerSlotIdFilter":80001},
              {"$type":"LevelEvent_OnDialogEnter","_nextID":6,"_filterMode":true,"_validate":true,"_filteredDialogId":"dlg_e1m3_5"},
              {"$type":"LevelEvent_OnTeleportFinish","_nextID":21,"_filterMode":false,"_validate":true,"actionId":"7964adc9"}],"actionList":[
              {"$type":"StartLevelCustomPerformance","_ID":5,"_nextID":10},{"$type":"SetCharacterGait","_ID":10,"_nextID":11},
              {"$type":"LevelCameraLookAt","_ID":11,"_nextID":12},{"$type":"AddCameraControlState","_ID":12,"_nextID":13},
              {"$type":"WaitForSeconds","_ID":13,"_nextID":14,"_seconds":3.2},
              {"$type":"StartDialogAction","_ID":14,"_nextID":15,"_dialogId":"dlg_e1m3_5","_shouldWaitForFinish":true},
              {"$type":"BlackScreenFadeIn","_ID":15,"_nextID":16,"_black":true,"_blockInput":true,"_duration":0},
              {"$type":"CallServer","_ID":16,"_nextID":-1,"_uid":"a0582423","_eventName":"#a0582423"},
              {"$type":"ExitLevelCustomPerformance","_ID":6,"_nextID":7},{"$type":"RestoreCharacterGait","_ID":7,"_nextID":8},
              {"$type":"RemoveCameraControlState","_ID":8,"_nextID":9},{"$type":"RemoveCameraControlState","_ID":9,"_nextID":-1},
              {"$type":"BlackScreenFadeInAndOut","_ID":21,"_nextID":22,"_isBlack":true,"_isBlock":true,"_fadeInTime":0,"_fadeWaitTime":0,"_fadeOutTime":0.5},
              {"$type":"CallServer","_ID":22,"_nextID":-1,"_uid":"51fe17c9","_eventName":"#51fe17c9"}]}}}
            """);
        var map = script["actionMap"]!["dataMap"]!;
        var headers = (JArray)map["headerList"]!;
        var actions = (JArray)map["actionList"]!;
        foreach (var node in headers.Concat(actions))
        {
            var type = (string)node["$type"]!;
            node["$type"] = "Beyond_Gameplay_Actions_" + type;
            node["scopeMask"] = 1;
            node["useGraphScope"] = true;
            node["useCurrentScope"] = !headers.Contains(node);
            if (type == "CallServer")
            {
                node["_waitForCallback"] = true;
                node["_useCustomEvent"] = false;
                node["_withEventArgs"] = false;
            }
            foreach (var field in new[] { "_validate", "_triggerSlotIdFilter", "_filteredDialogId", "actionId", "_seconds", "_dialogId",
                "_shouldWaitForFinish", "_black", "_blockInput", "_duration", "_eventName", "_isBlack", "_isBlock", "_fadeInTime", "_fadeWaitTime", "_fadeOutTime" })
                if (node[field] is JToken value)
                    node[field] = new JObject { ["paramSource"] = 0, ["constValue"] = value.DeepClone() };
        }
        Write(scriptFile, script.ToString());
        var registryPath = Path.Combine(json, "GameplayConfig", "DialogIdTable.json");
        var registry = JObject.Parse("""
            {"dialogStrToNum":[["dlg_e1m3_5",126]],"dialogOptionStrToNum":[],
             "dialogBriefInfo":[["dlg_e1m3_5",{"dialogId":"dlg_e1m3_5","dialogType":2,"npcProxyIds":null}]]}
            """);
        Write(registryPath, registry.ToString());
        var graph = JObject.Parse("""
            {"type":"Beyond.Gameplay.DialogTree","derivedData":{"_dialogType":2},
             "nodes":[{"$id":"0","$type":"Beyond.Gameplay.DialogTreeTrunkNode"},
                      {"$id":"1","$type":"Beyond.Gameplay.DialogTreeTrunkNode"},
                      {"$id":"2","$type":"Beyond.Gameplay.DialogTreeFinishNode"}],
             "connections":[{"_sourceNode":{"$ref":"0"},"_targetNode":{"$ref":"1"}},
                            {"_sourceNode":{"$ref":"1"},"_targetNode":{"$ref":"2"}}]}
            """);
        WriteGraph();

        var original = EndfieldServerAssets.ValleyBppcCrew(json, story);
        var crew = original["crew"]!;
        Expect(JToken.DeepEquals(crew, JObject.Parse("""
            {"missionId":"e1m3","questId":"e1m3_q#58","conditionId":"d9b24c8b","predecessor":"e1m3_q#57","value":1,"sceneId":21,
             "scriptId":2100130042,"triggerSlot":80001,"center":[1.0,2.0,3.0],"yaw":0.0,"bounds":{"box":[10.0,2.5,7.5]},
             "dialogId":126,"finishId":0,"departEvent":"#a0582423","arrivalEvent":"#51fe17c9","arrivalAction":"7964adc9"}
            """)), "the export contains the authored quest, leader box and travel handshake");
        Expect(original["repair"]?.Type == JTokenType.Null && original["exitObjectives"] == null && original["exit"] == null,
            "a release without emergency repairs keeps the original crew route");
        TestRepair();
        actions[5]["_shouldWaitForFinish"]!["constValue"] = false;
        Expect(Throws(() => EndfieldServerAssets.BppcCrewTrigger(script)), "departure must wait for the crew dialogue finish");
        actions[5]["_shouldWaitForFinish"]!["constValue"] = true;
        headers[2]["actionId"]!["constValue"] = "deadbeef";
        Expect(Throws(() => EndfieldServerAssets.BppcCrewTrigger(script)), "arrival requires the exact crew teleport action");
        mission["questDic"]!["e1m3_q#73"]!["prevQuestIdList"]![0] = "e1m3_q#57";
        Write(missionFile, mission.ToString());
        Expect(Throws(() => EndfieldServerAssets.ValleyBppcCrew(json, story)), "the crew quest must precede its authored successor");
        registry["dialogBriefInfo"]![0]![1]!["npcProxyIds"] = new JArray("crew_proxy");
        Write(registryPath, registry.ToString());
        Expect(Throws(() => EndfieldServerAssets.BppcCrewDialog(registryPath, story)), "the crew dialogue must come from the level script");
        registry["dialogBriefInfo"]![0]![1]!["npcProxyIds"] = JValue.CreateNull();
        Write(registryPath, registry.ToString());
        graph["nodes"]![1]!["$type"] = "Beyond.Gameplay.DialogTreeOptionNode";
        WriteGraph();
        Expect(Throws(() => EndfieldServerAssets.BppcCrewDialog(registryPath, story)), "the rooted crew dialogue path must be choice-free");

        void TestRepair()
        {
            const string repairName = "dlg_e1m3_5d5";
            const string repairQuest = "e1m3_q#74";
            var quest = (JObject)mission["questDic"]!["e1m3_q#58"]!.DeepClone();
            quest["questId"] = repairQuest;
            quest["prevQuestIdList"]![0] = "e1m3_q#73";
            quest["objectiveList"]![0]!["condition"]!["uniqueId"] = "9b98d78e";
            mission["questDic"]![repairQuest] = quest;
            mission["questDic"]!["e1m3_q#50"] = ExitQuest("e1m3_q#50", repairQuest, "c480f25b", 1);
            var landbreakers = ExitQuest("e1m3_q#69", "e1m3_q#50", "2533377e", 2);
            mission["questDic"]!["e1m3_q#69"] = landbreakers;
            var path = (JArray)mission["mainPathQuests"]!;
            path.Add(repairQuest);
            path.Add("e1m3_q#50");
            path.Add("e1m3_q#69");
            Write(missionFile, mission.ToString());

            var entry = (JObject)headers[0].DeepClone();
            entry["_nextID"] = 14;
            var arrive = (JObject)headers[2].DeepClone();
            arrive["actionId"]!["constValue"] = "bf732ebd";
            var dialogue = Action(14);
            dialogue["_dialogId"]!["constValue"] = repairName;
            var arrivalHold = Action(15);
            arrivalHold["_ID"] = 21;
            arrivalHold["_nextID"] = 22;
            var repairScript = (JObject)script.DeepClone();
            repairScript["scriptId"] = 2100130046;
            var repairMap = repairScript["actionMap"]!["dataMap"]!;
            repairMap["headerList"] = new JArray(entry, arrive);
            repairMap["actionList"] = new JArray(dialogue, Action(15), Callback(16, "#e2e0953a"), arrivalHold, Callback(22, "#d8b7c3e5"));
            Write(Path.Combine(json, "LevelScriptData", level, "2100130046.json"), repairScript.ToString());

            var layerFile = Path.Combine(json, "LevelData", level, level + "_lv_data_sub_e1m3.json");
            var layer = JObject.Parse(File.ReadAllText(layerFile));
            var position = new[] { -1.25f, 4.5f, 12f };
            var brief = new JObject
            {
                ["scriptId"] = 2100130046, ["levelScriptType"] = 1,
                ["propertyIdToKeyMap"] = new JArray { new JArray(1025, "MoveToPos") },
                ["properties"] = new JArray(new JObject
                {
                    ["key"] = "MoveToPos", ["value"] = new JObject
                    {
                        ["type"] = 11,
                        ["valueArray"] = new JArray(position.Select(coordinate => new JObject { ["valueBit64"] = BitConverter.SingleToInt32Bits(coordinate) })),
                    },
                }),
            };
            ((JArray)layer["levelScriptBriefDataDict"]!).Add(new JArray(2100130046, brief));
            ((JArray)layer["levelScriptBriefDataDict"]!).Add(new JArray(2100130031, new JObject
            {
                ["scriptId"] = 2100130031, ["levelScriptType"] = 1, ["maxStage"] = 3,
            }));
            layer["airWalls"] = JArray.Parse("""[{"scriptId":2100130031,"slotId":80003,"defaultOn":false,"polyLineWalls":[{}]}]""");
            Write(layerFile, layer.ToString());
            var exitScript = WriteExitScript(Path.Combine(json, "LevelScriptData", level, "2100130031.json"));
            ((JArray)registry["dialogStrToNum"]!).Add(new JArray(repairName, 901));
            ((JArray)registry["dialogBriefInfo"]!).Add(new JArray(repairName, new JObject
            {
                ["dialogId"] = repairName, ["dialogType"] = 2, ["npcProxyIds"] = JValue.CreateNull(),
            }));
            Write(registryPath, registry.ToString());
            WriteGraph(repairName, append: true);

            var exported = EndfieldServerAssets.ValleyBppcCrew(json, story);
            Expect(JToken.DeepEquals(exported["crew"], crew) && JToken.DeepEquals(exported["repair"], JObject.Parse("""
                {"missionId":"e1m3","questId":"e1m3_q#74","conditionId":"9b98d78e","predecessor":"e1m3_q#73","value":1,"sceneId":21,
                 "scriptId":2100130046,"triggerSlot":80001,"center":[1.0,2.0,3.0],"yaw":0.0,"bounds":{"box":[10.0,2.5,7.5]},
                 "dialogId":901,"finishId":0,"departEvent":"#e2e0953a","arrivalEvent":"#d8b7c3e5","arrivalAction":"bf732ebd",
                 "landingPosition":[-1.25,4.5,12.0]}
                """)), "emergency repairs add their own route and authored landing candidate alongside the original crew route");
            Expect(JToken.DeepEquals(exported["exitObjectives"], JArray.Parse("""
                [{"questId":"e1m3_q#50","conditionId":"c480f25b"},{"questId":"e1m3_q#69","conditionId":"2533377e"}]
                """)), "the BPPC exit objectives are owned in authored quest order");
            Expect(JToken.DeepEquals(exported["exit"], JObject.Parse("""
                {"missionId":"e1m3","questId":"e1m3_q#50","conditionId":"c480f25b","predecessor":"e1m3_q#74","followUpQuestId":"e1m3_q#69",
                 "value":1,"sceneId":21,"scriptId":2100130031,"triggerSlot":80001,"center":[1.0,2.0,3.0],"yaw":10.5,
                 "bounds":{"box":[10.0,2.5,7.5]},"immediateEvent":"#9d960693","delayedEvent":"#518e4df4","delaySeconds":4.0,
                 "wallActionId":20,"wallSlot":80003,"wallEnabledStage":1,"wallDisabledStage":2}
                """)), "the BPPC exit exports the leader box, independent wall callbacks, stage transitions and authored successor");
            var exitActions = exitScript["actionMap"]!["dataMap"]!["actionList"]!;
            var immediate = exitActions.Single(node => (int?)node["_ID"] == 25);
            immediate["_waitForCallback"] = false;
            Expect(Throws(() => EndfieldServerAssets.BppcExitTrigger(exitScript)), "the immediate exit callback must wait for the server");
            immediate["_waitForCallback"] = true;
            var delay = exitActions.Single(node => (int?)node["_ID"] == 22);
            delay["_seconds"]!["constValue"] = 0;
            Expect(Throws(() => EndfieldServerAssets.BppcExitTrigger(exitScript)), "the other exit callback must follow the authored wait");
            delay["_seconds"]!["constValue"] = 4;
            var stages = exitActions.Single(node => (int?)node["_ID"] == 30);
            stages["_caseIDList"]![2] = 32;
            Expect(Throws(() => EndfieldServerAssets.BppcExitTrigger(exitScript)), "stage 2 must disable the exit wall on activation");
            path.RemoveAt(path.Count - 1);
            Write(missionFile, mission.ToString());
            Expect(Throws(() => EndfieldServerAssets.ValleyBppcCrew(json, story)), "emergency repairs require the exit encounter in the main path");
            path.Add("e1m3_q#69");
            var encounter = landbreakers["objectiveList"]![0]!["condition"]!;
            encounter["_progressToCompare"]!["constValue"] = 0;
            Write(missionFile, mission.ToString());
            Expect(Throws(() => EndfieldServerAssets.ValleyBppcCrew(json, story)), "the Landbreaker owner requires its authored positive progress");
            encounter["_progressToCompare"]!["constValue"] = 2;
            Write(missionFile, mission.ToString());
            brief["propertyIdToKeyMap"]![0]![0] = 1026;
            Expect(Throws(() => EndfieldServerAssets.BppcRepairLanding(brief)), "the repairs landing candidate must come from property 1025");
            brief["propertyIdToKeyMap"]![0]![0] = 1025;
            var vector = brief["properties"]![0]!["value"]!;
            vector["type"] = 1;
            Expect(Throws(() => EndfieldServerAssets.BppcRepairLanding(brief)), "the repairs property must be an authored Vector3");
            vector["type"] = 11;
            vector["valueArray"]![0]!["valueBit64"] = BitConverter.SingleToInt32Bits(float.NaN);
            Expect(Throws(() => EndfieldServerAssets.BppcRepairLanding(brief)), "the repairs landing candidate must be finite");
            repairMap["actionList"]![2]!["_eventName"]!["constValue"] = "#a0582423";
            Expect(Throws(() => EndfieldServerAssets.BppcCrewTrigger(repairScript, repair: true)), "repairs require their own departure handshake");

            JObject ExitQuest(string id, string previous, string condition, int progress)
            {
                var exit = (JObject)quest.DeepClone();
                exit["questId"] = id;
                exit["prevQuestIdList"]![0] = previous;
                var objective = exit["objectiveList"]![0]!["condition"]!;
                objective["uniqueId"] = condition;
                objective["_comparer"]!["constValue"] = 3;
                objective["_progressToCompare"]!["constValue"] = progress;
                return exit;
            }

            JObject Action(int id) => (JObject)actions.Single(action => (int?)action["_ID"] == id).DeepClone();
            JObject Callback(int id, string callback)
            {
                var node = Action(id);
                node["_uid"] = callback[1..];
                node["_eventName"]!["constValue"] = callback;
                return node;
            }
        }

        JObject WriteExitScript(string path)
        {
            var data = JObject.Parse("""
                {"headerList":[
                    {"$type":"ScriptEvent_OnLeaderEnterTriggerVolume","_nextID":13,"_filterMode":true,"_validate":true,"_triggerSlotIdFilter":80001},
                    {"$type":"ScriptEvent_OnScriptActive","_nextID":30,"_filterMode":false,"_validate":true},
                    {"$type":"ScriptEvent_OnScriptStageChanged","_nextID":31,"_filterMode":true,"_validate":true,"_newStageFilter":2}],
                 "actionList":[
                    {"$type":"Split","_ID":13,"_nextID":-1,"_idList":[28,14]},
                    {"$type":"BlendToCameraTransformWithoutBack","_ID":28,"_nextID":-1},
                    {"$type":"WaitForSeconds","_ID":14,"_nextID":15,"_seconds":0.5},
                    {"$type":"Play3DRadioAndWait","_ID":15,"_nextID":16,"_radioId":"radio_e1m3_14d5"},
                    {"$type":"Split","_ID":16,"_nextID":-1,"_idList":[27,17]},
                    {"$type":"Play3DRadio","_ID":27,"_nextID":-1,"_radioId":"radio_e1m3_35"},
                    {"$type":"WaitForSeconds","_ID":17,"_nextID":18,"_seconds":1},
                    {"$type":"EnemyPatrolStart","_ID":18,"_nextID":19},
                    {"$type":"BlendOutFromCamera","_ID":19,"_nextID":20},
                    {"$type":"AirWallEnable","_ID":20,"_nextID":21,"_enable":true},
                    {"$type":"Split","_ID":21,"_nextID":-1,"_idList":[22,25]},
                    {"$type":"WaitForSeconds","_ID":22,"_nextID":23,"_seconds":4},
                    {"$type":"CallServer","_ID":23,"_nextID":-1,"_uid":"518e4df4","_eventName":"#518e4df4"},
                    {"$type":"CallServer","_ID":25,"_nextID":-1,"_uid":"9d960693","_eventName":"#9d960693"},
                    {"$type":"SwitchInt","_ID":30,"_nextID":-1,"_defaultID":0,"_caseValueList":[0,1,2],"_caseIDList":[-1,32,31],
                     "_value":{"paramSource":-1,"idRef":55}},
                    {"$type":"AirWallEnable","_ID":31,"_nextID":-1,"_enable":false},
                    {"$type":"AirWallEnable","_ID":32,"_nextID":-1,"_enable":true}],
                 "getterList":[{"$type":"GetLevelScriptStage","_ID":55,"_scriptPtr":{"paramSource":1002}}]}
                """);
            var exitHeaders = (JArray)data["headerList"]!;
            var exitActions = (JArray)data["actionList"]!;
            foreach (var node in exitHeaders.Concat(exitActions).Concat((JArray)data["getterList"]!))
            {
                var type = (string)node["$type"]!;
                node["$type"] = "Beyond_Gameplay_Actions_" + type;
                node["scopeMask"] = 1;
                node["useGraphScope"] = true;
                node["useCurrentScope"] = exitActions.Contains(node) && type is not ("Split" or "SwitchInt");
                if (exitHeaders.Contains(node)) node["_triggerTarget"] = 0;
                if (type == "AirWallEnable")
                    node["_airWallPtr"] = new JObject { ["useSlotId"] = true, ["logicId"] = 0, ["slotId"] = 80003 };
                if (type == "CallServer")
                {
                    node["_waitForCallback"] = true;
                    node["_useCustomEvent"] = false;
                    node["_withEventArgs"] = false;
                }
                foreach (var field in new[] { "_validate", "_triggerSlotIdFilter", "_newStageFilter", "_seconds", "_radioId", "_airWallPtr", "_enable", "_eventName" })
                    if (node[field] is JToken value)
                        node[field] = new JObject { ["paramSource"] = 0, ["constValue"] = value.DeepClone() };
            }
            var volumes = script["triggerVolumes"]!.DeepClone();
            volumes[0]![1]!["shapeList"]![0]!["rotation"]!["y"] = 10.5;
            var exit = new JObject
            {
                ["scriptId"] = 2100130031, ["startType"] = 1, ["endType"] = 1,
                ["triggerVolumes"] = volumes, ["actionMap"] = new JObject { ["dataMap"] = data },
            };
            Write(path, exit.ToString());
            return exit;
        }

        void WriteGraph(string dialogueName = name, bool append = false)
        {
            var relative = $"decoded-dialogue/chunk/{dialogueName}.json";
            var graphFile = Path.Combine(story, relative);
            Write(graphFile, graph.ToString());
            var bytes = File.ReadAllBytes(graphFile);
            var indexFile = Path.Combine(story, "dialogue-graphs.jsonl");
            var row = new JObject
            {
                ["asset_name"] = dialogueName, ["graph"] = relative, ["graph_bytes"] = bytes.Length, ["node_count"] = 3,
                ["graph_sha256"] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)),
            }.ToString(Newtonsoft.Json.Formatting.None) + "\n";
            if (append)
                File.AppendAllText(indexFile, row);
            else
                Write(indexFile, row);
        }
    }

    private static void TestValleyBppcCombat(string root)
    {
        Expect(EndfieldServerAssets.ValleyBppcCombat(Path.Combine(root, "no-bppc-combat"))["combat"]?.Type == JTokenType.Null,
            "a platform without the Valley story exports an empty BPPC combat binding");
        var config = JObject.Parse("""
            {"settings":{"autoComplete":true,"enemyLevelUseLevelGrade":false,"forbidDrop":true,"noNavmeshMove":false},
             "enemyLibrary":[{"key":"a","enemyId":"mob","enemyLevel":10},{"key":"b","enemyId":"mob","enemyLevel":10},
                             {"key":"c","enemyId":"hunter","enemyLevel":10},{"key":"d","enemyId":"hunter","enemyLevel":10}],
             "waveMap":[[1,{"waveId":1,"defaultDisable":false,"isHidden":false,"repeatable":false,"waveMode":0,
                           "groupMap":[[1,{"groupId":2,"defaultDisable":false,"groupMode":1,"limitGroupMaxCount":false,
                                           "actionMap":[]}]]}]]}
            """);
        var actions = (JArray)config["waveMap"]![0]![1]!["groupMap"]![0]![1]!["actionMap"]!;
        foreach (var key in new[] { 2, 1, 4, 3 })
            actions.Add(new JArray { key, new JObject
            {
                ["$type"] = "Beyond_Gameplay_SpawnerActions_SpawnMonsterFromTemplateV2", ["actionId"] = key + 2,
                ["defaultDisable"] = false, ["spawnCount"] = 1, ["startPointInvalid"] = false,
                ["libraryKey"] = ((char)('a' + key - 1)).ToString(),
            } });
        var position = new[] { -514.25f, 92.5f, -565.5f };
        var rotation = new[] { 0f, 25f, 0f };
        var enemies = EndfieldServerAssets.BppcCombatEnemies(config, position, rotation);
        Expect(enemies.Select(row => (int)row["actionId"]!).SequenceEqual(new[] { 3, 4, 5, 6 }) &&
            enemies.Select(row => (string)row["templateId"]!).SequenceEqual(new[] { "mob", "mob", "hunter", "hunter" }) &&
            enemies.All(row => (int?)row["spawnIndex"] == 0 && (int?)row["level"] == 10 &&
                row["position"]!.Values<float>().SequenceEqual(position) && row["rotation"]!.Values<float>().SequenceEqual(rotation)),
            "BPPC combat uses embedded action IDs and zero spawn indices with the spawner's world pose");
        config["settings"]!["forbidDrop"] = false;
        Expect(Throws(() => EndfieldServerAssets.BppcCombatEnemies(config, position, rotation)),
            "a BPPC wave with changed drop policy cannot use the fixed combat owner");
        config["settings"]!["forbidDrop"] = true;
        actions[1]![1]!["spawnCount"] = 2;
        Expect(Throws(() => EndfieldServerAssets.BppcCombatEnemies(config, position, rotation)),
            "a changed BPPC action count cannot use the four fixed enemy slots");
        config["waveMap"]![0]![1]!["groupMap"]![0]![1] = 0;
        Expect(Throws(() => EndfieldServerAssets.BppcCombatEnemies(config, position, rotation)),
            "a non-object BPPC group produces a validation error");
    }

    private static void TestValleyBppcInvestigation(string root)
    {
        Expect(EndfieldServerAssets.ValleyBppcInvestigation(Path.Combine(root, "no-bppc-investigation"))["investigation"]?.Type == JTokenType.Null,
            "a release without the Valley mission exports no BPPC investigation");
        var script = JObject.Parse("""
            {"scriptId":2100130034,"startType":1,"endType":1,"triggerVolumes":[[80003,{
               "$type":"Beyond_Gameplay_LevelScriptTriggerVolumeDataForLeader","slotId":80003,
               "triggerCountLimit":1,"waitSrvRes":false,"triggerOnPole":false,"enterCheckOnGround":false,
               "usePointCheck":false,"exitShapeStartIndex":-1,"shapeList":[{"shapeType":1,
               "position":{"x":1,"y":2,"z":3},"rotation":{"x":0,"y":312.7868,"z":0},"size":{"x":20,"y":8,"z":6}}]}]],
             "actionMap":{"dataMap":{"headerList":[{"$type":"ScriptEvent_OnLeaderEnterTriggerVolume","_ID":21,
               "_nextID":22,"_filterMode":true,"_validate":true,"_triggerSlotIdFilter":80003}],"actionList":[
                {"$type":"WaitForSeconds","_ID":22,"_nextID":23,"_seconds":2},
                {"$type":"Split","_ID":23,"_nextID":-1,"_idList":[24,26]},
                {"$type":"Play3DRadioAndWait","_ID":24,"_nextID":25,"_radioId":"radio_e1m3_14d7"},
                {"$type":"PlayRadio","_ID":25,"_nextID":-1,"_radioId":"radio_e1m3_15"},
                {"$type":"CallServer","_ID":26,"_nextID":-1,"_uid":"231a3f5b","_eventName":"#231a3f5b",
                 "_waitForCallback":true,"_useCustomEvent":false,"_withEventArgs":false}]}}}
            """);
        var graph = script["actionMap"]!["dataMap"]!;
        var headers = (JArray)graph["headerList"]!;
        var actions = (JArray)graph["actionList"]!;
        foreach (var node in headers.Concat(actions))
        {
            var type = (string)node["$type"]!;
            node["$type"] = "Beyond_Gameplay_Actions_" + type;
            node["scopeMask"] = 1;
            node["useGraphScope"] = true;
            node["useCurrentScope"] = type is not ("ScriptEvent_OnLeaderEnterTriggerVolume" or "Split");
            foreach (var field in new[] { "_validate", "_triggerSlotIdFilter", "_seconds", "_eventName", "_radioId" })
                if (node[field] is JToken value)
                    node[field] = new JObject { ["paramSource"] = 0, ["constValue"] = value.DeepClone() };
        }
        var (center, yaw, bounds) = Export();
        Expect(center.SequenceEqual(new[] { 1f, 2f, 3f }) && yaw == 312.7868f &&
            bounds["box"]!.Values<float>().SequenceEqual(new[] { 10f, 4f, 3f }),
            "the final BPPC corridor box preserves yaw and halves the authored size");
        TestBppcInvestigationCompletion(root, script);
        actions[1]["_idList"] = new JArray(24);
        Expect(Throws(() => Export()), "the BPPC final callback must be reachable beside the radio branch");
        actions[1]["_idList"] = new JArray(24, 26);
        actions[2]["_radioId"]!["constValue"] = "radio_other";
        Expect(Throws(() => Export()), "the BPPC survivor radio identifies the final checkpoint");
        actions[2]["_radioId"]!["constValue"] = "radio_e1m3_14d7";
        var volume = script["triggerVolumes"]![0]![1]!;
        volume["triggerCountLimit"] = 2;
        Expect(Throws(() => Export()), "the BPPC corridor leader trigger must be one-shot");
        volume["triggerCountLimit"] = 1;
        volume["shapeList"]![0]!["rotation"]!["z"] = 10;
        Expect(Throws(() => Export()), "a pitched or rolled BPPC box cannot be represented by the yaw-only binding");

        (float[] Center, float Yaw, JObject Bounds) Export() =>
            EndfieldServerAssets.BppcInvestigationTrigger(script, 2100130034, 80003, "#231a3f5b");
    }

    private static void TestBppcInvestigationCompletion(string root, JObject radioScript)
    {
        const string level = "map01_lv001";
        const string movement = "objective_e1m3_10d7_001";
        const string combat = "objective_e1m3_11_001";
        var json = Path.Combine(root, "bppc-investigation-json");
        var scripts = Path.Combine(json, "LevelScriptData", level);
        var missionFile = Path.Combine(json, "MissionRuntimeAsset", "e1m3.json");
        var corridor = (JObject)radioScript.DeepClone();
        var taskCondition = new JObject
        {
            ["$type"] = "Beyond_Gameplay_CheckQuestState", ["uniqueId"] = "d9e58d69", ["scopeMask"] = 1,
            ["useCurrentScope"] = false, ["useGraphScope"] = true, ["_questId"] = Constant("e1m3_q#12"),
            ["_comparer"] = Constant(0), ["_targetQuestState"] = Constant(3),
        };
        corridor["taskMap"] = new JArray { new JArray("8c86c8a6", new JObject
        {
            ["canBeTracked"] = false, ["needManualCheck"] = false, ["taskType"] = 0,
            ["conditionDict"] = new JArray { new JArray("d9e58d69", new JObject
            {
                ["condition"] = taskCondition, ["isMainObjective"] = true,
            }) },
        }) };
        var corridorMap = corridor["actionMap"]!["dataMap"]!;
        var headers = (JArray)corridorMap["headerList"]!;
        var actions = (JArray)corridorMap["actionList"]!;
        var volumes = (JArray)corridor["triggerVolumes"]!;
        headers.Add(Header(0, 1, 80001));
        headers.Add(Header(17, 18, 80002));
        var sequence = new[]
        {
            (1, 5, "StartLevelCustomPerformance"), (5, 6, "SetCharacterGait"), (6, 7, "LevelCameraLookAt"),
            (7, 8, "PlayRadio"), (8, 9, "WaitForSeconds"), (9, 10, "RestoreCharacterGait"),
            (10, 2, "RemoveCameraControlState"), (2, 3, "ExitLevelCustomPerformance"),
        };
        foreach (var (id, next, type) in sequence)
        {
            var action = Node(id, next, type);
            if (type == "WaitForSeconds") action["_seconds"] = Constant(3.5f);
            actions.Add(action);
        }
        actions.Add(Call(3, "#87208f14"));
        var split = Node(18, -1, "Split", false);
        split["_idList"] = new JArray(19);
        actions.Add(split);
        actions.Add(Call(19, "#1fab098b"));
        volumes.Add(Volume(80001, 1));
        volumes.Add(Volume(80002, 1));
        var corridorFile = Path.Combine(scripts, "2100130034.json");
        Write(corridorFile, corridor.ToString());
        var checkpoint = new JObject
        {
            ["scriptId"] = 2100130056, ["startType"] = 1, ["triggerVolumes"] = new JArray { Volume(80001, 2) },
            ["actionMap"] = new JObject { ["dataMap"] = new JObject
            {
                ["headerList"] = new JArray(Header(4, 5, 80001)), ["actionList"] = new JArray(Call(5, "#912d59ff")),
            } },
        };
        Write(Path.Combine(scripts, "2100130056.json"), checkpoint.ToString());
        Write(Path.Combine(json, "LevelConfig", level + ".json"),
            """{"m_id":"map01_lv001","m_idNum":21,"m_scope":1,"m_isDimensionLevel":false}""");
        Write(Path.Combine(json, "LevelData", level, level + "_lv_data_sub_e1m3.json"), """
            {"sceneId":"map01_lv001","levelIdNum":21,"levelScriptBriefDataDict":[
              [2100130056,{"scriptId":2100130056,"levelScriptType":1}],[2100130034,{"scriptId":2100130034,"levelScriptType":1}]]}
            """);
        var path = new JArray("e1m3_q#70");
        var quests = new JObject();
        foreach (var (id, condition, value, compare, description) in new[]
        {
            ("e1m3_q#59", "e7a10dbb", 1, 3, movement), ("e1m3_q#13", "74f57da8", 1, 3, movement),
            ("e1m3_q#14", "4cf3bdeb", 2, 3, movement), ("e1m3_q#12", "d3478cb3", 3, 0, combat),
            ("e1m3_q#57", "3d3f7924", 4, 0, movement),
        })
        {
            quests[id] = new JObject
            {
                ["questId"] = id, ["overrideLevelId"] = false, ["rewardId"] = "", ["objectiveConditionNum"] = 1,
                ["prevQuestIdList"] = new JArray(path.Last!.DeepClone()), ["objectiveList"] = new JArray(new JObject
                {
                    ["description"] = new JObject { ["key"] = description },
                    ["condition"] = new JObject
                    {
                        ["$type"] = "Beyond.Gameplay.GameConditionServerPlaceHolder, Gameplay.Beyond",
                        ["uniqueId"] = condition, ["scopeMask"] = 1, ["useCurrentScope"] = false, ["useGraphScope"] = true,
                        ["_comparer"] = Constant(compare), ["_progressToCompare"] = Constant(value),
                    },
                }),
            };
            path.Add(id);
        }
        var mission = new JObject { ["missionId"] = "e1m3", ["levelId"] = level, ["scope"] = 0, ["mainPathQuests"] = path, ["questDic"] = quests };
        Write(missionFile, mission.ToString());
        var investigation = EndfieldServerAssets.ValleyBppcInvestigation(json)["investigation"]!;
        var steps = (JArray)investigation["steps"]!;
        Expect(steps.Select(step => (string?)step["questId"]).SequenceEqual(new[] { "e1m3_q#59", "e1m3_q#13", "e1m3_q#14", "e1m3_q#57" }) &&
            steps.All(step => step["completeOnCallback"] == null) &&
            (string?)steps[3]["predecessor"] == "e1m3_q#12" && (string?)steps[3]["conditionId"] == "3d3f7924" &&
            (int?)steps[3]["value"] == 4 && (string?)steps[3]["callbackEvent"] == "#231a3f5b",
            "the survivor checkpoint follows combat and exports the authored objective target of four");
        Expect(JToken.DeepEquals(investigation["combat"], new JObject
        {
            ["questId"] = "e1m3_q#12", ["conditionId"] = "d3478cb3", ["predecessor"] = "e1m3_q#14", ["value"] = 3,
        }), "the Landbreaker objective is separate from the corridor callbacks");
        taskCondition["_targetQuestState"]!["constValue"] = 2;
        Write(corridorFile, corridor.ToString());
        Expect(Throws(() => EndfieldServerAssets.ValleyBppcInvestigation(json)),
            "the BPPC corridor combat task must require completed Landbreaker combat");
        taskCondition["_targetQuestState"]!["constValue"] = 3;
        Write(corridorFile, corridor.ToString());
        quests["e1m3_q#57"]!["prevQuestIdList"]![0] = "e1m3_q#14";
        Write(missionFile, mission.ToString());
        Expect(Throws(() => EndfieldServerAssets.ValleyBppcInvestigation(json)),
            "a survivor checkpoint with a changed predecessor cannot use the old binding");
        quests["e1m3_q#57"]!["prevQuestIdList"]![0] = "e1m3_q#12";
        quests["e1m3_q#12"]!["objectiveList"]![0]!["description"]!["key"] = movement;
        Write(missionFile, mission.ToString());
        Expect(Throws(() => EndfieldServerAssets.ValleyBppcInvestigation(json)),
            "a changed combat objective cannot silently use the movement callback policy");

        JArray Volume(int slot, int type)
        {
            var volume = (JObject)radioScript["triggerVolumes"]![0]![1]!.DeepClone();
            volume["slotId"] = slot;
            volume["shapeList"]![0]!["shapeType"] = type;
            if (type == 2)
            {
                volume["shapeList"]![0]!["radius"] = 20;
                volume["shapeList"]![0]!["rotation"]!["y"] = 0;
            }
            return new JArray(slot, volume);
        }

        static JObject Constant(object value) => new() { ["paramSource"] = 0, ["constValue"] = new JValue(value) };
        static JObject Node(int id, int next, string type, bool current = true) => new()
        {
            ["$type"] = "Beyond_Gameplay_Actions_" + type, ["_ID"] = id, ["_nextID"] = next,
            ["scopeMask"] = 1, ["useGraphScope"] = true, ["useCurrentScope"] = current,
        };
        static JObject Header(int id, int next, int slot)
        {
            var header = Node(id, next, "ScriptEvent_OnLeaderEnterTriggerVolume", false);
            header["_filterMode"] = true;
            header["_validate"] = Constant(true);
            header["_triggerSlotIdFilter"] = Constant(slot);
            return header;
        }
        static JObject Call(int id, string name)
        {
            var call = Node(id, -1, "CallServer");
            call["_eventName"] = Constant(name);
            call["_uid"] = name[1..];
            call["_useCustomEvent"] = false;
            call["_withEventArgs"] = false;
            call["_waitForCallback"] = true;
            return call;
        }
    }

    private static void TestRefiningPlacement(string root)
    {
        var source = Path.Combine(root, "refining-placement");
        var json = Path.Combine(source, "json");
        var tables = Path.Combine(source, "tables");
        var missing = EndfieldServerAssets.RefiningPlacement(tables, json);
        Expect(missing["placement"]?.Type == JTokenType.Null, "a source without e1m3 exports no Refining Unit placement");
        Write(Path.Combine(json, "MissionRuntimeAsset", "e1m3.json"), """
            {"missionId":"e1m3","levelId":"map01_lv001","questDic":{
              "e1m3_q#6":{"questId":"e1m3_q#6","overrideLevelId":false,"objectiveConditionNum":1,"prevQuestIdList":["e1m3_q#5"],
                "objectiveList":[{"condition":{"$type":"Beyond.Gameplay.CheckBuildingStateInArea, Gameplay.Beyond","uniqueId":"test-place",
                "useCurrentScope":false,"scopeMask":1,"useGraphScope":true,"_facBuildingId":{"constValue":"furnance_1"},
                "_facStateType":{"constValue":10},"_targetCount":{"constValue":1},"_targetAreaId":{"constValue":"e1m3_002"},
                "_targetMapId":{"constValue":"map01_lv001"}}}]},
              "e1m3_q#7":{"questId":"e1m3_q#7","overrideLevelId":false,"objectiveConditionNum":1,"prevQuestIdList":["e1m3_q#6"],
                "objectiveList":[{"condition":{"$type":"Beyond.Gameplay.CheckBuildingStateInArea, Gameplay.Beyond","uniqueId":"test-power",
                "useCurrentScope":false,"scopeMask":1,"useGraphScope":true,"_facBuildingId":{"constValue":"furnance_1"},
                "_facStateType":{"constValue":1},"_targetCount":{"constValue":1},"_targetAreaId":{"constValue":"e1m3_002"},
                "_targetMapId":{"constValue":"map01_lv001"}}}]}}}
            """);
        Write(Path.Combine(json, "LevelConfig", "map01_lv001.json"),
            """{"m_id":"map01_lv001","m_idNum":21,"m_scope":1,"m_isDimensionLevel":false,"m_mapIdStr":"map01"}""");
        var missionArea = Path.Combine(json, "GameplayConfig", "MissionAreaTable.json");
        var area = JObject.Parse("""
            {"m_areas":{"21":{"e1m3_002":{"missionAreaId":"e1m3_002","activeOnTravelLine":false,"subDataParentId":2100130000,
            "shape":{"type":1,"position":{"x":-395.7,"y":118.304092,"z":-156.0},"size":{"x":70,"y":5,"z":75},
            "eulerAngles":{"x":0,"y":359.4956,"z":0}}}}}}
            """);
        Write(missionArea, area.ToString());
        var building = new JObject();
        var items = new JObject();
        var reverse = new JObject();
        var craft = new JObject();
        var machineTech = new JObject();
        var tech = new JObject();
        foreach (var (id, type, cost, size, bandwidth, techId) in new[]
        {
            ("furnance_1", 6, 5, new[] { 3, 4, 3 }, 2, "tech_tundra_1_furnance_1"),
            ("power_diffuser_1", 23, 0, new[] { 2, 7, 2 }, 1, "tech_tundra_1_diffuser_1"),
        })
        {
            var kit = "item_port_" + id;
            var ports = type == 6 ? new JArray(new JObject { ["index"] = 0 }, new JObject { ["index"] = 1 }) : new JArray();
            building.Add(id, new JObject
            {
                ["id"] = id, ["type"] = type, ["needPower"] = true, ["limitType"] = 0,
                ["placeLevels"] = new JArray(), ["placeDomains"] = new JArray("domain_1"),
                ["powerConsume"] = cost, ["bandwidth"] = bandwidth,
                ["range"] = new JObject
                {
                    ["x"] = 0, ["y"] = 0, ["z"] = 0, ["width"] = size[0], ["height"] = size[1], ["depth"] = size[2],
                },
                ["inputPorts"] = ports, ["outputPorts"] = ports.DeepClone(),
            });
            var mapping = new JObject { ["itemId"] = kit, ["buildingId"] = id };
            items.Add(kit, mapping);
            reverse.Add(id, mapping.DeepClone());
            craft.Add(id, new JObject
            {
                ["id"] = id, ["defaultUnlock"] = true, ["usableLevel"] = 1,
                ["ingredients"] = new JArray(new JObject { ["id"] = "item_originium_ore", ["count"] = 5 }),
                ["outcomes"] = new JArray(new JObject { ["id"] = kit, ["count"] = 1 }),
            });
            machineTech.Add(kit, new JObject { ["techId"] = techId });
            tech.Add(techId, new JObject { ["techId"] = techId, ["alreadyUnlock"] = true, ["conditions"] = new JArray(), ["preNode"] = new JArray() });
        }
        building.Add("power_pole_2", new JObject { ["id"] = "power_pole_2", ["type"] = 2, ["bandwidth"] = 1 });
        Table("FactoryBuildingTable", building);
        Table("FactoryBuildingItemTable", items);
        Table("FactoryBuildingItemReverseTable", reverse);
        Table("FactoryHubCraftTable", craft);
        Table("MachineId2MachineTechIdTable", machineTech);
        Table("FacSTTNodeTable", tech);
        Table("FactoryBuildingTypeToNodeType", JObject.Parse("""{"6":"ProducerWithEnv","23":"PowerDiffuser"}"""));
        Table("FactoryPowerPoleTable", JObject.Parse("""
            {"power_diffuser_1":{"id":"power_diffuser_1","defaultEnableDiffuser":true,"autoConnect":false,"defaultCanBeWireStart":false,
            "rangeExtend":{"x":5,"y":5,"z":5}}}
            """));
        Table("DomainDataTable", JObject.Parse("""
            {"domain_1":{"domainId":"domain_1","levelGroup":["map01_lv001"],"domainDevelopmentLevel":[
            {"domainDevelopmentLevel":2,"domainDevelopmentLevelEffect":{"map01_lv001":{"levelId":"map01_lv001","bandwidth":110,"travelPoleLimit":12,"battleBuildingLimit":6}}},
            {"domainDevelopmentLevel":1,"domainDevelopmentLevelEffect":{"map01_lv001":{"levelId":"map01_lv001","bandwidth":80,"travelPoleLimit":10,"battleBuildingLimit":5}}}]}}
            """));
        Table("FactoryMachineCrafterTable", JObject.Parse("""
            {"furnance_1":{"modeMap":[{"modeName":"normal","groupName":"group_furnance_normal","isEnvMode":false},
            {"modeName":"liquid","groupName":"group_furnance_liquid","isEnvMode":false}],"modeUnlockDefaultMap":{"normal":true,"liquid":false}}}
            """));
        var placement = EndfieldServerAssets.RefiningPlacement(tables, json)["placement"]!;
        Expect(placement["mining"] == null && placement["grinder"] == null, "partial Refining Unit corpora can omit mining and grinding");
        Expect((string?)placement["place"]?["conditionId"] == "test-place" && (string?)placement["power"]?["conditionId"] == "test-power" &&
            (float?)placement["area"]?["yaw"] == 359.4956f &&
            placement["furnace"]!["inputPorts"]!.Values<int>().SequenceEqual(new[] { 0, 1 }) &&
            (int?)placement["pylon"]?["powerCost"] == 0 && placement["pylonRange"]!.Values<int>().SequenceEqual(new[] { 5, 5, 5 }),
            "Refining Unit export keeps the distinct objectives, rotated mission box, ports and passive Pylon range");
        Expect((int?)placement["bandwidth"]?["max"] == 80 && (int?)placement["bandwidth"]?["travelPoleMax"] == 10 &&
            (int?)placement["bandwidth"]?["battleMax"] == 5 && (int?)placement["relayBandwidth"] == 1 &&
            (string?)placement["normalMode"] == "normal" && (string?)placement["normalGroup"] == "group_furnance_normal",
            "Refining Unit export selects development level one and the default normal production group");
        tech["tech_tundra_1_diffuser_1"]!["alreadyUnlock"] = false;
        Table("FacSTTNodeTable", tech);
        Expect(Throws(() => EndfieldServerAssets.RefiningPlacement(tables, json)), "a new starter technology requirement fails preflight");

        void Table(string name, JObject value) => Write(Path.Combine(tables, name + ".json"), value.ToString());
    }

    private static void TestRefiningProduction(string root)
    {
        var source = Path.Combine(root, "refining-production");
        var json = Path.Combine(source, "json");
        var tables = Path.Combine(source, "tables");
        Expect(EndfieldServerAssets.RefiningProduction(tables, json)["production"]?.Type == JTokenType.Null,
            "a source without e1m3 exports no Refining Unit production route");
        var missionPath = Path.Combine(json, "MissionRuntimeAsset", "e1m3.json");
        Write(missionPath, """
            {"missionId":"e1m3","levelId":"map01_lv001","questDic":{
              "e1m3_q#9":{"questId":"e1m3_q#9","overrideLevelId":false,"rewardId":"","objectiveConditionNum":1,
                "prevQuestIdList":["e1m3_q#8"],"objectiveList":[{"condition":{
                "$type":"Beyond.Gameplay.PlayerHasItemInItemBag, Gameplay.Beyond","uniqueId":"test-shell-stock",
                "useCurrentScope":false,"scopeMask":1,"useGraphScope":true,"_itemId":{"constValue":"item_crystal_shell"},
                "_compareOperator":{"constValue":3},"_targetItemCount":{"constValue":5}}}]}}}
            """);
        Table("FactoryMachineCrafterTable", """
            {"furnance_1":{"modeMap":[{"modeName":"normal","groupName":"group_furnance_normal","isEnvMode":false}],
            "modeUnlockDefaultMap":{"normal":true,"liquid":false}}}
            """);
        Table("DomainDataTable", """{"domain_1":{"machineModeTypeGroup":["normal"]}}""");
        var ports = Enumerable.Range(0, 4).Select(index => new JObject { ["index"] = index, ["isPipe"] = index == 3 }).ToArray();
        Table("FactoryBuildingTable", new JObject
        {
            ["furnance_1"] = new JObject { ["inputPorts"] = new JArray(ports), ["outputPorts"] = new JArray(ports) },
        }.ToString());
        var formulas = new JObject
        {
            ["furnance_crystal_shell_1"] = Formula("furnance_crystal_shell_1", "item_originium_ore", 1, "item_crystal_shell", 1),
            ["furnance_crystal_shell_2"] = Formula("furnance_crystal_shell_2", "item_crystal_powder", 1, "item_crystal_shell", 1),
            ["fixture_three_to_two"] = Formula("fixture_three_to_two", "item_example_input", 3, "item_example_output", 2),
            ["fixture_limited"] = Formula("fixture_limited", "item_example_input", 1, "item_example_output", 1),
            ["fixture_signal"] = Formula("fixture_signal", "item_example_input", 1, "item_example_output", 1),
        };
        formulas["fixture_signal"]!["signal"] = 2;
        Table("FactoryMachineCraftTable", formulas.ToString());
        Table("FactoryMachineCraftGroupTable", """
            {"group_furnance_normal":{"formulaGroupIdGroup":"group_furnance_normal","msPerRound":750,
            "craftList":["furnance_crystal_shell_1","furnance_crystal_shell_2","fixture_three_to_two","fixture_limited","fixture_signal"],
            "ingredientBufferBinding":[{"bindingPortIndices":[0,1,2],"pipePortPhaseType":[]}],
            "outcomeBufferBinding":[{"bindingPortIndices":[0,1,2],"pipePortPhaseType":[]}],
            "pipeIngredientBufferBinding":[],"pipeOutcomeBufferBinding":[]}}
            """);
        var items = new JObject();
        foreach (var id in new[] { "item_originium_ore", "item_crystal_powder", "item_crystal_shell", "item_example_input", "item_example_output" })
            items.Add(id, new JObject { ["id"] = id, ["phaseType"] = 1, ["buildingBufferStackLimit"] = 80 });
        Table("FactoryItemTable", items.ToString());
        Table("LimitedFormulaCraftIdReverseTable", """{"fixture_limited":"fixture_activity"}""");
        Table("ActivityLimitedFormulaTable", """{"fixture_activity":{"timeLimitFormula":["fixture_limited"]}}""");

        var omitted = new System.Collections.Generic.List<string>();
        var production = EndfieldServerAssets.RefiningProduction(tables, json, omitted.Add)["production"]!;
        Expect(production["recipes"] is JArray { Count: 3 } recipes && (int?)production["stackLimit"] == 80 &&
            (int?)recipes[2]["inputCount"] == 3 && (int?)recipes[2]["outputCount"] == 2 &&
            (int?)recipes[2]["durationMs"] == 1500 && (int?)recipes[2]["totalProgress"] == 12000 &&
            (string?)production["backpackGoal"]?["conditionId"] == "test-shell-stock" && (int?)production["backpackGoal"]?["count"] == 5,
            "normal Refining Unit production derives the exact amounts, timing, capacity and backpack goal");
        Expect(omitted.Count == 2 && omitted[0].Contains("requires activity fixture_activity", StringComparison.Ordinal) &&
            omitted[1].Contains("signal", StringComparison.Ordinal), "unsupported formulas report their omitted dependencies");
        Expect(EndfieldServerAssets.RefiningProduction(tables, json)["grinder"] == null,
            "a source predating the owned powder objective does not add the Shredding Unit projection");

        var mission = JObject.Parse(File.ReadAllText(missionPath));
        mission["scope"] = 0;
        mission["questDic"]!["e1m3_q#24"] = new JObject();
        var powderQuest = JObject.Parse("""
            {"questId":"e1m3_q#25","overrideLevelId":false,"rewardId":"","objectiveConditionNum":1,
             "prevQuestIdList":["e1m3_q#24"],"objectiveList":[{"condition":{
               "$type":"Beyond.Gameplay.PlayerHasItem, Gameplay.Beyond","uniqueId":"099e55d8",
               "useCurrentScope":false,"scopeMask":1,"useGraphScope":true,"_itemId":{"constValue":"item_originium_powder"},
               "_comparer":{"constValue":3},"_progressToCompare":{"constValue":10}}}]}
            """);
        mission["questDic"]!["e1m3_q#25"] = powderQuest;
        Write(missionPath, mission.ToString());
        var grinder = Formula("grinder_originium_powder_1", "item_originium_ore", 1, "item_originium_powder", 1);
        grinder["machineId"] = "grinder_1";
        grinder["formulaGroupId"] = "group_grinder_normal";
        formulas["grinder_originium_powder_1"] = grinder;
        Table("FactoryMachineCraftTable", formulas.ToString());
        items["item_originium_powder"] = new JObject { ["id"] = "item_originium_powder", ["phaseType"] = 1, ["buildingBufferStackLimit"] = 80 };
        Table("FactoryItemTable", items.ToString());
        AddGrinderRow("FactoryBuildingTable", "furnance_1", "grinder_1", _ => { });
        AddGrinderRow("FactoryMachineCrafterTable", "furnance_1", "grinder_1", row => row["modeMap"]![0]!["groupName"] = "group_grinder_normal");
        AddGrinderRow("FactoryMachineCraftGroupTable", "group_furnance_normal", "group_grinder_normal", row =>
        {
            row["formulaGroupIdGroup"] = "group_grinder_normal";
            row["craftList"] = new JArray("grinder_originium_powder_1");
            row["msPerRound"] = 1000;
        });

        var both = EndfieldServerAssets.RefiningProduction(tables, json);
        var expected = JObject.Parse("""
            {"recipe":{"formulaId":"grinder_originium_powder_1","inputItemId":"item_originium_ore","inputCount":1,
               "outputItemId":"item_originium_powder","outputCount":1,"durationMs":2000,"totalProgress":12000},
             "stackLimit":80,"ownedGoal":{"missionId":"e1m3","questId":"e1m3_q#25","conditionId":"099e55d8",
               "predecessor":"e1m3_q#24","itemId":"item_originium_powder","count":10}}
            """);
        Expect(JToken.DeepEquals(both["grinder"], expected) && JToken.DeepEquals(both["production"], production),
            "the Shredding Unit recipe and owned powder objective are separate from Refining Unit recipes sharing the same input");
        powderQuest["objectiveList"]![0]!["condition"]!["$type"] = "Beyond.Gameplay.PlayerHasItemInItemBag, Gameplay.Beyond";
        Write(missionPath, mission.ToString());
        Expect(Throws(() => EndfieldServerAssets.RefiningProduction(tables, json)), "a backpack-only objective cannot replace the authored owned powder objective");
        powderQuest["objectiveList"]![0]!["condition"]!["$type"] = "Beyond.Gameplay.PlayerHasItem, Gameplay.Beyond";
        Write(missionPath, mission.ToString());

        formulas["furnance_crystal_shell_2"]!["buffers"]!["item_crystal_powder"] = 1;
        Table("FactoryMachineCraftTable", formulas.ToString());
        Expect(Throws(() => EndfieldServerAssets.RefiningProduction(tables, json)), "the authored Origocrust powder formula may not be omitted");

        void Table(string name, string value) => Write(Path.Combine(tables, name + ".json"), value);
        void AddGrinderRow(string name, string original, string newId, Action<JToken> change)
        {
            var rows = JObject.Parse(File.ReadAllText(Path.Combine(tables, name + ".json")));
            var row = rows[original]!.DeepClone();
            change(row);
            rows[newId] = row;
            Table(name, rows.ToString());
        }
        static JObject Formula(string id, string input, int inputCount, string output, int outputCount) => new()
        {
            ["id"] = id, ["machineId"] = "furnance_1", ["formulaGroupId"] = "group_furnance_normal",
            ["gasEnv"] = 0, ["signal"] = 0, ["byproduct"] = new JObject { ["id"] = "", ["count"] = 0, ["prob"] = 0 },
            ["buffers"] = new JObject { [input] = 0, [output] = 0 },
            ["ingredients"] = Item(input, inputCount), ["outcomes"] = Item(output, outputCount),
            ["progressRound"] = 2, ["totalProgress"] = 12000,
        };
        static JArray Item(string id, int count) =>
            new(new JObject { ["group"] = new JArray(new JObject { ["id"] = id, ["count"] = count }) });
    }

    private static void TestValleyMining(string root)
    {
        var tables = Path.Combine(root, "mining-tables");
        var json = Path.Combine(root, "mining-level");
        var mission = JObject.Parse("""
            {"missionId":"e1m3","levelId":"map01_lv001","scope":0,
             "mainPathQuests":["e1m3_q#18","e1m3_q#19","e1m3_q#20","e1m3_q#56","e1m3_q#21"]}
            """);
        var quests = new System.Collections.Generic.Dictionary<string, JToken>();
        AddQuest(18, 17, "5c93a906", "ReachDestination", """{"_areaId":"e1m3_007","_mapId":"map01_lv001"}""");
        AddQuest(19, 18, "b5507dab", "CheckBuildingStateInArea", """
            {"_facBuildingId":"miner_1","_facStateType":10,"_targetCount":1,"_targetAreaId":"e1m3_007","_targetMapId":"map01_lv001"}
            """);
        AddQuest(20, 19, "f6864ef9", "CheckGuideGroupComplete", """{"_guideGroupId":"guide_group_open_miner","_completeType":0}""");
        AddQuest(56, 20, "2c18b8ee", "ReachDestination", """{"_areaId":"e1m3_020","_mapId":"map01_lv001"}""");
        AddQuest(21, 56, "b35942f3", "PlayerHasItemInItemBag", """{"_itemId":"item_crystal_shell","_compareOperator":3,"_targetItemCount":30}""");
        Write(Path.Combine(tables, "FactoryMinerTable.json"), """
            {"miner_1":{"id":"miner_1","hasDroneMode":false,"minePosition":{"x":1,"y":0,"z":1},"msPerRound":3000,"msTransferCD":0,
             "mineable":[{"miningItemId":"item_originium_ore","produceRate":1,"consumeItem":{"id":"","count":0}}]}}
            """);
        Write(Path.Combine(tables, "FactoryItemTable.json"), """{"item_originium_ore":{"id":"item_originium_ore","buildingBufferStackLimit":50}}""");
        var layer = Path.Combine(json, "LevelData", "map01_lv001", "map01_lv001_lv_data_sub_factory.json");
        Write(layer, """
            {"sceneId":"map01_lv001","levelIdNum":21,"factoryMines":[
             {"logicMineDataId":2100030890,"itemId":"item_originium_ore","protoId":"originium_mine_01","trans":{"voxelPosition":{"x":-357,"y":122,"z":-223}}},
             {"logicMineDataId":2100030883,"itemId":"item_originium_ore","protoId":"originium_mine_01","trans":{"voxelPosition":{"x":-370,"y":121,"z":-223}}},
             {"logicMineDataId":2100030900,"itemId":"item_originium_ore","protoId":"originium_mine_01","trans":{"voxelPosition":{"x":-410,"y":122,"z":-223}}}]}
            """);
        var registry = Path.Combine(json, "GameplayConfig", "WorldEntityRegistry.json");
        Write(registry, """
            {"worldEntityBriefInfos":{
              "2100030883":{"entityType":32,"detailId":"int_doodad_core_mine_originium","position":{"x":-369.5,"y":121,"z":-222.5}},
              "2100030890":{"entityType":32,"detailId":"int_doodad_core_mine_originium","position":{"x":-356.5,"y":122,"z":-222.5}}}}
            """);
        var areas = JObject.Parse("""
            {"e1m3_007":{"missionAreaId":"e1m3_007","activeOnTravelLine":false,"subDataParentId":2100130000,
             "shape":{"type":2,"position":{"x":-364.72,"y":119.82,"z":-221.53},"radius":15}}}
            """);
        var rig = JObject.Parse("""{"templateId":"miner_1","size":[3,3,3],"bandwidth":2,"inputPorts":[],"outputPorts":[0,1,2]}""");
        var mining = EndfieldServerAssets.RefiningMining(tables, json, mission, quests, areas, rig);
        Expect(mining["mineNodes"] is JArray { Count: 2 } nodes && (ulong?)nodes[0]!["id"] == 2100030883 &&
            nodes[1]!["cell"]!.Values<int>().SequenceEqual(new[] { -357, 122, -223 }) &&
            (int?)mining["backpackGoal"]?["count"] == 30 && (int?)mining["cycleMs"] == 3000 && (int?)mining["capacity"] == 50,
            "the mining export preserves the authored mine cells, output period, capacity, and follow-up backpack count");
        var shifted = JObject.Parse(File.ReadAllText(registry));
        shifted["worldEntityBriefInfos"]!["2100030883"]!["position"]!["x"] = -360;
        Write(registry, shifted.ToString());
        Expect(Throws(() => EndfieldServerAssets.RefiningMining(tables, json, mission, quests, areas, rig)),
            "the mining export rejects a mismatch between rendered mine position and factory voxel");

        void AddQuest(int number, int predecessor, string id, string type, string input)
        {
            var questId = $"e1m3_q#{number}";
            var condition = JObject.Parse("""{"scopeMask":1,"useGraphScope":true,"useCurrentScope":false}""");
            condition["uniqueId"] = id;
            condition["$type"] = $"Beyond.Gameplay.{type}, Gameplay.Beyond";
            foreach (var field in JObject.Parse(input).Properties())
                condition[field.Name] = new JObject { ["constValue"] = field.Value.DeepClone() };
            quests[questId] = new JObject
            {
                ["questId"] = questId, ["prevQuestIdList"] = new JArray($"e1m3_q#{predecessor}"),
                ["overrideLevelId"] = false, ["rewardId"] = "", ["objectiveConditionNum"] = 1,
                ["objectiveList"] = new JArray(new JObject { ["condition"] = condition }),
            };
        }
    }

    private static void TestGrinderPlacement()
    {
        var mission = JObject.Parse("""
            {"missionId":"e1m3","levelId":"map01_lv001","scope":0,
             "mainPathQuests":["e1m3_q#23","e1m3_q#34","e1m3_q#47","e1m3_q#24"]}
            """);
        var guide = Combine("8c698054", "{0} and {1}",
            Condition("CheckGuideGroupComplete", "822c165f", """{"_guideGroupId":"guide_group_make_grinder","_completeType":0}"""),
            Condition("HasItemCount", "c3e2c631", """{"_itemId":"item_port_grinder_1","_compareOperator":3,"_progressToCompare":1}"""));
        var place = Combine("d7334ed3", "{0} or {1}",
            Condition("CheckBuildingStateInArea", "1efaf36c", """
                {"_facBuildingId":"grinder_1","_facStateType":1,"_targetCount":1,"_targetAreaId":"e1m3_013","_targetMapId":"map01_lv001"}
                """),
            Condition("CheckBuildingStateInArea", "05df0312", """
                {"_facBuildingId":"grinder_1","_facStateType":0,"_targetCount":1,"_targetAreaId":"e1m3_013","_targetMapId":"map01_lv001"}
                """));
        var quests = new System.Collections.Generic.Dictionary<string, JToken>
        {
            ["e1m3_q#34"] = Quest("e1m3_q#34", "e1m3_q#23", guide),
            ["e1m3_q#47"] = Quest("e1m3_q#47", "e1m3_q#34", place),
        };
        var areas = JObject.Parse("""
            {"e1m3_013":{"missionAreaId":"e1m3_013","subDataParentId":2100130000,"activeOnTravelLine":false,
              "shape":{"type":2,"position":{"x":-379.98,"y":118.304092,"z":-172.54},"radius":80,"size":{"x":70,"y":5,"z":75}}}}
            """);
        var building = JObject.Parse("""
            {"templateId":"grinder_1","itemId":"item_port_grinder_1","size":[3,4,3],"powerCost":5,"bandwidth":2,"inputPorts":[0,1,2],"outputPorts":[0,1,2]}
            """);
        var binding = EndfieldServerAssets.RefiningGrinder(mission, quests, areas, building);
        Expect((float?)binding["area"]?["bounds"]?["sphere"] == 80 && binding["area"]?["bounds"]?["box"] == null &&
            (string?)binding["guide"]?["guideConditionId"] == "822c165f" && (string?)binding["guide"]?["kitConditionId"] == "c3e2c631" &&
            binding["place"]!["states"]!.Select(state => (int)state["state"]!).SequenceEqual(new[] { 1, 0 }),
            "grinder ownership pairs the guide and kit and uses the Idle/Normal sphere");
        var crafter = JObject.Parse("""
            {"modeMap":[{"modeName":"normal","groupName":"group_grinder_normal","isEnvMode":false}],"modeUnlockDefaultMap":{"normal":true}}
            """);
        Expect(EndfieldServerAssets.RefiningNormalGroup(crafter, "normal", "grinder_1") == "group_grinder_normal",
            "the Shredding Unit uses its authored default non-environment recipe group");
        crafter["modeUnlockDefaultMap"]!["normal"] = false;
        Expect(Throws(() => EndfieldServerAssets.RefiningNormalGroup(crafter, "normal", "grinder_1")),
            "a story Shredding Unit cannot use a locked mode");
        guide["conditionEvalString"] = "{0} or {1}";
        Expect(Throws(() => EndfieldServerAssets.RefiningGrinder(mission, quests, areas, building)), "the guide alone cannot replace the kit objective");
        guide["conditionEvalString"] = "{0} and {1}";
        areas["e1m3_013"]!["shape"]!["type"] = 1;
        Expect(Throws(() => EndfieldServerAssets.RefiningGrinder(mission, quests, areas, building)), "legacy size fields cannot replace the grinder sphere");

        static JObject Combine(string id, string expression, params JObject[] leaves)
        {
            var root = Condition("CombineCondition", id, "{}");
            root["conditionEvalString"] = expression;
            root["subConditions"] = new JArray(leaves);
            return root;
        }
        static JObject Condition(string type, string id, string parameters)
        {
            var row = new JObject { ["$type"] = $"Beyond.Gameplay.{type}, Gameplay.Beyond", ["uniqueId"] = id,
                ["scopeMask"] = 1, ["useCurrentScope"] = false, ["useGraphScope"] = true };
            foreach (var field in JObject.Parse(parameters).Properties())
                row[field.Name] = new JObject { ["constValue"] = field.Value.DeepClone() };
            return row;
        }
        static JObject Quest(string id, string predecessor, JObject condition) => new()
        {
            ["questId"] = id, ["prevQuestIdList"] = new JArray(predecessor), ["overrideLevelId"] = false,
            ["rewardId"] = "", ["objectiveConditionNum"] = 1, ["objectiveList"] = new JArray(new JObject { ["condition"] = condition }),
        };
    }

    private static void TestGrinderGuide()
    {
        const string name = "guide_group_make_grinder";
        const string actions = "Beyond.Gameplay.Actions";
        const string data = "Beyond.Gameplay";
        int[] ids = [30, 31, 1, 2, 4, 5, 6, 7, 8, 13, 14, 15, 16, 17, 18, 19];
        int[] next = [31, 1, 2, 3, 5, 6, 7, 8, -1, 14, 15, 16, 17, 18, 19, -1];
        var steps = new JArray(ids.Zip(next).Select(pair => new JObject
        {
            ["id"] = pair.First, ["nextStepId"] = pair.Second, ["isKeyStep"] = 0,
        }));
        Step(2)["startActionId"] = 24;
        Step(7)["endActionId"] = 12;
        Step(18)["endActionId"] = 23;
        Step(8)["endActionId"] = 10;
        Step(19)["endActionId"] = 21;
        Step(16)["waitPanelOpenName"] = "RewardsPopUpForCraft";
        Highlight(15, "List/InfoNode/craftNode/BuildBtn");
        Highlight(7, "List/InfoNode/placeNode/ConfirmBtn");
        Highlight(18, "List/InfoNode/placeNode/ConfirmBtn");
        Highlight(8, "MainHudPanel/ExtraBg");
        Highlight(19, "MainHudPanel/ExtraBg");
        var refs = new JArray(
            Rule(1, "CombineCondition", data, """{"conditionEvalString":"{0} or {1}","subConditions":[{"rid":2},{"rid":3}]}"""),
            Rule(2, "PlayerHasItem", data, """{"_itemId":{"paramSource":0,"constValue":"item_port_grinder_1"},"_comparer":{"paramSource":0,"constValue":3},"_progressToCompare":{"paramSource":0,"constValue":1}}"""),
            Rule(3, "PlayerHasItem", data, """{"_itemId":{"paramSource":0,"constValue":"item_crystal_shell"},"_comparer":{"paramSource":0,"constValue":4},"_progressToCompare":{"paramSource":0,"constValue":5}}"""),
            Rule(24, "ScrollToBuildListTargetItem", actions, """{"_ID":24,"_buildingId":{"paramSource":0,"constValue":"grinder_1"}}"""),
            Rule(12, "FacLockBuildPos", actions, """{"_ID":12,"_lockBuildPos":{"paramSource":0,"constValue":1}}"""),
            Rule(23, "FacLockBuildPos", actions, """{"_ID":23,"_lockBuildPos":{"paramSource":0,"constValue":1}}"""),
            Rule(10, "BlendOutFromCamera", actions, """{"_ID":10,"_nextID":11}"""),
            Rule(21, "BlendOutFromCamera", actions, """{"_ID":21,"_nextID":22}"""),
            Rule(11, "FacLockBuildPos", actions, """{"_ID":11,"_lockBuildPos":{"paramSource":0,"constValue":0}}"""),
            Rule(22, "FacLockBuildPos", actions, """{"_ID":22,"_lockBuildPos":{"paramSource":0,"constValue":0}}"""));
        var asset = JObject.Parse("""
            {"$animestudio":{"pathId":-192534561854227284,"name":"guide_group_make_grinder","classId":114,"managedReferencesRegistryFullyDecoded":true},
             "branchInfos":{"_keyData":[3],"_valueData":[{"id":3,"nextStepIfTrueId":4,"nextStepIfFalseId":13,"branchCondition":{"rid":1}}]}}
            """);
        asset["stepInfos"] = new JObject { ["_keyData"] = new JArray(ids) };
        asset["dataMap"] = new JObject { ["actionList"] = new JArray(new[] { 24, 12, 23, 10, 21, 11, 22 }.Select(id => new JObject { ["rid"] = id })) };
        Expect(EndfieldServerAssets.HasGrinderGuidePath(asset, name, steps, refs, 30), "the grinder guide has both craft and existing-kit paths into placement mode");
        Step(17)["nextStepId"] = 19;
        Expect(!EndfieldServerAssets.HasGrinderGuidePath(asset, name, steps, refs, 30), "the grinder guide cannot bypass the placement-mode confirm");

        JToken Step(int id) => steps.Single(row => (int?)row["id"] == id);
        void Highlight(int id, string path) => Step(id)["uiHighlightInfos"] = new JArray(new JObject { ["path"] = path });
        static JObject Rule(int id, string name, string ns, string literal)
        {
            var fields = JObject.Parse(literal);
            fields["exactTypeTreeDecoded"] = true;
            fields["useCurrentScope"] = 0;
            fields["useGraphScope"] = 1;
            fields["scopeMask"] = 1;
            return new JObject { ["rid"] = id, ["type"] = new JObject { ["class"] = name, ["ns"] = ns, ["asm"] = "Gameplay.Beyond" }, ["data"] = fields };
        }
    }

    private static void TestOpenGrinderGuide()
    {
        const string group = "guide_group_open_grinder";
        const string gameplay = "Beyond.Gameplay";
        const string conditions = gameplay + ".Conditions";
        const string inventory = "FacMachineCrafterPanel/InventoryArea/Content/ContentAnimation/";
        foreach (var controller in new[] { false, true })
        {
            var name = controller ? group + "_ct" : group;
            int[] approach = controller ? [26, 15, 16, 17] : [20, 21, 22, 23];
            var depot = controller ? 10 : 9;
            var empty = controller ? 9 : 12;
            var end = controller ? 24 : 18;
            int[] ids = [.. approach, 2, 6, 7, depot, empty];
            int[] next = [.. approach.Skip(1), 1, -1, 7, 8, -1, -1];
            var steps = new JArray(ids.Zip(next).Select(pair => new JObject
            {
                ["id"] = pair.First, ["nextStepId"] = pair.Second,
                ["waitPanelOpenName"] = pair.First == approach[0] ? "FacMachineCrafter" : pair.First == approach[2] ? "Formula" : "",
                ["startCondition"] = Handle(-2), ["finishCondition"] = Handle(-2),
            }));
            var startup = Rule(100, "CombineCondition", gameplay, ("conditionEvalString", "{0} and {1}"));
            startup["data"]!["subConditions"] = new JArray(Handle(101), Handle(102));
            var refs = new JArray(startup,
                Condition(101, "CheckIsInFacMainRegion", conditions, ("_isInFacMainRegion", 1)),
                Condition(102, "OnBuildingPanelOpen", conditions, ("_buildingId", "grinder_1"), ("_needWaitAnimation", 0)),
                Condition(103, "PlayerHasItemInItemBag", gameplay, ("_itemId", "item_originium_ore"), ("_compareOperator", 3), ("_targetItemCount", 1)),
                Condition(104, "PlayerHasItem", gameplay, ("_itemId", "item_originium_ore"), ("_comparer", 3), ("_progressToCompare", 1)),
                Condition(105, "OnFacCurMachineCacheAddItem", conditions, ("_itemId", "item_originium_ore"), ("_num", 1), ("_isIn", 1)),
                Scroll(106, end, end + 1, inventory + "ItemBagNode/ItemBag/FullBg/ItemBagContent/ItemList"),
                Scroll(107, end + 1, -1, inventory + "DepotNode/Depot/Content/DepotContent/ItemList"));
            if (controller)
            {
                AddAction(15, 108, "fac_machine_show_formula");
                AddAction(17, 109, "common_back");
                AddAction(6, 110, "fac_inventory_area_switch");
            }
            Step(2)["finishCondition"] = Handle(105);
            Step(depot)["finishCondition"] = Handle(105);
            Step(approach[2])["uiHighlightInfos"] = new JArray(new JObject
            {
                ["path"] = "FormulaPanel/Main/Content/ScrollList/Container/ModeGroupCell1/ModeCellsNode/grinder_originium_powder_1/FormulaCell",
            });
            var asset = new JObject
            {
                ["$animestudio"] = new JObject { ["pathId"] = controller ? 2864489573653721090L : 6938542573701261615L,
                    ["classId"] = 114, ["name"] = name, ["managedReferencesRegistryFullyDecoded"] = true },
                ["groupInfo"] = new JObject { ["clientEndActionId"] = end },
                ["stepInfos"] = new JObject { ["_keyData"] = new JArray(ids) },
                ["branchInfos"] = new JObject { ["_keyData"] = new JArray(1, 8),
                    ["_valueData"] = new JArray(Branch(1, 2, 6, 103), Branch(8, depot, empty, 104)) },
                ["dataMap"] = new JObject { ["actionList"] = new JArray(Handle(106), Handle(107)) },
            };
            Expect(PathMatches(), $"{name} retains the backpack, depot and ungated no-ore routes");
            Step(empty)["finishCondition"] = Handle(105);
            Expect(!PathMatches(), $"{name} must not require an ore deposit on the no-ore route");
            Step(empty)["finishCondition"] = Handle(-2);
            Step(depot)["finishCondition"] = Handle(-2);
            Expect(!PathMatches(), $"{name} must wait for an ore deposit on the depot route");

            bool PathMatches() => EndfieldServerAssets.HasOpenGrinderGuidePath(asset, name, steps, refs, approach[0], startup);
            JToken Step(int id) => steps.Single(row => (int?)row["id"] == id);
            void AddAction(int step, int rid, string action)
            {
                Step(step)["finishCondition"] = Handle(rid);
                refs.Add(Condition(rid, "OnPlayerActionTriggerOnly", conditions, ("_actionId", action)));
            }
        }

        static JObject Handle(int rid) => new() { ["rid"] = rid };
        static JObject Branch(int id, int yes, int no, int rid) => new()
        {
            ["id"] = id, ["nextStepIfTrueId"] = yes, ["nextStepIfFalseId"] = no, ["branchCondition"] = Handle(rid),
        };
        static JObject Scroll(int rid, int id, int next, string path)
        {
            var row = Condition(rid, "ToggleScrollRect", "Beyond.Gameplay.Actions", ("_scrollRectPath", path), ("_scrollEnabled", 1));
            row["data"]!["_ID"] = id;
            row["data"]!["_nextID"] = next;
            return row;
        }
        static JObject Condition(int rid, string type, string ns, params (string Field, JToken Value)[] fields) =>
            Rule(rid, type, ns, fields.Select(field => (field.Field, (JToken)new JObject { ["paramSource"] = 0, ["constValue"] = field.Value })).ToArray());
        static JObject Rule(int rid, string type, string ns, params (string Field, JToken Value)[] fields)
        {
            var data = new JObject { ["exactTypeTreeDecoded"] = true, ["useCurrentScope"] = 0, ["scopeMask"] = 1, ["useGraphScope"] = 1 };
            foreach (var (field, value) in fields) data[field] = value;
            return new JObject { ["rid"] = rid, ["type"] = new JObject { ["class"] = type, ["ns"] = ns, ["asm"] = "Gameplay.Beyond" }, ["data"] = data };
        }
    }

    private static void TestRefiningGuide(string root)
    {
        const string groupId = "guide_group_open_furnance";
        const string gameplay = "Beyond.Gameplay";
        const string conditions = gameplay + ".Conditions";
        var missions = Path.Combine(root, "refining-guide-missions");
        var guides = Path.Combine(root, "refining-guide-assets");
        Write(Path.Combine(missions, "e1m3.json"), """
            {"missionId":"e1m3","levelId":"map01_lv001","questDic":{"e1m3_q#7":{},"e1m3_q#8":{
              "objectiveConditionNum":1,"rewardId":"","prevQuestIdList":["e1m3_q#7"],"objectiveList":[{"condition":{
                "$type":"Beyond.Gameplay.CheckGuideGroupComplete, Gameplay.Beyond","uniqueId":"test-refining-guide",
                "scopeMask":1,"useGraphScope":true,"useCurrentScope":false,
                "_guideGroupId":{"constValue":"guide_group_open_furnance"},"_completeType":{"constValue":0}}}]}}}
            """);
        var pc = Guide(groupId, 6983125943294637805L);
        var controller = Guide(groupId + "_ct", -6259381569584525659L);
        var controllerFile = Path.Combine(guides, groupId + "_ct.json");
        Write(Path.Combine(guides, groupId + ".json"), pc.ToString());
        Expect(Throws(() => EndfieldServerAssets.QuestGuideRoutes(missions, guides)), "the Refining Unit guide needs both device variants");
        Write(controllerFile, controller.ToString());
        var route = EndfieldServerAssets.QuestGuideRoutes(missions, guides)["routes"]![groupId]!;
        Expect((bool?)route["keyStep"] == true && (string?)route["predecessor"] == "e1m3_q#7" &&
            (string?)route["conditionId"] == "test-refining-guide" && route["requiredSystems"] is JArray { Count: 0 },
            "the Refining Unit guide uses the authored key ACK without unrelated UI unlock requirements");
        controller["branchInfos"]!["_valueData"]![1]!["nextStepIfTrueId"] = 12;
        Write(controllerFile, controller.ToString());
        Expect(Throws(() => EndfieldServerAssets.QuestGuideRoutes(missions, guides)), "a branch that bypasses its key step fails preflight");
        controller["branchInfos"]!["_valueData"]![1]!["nextStepIfTrueId"] = 10;
        Write(controllerFile, controller.ToString());
        TestCharacterLevelGuide(missions, guides);

        static JObject Guide(string name, long pathId)
        {
            var edges = new[] { (3, 6), (6, 7), (8, 9), (10, 12), (12, 13), (13, 14), (14, 15), (15, -1), (16, 17),
                (17, 18), (18, 20), (20, 21), (21, 22), (22, 23), (23, -1), (24, 25), (25, 27), (27, -1) };
            return new JObject
            {
                ["m_Name"] = name, ["guideScope"] = 1,
                ["$animestudio"] = new JObject
                {
                    ["classId"] = 114, ["name"] = name, ["pathId"] = pathId, ["managedReferencesRegistryFullyDecoded"] = true,
                },
                ["groupInfo"] = new JObject
                {
                    ["id"] = groupId, ["startStepNodeId"] = 3, ["clientOnly"] = 0, ["type"] = 1, ["autoAcceptWhenComplete"] = 0,
                    ["startCondition"] = Ref(1), ["closeCondition"] = Ref(-2), ["autoCloseCondition"] = Ref(-2),
                },
                ["stepInfos"] = new JObject
                {
                    ["_keyData"] = new JArray(edges.Select(edge => edge.Item1)),
                    ["_valueData"] = new JArray(edges.Select(edge => new JObject
                    {
                        ["id"] = edge.Item1, ["nextStepId"] = edge.Item2, ["isKeyStep"] = edge.Item1 is 10 or 18 or 25 ? 1 : 0,
                        ["finishCondition"] = Ref(edge.Item1 is 10 or 18 ? 4 : -2),
                    })),
                },
                ["branchInfos"] = new JObject
                {
                    ["_keyData"] = new JArray(7, 9),
                    ["_valueData"] = new JArray(Branch(7, 8, 24, 2), Branch(9, 10, 16, 3)),
                },
                ["references"] = new JObject
                {
                    ["RefIds"] = new JArray(
                        Rule(1, "OnBuildingPanelOpen", conditions, new JObject { ["_buildingId"] = Const("furnance_1"), ["_needWaitAnimation"] = Const(0) }),
                        Rule(2, "PlayerHasItem", gameplay, new JObject { ["_itemId"] = Const("item_originium_ore"), ["_comparer"] = Const(3), ["_progressToCompare"] = Const(1) }),
                        Rule(3, "PlayerHasItemInItemBag", gameplay, new JObject { ["_itemId"] = Const("item_originium_ore"), ["_compareOperator"] = Const(3), ["_targetItemCount"] = Const(1) }),
                        Rule(4, "CombineCondition", gameplay, new JObject { ["conditionEvalString"] = "{0}or{1}", ["subConditions"] = new JArray(Ref(5), Ref(6)) }),
                        Cache(5, "item_originium_ore", 1), Cache(6, "item_crystal_shell", 0)),
                },
            };
        }

        static JObject Ref(int id) => new() { ["rid"] = id };
        static JObject Const(JToken value) => new() { ["paramSource"] = 0, ["constValue"] = value };
        static JObject Branch(int id, int yes, int no, int condition) => new()
        {
            ["id"] = id, ["nextStepIfTrueId"] = yes, ["nextStepIfFalseId"] = no, ["branchCondition"] = Ref(condition),
        };
        static JObject Cache(int id, string item, int input) => Rule(id, "OnFacCurMachineCacheAddItem", conditions, new JObject
        {
            ["_itemId"] = Const(item), ["_num"] = Const(5), ["_isIn"] = Const(input),
        });
        static JObject Rule(int id, string type, string ns, JObject data)
        {
            data["exactTypeTreeDecoded"] = true;
            data["useCurrentScope"] = 0;
            data["scopeMask"] = 1;
            data["useGraphScope"] = 1;
            return new JObject { ["rid"] = id, ["type"] = new JObject { ["class"] = type, ["ns"] = ns, ["asm"] = "Gameplay.Beyond" }, ["data"] = data };
        }
    }

    private static void TestMiningGuide()
    {
        const string name = "guide_group_open_miner_ct";
        var asset = JObject.Parse("""
            {"$animestudio":{"pathId":-2567444904837006748,"name":"guide_group_open_miner_ct","classId":114,"managedReferencesRegistryFullyDecoded":true},
             "branchInfos":{"_keyData":[],"_valueData":[]},"stepInfos":{"_keyData":[5,6,7,8]}}
            """);
        var steps = new JArray(Step(5, 6, "FacMinerPanel/Right/Content"), Step(6, 7, "FacMinerPanel/Right/Content/OutCacheRepository"),
            Step(7, 8, "FacMinerPanel/Right/BottomNodes/FunctionBtn/GainBtn"), Step(8, -1, null));
        Expect(EndfieldServerAssets.HasMiningGuidePath(asset, name, steps, 5), "the Mining Rig guide passes through the output cache, Gain key, and tutorial video");
        steps[1]!["nextStepId"] = 8;
        Expect(!EndfieldServerAssets.HasMiningGuidePath(asset, name, steps, 5), "the mining guide cannot bypass the authored Gain button");

        static JObject Step(int id, int next, string? path)
        {
            var step = new JObject
            {
                ["id"] = id, ["nextStepId"] = next, ["type"] = id == 8 ? 2 : 1, ["isKeyStep"] = id == 7 ? 1 : 0,
                ["startCondition"] = new JObject { ["rid"] = -2 }, ["finishCondition"] = new JObject { ["rid"] = -2 },
                ["startActionId"] = -1, ["endActionId"] = -1, ["waitPanelOpenName"] = id == 5 ? "FacMiner" : "",
            };
            if (path != null)
                step["uiHighlightInfos"] = new JArray(new JObject { ["path"] = path });
            else
                step["mediaInfos"] = new JArray(new JObject { ["type"] = 1, ["videoPath"] = "sketch_guide_video_open_miner_1" });
            return step;
        }
    }

    private static void TestCharacterLevelGuide(string missions, string guides)
    {
        const string groupId = "guide_group_char_levelup";
        var missionPath = Path.Combine(missions, "e1m3.json");
        var mission = JObject.Parse(File.ReadAllText(missionPath));
        mission["scope"] = 0;
        mission["mainPathQuests"] = new JArray("e1m3_q#58", "e1m3_q#73", "e1m3_q#74");
        mission["questDic"]!["e1m3_q#58"] = new JObject();
        mission["questDic"]!["e1m3_q#73"] = JObject.Parse("""
            {"overrideLevelId":false,"objectiveConditionNum":1,"rewardId":"","prevQuestIdList":["e1m3_q#58"],"objectiveList":[{"condition":{
              "$type":"Beyond.Gameplay.CheckGuideGroupComplete, Gameplay.Beyond","uniqueId":"70761d95",
              "scopeMask":1,"useGraphScope":true,"useCurrentScope":false,
              "_guideGroupId":{"constValue":"guide_group_char_levelup"},"_completeType":{"constValue":0}}}]}
            """);
        Write(missionPath, mission.ToString());
        var files = new[] { "", "_ct", "_mb" }.Select(suffix => Path.Combine(guides, groupId + suffix + ".json")).ToArray();
        var assets = new[] { Guide(groupId), Guide(groupId + "_ct"), Guide(groupId + "_mb") };
        Write(files[0], assets[0].ToString());
        Write(files[1], assets[1].ToString());
        Expect(Throws(() => Export()), "the character-level guide needs base, controller and mobile assets");
        Write(files[2], assets[2].ToString());
        Expect(JToken.DeepEquals(JObject.Parse(Export().ToString()), JObject.Parse("""
            {"missionId":"e1m3","questId":"e1m3_q#73","conditionId":"70761d95","levelId":"map01_lv001","predecessor":"e1m3_q#58",
             "requiredSystems":[],"keyStep":false,"closeCharacter":null,"closeMissionId":"e1m3"}
            """)), "the character-level guide exports the visit prerequisite and route-only completion without a level or unlock threshold");
        var mobile = assets[2];
        mobile["groupInfo"]!["autoCloseCondition"]!["rid"] = 2;
        Write(files[2], mobile.ToString());
        Expect(Throws(() => Export()), "the character-level guide has no automatic close rule");
        mobile["groupInfo"]!["autoCloseCondition"]!["rid"] = -2;
        mobile["references"]!["RefIds"]![1]!["data"]!["_targetMissionState"]!["constValue"] = 2;
        Write(files[2], mobile.ToString());
        Expect(Throws(() => Export()), "the close condition requires the Valley mission to be completed");
        mobile["references"]!["RefIds"]![1]!["data"]!["_targetMissionState"]!["constValue"] = 3;
        Write(files[2], mobile.ToString());
        var controller = assets[1];
        controller["branchInfos"]!["_valueData"]![0]!["nextStepIfFalseId"] = 13;
        Write(files[1], controller.ToString());
        Expect(Throws(() => Export()), "the controller branch must reach its separate breakthrough path");
        controller["branchInfos"]!["_valueData"]![0]!["nextStepIfFalseId"] = 17;
        controller["stepInfos"]!["_valueData"]!.Single(step => (int?)step["id"] == 16)["finishCondition"]!["rid"] = 2;
        Write(files[1], controller.ToString());
        Expect(Throws(() => Export()), "an additional finish guard invalidates the character-level guide route");

        JToken Export() => EndfieldServerAssets.QuestGuideRoutes(missions, guides)["routes"]![groupId]!;

        static JObject Guide(string name)
        {
            var controller = name.EndsWith("_ct", StringComparison.Ordinal);
            int[][] paths = controller ? [[3, 4, 5, 9, 10, 11, 12], [13, 14, 15, 16, -1], [17, 18, 19, -1]] :
                [[3, 4, 5, 6, 7, 8], [9, 10, 11, 12, -1], [13, 14, 15, -1]];
            var edges = paths.SelectMany(path => path.Zip(path.Skip(1))).ToArray();
            var close = Rule(2, "CheckMissionState");
            close["data"]!["_missionId"] = Param("e1m3");
            close["data"]!["_comparer"] = Param(0);
            close["data"]!["_targetMissionState"] = Param(3);
            var open = Rule(4, "OnPlayerActionTriggerOnly", "Beyond.Gameplay.Conditions");
            open["data"]!["_actionId"] = Param("common_open_quick_menu_start");
            var hover = Rule(5, "OnQuickMenuSystemHover", "Beyond.Gameplay.Conditions");
            hover["data"]!["_systemId"] = Param("character");
            var click = Rule(6, "OnPlayerActionTriggerOnly", "Beyond.Gameplay.Conditions");
            click["data"]!["_actionId"] = Param("navigation_target_click");
            return new JObject
            {
                ["m_Name"] = name, ["guideScope"] = 1,
                ["$animestudio"] = new JObject { ["name"] = name, ["classId"] = 114, ["managedReferencesRegistryFullyDecoded"] = true },
                ["groupInfo"] = new JObject
                {
                    ["id"] = groupId, ["clientOnly"] = 0, ["type"] = 1, ["startStepNodeId"] = 3,
                    ["autoAcceptWhenComplete"] = 0, ["clientEndActionId"] = -1, ["startCondition"] = Handle(1),
                    ["closeCondition"] = Handle(2), ["autoCloseCondition"] = Handle(-2),
                },
                ["stepInfos"] = new JObject
                {
                    ["_keyData"] = new JArray(edges.Select(edge => edge.First)),
                    ["_valueData"] = new JArray(edges.Select(edge => new JObject
                    {
                        ["id"] = edge.First, ["nextStepId"] = edge.Second, ["isKeyStep"] = 0,
                        ["waitPanelOpenName"] = edge.First == paths[0][^2] ? "CharUpgrade" : "",
                        ["finishCondition"] = Handle(controller ? edge.First switch { 4 => 4, 5 => 5, 10 => 6, _ => -2 } : -2),
                    })),
                },
                ["branchInfos"] = new JObject
                {
                    ["_keyData"] = new JArray(paths[0][^1]),
                    ["_valueData"] = new JArray(new JObject
                    {
                        ["id"] = paths[0][^1], ["nextStepIfTrueId"] = paths[1][0], ["nextStepIfFalseId"] = paths[2][0],
                        ["branchCondition"] = Handle(3),
                    }),
                },
                ["references"] = new JObject
                {
                    ["RefIds"] = new JArray(Rule(1, "InMainHud"), close, Rule(3, "CheckInCharInfoUpgradePanel"), open, hover, click),
                },
            };
        }

        static JObject Handle(int id) => new() { ["rid"] = id };
        static JObject Param(JToken value) => new() { ["paramSource"] = 0, ["constValue"] = value };
        static JObject Rule(int id, string type, string ns = "Beyond.Gameplay") => new()
        {
            ["rid"] = id, ["type"] = new JObject { ["class"] = type, ["ns"] = ns, ["asm"] = "Gameplay.Beyond" },
            ["data"] = new JObject { ["exactTypeTreeDecoded"] = true, ["useCurrentScope"] = 0, ["scopeMask"] = 1, ["useGraphScope"] = 1 },
        };
    }

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static bool Throws(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException)
        {
            return true;
        }
    }

    private static void Expect(bool condition, string what)
    {
        if (!condition)
            throw new InvalidDataException("export-server-assets: expected " + what);
    }
}

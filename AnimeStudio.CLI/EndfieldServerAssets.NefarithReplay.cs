#nullable enable

using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject NefarithReplay(string tables, string json)
        {
            const string id = "dung02_bossrush02_01";
            const string nextRank = "dung02_bossrush02_02";
            const string series = "dung02_group_bossrush02";
            const string origin = "indie_dg005";
            const string arena = "dung02_bdg002";
            const string portalMission = "e6m1";
            const string rankMission = "e9m4";
            const string quest = "e9m4_q#1";
            const string rankCondition = id + "_cond_1";
            const string nextCondition = nextRank + "_cond_1";
            const string firstReward = "reward_dung02_bossrush02_01_firstpass";
            const string humanTemplate = "eny_0078_nefarp1";
            const string dragonTemplate = "eny_0079_nefarp2";
            const string startEvent = "#3a69ba65";
            const string entranceEvent = "#a1b7ea20";
            const string guideOne = "#2ddc8318";
            const string guideTwo = "#47f8d0e5";
            const string filmFinished = "#a3fb6020";
            const ulong portalId = 25600200002;
            const ulong parent = 41100000000;
            const ulong shared = 41100000004;
            const ulong bound = 41100000005;
            const ulong humanId = 41100000011;
            const ulong dragonId = 41100000012;
            const string clearTask = "3b8c7cd1";
            const string clearCondition = "4ebcd56b";

            var stage = Read(Path.Combine(tables, "DungeonTable.json"))[id];
            if (stage == null || stage.Type == JTokenType.Null) return new JObject { ["route"] = null };
            var seriesRanks = Read(Path.Combine(tables, "DungeonSeriesTable.json"))[series]?["includeDungeonIds"];
            var mechanics = Read(Path.Combine(tables, "GameMechanicTable.json"));
            var conditions = Read(Path.Combine(tables, "GameMechanicConditionTable.json"));
            var unlock = conditions[rankCondition];
            var next = conditions[nextCondition];
            var reward = Read(Path.Combine(tables, "RewardTable.json"))[firstReward];
            var instance = Read(Path.Combine(json, "GameplayConfig", "SubGameInstanceDataTable.json"))["dataTable"]?[id];
            if ((string?)stage["dungeonCategory"] != "dungeon_bossrush" || (string?)stage["dungeonSeriesId"] != series ||
                (string?)stage["levelId"] != origin || (string?)stage["sceneId"] != arena ||
                (string?)Only(stage["enemyIds"]) != humanTemplate || (int?)Only(stage["enemyLevels"]) != 70 ||
                (int?)stage["costStamina"] != 0 || (int?)stage["hunterModeCostStamina"] != 0 ||
                !string.IsNullOrEmpty((string?)stage["rewardId"]) || !string.IsNullOrEmpty((string?)stage["hunterModeRewardId"]) ||
                (string?)stage["firstPassRewardId"] != firstReward || (string?)mechanics[id]?["firstPassRewardId"] != firstReward ||
                reward?["itemBundles"] is not JArray { Count: 6 } || reward["probItemBundles"] is not JArray { Count: 0 } ||
                seriesRanks is not JArray { Count: 3 } || (string?)seriesRanks[0] != id || (string?)seriesRanks[1] != nextRank ||
                (string?)Only(mechanics[id]?["conditionIds"]) != rankCondition ||
                (string?)Only(mechanics[nextRank]?["conditionIds"]) != nextCondition ||
                (int?)unlock?["conditionType"] != 18 || (int?)unlock?["compareOperator"] != 3 ||
                (int?)unlock?["progressToCompare"] != 1 || (string?)Only(unlock?["parameter"]?.First?["valueStringList"]) != quest ||
                (int?)next?["conditionType"] != 5031 || (int?)next?["compareOperator"] != 3 ||
                (int?)next?["progressToCompare"] != 1 || (string?)Only(Only(next?["parameter"])?["valueStringList"]) != id ||
                (ulong?)instance?["subDataParentId"] != parent || (ulong?)instance?["bindScriptId"] != bound ||
                (string?)Only(instance?["mainTasks"])?["taskId"] != clearTask ||
                (bool?)instance?["hasTimeLimit"] != false || (bool?)instance?["allowReadProgressOnReenter"] != false)
                throw new InvalidDataException("Nefarith rank I changed its dungeon, prerequisite, task or first reward.");

            var story = Data(Path.Combine(json, "MissionRuntimeAsset", rankMission + ".json"));
            if ((string?)story["missionId"] != rankMission ||
                story["mainPathQuests"] is not JArray path || !path.Values<string>().Contains(quest, StringComparer.Ordinal))
                throw new InvalidDataException("Nefarith rank I changed its mandatory story quest.");

            var portalRegion = Data(Path.Combine(json, "LevelData", origin, origin + "_lv_data_sub_bossrush_entry.json"));
            var portal = ResourceActor(portalRegion, portalId, "int_system_dungeon_entry", 0);
            var portalTemplate = Data(Path.Combine(json, "Interactive", "InteractiveData", "data_int_system_dungeon_entry.json"));
            var portalLock = portal["progressLockCondition"];
            var properties = (portal["componentProperties"] as JArray)?.SingleOrDefault(pair => (int?)pair[0] == 243)?[1];
            if ((int?)portalRegion["levelIdNum"] != 256 ||
                (string?)ResourceAtom(properties, "system_inst_key")["valueString"] != series ||
                (string?)portalLock?["$type"] != "Beyond_Gameplay_CombinedConditionRuntime" ||
                (int?)portalLock?["conditionOperator"] != 1 || (bool?)portalLock?["reverse"] != false ||
                portalLock["subConditions"] is not JArray { Count: 2 } portalConditions ||
                portalConditions.Any(row => (string?)row["$type"] != "Beyond_Gameplay_SimpleConditionCheckMissionState" ||
                    (string?)row["missionId"] != portalMission || (int?)row["compareOperator"] != 0) ||
                !portalConditions.Select(row => (int?)row["compareTarget"]).OrderBy(x => x).SequenceEqual(new int?[] { 2, 3 }))
                throw new InvalidDataException("Nefarith changed the replay portal's story visibility.");

            var level = Data(Path.Combine(json, "LevelConfig", arena + ".json"));
            var map = Data(Path.Combine(json, "MapConfig", arena + ".json"));
            var region = Data(Path.Combine(json, "LevelData", arena, arena + "_lv_data.json"));
            var sharedGraph = Data(Path.Combine(json, "LevelScriptData", arena, shared + ".json"));
            var boundGraph = Data(Path.Combine(json, "LevelScriptData", arena, bound + ".json"));
            var brief = (region["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(row => (ulong?)row[0] == shared)?[1];
            var sharedProps = (JArray?)brief?["propertyIdToKeyMap"];
            bool Property(int id_, string name) => sharedProps?.Any(row => (int?)row[0] == id_ && (string?)row[1] == name) == true;
            var objective = Pairs(boundGraph["taskMap"], arena).SingleOrDefault(row => row.Key == clearTask).Value;
            var condition = Pairs(objective?["conditionDict"], arena).SingleOrDefault(row => row.Key == clearCondition).Value?["condition"];
            if ((int?)level["m_idNum"] != 411 || (int?)region["levelIdNum"] != 411 ||
                (ulong?)sharedGraph["scriptId"] != shared || (ulong?)boundGraph["scriptId"] != bound ||
                !Property(5, "step1finish") || !Property(7, "guide1") || !Property(8, "guide2") ||
                (int?)map["sceneStates"]?["Nefarp_human_green"] != 0 || (int?)map["sceneStates"]?["Nefarp_dragon_red"] != 1 ||
                (string?)condition?["$type"] != "Beyond_Gameplay_CheckMonsterKilled" || (bool?)condition?["needKillAll"] != true ||
                condition?["_enemyIds"]?["constValue"] is not JArray { Count: 2 } targets ||
                targets.Any(row => (bool?)row["useSlotId"] != false) ||
                !targets.Select(row => (ulong?)row["logicId"]).SequenceEqual(new ulong?[] { humanId, dragonId }))
                throw new InvalidDataException("Nefarith changed the two authored phases or terminal actor ownership.");

            ValidateNefarithGraph(sharedGraph, boundGraph, id, "BOSSRUSH_lv60", entranceEvent, startEvent, guideOne, guideTwo, filmFinished);
            var lowerEntry = NefarithVolume(sharedGraph, 80004);
            var exit = ResourceActor(region, 41100000002, "int_dungeon_exit_bossrush", 1);
            ValidateNefarithLowerFloor(json, level, lowerEntry, exit);
            return new JObject
            {
                ["route"] = new JObject
                {
                    ["id"] = id, ["series"] = series, ["origin"] = 256, ["arena"] = 411, ["arenaKey"] = arena,
                    ["portal"] = portalId, ["portalMission"] = portalMission, ["portalCenter"] = new JArray(CommVector(portal["position"])),
                    ["portalRadius"] = InteractionSphere(portal, portalTemplate),
                    ["rankMission"] = rankMission, ["rankQuest"] = quest, ["rankCondition"] = rankCondition,
                    ["spawn"] = new JArray(CommVector(level["m_playerInitPos"])), ["rotation"] = new JArray(CommVector(level["m_playerInitRot"])),
                    ["sharedScript"] = shared, ["rankScript"] = bound,
                    ["entryVolume"] = NefarithVolume(sharedGraph, 80001), ["lowerEntryVolume"] = lowerEntry, ["exit"] = 41100000002,
                    ["entranceEvent"] = entranceEvent, ["startEvent"] = startEvent, ["guideOne"] = guideOne, ["guideTwo"] = guideTwo,
                    ["filmFinished"] = filmFinished, ["stepOneProperty"] = 5, ["guideOneProperty"] = 7, ["guideTwoProperty"] = 8,
                    ["human"] = NefarithActor(region, humanId, humanTemplate, 70), ["dragon"] = NefarithActor(region, dragonId, dragonTemplate, 70),
                    ["clearTask"] = clearTask, ["clearCondition"] = clearCondition, ["firstReward"] = firstReward,
                    ["nextRank"] = nextRank, ["nextCondition"] = nextCondition,
                    ["rankTwo"] = NefarithLaterRank(tables, json, origin, arena, series, sharedGraph, region, guideOne, guideTwo, filmFinished, false),
                    ["rankThree"] = NefarithLaterRank(tables, json, origin, arena, series, sharedGraph, region, guideOne, guideTwo, filmFinished, true),
                },
            };
        }

        private static JObject NefarithLaterRank(string tables, string json, string origin, string arena, string series,
            JToken sharedGraph, JToken region, string guideOne, string guideTwo, string filmFinished, bool finalRank)
        {
            const string nextRank = "dung02_bossrush02_03";
            const string nextCondition = nextRank + "_cond_1";
            const string humanTemplate = "eny_0078_nefarp1";
            const string dragonTemplate = "eny_0079_nefarp2";
            const string startEvent = "#3a69ba65";
            const string clearCondition = "4ebcd56b";
            var id = finalRank ? nextRank : "dung02_bossrush02_02";
            var firstReward = "reward_" + id + "_firstpass";
            var hunterReward = finalRank ? "reward_" + id : "";
            var entranceEvent = finalRank ? "#56a47ca4" : "#c2c032af";
            var startTrigger = finalRank ? "BOSSRUSH_lv90" : "BOSSRUSH_lv80";
            var level = finalRank ? 90 : 80;
            ulong rankScript = finalRank ? 41100000007UL : 41100000006UL;
            ulong human = finalRank ? 41100000009UL : 41100000007UL;
            ulong dragon = finalRank ? 41100000010UL : 41100000008UL;
            var clearTask = finalRank ? "45bda136" : "dfb08def";

            var stage = Read(Path.Combine(tables, "DungeonTable.json"))[id];
            var mechanics = Read(Path.Combine(tables, "GameMechanicTable.json"));
            var conditions = Read(Path.Combine(tables, "GameMechanicConditionTable.json"));
            var reward = Read(Path.Combine(tables, "RewardTable.json"))[firstReward];
            var next = conditions[nextCondition];
            var instance = Read(Path.Combine(json, "GameplayConfig", "SubGameInstanceDataTable.json"))["dataTable"]?[id];
            if ((string?)stage?["dungeonCategory"] != "dungeon_bossrush" || (string?)stage?["dungeonSeriesId"] != series ||
                (string?)stage?["levelId"] != origin || (string?)stage?["sceneId"] != arena ||
                (string?)Only(stage?["enemyIds"]) != humanTemplate || (int?)Only(stage?["enemyLevels"]) != level ||
                (int?)stage?["costStamina"] != 0 || (int?)stage?["hunterModeCostStamina"] != (finalRank ? 120 : 0) ||
                !string.IsNullOrEmpty((string?)stage?["rewardId"]) ||
                (string?)stage?["hunterModeRewardId"] != hunterReward || (string?)mechanics[id]?["hunterModeRewardId"] != hunterReward ||
                (string?)stage?["firstPassRewardId"] != firstReward || (string?)mechanics[id]?["firstPassRewardId"] != firstReward ||
                reward?["itemBundles"] is not JArray bundle || bundle.Count != (finalRank ? 3 : 6) ||
                reward["probItemBundles"] is not JArray { Count: 0 } ||
                (ulong?)instance?["subDataParentId"] != 41100000000 || (ulong?)instance?["bindScriptId"] != rankScript ||
                (string?)Only(instance?["mainTasks"])?["taskId"] != clearTask || (bool?)instance?["hasTimer"] != true ||
                (bool?)instance?["hasTimeLimit"] != false || (bool?)instance?["allowReadProgressOnReenter"] != false)
                throw new InvalidDataException($"Nefarith {id} changed its dungeon, timer or first reward.");
            if (!finalRank && ((string?)Only(mechanics[nextRank]?["conditionIds"]) != nextCondition ||
                (int?)next?["conditionType"] != 5031 || (int?)next?["compareOperator"] != 3 ||
                (int?)next?["progressToCompare"] != 1 || (string?)Only(Only(next?["parameter"])?["valueStringList"]) != id))
                throw new InvalidDataException("Nefarith rank III changed its prior clear prerequisite.");
            if (finalRank && !bundle.Select(row => ((string?)row["id"], (int?)row["count"])).SequenceEqual(new (string?, int?)[]
                { ("item_adventureexp", 200), ("item_diamond", 50), ("item_char_skill_specialize_5", 3) }))
                throw new InvalidDataException("Nefarith rank III changed its ordinary first-clear bundle.");

            var bound = Data(Path.Combine(json, "LevelScriptData", arena, rankScript + ".json"));
            var objective = Pairs(bound["taskMap"], arena).SingleOrDefault(row => row.Key == clearTask).Value;
            var condition = Pairs(objective?["conditionDict"], arena).SingleOrDefault(row => row.Key == clearCondition).Value?["condition"];
            if ((ulong?)bound["scriptId"] != rankScript ||
                (string?)condition?["$type"] != "Beyond_Gameplay_CheckMonsterKilled" || (bool?)condition?["needKillAll"] != true ||
                condition?["_enemyIds"]?["constValue"] is not JArray { Count: 2 } targets ||
                targets.Any(row => (bool?)row["useSlotId"] != false) ||
                !targets.Select(row => (ulong?)row["logicId"]).SequenceEqual(new ulong?[] { human, dragon }))
                throw new InvalidDataException($"Nefarith {id} changed the two terminal actors.");

            ValidateNefarithGraph(sharedGraph, bound, id, startTrigger, entranceEvent, startEvent, guideOne, guideTwo, filmFinished);
            var entry = new JObject
            {
                ["id"] = id, ["rankScript"] = rankScript, ["entranceEvent"] = entranceEvent, ["startEvent"] = startEvent,
                ["human"] = NefarithActor(region, human, humanTemplate, level),
                ["dragon"] = NefarithActor(region, dragon, dragonTemplate, level),
                ["clearTask"] = clearTask, ["clearCondition"] = clearCondition, ["firstReward"] = firstReward,
            };
            if (!finalRank)
            {
                entry["nextRank"] = nextRank;
                entry["nextCondition"] = nextCondition;
            }
            return entry;
        }

        private static JObject NefarithActor(JToken region, ulong id, string template, int level)
        {
            var row = (region["enemies"] as JArray)?.SingleOrDefault(actor => (ulong?)actor["levelLogicId"] == id);
            if ((string?)row?["entityDataIdKey"] != template || (int?)row?["entityType"] != 16 ||
                (int?)row?["createState"] != 1 || (ulong?)row?["belongLevelScriptId"] != 0 || (int?)row?["level"] != level)
                throw new InvalidDataException($"Nefarith changed the disabled world actor {id}.");
            return new JObject { ["id"] = id, ["template"] = template, ["level"] = level };
        }

        private static JObject NefarithVolume(JToken graph, int slot)
        {
            var volume = (graph["triggerVolumes"] as JArray)?.SingleOrDefault(row => (int?)row[0] == slot)?[1];
            var shape = Only(volume?["shapeList"]);
            if ((int?)volume?["slotId"] != slot || (int?)volume?["triggerCountLimit"] != 1 ||
                (bool?)volume?["waitSrvRes"] != false || (int?)volume?["exitShapeStartIndex"] != -1 ||
                (int?)shape?["shapeType"] != 2 || (float?)shape?["radius"] is not > 0)
                throw new InvalidDataException($"Nefarith changed the entry volume {slot}.");
            return new JObject { ["slot"] = slot, ["center"] = new JArray(CommVector(shape!["position"])), ["radius"] = (float)shape["radius"]! };
        }

        private static void ValidateNefarithLowerFloor(string json, JToken level, JObject lowerEntry, JToken exit)
        {
            // The retail server's exact arrival transform is not present. The offline
            // preview uses the authored lower entrance center on the same navigation
            // surface as the story entrance and the bossrush exit.
            const string storyMap = "dung02_dg003";
            var storyLevel = Data(Path.Combine(json, "LevelConfig", storyMap + ".json"));
            var story = Data(Path.Combine(json, "LevelScriptData", storyMap, "29800030001.json"));
            var storyEntry = (story["triggerVolumes"] as JArray)?.SingleOrDefault(row => (int?)row[0] == 80001)?[1];
            var storyCenter = new JArray(CommVector(((JArray?)storyEntry?["shapeList"])?.First?["position"]));
            var exitCenter = new JArray(CommVector(exit["position"]));
            var replayCenter = (JArray)lowerEntry["center"]!;
            // PC NavMeshBuildData.chunkSize defaults to 64. NavMeshChunkManager
            // encodes (floor(z / size) + 5000) << 15 | (floor(x / size) + 5000).
            static ulong Surface(JArray point) =>
                ((ulong)(MathF.Floor((float)point[2]! / 64) + 5000) << 15) |
                (ulong)(MathF.Floor((float)point[0]! / 64) + 5000);
            var surface = Surface(replayCenter);
            var nav = Data(Path.Combine(json, "NavMesh", "indie_dg006", "NavMeshStateContainer.json"));
            if (!JToken.DeepEquals(level["m_defaultState"]?["exportedSceneConfigPath"], storyLevel["m_defaultState"]?["exportedSceneConfigPath"]) ||
                MathF.Abs((float)replayCenter[1]! - (float)storyCenter[1]!) > 0.01f ||
                MathF.Abs((float)replayCenter[1]! - (float)exitCenter[1]!) > 0.01f ||
                Surface(storyCenter) != surface || Surface(exitCenter) != surface ||
                ((JArray?)nav["surfTileIDToSceneStateBucketsMask"])?.Any(row =>
                    (ulong?)row[0] == surface && ((int?)row[1]?["bucket0"] & 3) == 3) != true)
                throw new InvalidDataException("Nefarith lower entrance and exit no longer share the authored story floor and navigation surface.");
        }

        private static void ValidateNefarithGraph(JToken sharedGraph, JToken boundGraph, string rank, string startTrigger,
            string entrance, string start, string guideOne, string guideTwo, string filmFinished)
        {
            var shared = sharedGraph["actionMap"]?["dataMap"];
            var bound = boundGraph["actionMap"]?["dataMap"];
            var nodes = ((JArray?)shared?["actionList"] ?? new JArray())
                .GroupBy(row => (int)row["_ID"]!).ToDictionary(rows => rows.Key, rows => rows.First());
            var headers = (JArray?)shared?["headerList"] ?? new JArray();
            JToken? Node(int? key) => key is int id && nodes.TryGetValue(id, out var node) ? node : null;
            JToken? Next(JToken? row) => Node((int?)row?["_nextID"]);
            JToken? Header(string type, string key, string value) => headers.SingleOrDefault(row =>
                (string?)row["$type"] == "Beyond_Gameplay_Actions_" + type && (string?)row[key]?["constValue"] == value);
            static bool Callback(JToken? node, string name) =>
                (string?)node?["$type"] == "Beyond_Gameplay_Actions_CallServer" &&
                (string?)node?["_eventName"]?["constValue"] == name &&
                (bool?)node?["_waitForCallback"] == true && (bool?)node?["_withEventArgs"] == false;
            var entry = Header("ScriptEvent_OnLeaderEnterTriggerVolume", "_triggerSlotIdFilter", "80001");
            var lower = Header("ScriptEvent_OnLeaderEnterTriggerVolume", "_triggerSlotIdFilter", "80004");
            var rankBranch = Next(Next(Next(entry)));
            var cases = (JArray?)rankBranch?["_caseIDList"];
            var match = ((JArray?)rankBranch?["_caseValueList"])?.Values<string>().ToList().IndexOf(rank) ?? -1;
            var film = Next(Next(Next(Header("ScriptEvent_OnPropertyChanged", "_propertyKey", "step1finish"))));
            var red = Next(Next(film));
            var boundActions = (JArray?)bound?["actionList"] ?? new JArray();
            var open = (JArray?)bound?["headerList"];
            if (cases == null || match < 0 || match >= cases.Count || !Callback(Next(Node((int?)cases[match])), entrance) ||
                lower == null || !boundActions.Any(row => Callback(row, start)) ||
                open == null || !open.Any(row => (string?)row["_eventKey"]?["constValue"] == startTrigger) ||
                !nodes.Values.Any(row => (string?)row["_eventKey"]?["constValue"] == startTrigger &&
                    (ulong?)row["_receiver"]?["constValue"]?["scriptId"] == (ulong?)boundGraph["scriptId"]) ||
                !Callback(Next(Header("LevelEvent_OnGuideGroupComplete", "_guideIdFilter", "guide_group_nefar_jump_3")), guideOne) ||
                !Callback(Next(Header("LevelEvent_OnGuideGroupComplete", "_guideIdFilter", "guide_group_nefar_jump_4")), guideTwo) ||
                (string?)film?["_moviePath"]?["constValue"] != "cs_video_e9m3_2" ||
                (bool?)film?["_shouldWaitForFinish"]?["constValue"] != true ||
                (string?)red?["_targetSceneState"]?["constValue"] != "Nefarp_dragon_red" || !Callback(Next(red), filmFinished) ||
                !nodes.Values.Any(row => (string?)row["_targetSceneState"]?["constValue"] == "Nefarp_human_green"))
                throw new InvalidDataException("Nefarith changed its selected opening, guide or phase-two film chain.");
        }
    }
}

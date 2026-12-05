#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject TriaggelosReplay(string tables, string json)
        {
            const string id = "dung01_bossrush02_01";
            const string series = "dung01_group_bossrush02";
            const string origin = "map01_lv006";
            const string arena = "dung01_bdg002";
            const string mission = "e2m7";
            const string rankMission = "e2m8";
            const string quest = "e2m8_q#3";
            const string template = "eny_0045_agtrinit";
            const string condition = id + "_cond_1";
            const ulong portalId = 3500031333;
            const ulong scriptId = 20900000008;
            const ulong parentId = 20900000000;
            const ulong wallId = 20900000001;

            var stage = Read(Path.Combine(tables, "DungeonTable.json"))[id];
            if (stage == null || stage.Type == JTokenType.Null) return new JObject { ["route"] = null };
            var mechanics = Read(Path.Combine(tables, "GameMechanicTable.json"));
            var mechanic = mechanics[id];
            var conditions = Read(Path.Combine(tables, "GameMechanicConditionTable.json"));
            var requirement = conditions[condition];
            var instances = Read(Path.Combine(json, "GameplayConfig", "SubGameInstanceDataTable.json"))["dataTable"];
            var instance = instances?[id];
            if ((string?)stage["dungeonCategory"] != "dungeon_bossrush" || (string?)stage["dungeonSeriesId"] != series ||
                (string?)stage["levelId"] != origin || (string?)stage["sceneId"] != arena || (int?)stage["costStamina"] != 0 ||
                (string?)Only(stage["enemyIds"]) != template || (int?)Only(stage["enemyLevels"]) != 60 ||
                (string?)Only(mechanic?["conditionIds"]) != condition || (string?)requirement?["gameMechanicsId"] != id ||
                (int?)requirement?["conditionType"] != 18 || (int?)requirement?["progressToCompare"] != 1 ||
                (string?)Only(requirement?["parameter"]?.First?["valueStringList"]) != quest ||
                (ulong?)instance?["subDataParentId"] != parentId || (ulong?)instance?["bindScriptId"] != scriptId ||
                (bool?)instance?["hasTimeLimit"] != false || (bool?)instance?["hasTimer"] != true)
                throw new InvalidDataException("Triaggelos rank I changed its placement, quest admission or replay graph.");

            var ranks = Read(Path.Combine(tables, "DungeonSeriesTable.json"))[series]?["includeDungeonIds"];
            var nextRank = (string?)ranks?[1];
            var nextConditionId = (string?)Only(mechanics[nextRank ?? ""]?["conditionIds"]);
            var nextCondition = conditions[nextConditionId ?? ""];
            var reward = (string?)stage["firstPassRewardId"];
            var rewardRow = Read(Path.Combine(tables, "RewardTable.json"))[reward ?? ""];
            if (ranks is not JArray { Count: 3 } || (string?)ranks.First != id || nextRank != "dung01_bossrush02_02" ||
                (string?)nextCondition?["gameMechanicsId"] != nextRank || (int?)nextCondition?["conditionType"] != 5031 ||
                (int?)nextCondition?["compareOperator"] != 3 || (int?)nextCondition?["progressToCompare"] != 1 ||
                (string?)Only(Only(nextCondition?["parameter"])?["valueStringList"]) != id ||
                (int?)stage["hunterModeCostStamina"] != 0 || !string.IsNullOrEmpty((string?)stage["hunterModeRewardId"]) ||
                !string.IsNullOrEmpty((string?)stage["rewardId"]) || !string.IsNullOrEmpty((string?)stage["extraRewardId"]) ||
                !string.IsNullOrEmpty((string?)stage["customRewardId"]) ||
                reward != (string?)mechanic?["firstPassRewardId"] || rewardRow?["itemBundles"] is not JArray { Count: 6 } bundle ||
                bundle.Any(row => (string?)row["id"] is not { Length: > 0 } || (int?)row["count"] is not > 0) ||
                rewardRow["probItemBundles"] is not JArray { Count: 0 })
                throw new InvalidDataException("Triaggelos rank I changed its first-pass reward or rank-II prerequisite.");

            var rankStory = Data(Path.Combine(json, "MissionRuntimeAsset", rankMission + ".json"));
            if ((string?)rankStory["missionId"] != rankMission ||
                rankStory["mainPathQuests"] is not JArray path || !path.Values<string>().Contains(quest, StringComparer.Ordinal))
                throw new InvalidDataException("Triaggelos rank I requires a quest on the mandatory story path.");

            var portalRegion = Data(Path.Combine(json, "LevelData", origin, origin + "_lv_data_sub03.json"));
            var portal = ResourceActor(portalRegion, portalId, "int_system_dungeon_entry", 1);
            var portalLock = portal["progressLockCondition"];
            var portalProperties = (portal["componentProperties"] as JArray)?.SingleOrDefault(pair => (int?)pair[0] == 243)?[1];
            if ((int?)portalRegion["levelIdNum"] != 35 ||
                (string?)ResourceAtom(portalProperties, "system_inst_key")["valueString"] != series ||
                (string?)portalLock?["$type"] != "Beyond_Gameplay_SimpleConditionCheckMissionState" ||
                (string?)portalLock?["missionId"] != mission || (int?)portalLock?["compareOperator"] != 0 ||
                (int?)portalLock?["compareTarget"] != 3)
                throw new InvalidDataException("Triaggelos's replay portal changed its visibility gate.");
            var portalTemplate = Data(Path.Combine(json, "Interactive", "InteractiveData", "data_int_system_dungeon_entry.json"));

            var level = Data(Path.Combine(json, "LevelConfig", arena + ".json"));
            var region = Data(Path.Combine(json, "LevelData", arena, arena + "_lv_data.json"));
            var wall = (region["airWalls"] as JArray)?.SingleOrDefault(row => (ulong?)row["groupId"] == wallId);
            var boundary = Only(wall?["polyLineWalls"]);
            var points = boundary?["posList"] as JArray;
            if ((int?)level["m_idNum"] != 209 || (int?)region["levelIdNum"] != 209 ||
                (bool?)wall?["defaultOn"] != false || (bool?)boundary?["enableNavObstacle"] != true ||
                points == null || points.Count < 4 || !JToken.DeepEquals(points.First, points.Last) ||
                (float?)boundary?["heightRange"]?["x"] >= (float?)boundary?["heightRange"]?["y"])
                throw new InvalidDataException("Triaggelos's closed encounter air wall changed.");

            var scriptDir = Path.Combine(json, "LevelScriptData", arena);
            var script = Data(Path.Combine(scriptDir, scriptId + ".json"));
            var enemyPair = Only(script["enemies"]);
            var enemy = enemyPair?[1];
            var mainTask = (string?)Only(instance?["mainTasks"])?["taskId"];
            var task = Pairs(script["taskMap"], scriptDir).SingleOrDefault(row => row.Key == mainTask).Value;
            var conditionPair = Only(task?["conditionDict"]);
            var killCondition = conditionPair?[1]?["condition"];
            var target = Only(killCondition?["_enemyIds"]?["constValue"]);
            if ((ulong?)script["scriptId"] != scriptId || (int?)enemyPair?[0] != 30001 ||
                (ulong?)enemy?["belongLevelScriptId"] != scriptId || (ulong?)enemy?["levelLogicId"] != 0 ||
                (int?)enemy?["entityType"] != 16 || (int?)enemy?["createState"] != 1 || (int?)enemy?["level"] != 60 ||
                (string?)enemy?["entityDataIdKey"] != template || mainTask != "fb2b3d0d" ||
                (string?)conditionPair?[0] != "57b012f3" ||
                (string?)killCondition?["$type"] != "Beyond_Gameplay_CheckMonsterKilled" ||
                (bool?)target?["useSlotId"] != true || (int?)target?["slotId"] != 30001 ||
                (int?)killCondition?["_targetValue"]?["constValue"] != 1)
                throw new InvalidDataException("Triaggelos changed its disabled script-slot actor or terminal objective.");

            var shared = new ulong[] { 20900000014, 20900000015 };
            foreach (var sharedId in shared)
            {
                var graph = Data(Path.Combine(scriptDir, sharedId + ".json"));
                if ((ulong?)graph["scriptId"] != sharedId || (int?)graph["startType"] != 2)
                    throw new InvalidDataException("Triaggelos changed its shared arena graph.");
            }
            var rankVolume = TriaggelosVolume(script, 80001);
            var introVolume = TriaggelosVolume(script, 80002);
            ValidateTriaggelosOpening(script, wallId, "#0eaffbc2", "61ff74ef", "#39091340");

            return new JObject
            {
                ["route"] = new JObject
                {
                    ["id"] = id, ["series"] = series, ["origin"] = 35, ["arena"] = 209, ["arenaKey"] = arena,
                    ["portalMission"] = mission, ["rankMission"] = rankMission, ["rankQuest"] = quest, ["rankCondition"] = condition, ["portal"] = portalId,
                    ["portalCenter"] = new JArray(CommVector(portal["position"])),
                    ["portalRadius"] = InteractionSphere(portal, portalTemplate),
                    ["spawn"] = new JArray(CommVector(level["m_playerInitPos"])),
                    ["rotation"] = new JArray(CommVector(level["m_playerInitRot"])),
                    ["rankScript"] = scriptId, ["sharedScripts"] = new JArray(shared),
                    ["rankVolume"] = rankVolume, ["introVolume"] = introVolume,
                    ["introEvent"] = "#0eaffbc2", ["finishAction"] = "61ff74ef", ["fightEvent"] = "#39091340",
                    ["clearTask"] = mainTask, ["clearCondition"] = (string?)conditionPair?[0],
                    ["firstReward"] = reward, ["nextRank"] = nextRank, ["nextCondition"] = nextConditionId,
                    ["rankTwo"] = TriaggelosRankTwo(tables, scriptDir, instances, series, origin, arena, wallId,
                        nextRank, (string?)ranks[2], mechanics, conditions),
                    ["rankThree"] = TriaggelosRankThree(tables, scriptDir, instances, series, origin, arena, wallId,
                        (string?)ranks[2], mechanics),
                    ["wallId"] = wallId,
                    ["wall"] = new JObject
                    {
                        ["height"] = new JArray((float)boundary!["heightRange"]!["x"]!, (float)boundary["heightRange"]!["y"]!),
                        ["points"] = new JArray(points.Select(x => new JArray((float)x["x"]!, (float)x["y"]!))),
                    },
                    ["enemy"] = new JObject
                    {
                        ["slotId"] = 30001, ["templateId"] = template, ["entityType"] = 16, ["createState"] = 1, ["level"] = 60,
                        ["position"] = new JArray(CommVector(enemy!["position"])),
                        ["rotation"] = new JArray(CommVector(enemy["rotation"])),
                    },
                },
            };
        }

        private static JObject TriaggelosRankTwo(string tables, string scriptDir, JToken? instances, string series,
            string origin, string arena, ulong wallId, string id, string? nextRank, JToken mechanics, JToken conditions)
        {
            const ulong scriptId = 20900000009;
            const string template = "eny_0045_agtrinit";
            const string introEvent = "#8aee909c";
            const string finishAction = "9e371bab";
            const string fightEvent = "#7da72c48";

            var stage = Read(Path.Combine(tables, "DungeonTable.json"))[id];
            var instance = instances?[id];
            var reward = (string?)stage?["firstPassRewardId"];
            var rewardRow = Read(Path.Combine(tables, "RewardTable.json"))[reward ?? ""];
            var nextConditionId = (string?)Only(mechanics[nextRank ?? ""]?["conditionIds"]);
            var nextCondition = conditions[nextConditionId ?? ""];
            if ((string?)stage?["dungeonCategory"] != "dungeon_bossrush" || (string?)stage?["dungeonSeriesId"] != series ||
                (string?)stage?["levelId"] != origin || (string?)stage?["sceneId"] != arena ||
                (string?)Only(stage?["enemyIds"]) != template || (int?)Only(stage?["enemyLevels"]) != 80 ||
                (int?)stage?["costStamina"] != 0 || (int?)stage?["hunterModeCostStamina"] != 0 ||
                !string.IsNullOrEmpty((string?)stage?["hunterModeRewardId"]) || !string.IsNullOrEmpty((string?)stage?["rewardId"]) ||
                !string.IsNullOrEmpty((string?)stage?["extraRewardId"]) || !string.IsNullOrEmpty((string?)stage?["customRewardId"]) ||
                (ulong?)instance?["subDataParentId"] != 20900000000 || (ulong?)instance?["bindScriptId"] != scriptId ||
                (bool?)instance?["hasTimeLimit"] != false || (bool?)instance?["hasTimer"] != true ||
                reward != (string?)mechanics[id]?["firstPassRewardId"] || rewardRow?["itemBundles"] is not JArray { Count: 6 } bundle ||
                bundle.Any(row => (string?)row["id"] is not { Length: > 0 } || (int?)row["count"] is not > 0) ||
                rewardRow["probItemBundles"] is not JArray { Count: 0 } ||
                nextRank != "dung01_bossrush02_03" || (string?)nextCondition?["gameMechanicsId"] != nextRank ||
                (int?)nextCondition?["conditionType"] != 5031 || (int?)nextCondition?["compareOperator"] != 3 ||
                (int?)nextCondition?["progressToCompare"] != 1 ||
                (string?)Only(Only(nextCondition?["parameter"])?["valueStringList"]) != id)
                throw new InvalidDataException("Triaggelos rank II changed its stage, timer, first reward or rank-III prerequisite.");

            var entry = TriaggelosEncounter(scriptDir, instance, id, reward, wallId, scriptId, 80,
                introEvent, finishAction, fightEvent, "10ff7a0f", "c0a88990");
            entry.Property("enemy")!.AddBeforeSelf(new JProperty("nextRank", nextRank));
            entry.Property("enemy")!.AddBeforeSelf(new JProperty("nextCondition", nextConditionId));
            return entry;
        }

        private static JObject TriaggelosRankThree(string tables, string scriptDir, JToken? instances, string series,
            string origin, string arena, ulong wallId, string? id, JToken mechanics)
        {
            const ulong scriptId = 20900000017;
            const string template = "eny_0045_agtrinit";
            const string hunterReward = "reward_dung01_bossrush02_03";
            if (id != "dung01_bossrush02_03")
                throw new InvalidDataException("The Triaggelos dungeon series changed its final rank.");
            var stage = Read(Path.Combine(tables, "DungeonTable.json"))[id];
            var instance = instances?[id];
            var reward = (string?)stage?["firstPassRewardId"];
            var rewardRow = Read(Path.Combine(tables, "RewardTable.json"))[reward ?? ""];
            if ((string?)stage?["dungeonCategory"] != "dungeon_bossrush" || (string?)stage?["dungeonSeriesId"] != series ||
                (string?)stage?["levelId"] != origin || (string?)stage?["sceneId"] != arena ||
                (string?)Only(stage?["enemyIds"]) != template || (int?)Only(stage?["enemyLevels"]) != 90 ||
                (int?)stage?["costStamina"] != 0 || (int?)stage?["hunterModeCostStamina"] != 120 ||
                (string?)stage?["hunterModeRewardId"] != hunterReward || (string?)mechanics[id]?["hunterModeRewardId"] != hunterReward ||
                !string.IsNullOrEmpty((string?)stage?["rewardId"]) || !string.IsNullOrEmpty((string?)stage?["extraRewardId"]) ||
                !string.IsNullOrEmpty((string?)stage?["customRewardId"]) ||
                (ulong?)instance?["subDataParentId"] != 20900000000 || (ulong?)instance?["bindScriptId"] != scriptId ||
                (bool?)instance?["hasTimeLimit"] != false || (bool?)instance?["hasTimer"] != true ||
                (bool?)instance?["allowReadProgressOnReenter"] != false ||
                (string?)instance?["modeId"] != "dungeon_bossrush" || instance?["extraTasks"] is not JArray { Count: 0 } ||
                instance?["failTasks"] is not JArray { Count: 0 } ||
                reward != "reward_dung01_bossrush02_03_firstpass" || reward != (string?)mechanics[id]?["firstPassRewardId"] ||
                rewardRow?["itemBundles"] is not JArray { Count: 3 } bundle ||
                rewardRow["probItemBundles"] is not JArray { Count: 0 } ||
                !bundle.Select(item => ((string?)item["id"], (int?)item["count"])).SequenceEqual(new (string?, int?)[]
                {
                    ("item_adventureexp", 200), ("item_diamond", 50), ("item_char_skill_specialize_2", 3),
                }))
                throw new InvalidDataException("Triaggelos rank III changed its ordinary encounter, first-pass or Hunter split.");

            return TriaggelosEncounter(scriptDir, instance, id, reward, wallId, scriptId, 90,
                "#380719ce", "aba2c6e3", "#33f6ec3e", "5a5c64ad", "7fffb1b0");
        }

        private static JObject TriaggelosEncounter(string scriptDir, JToken? instance, string id, string? reward,
            ulong wallId, ulong scriptId, int level, string introEvent, string finishAction, string fightEvent,
            string clearTask, string clearCondition)
        {
            const string template = "eny_0045_agtrinit";
            var script = Data(Path.Combine(scriptDir, scriptId + ".json"));
            var enemyPair = Only(script["enemies"]);
            var enemy = enemyPair?[1];
            var taskId = (string?)Only(instance?["mainTasks"])?["taskId"];
            var task = Pairs(script["taskMap"], scriptDir).SingleOrDefault(row => row.Key == taskId).Value;
            var conditionPair = Only(task?["conditionDict"]);
            var terminal = conditionPair?[1]?["condition"];
            var target = Only(terminal?["_enemyIds"]?["constValue"]);
            if ((ulong?)script["scriptId"] != scriptId || (int?)enemyPair?[0] != 30001 ||
                (ulong?)enemy?["belongLevelScriptId"] != scriptId || (ulong?)enemy?["levelLogicId"] != 0 ||
                (int?)enemy?["entityType"] != 16 || (int?)enemy?["createState"] != 1 || (int?)enemy?["level"] != level ||
                (string?)enemy?["entityDataIdKey"] != template || taskId != clearTask ||
                (string?)conditionPair?[0] != clearCondition || (string?)terminal?["$type"] != "Beyond_Gameplay_CheckMonsterKilled" ||
                (bool?)terminal?["needKillAll"] != true || (bool?)target?["useSlotId"] != true || (int?)target?["slotId"] != 30001 ||
                (int?)terminal?["_targetValue"]?["constValue"] != 1)
                throw new InvalidDataException($"Triaggelos {id} changed its disabled slot actor or terminal objective.");

            ValidateTriaggelosOpening(script, wallId, introEvent, finishAction, fightEvent);
            return new JObject
            {
                ["id"] = id, ["rankScript"] = scriptId,
                ["rankVolume"] = TriaggelosVolume(script, 80001), ["introVolume"] = TriaggelosVolume(script, 80002),
                ["introEvent"] = introEvent, ["finishAction"] = finishAction, ["fightEvent"] = fightEvent,
                ["clearTask"] = taskId, ["clearCondition"] = clearCondition,
                ["firstReward"] = reward,
                ["enemy"] = new JObject
                {
                    ["slotId"] = 30001, ["templateId"] = template, ["entityType"] = 16, ["createState"] = 1, ["level"] = level,
                    ["position"] = new JArray(CommVector(enemy!["position"])),
                    ["rotation"] = new JArray(CommVector(enemy["rotation"])),
                },
            };
        }

        private static void ValidateTriaggelosOpening(JToken script, ulong wallId, string introEvent,
            string finishAction, string fightEvent)
        {
            var actions = script["actionMap"]?["dataMap"];
            var nodes = ((JArray?)actions?["actionList"] ?? new JArray()).ToDictionary(row => (int)row["_ID"]!);
            var headers = (JArray?)actions?["headerList"] ?? new JArray();
            JToken? Node(int? id) => id is int key && nodes.TryGetValue(key, out var node) ? node : null;
            JToken? Next(JToken? row) => Node((int?)row?["_nextID"]);
            var intro = headers.SingleOrDefault(row => (string?)row["$type"] ==
                "Beyond_Gameplay_Actions_ScriptEvent_OnLeaderEnterTriggerVolume" &&
                (int?)row["_triggerSlotIdFilter"]?["constValue"] == 80002);
            var introMovie = Next(intro);
            var introCall = Next(Next(introMovie));
            var arrived = headers.SingleOrDefault(row => (string?)row["$type"] ==
                "Beyond_Gameplay_Actions_LevelEvent_OnTeleportFinish" && (string?)row["actionId"]?["constValue"] == finishAction);
            var branches = Next(Next(Next(arrived)))?["_idList"] as JArray;
            var camera = branches?.Values<int>().Select(x => Node(x)).SingleOrDefault(row =>
                (string?)row?["_eventKey"]?["constValue"] == "AgtrinitCamera");
            var enableWall = Next(Next(camera));
            var fightCall = branches?.Values<int>().Select(x => Node(x)).SingleOrDefault(row =>
                (string?)row?["_eventName"]?["constValue"] == fightEvent);
            bool Callback(JToken? row, string callback) =>
                (string?)row?["$type"] == "Beyond_Gameplay_Actions_CallServer" &&
                (string?)row?["_eventName"]?["constValue"] == callback &&
                (bool?)row?["_waitForCallback"] == true && (bool?)row?["_withEventArgs"] == false;
            if ((string?)introMovie?["_cutsceneId"]?["constValue"] != "cutscene_e2m8_1" ||
                (bool?)introMovie?["_shouldWaitForFinish"]?["constValue"] != true ||
                !Callback(introCall, introEvent) || !Callback(fightCall, fightEvent) ||
                (string?)enableWall?["$type"] != "Beyond_Gameplay_Actions_AirWallEnable" ||
                (ulong?)enableWall?["_airWallPtr"]?["constValue"]?["logicId"] != wallId ||
                (bool?)enableWall?["_enable"]?["constValue"] != true)
                throw new InvalidDataException("Triaggelos changed its authored intro finish, boss callback or wall activation.");
        }

        private static JObject TriaggelosVolume(JToken script, int slot)
        {
            var volume = (script["triggerVolumes"] as JArray)?.SingleOrDefault(row => (int?)row[0] == slot)?[1];
            var shapes = volume?["shapeList"] as JArray;
            if ((int?)volume?["slotId"] != slot || (int?)volume?["triggerCountLimit"] != 0 ||
                (int?)volume?["exitShapeStartIndex"] != 1 || (bool?)volume?["waitSrvRes"] != false ||
                shapes == null || shapes.Count != 2 || shapes.Any(row => (int?)row["shapeType"] != 2) ||
                !JToken.DeepEquals(shapes[0]["position"], shapes[1]["position"]) ||
                (float?)shapes[0]["radius"] is not > 0 || (float?)shapes[1]["radius"] <= (float?)shapes[0]["radius"])
                throw new InvalidDataException($"Triaggelos volume {slot} changed its authored enter or exit sphere.");
            return new JObject
            {
                ["slot"] = slot, ["center"] = new JArray(CommVector(shapes[0]["position"])),
                ["enterRadius"] = (float)shapes[0]["radius"]!, ["exitRadius"] = (float)shapes[1]["radius"]!,
            };
        }
    }
}

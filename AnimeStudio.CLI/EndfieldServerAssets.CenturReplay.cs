#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject CenturReplay(string tables, string json)
        {
            var route = CenturReplayRank(tables, json, 1);
            return new JObject
            {
                ["route"] = route,
                ["rankTwo"] = route == null ? null : CenturReplayRank(tables, json, 2),
                ["rankThree"] = route == null ? null : CenturReplayRank(tables, json, 3),
            };
        }

        private static JObject? CenturReplayRank(string tables, string json, int rank)
        {
            static string RankId(int number) => $"dung02_bossrush03_0{number}";
            string id = RankId(rank);
            string next = rank < 3 ? RankId(rank + 1) : "";
            int enemyLevel = 60 + rank * 10;
            const string series = "dung02_group_bossrush03";
            const string origin = "map02_lv008";
            const string arena = "dung02_bdg005";
            const string mission = "e11m7";
            const string template = "eny_0125_fdcentur";
            const string cue = "#812d461a";
            const string lowHp = "#ec312d32";
            ulong scriptId = 48000010008UL - (ulong)rank;
            string teleportId = $"TpForLs_{scriptId}_8a048de3";
            const ulong parent = 48000010000;
            const ulong portalId = 23100010682;
            const ulong exitId = 48000010001;

            var stage = Read(Path.Combine(tables, "DungeonTable.json"))[id];
            if (stage == null || stage.Type == JTokenType.Null)
            {
                if (rank == 1) return null;
                throw new InvalidDataException($"Missing authored Centur rank {rank}.");
            }
            var mechanics = Read(Path.Combine(tables, "GameMechanicTable.json"));
            var conditions = Read(Path.Combine(tables, "GameMechanicConditionTable.json"));
            var rankCondition = (string?)Only(mechanics[id]?["conditionIds"]);
            var nextCondition = rank < 3 ? (string?)Only(mechanics[next]?["conditionIds"]) : "";
            var requirement = conditions[rankCondition ?? ""];
            var nextRequirement = conditions[nextCondition ?? ""];
            var instance = Read(Path.Combine(json, "GameplayConfig", "SubGameInstanceDataTable.json"))["dataTable"]?[id];
            var ranks = Read(Path.Combine(tables, "DungeonSeriesTable.json"))[series]?["includeDungeonIds"];
            var reward = (string?)stage["firstPassRewardId"];
            var bundle = Read(Path.Combine(tables, "RewardTable.json"))[reward ?? ""];
            bool IsPriorClear(JToken? conditionRow, string stageId, string priorId) =>
                (int?)conditionRow?["conditionType"] == 5031 && (int?)conditionRow?["compareOperator"] == 3 &&
                (int?)conditionRow?["progressToCompare"] == 1 && (string?)conditionRow?["gameMechanicsId"] == stageId &&
                (string?)Only(Only(conditionRow?["parameter"])?["valueStringList"]) == priorId;
            bool rankGate = rank == 1
                ? (int?)requirement?["conditionType"] == 19 && (int?)requirement?["compareOperator"] == 3 &&
                  (int?)requirement?["progressToCompare"] == 1 && (string?)requirement?["gameMechanicsId"] == id &&
                  (string?)Only(requirement?["parameter"]?.First?["valueStringList"]) == mission
                : IsPriorClear(requirement, id, RankId(rank - 1));
            string paidReward = rank == 3 ? "reward_dung02_bossrush03_03" : "";
            int rewardCount = rank == 3 ? 3 : 6;
            if ((string?)stage["dungeonCategory"] != "dungeon_bossrush" || (string?)stage["dungeonSeriesId"] != series ||
                (string?)stage["levelId"] != origin || (string?)stage["sceneId"] != arena ||
                (string?)Only(stage["enemyIds"]) != template || (int?)Only(stage["enemyLevels"]) != enemyLevel ||
                (int?)stage["costStamina"] != 0 || (int?)stage["hunterModeCostStamina"] != (rank == 3 ? 120 : 0) ||
                (string?)stage["hunterModeRewardId"] != paidReward ||
                ranks is not JArray { Count: 3 } || !ranks.Values<string>().SequenceEqual(Enumerable.Range(1, 3).Select(RankId)) ||
                !rankGate || (rank < 3 && !IsPriorClear(nextRequirement, next, id)) ||
                (ulong?)instance?["subDataParentId"] != parent || (ulong?)instance?["bindScriptId"] != scriptId ||
                (bool?)instance?["hasTimer"] != true || (bool?)instance?["hasTimeLimit"] != false ||
                reward != (string?)mechanics[id]?["firstPassRewardId"] ||
                bundle?["itemBundles"] is not JArray items || items.Count != rewardCount ||
                items.Any(row => (string?)row["id"] is not { Length: > 0 } || (int?)row["count"] is not > 0) ||
                bundle["probItemBundles"] is not JArray { Count: 0 })
                throw new InvalidDataException($"Centur rank {rank} changed its unlock, stage or ordinary first-pass reward.");

            var portalRegion = Data(Path.Combine(json, "LevelData", origin, origin + "_lv_data_sub_sub01.json"));
            var portal = ResourceActor(portalRegion, portalId, "int_system_dungeon_entry", 0);
            var portalTemplate = Data(Path.Combine(json, "Interactive", "InteractiveData", "data_int_system_dungeon_entry.json"));
            var portalLock = portal["progressLockCondition"];
            var portalProps = (portal["componentProperties"] as JArray)?.SingleOrDefault(pair => (int?)pair[0] == 243)?[1];
            var level = Data(Path.Combine(json, "LevelConfig", arena + ".json"));
            var battle = Data(Path.Combine(json, "LevelData", arena, arena + "_lv_data_sub_battle.json"));
            var exit = ResourceActor(battle, exitId, "int_dungeon_exit_bossrush", 1);
            var wallDef = (battle["airWalls"] as JArray)?.SingleOrDefault(row => (ulong?)row["scriptId"] == scriptId);
            var wall = Only(wallDef?["polyLineWalls"]);
            var points = wall?["posList"] as JArray;
            if ((int?)portalRegion["levelIdNum"] != 231 || (string?)ResourceAtom(portalProps, "system_inst_key")["valueString"] != series ||
                (string?)portalLock?["$type"] != "Beyond_Gameplay_SimpleConditionCheckMissionState" ||
                (string?)portalLock?["missionId"] != mission || (int?)portalLock?["compareOperator"] != 0 ||
                (int?)portalLock?["compareTarget"] != 3 || (int?)level["m_idNum"] != 480 || (int?)battle["levelIdNum"] != 480 ||
                (int?)wallDef?["slotId"] != 90001 || (bool?)wallDef?["defaultOn"] != false ||
                (bool?)wall?["enableNavObstacle"] != true || points == null || points.Count < 4 ||
                !JToken.DeepEquals(points.First, points.Last) || (float?)wall?["heightRange"]?["x"] >= (float?)wall?["heightRange"]?["y"])
                throw new InvalidDataException("Centur changed its portal, stage coordinates or encounter wall.");

            var scriptDir = Path.Combine(json, "LevelScriptData", arena);
            var script = Data(Path.Combine(scriptDir, scriptId + ".json"));
            var actorPair = Only(script["enemies"]);
            var actor = actorPair?[1];
            var module = Only(script["modules"])?[1];
            var task = (string?)Only(instance?["mainTasks"])?["taskId"];
            var taskValue = Pairs(script["taskMap"], scriptDir).SingleOrDefault(row => row.Key == task).Value;
            var condition = Only(taskValue?["conditionDict"]);
            var kill = condition?[1]?["condition"];
            var enemy = Only(kill?["_enemyIds"]?["constValue"]);
            if ((ulong?)script["scriptId"] != scriptId || (int?)actorPair?[0] != 30001 ||
                (ulong?)actor?["belongLevelScriptId"] != scriptId || (int?)actor?["createState"] != 2 ||
                (int?)actor?["entityType"] != 16 || (int?)actor?["level"] != enemyLevel ||
                (string?)actor?["entityDataIdKey"] != template || (ulong?)actor?["levelLogicId"] != 0 ||
                (ulong?)module?["id"] != scriptId || (int?)module?["activateMode"] != 2 ||
                (ulong?)Only(module?["airWallPtrList"])?["logicId"] != scriptId ||
                (int?)Only(module?["airWallPtrList"])?["slotId"] != 90001 ||
                (int?)module?["battlePart"]?["exitTriggerSlotId"] != 80006 || task != "28f058dc" ||
                (string?)condition?[0] != "c39b6ba9" || (string?)kill?["$type"] != "Beyond_Gameplay_CheckMonsterKilled" ||
                (bool?)kill?["needKillAll"] != true || (int?)enemy?["slotId"] != 30001 || (bool?)enemy?["useSlotId"] != true)
                throw new InvalidDataException("Centur changed its encounter-owned slot, custom activation or authored kill task.");

            var graph = script["actionMap"]?["dataMap"];
            var actions = graph?["actionList"] as JArray ?? throw new InvalidDataException("Centur action list is missing.");
            var headers = graph?["headerList"] as JArray ?? throw new InvalidDataException("Centur header list is missing.");
            var call = actions.SingleOrDefault(row => (string?)row?["_eventName"]?["constValue"] == cue);
            var healthCall = actions.SingleOrDefault(row => (string?)row?["_eventName"]?["constValue"] == lowHp);
            var start = headers.SingleOrDefault(row => (string?)row?["_eventKey"]?["constValue"] == "BossRushStart");
            var wait = actions.SingleOrDefault(row => (string?)row?["$type"] == "Beyond_Gameplay_Actions_WaitForEntityStart");
            var cutscene = actions.SingleOrDefault(row => (string?)row?["teleportId"]?["constValue"] == teleportId);
            var landing = Read(Path.Combine(json, "GameplayConfig", "LevelScriptTeleportValidationDataTable.json"))["teleportValidationDatas"]?[teleportId];
            if ((string?)call?["$type"] != "Beyond_Gameplay_Actions_CallServer" ||
                (bool?)call?["_waitForCallback"] != true || (bool?)call?["_withEventArgs"] != false ||
                (int?)start?["_nextID"] != (int?)call?["_ID"] ||
                (bool?)healthCall?["_waitForCallback"] != true ||
                (int?)wait?["_target"]?["constValue"]?["slotId"] != 30001 ||
                (string?)cutscene?["$type"] != "Beyond_Gameplay_Actions_StartCutsceneAndTeleportAction" ||
                (string?)cutscene?["_cutsceneId"]?["constValue"] != "cutscene_e11m7_2" ||
                (int?)Only(cutscene?["_existingEnemy"]?["constValue"])?["slotId"] != 30001 ||
                (ulong?)landing?["subDataParentId"] != parent || (string?)landing?["sceneId"] != arena ||
                (int?)landing?["teleportReason"] != 1002)
                throw new InvalidDataException("Centur changed its actor preload, custom callback or cutscene landing.");

            JToken VolumeShape(int id, int type, int triggerCount)
            {
                var volume = (script["triggerVolumes"] as JArray)?.SingleOrDefault(row => (int?)row[0] == id)?[1];
                var shape = Only(volume?["shapeList"]);
                if ((string?)volume?["$type"] != "Beyond_Gameplay_LevelScriptTriggerVolumeDataForLeader" ||
                    (int?)volume?["triggerCountLimit"] != triggerCount || (bool?)volume?["waitSrvRes"] != false ||
                    (int?)shape?["shapeType"] != type)
                    throw new InvalidDataException("Centur changed its leader trigger.");
                return shape!;
            }
            var startShape = VolumeShape(80001, 1, 1);
            var introShape = VolumeShape(80003, 2, 1);
            foreach (int slot in new[] { 80002, 80004, 80005 })
            {
                if (!JToken.DeepEquals(introShape, VolumeShape(slot, 2, 1)))
                    throw new InvalidDataException("Centur changed its shared intro volume geometry.");
            }
            var exitShape = VolumeShape(80006, 1, 0);
            return new JObject
            {
                ["id"] = id, ["series"] = series, ["origin"] = 231, ["arena"] = 480, ["arenaKey"] = arena,
                ["portalMission"] = mission, ["rankCondition"] = rankCondition, ["portal"] = portalId,
                ["portalCenter"] = new JArray(CommVector(portal["position"])), ["portalRadius"] = InteractionSphere(portal, portalTemplate),
                ["spawn"] = new JArray(CommVector(level["m_playerInitPos"])), ["rotation"] = new JArray(CommVector(level["m_playerInitRot"])),
                ["script"] = scriptId, ["activateEvent"] = cue, ["lowHealthEvent"] = lowHp,
                ["entryCenter"] = new JArray(CommVector(startShape["position"])),
                ["entryHalf"] = new JArray(CommVector(startShape["size"]).Select(x => x * 0.5f)),
                ["entryYaw"] = startShape["rotation"]?["y"],
                ["introCenter"] = new JArray(CommVector(introShape["position"])), ["introRadius"] = introShape["radius"],
                ["introTeleport"] = teleportId, ["introReason"] = landing!["teleportReason"],
                ["introLanding"] = new JArray(CommVector(landing["position"])),
                ["introRotation"] = new JArray(CommVector(landing["rotationEuler"])),
                ["firstReward"] = reward, ["nextRank"] = next, ["nextCondition"] = nextCondition,
                ["clearTask"] = task, ["clearCondition"] = condition![0], ["exit"] = (ulong)exit["levelLogicId"]!,
                ["exitCenter"] = new JArray(CommVector(exitShape["position"])),
                ["exitHalf"] = new JArray(CommVector(exitShape["size"]).Select(x => x * 0.5f)),
                ["exitYaw"] = exitShape["rotation"]?["y"],
                ["wall"] = new JObject
                {
                    ["height"] = new JArray((float)wall!["heightRange"]!["x"]!, (float)wall["heightRange"]!["y"]!),
                    ["points"] = new JArray(points.Select(x => new JArray((float)x["x"]!, (float)x["y"]!))),
                },
                ["enemy"] = new JObject
                {
                    ["slotId"] = 30001, ["templateId"] = template, ["entityType"] = 16, ["createState"] = 2, ["level"] = enemyLevel,
                    ["position"] = new JArray(CommVector(actor!["position"])),
                    ["rotation"] = new JArray(CommVector(actor["rotation"])),
                },
            };
        }
    }
}

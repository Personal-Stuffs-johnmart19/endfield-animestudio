#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private const string MarbleArena = "dung01_bdg003";
        private const string MarbleOrigin = "map01_lv007";
        private const string MarbleSeries = "dung01_group_bossrush03";
        private const string MarbleRankOne = "dung01_bossrush03_01";
        private const string MarbleStory = "e3m5";
        private const ulong MarblePortal = 2800001097;
        private const ulong MarbleRankScript = 17500000002;
        private const ulong MarbleSharedScript = 17500000001;
        private const ulong MarblePalecore = 17500000001;
        private const ulong MarblePalesent = 17500000005;
        private const ulong MarbleRankTwoScript = 17500000003;
        private const ulong MarbleRankTwoPalecore = 17500000003;
        private const ulong MarbleRankThreeScript = 17500000005;
        private const ulong MarbleRankThreePalecore = 17500000006;
        private const string MarblePhaseEvent = "#a854c42f";
        private const string MarblePhaseAction = "2052ede0";
        private const string MarbleOpeningEvent = "#7b1bb40b";

        internal static JObject MarbleReplay(string tables, string json)
        {
            var stage = Read(Path.Combine(tables, "DungeonTable.json"))[MarbleRankOne];
            var series = Read(Path.Combine(tables, "DungeonSeriesTable.json"))[MarbleSeries];
            if (stage == null || stage.Type == JTokenType.Null) return new JObject { ["route"] = null };
            var mechanic = Read(Path.Combine(tables, "GameMechanicTable.json"))[MarbleRankOne];
            var conditionId = (string?)Only(mechanic?["conditionIds"]);
            var condition = Read(Path.Combine(tables, "GameMechanicConditionTable.json"))[conditionId ?? ""];
            var instance = Read(Path.Combine(json, "GameplayConfig", "SubGameInstanceDataTable.json"))["dataTable"]?[MarbleRankOne];
            if ((string?)stage["dungeonSeriesId"] != MarbleSeries || (string?)stage["dungeonCategory"] != "dungeon_bossrush" ||
                (string?)stage["levelId"] != MarbleOrigin || (string?)stage["sceneId"] != MarbleArena ||
                (int?)stage["costStamina"] != 0 || (int?)stage["hunterModeCostStamina"] != 0 ||
                (string?)Only(stage["enemyIds"]) != "eny_0052_palesent" || (int?)Only(stage["enemyLevels"]) != 60 ||
                (string?)series?["gameCategory"] != "dungeon_bossrush" ||
                (string?)series?["includeDungeonIds"]?.First != MarbleRankOne ||
                (string?)condition?["gameMechanicsId"] != MarbleRankOne || (int?)condition?["conditionType"] != 19 ||
                (string?)Only(condition?["parameter"]?.First?["valueStringList"]) != MarbleStory ||
                (string?)instance?["modeId"] != "dungeon_bossrush" || (string?)instance?["id"] != MarbleRankOne ||
                (ulong?)instance?["bindScriptId"] != MarbleRankScript || (ulong?)instance?["subDataParentId"] != 17500000000)
                throw new InvalidDataException("Marble rank I no longer matches the authored replay, story lock and bind script.");

            var origin = Data(Path.Combine(json, "LevelData", MarbleOrigin, MarbleOrigin + "_lv_data.json"));
            var portal = ResourceActor(origin, MarblePortal, "int_system_dungeon_entry", 1);
            var systemProperties = (portal["componentProperties"] as JArray)?.SingleOrDefault(row => (int?)row[0] == 243)?[1];
            var lockCondition = portal["progressLockCondition"];
            if ((int?)origin["levelIdNum"] != 28 ||
                (string?)ResourceAtom(systemProperties, "system_inst_key")["valueString"] != MarbleSeries ||
                (string?)lockCondition?["$type"] != "Beyond_Gameplay_SimpleConditionCheckMissionState" ||
                (int?)lockCondition?["compareOperator"] != 0 || (int?)lockCondition?["compareTarget"] != 3 ||
                (string?)lockCondition?["missionId"] != MarbleStory)
                throw new InvalidDataException("Marble's replay portal changed its story completion gate.");
            var portalTemplate = Data(Path.Combine(json, "Interactive", "InteractiveData", "data_int_system_dungeon_entry.json"));

            var arena = Data(Path.Combine(json, "LevelConfig", MarbleArena + ".json"));
            var region = Data(Path.Combine(json, "LevelData", MarbleArena, MarbleArena + "_lv_data.json"));
            if ((string?)arena["m_id"] != MarbleArena || (int?)arena["m_idNum"] != 175 ||
                (bool?)arena["m_isDimensionLevel"] != false || (int?)arena["m_scope"] != 1 ||
                (int?)region["levelIdNum"] != 175 ||
                !(region["airWalls"] as JArray ?? new JArray()).Any(wall => (ulong?)wall["groupId"] == MarbleRankScript && (bool?)wall["defaultOn"] == false))
                throw new InvalidDataException("Marble's authored arena or entry air wall changed.");
            var enemy = (region["enemies"] as JArray)?.SingleOrDefault(row => (ulong?)row["levelLogicId"] == MarblePalecore);
            if ((string?)enemy?["entityDataIdKey"] != "eny_0061_palecore" || (int?)enemy?["level"] != 60 ||
                (int?)enemy?["createState"] != 1)
                throw new InvalidDataException("Marble's rank-I Palecore changed its actor, level or initial state.");

            var phaseEnemy = (region["enemies"] as JArray)?.SingleOrDefault(row => (ulong?)row["levelLogicId"] == MarblePalesent);
            if ((string?)phaseEnemy?["entityDataIdKey"] != "eny_0052_palesent" || (int?)phaseEnemy?["level"] != 60 ||
                (int?)phaseEnemy?["createState"] != 1)
                throw new InvalidDataException("Marble's rank-I Palesent changed its actor, level or initial state.");

            var scriptDir = Path.Combine(json, "LevelScriptData", MarbleArena);
            var rankScript = Data(Path.Combine(scriptDir, MarbleRankScript + ".json"));
            var sharedScript = Data(Path.Combine(scriptDir, MarbleSharedScript + ".json"));
            var volume = (rankScript["triggerVolumes"] as JArray)?.SingleOrDefault(row => (int?)row[0] == 80001)?[1];
            var box = MarbleTriggerBox(volume);
            var actionMap = rankScript["actionMap"]?["dataMap"];
            var actions = ((JArray?)actionMap?["actionList"] ?? new JArray()).ToDictionary(row => (int)row["_ID"]!);
            var enter = ((JArray?)actionMap?["headerList"] ?? new JArray()).SingleOrDefault(row =>
                (string?)row["$type"] == "Beyond_Gameplay_Actions_ScriptEvent_OnLeaderEnterTriggerVolume" &&
                (int?)row["_triggerSlotIdFilter"]?["constValue"] == 80001);
            JToken? Next(JToken? action) => (int?)action?["_nextID"] is int id && actions.TryGetValue(id, out var next) ? next : null;
            // Enter -> music -> arena wall -> camera -> split; the split owns the CallServer action.
            var wallAction = Next(Next(enter));
            var split = Next(Next(wallAction));
            actions.TryGetValue(25, out var open);
            if ((ulong?)rankScript["scriptId"] != MarbleRankScript || (ulong?)sharedScript["scriptId"] != MarbleSharedScript ||
                (string?)wallAction?["$type"] != "Beyond_Gameplay_Actions_AirWallEnable" ||
                (ulong?)wallAction?["_airWallPtr"]?["constValue"]?["logicId"] != MarbleRankScript ||
                (bool?)wallAction?["_enable"]?["constValue"] != true ||
                (string?)split?["$type"] != "Beyond_Gameplay_Actions_Split" ||
                (split?["_idList"] as JArray)?.Values<int>().Contains(25) != true ||
                (string?)open?["$type"] != "Beyond_Gameplay_Actions_CallServer" ||
                (string?)open?["_eventName"]?["constValue"] != MarbleOpeningEvent ||
                (bool?)open?["_waitForCallback"] != true || (bool?)open?["_withEventArgs"] != false)
                throw new InvalidDataException("Marble's rank-I trigger, air wall and opening callback changed.");

            ValidateMarbleHandoff(sharedScript, MarblePalecore, MarblePalesent, MarblePhaseEvent, MarblePhaseAction);

            var taskId = (string?)Only(instance?["mainTasks"])?["taskId"] ?? "";
            var task = Pairs(rankScript["taskMap"], scriptDir).SingleOrDefault(row => row.Key == taskId).Value;
            var conditionRow = Only(task?["conditionDict"]);
            var clearCondition = (string?)conditionRow?[0];
            var conditionBody = conditionRow?[1]?["condition"];
            var rankTwo = (string?)series?["includeDungeonIds"]?[1];
            var rankThree = (string?)series?["includeDungeonIds"]?[2];
            var nextMechanic = Read(Path.Combine(tables, "GameMechanicTable.json"))[rankTwo ?? ""];
            var nextConditionId = (string?)Only(nextMechanic?["conditionIds"]);
            var nextCondition = Read(Path.Combine(tables, "GameMechanicConditionTable.json"))[nextConditionId ?? ""];
            var reward = (string?)stage["firstPassRewardId"];
            var rewardRow = Read(Path.Combine(tables, "RewardTable.json"))[reward ?? ""];
            if (taskId != "34844a36" || clearCondition != "faea2361" || (bool?)task?["needManualCheck"] != false ||
                (bool?)conditionRow?[1]?["isMainObjective"] != true ||
                (string?)conditionBody?["$type"] != "Beyond_Gameplay_CheckMonsterKilled" ||
                (ulong?)Only(conditionBody?["_enemyIds"]?["constValue"])?["logicId"] != MarblePalesent ||
                (int?)conditionBody?["_targetValue"]?["constValue"] != 1 ||
                rankTwo != "dung01_bossrush03_02" || (int?)nextCondition?["conditionType"] != 5031 ||
                (string?)nextCondition?["gameMechanicsId"] != rankTwo ||
                (string?)Only(Only(nextCondition?["parameter"])?["valueStringList"]) != MarbleRankOne ||
                (int?)nextCondition?["progressToCompare"] != 1 ||
                !string.IsNullOrEmpty((string?)stage["rewardId"]) || !string.IsNullOrEmpty((string?)stage["hunterModeRewardId"]) ||
                reward != (string?)mechanic?["firstPassRewardId"] || rewardRow?["itemBundles"] is not JArray { Count: 6 } bundles ||
                bundles.Any(item => (int?)item["count"] is not > 0) ||
                rewardRow["probItemBundles"] is not JArray { Count: 0 })
                throw new InvalidDataException("Marble's terminal Palesent objective, first-pass bundle or next-rank condition changed.");

            return new JObject
            {
                ["route"] = new JObject
                {
                    ["id"] = MarbleRankOne, ["series"] = MarbleSeries, ["condition"] = conditionId, ["mission"] = MarbleStory,
                    ["origin"] = (int)origin["levelIdNum"]!, ["arena"] = (int)arena["m_idNum"]!, ["arenaKey"] = MarbleArena,
                    ["spawn"] = new JArray(CommVector(arena["m_playerInitPos"])),
                    ["rotation"] = new JArray(CommVector(arena["m_playerInitRot"])),
                    ["portal"] = MarblePortal, ["portalCenter"] = new JArray(CommVector(portal["position"])),
                    ["portalRadius"] = InteractionSphere(portal, portalTemplate),
                    ["sharedScript"] = MarbleSharedScript, ["rankScript"] = MarbleRankScript,
                    ["volume"] = (int)volume!["slotId"]!, ["volumeCenter"] = new JArray(box.Center),
                    ["volumeRotation"] = new JArray(box.Rotation), ["volumeHalf"] = new JArray(box.Half),
                    ["opening"] = MarbleOpeningEvent,
                    ["palecore"] = MarblePalecore, ["palecoreLevel"] = (int)enemy!["level"]!,
                    ["palesent"] = MarblePalesent, ["palesentLevel"] = (int)phaseEnemy!["level"]!,
                    ["phaseEvent"] = MarblePhaseEvent, ["phaseAction"] = MarblePhaseAction,
                    ["clearTask"] = taskId, ["clearCondition"] = clearCondition,
                    ["firstReward"] = reward, ["nextRank"] = rankTwo, ["nextCondition"] = nextConditionId,
                    ["rankTwoOpening"] = MarbleRankOpening(tables, json, region, rankTwo,
                        MarbleRankTwoScript, MarbleRankTwoPalecore, 80, "#ab98312c"),
                    ["rankTwoFinish"] = MarbleRankTwoFinish(tables, json, region, sharedScript, rankTwo, rankThree),
                    ["rankThreeOpening"] = MarbleRankOpening(tables, json, region, rankThree!,
                        MarbleRankThreeScript, MarbleRankThreePalecore, 90, "#5c3b4770"),
                    ["rankThreeFinish"] = MarbleRankThreeFinish(tables, json, region, sharedScript, rankThree!),
                }
            };
        }

        private static JObject MarbleRankOpening(string tables, string json, JToken region, string id,
            ulong rankScriptId, ulong palecoreId, int level, string callback)
        {
            var stage = Read(Path.Combine(tables, "DungeonTable.json"))[id];
            var instance = Read(Path.Combine(json, "GameplayConfig", "SubGameInstanceDataTable.json"))["dataTable"]?[id];
            var enemy = (region["enemies"] as JArray)?.SingleOrDefault(row => (ulong?)row["levelLogicId"] == palecoreId);
            if ((string?)stage?["dungeonId"] != id || (string?)stage?["dungeonCategory"] != "dungeon_bossrush" ||
                (string?)stage?["dungeonSeriesId"] != MarbleSeries || (string?)stage?["levelId"] != MarbleOrigin ||
                (string?)stage?["sceneId"] != MarbleArena || (int?)stage?["costStamina"] != 0 ||
                (string?)instance?["id"] != id || (string?)instance?["modeId"] != "dungeon_bossrush" ||
                (ulong?)instance?["bindScriptId"] != rankScriptId || (ulong?)instance?["subDataParentId"] != 17500000000 ||
                (string?)enemy?["entityDataIdKey"] != "eny_0061_palecore" || (int?)enemy?["level"] != level ||
                (int?)enemy?["createState"] != 1)
                throw new InvalidDataException($"Marble {id} changed its stage ownership, rank graph or disabled Palecore placement.");

            var rankScript = Data(Path.Combine(json, "LevelScriptData", MarbleArena, rankScriptId + ".json"));
            var volume = (rankScript["triggerVolumes"] as JArray)?.SingleOrDefault(row => (int?)row[0] == 80001)?[1];
            var box = MarbleTriggerBox(volume);
            var map = rankScript["actionMap"]?["dataMap"];
            var actions = ((JArray?)map?["actionList"] ?? new JArray()).ToDictionary(row => (int)row["_ID"]!);
            var enter = ((JArray?)map?["headerList"] ?? new JArray()).SingleOrDefault(row =>
                (string?)row["$type"] == "Beyond_Gameplay_Actions_ScriptEvent_OnLeaderEnterTriggerVolume" &&
                (int?)row["_triggerSlotIdFilter"]?["constValue"] == 80001);
            JToken? Next(JToken? action) => (int?)action?["_nextID"] is int row && actions.TryGetValue(row, out var next) ? next : null;
            var wall = Next(Next(enter));
            var split = Next(Next(wall));
            var open = (split?["_idList"] as JArray)?.Values<int>().Select(row =>
                actions.TryGetValue(row, out var action) ? action : null).SingleOrDefault(action =>
                (string?)action?["$type"] == "Beyond_Gameplay_Actions_CallServer");
            if ((ulong?)rankScript["scriptId"] != rankScriptId ||
                (string?)wall?["$type"] != "Beyond_Gameplay_Actions_AirWallEnable" ||
                (ulong?)wall?["_airWallPtr"]?["constValue"]?["logicId"] != MarbleRankScript ||
                (bool?)wall?["_enable"]?["constValue"] != true ||
                (string?)split?["$type"] != "Beyond_Gameplay_Actions_Split" ||
                (string?)open?["_eventName"]?["constValue"] != callback ||
                (bool?)open?["_waitForCallback"] != true || (bool?)open?["_withEventArgs"] != false)
                throw new InvalidDataException($"Marble {id} changed its authored trigger and opening callback.");

            return new JObject
            {
                ["rankScript"] = rankScriptId, ["volume"] = (int)volume!["slotId"]!,
                ["volumeCenter"] = new JArray(box.Center), ["volumeRotation"] = new JArray(box.Rotation),
                ["volumeHalf"] = new JArray(box.Half),
                ["opening"] = callback, ["palecore"] = palecoreId, ["palecoreLevel"] = (int)enemy!["level"]!,
            };
        }

        private static (float[] Center, float[] Rotation, float[] Half) MarbleTriggerBox(JToken? volume)
        {
            // LevelScriptTriggerVolumeOverlapUnit initializes the box with size * 0.5
            // and checks the transformed leader sphere against it.
            var shape = Only(volume?["shapeList"]);
            if ((int?)volume?["slotId"] != 80001 || (int?)volume?["triggerCountLimit"] != 1 ||
                (int?)volume?["exitShapeStartIndex"] != -1 || (bool?)volume?["waitSrvRes"] != false ||
                (bool?)volume?["enterCheckOnGround"] != false || (bool?)volume?["triggerOnPole"] != false ||
                (bool?)volume?["usePointCheck"] != false || (int?)shape?["shapeType"] != 1 ||
                shape?["position"] is not JObject position || shape["rotation"] is not JObject rotationData ||
                shape["size"] is not JObject sizeData)
                throw new InvalidDataException("Marble's one-shot leader box changed its trigger behavior or shape.");

            var center = CommVector(position);
            var rotation = CommVector(rotationData);
            var half = CommVector(sizeData).Select(size => size * 0.5f).ToArray();
            if (center.Any(value => !float.IsFinite(value)) || rotation.Any(value => !float.IsFinite(value)) ||
                half.Any(value => !float.IsFinite(value) || value <= 0))
                throw new InvalidDataException("Marble's leader box has invalid coordinates, rotation or extents.");
            return (center, rotation, half);
        }

        private static JObject MarbleRankTwoFinish(string tables, string json, JToken region, JToken sharedScript, string id, string? rankThree)
        {
            const ulong palesentId = 17500000004;
            const string phaseEvent = "#7890a357";
            const string phaseAction = "40b58daf";

            var stage = Read(Path.Combine(tables, "DungeonTable.json"))[id];
            var instance = Read(Path.Combine(json, "GameplayConfig", "SubGameInstanceDataTable.json"))["dataTable"]?[id];
            var enemy = (region["enemies"] as JArray)?.SingleOrDefault(row => (ulong?)row["levelLogicId"] == palesentId);
            var scriptDir = Path.Combine(json, "LevelScriptData", MarbleArena);
            var rankScript = Data(Path.Combine(scriptDir, MarbleRankTwoScript + ".json"));
            var taskId = (string?)Only(instance?["mainTasks"])?["taskId"];
            var task = Pairs(rankScript["taskMap"], scriptDir).SingleOrDefault(row => row.Key == taskId).Value;
            var conditionRow = Only(task?["conditionDict"]);
            var clearCondition = (string?)conditionRow?[0];
            var condition = conditionRow?[1]?["condition"];
            if ((string?)enemy?["entityDataIdKey"] != "eny_0052_palesent" || (int?)enemy?["level"] != 80 ||
                (int?)enemy?["createState"] != 1 || (string?)Only(stage?["enemyIds"]) != "eny_0052_palesent" ||
                (int?)Only(stage?["enemyLevels"]) != 80 || (bool?)instance?["hasTimer"] != true ||
                (bool?)instance?["hasTimeLimit"] != false || taskId != "048bb2fa" || clearCondition != "a2309e82" ||
                (bool?)task?["needManualCheck"] != false || (bool?)conditionRow?[1]?["isMainObjective"] != true ||
                (string?)condition?["$type"] != "Beyond_Gameplay_CheckMonsterKilled" ||
                (ulong?)Only(condition?["_enemyIds"]?["constValue"])?["logicId"] != palesentId ||
                (int?)condition?["_targetValue"]?["constValue"] != 1)
                throw new InvalidDataException("Marble rank II changed its Palesent, timer or terminal task.");

            ValidateMarbleHandoff(sharedScript, MarbleRankTwoPalecore, palesentId, phaseEvent, phaseAction);

            var mechanics = Read(Path.Combine(tables, "GameMechanicTable.json"));
            var nextConditionId = (string?)Only(mechanics[rankThree ?? ""]?["conditionIds"]);
            var nextCondition = Read(Path.Combine(tables, "GameMechanicConditionTable.json"))[nextConditionId ?? ""];
            var reward = (string?)stage?["firstPassRewardId"];
            var rewardRow = Read(Path.Combine(tables, "RewardTable.json"))[reward ?? ""];
            if (rankThree != "dung01_bossrush03_03" || (int?)nextCondition?["conditionType"] != 5031 ||
                (string?)nextCondition?["gameMechanicsId"] != rankThree ||
                (string?)Only(Only(nextCondition?["parameter"])?["valueStringList"]) != id ||
                (int?)nextCondition?["progressToCompare"] != 1 ||
                (int?)stage?["hunterModeCostStamina"] != 0 || !string.IsNullOrEmpty((string?)stage?["hunterModeRewardId"]) ||
                !string.IsNullOrEmpty((string?)stage?["rewardId"]) ||
                reward != (string?)mechanics[id]?["firstPassRewardId"] ||
                rewardRow?["itemBundles"] is not JArray { Count: 6 } bundles ||
                bundles.Any(item => (int?)item["count"] is not > 0) ||
                rewardRow["probItemBundles"] is not JArray { Count: 0 })
                throw new InvalidDataException("Marble rank II changed its first-pass bundle or rank-III prerequisite.");

            return new JObject
            {
                ["palesent"] = palesentId, ["palesentLevel"] = (int)enemy!["level"]!,
                ["phaseEvent"] = phaseEvent, ["phaseAction"] = phaseAction,
                ["clearTask"] = taskId, ["clearCondition"] = clearCondition, ["firstReward"] = reward,
                ["nextRank"] = rankThree, ["nextCondition"] = nextConditionId,
            };
        }

        private static JObject MarbleRankThreeFinish(string tables, string json, JToken region, JToken sharedScript, string id)
        {
            const ulong palesentId = 17500000007;
            const string phaseEvent = "#5080f925";
            const string phaseAction = "7c464a10";
            var stage = Read(Path.Combine(tables, "DungeonTable.json"))[id];
            var mechanics = Read(Path.Combine(tables, "GameMechanicTable.json"))[id];
            var instance = Read(Path.Combine(json, "GameplayConfig", "SubGameInstanceDataTable.json"))["dataTable"]?[id];
            var enemy = (region["enemies"] as JArray)?.SingleOrDefault(row => (ulong?)row["levelLogicId"] == palesentId);
            var scriptDir = Path.Combine(json, "LevelScriptData", MarbleArena);
            var rankScript = Data(Path.Combine(scriptDir, MarbleRankThreeScript + ".json"));
            var taskId = (string?)Only(instance?["mainTasks"])?["taskId"];
            var task = Pairs(rankScript["taskMap"], scriptDir).SingleOrDefault(row => row.Key == taskId).Value;
            var conditionRow = Only(task?["conditionDict"]);
            var clearCondition = (string?)conditionRow?[0];
            var condition = conditionRow?[1]?["condition"];
            if ((string?)enemy?["entityDataIdKey"] != "eny_0052_palesent" || (int?)enemy?["level"] != 90 ||
                (int?)enemy?["createState"] != 1 || (string?)Only(stage?["enemyIds"]) != "eny_0052_palesent" ||
                (int?)Only(stage?["enemyLevels"]) != 90 || (bool?)instance?["hasTimer"] != true ||
                (bool?)instance?["hasTimeLimit"] != false || taskId != "0edb58ad" || clearCondition != "cc324eea" ||
                (bool?)task?["needManualCheck"] != false || (bool?)conditionRow?[1]?["isMainObjective"] != true ||
                (string?)condition?["$type"] != "Beyond_Gameplay_CheckMonsterKilled" ||
                (ulong?)Only(condition?["_enemyIds"]?["constValue"])?["logicId"] != palesentId ||
                (int?)condition?["_targetValue"]?["constValue"] != 1)
                throw new InvalidDataException("Marble rank III changed its Palesent, timer or terminal task.");

            ValidateMarbleHandoff(sharedScript, MarbleRankThreePalecore, palesentId, phaseEvent, phaseAction);

            var reward = (string?)stage?["firstPassRewardId"];
            var rewardRow = Read(Path.Combine(tables, "RewardTable.json"))[reward ?? ""];
            var hunterReward = (string?)stage?["hunterModeRewardId"];
            if (reward != (string?)mechanics?["firstPassRewardId"] ||
                string.IsNullOrEmpty(hunterReward) || hunterReward != (string?)mechanics?["hunterModeRewardId"] ||
                (int?)stage?["hunterModeCostStamina"] is not > 0 || hunterReward == reward ||
                !string.IsNullOrEmpty((string?)stage?["rewardId"]) ||
                rewardRow?["itemBundles"] is not JArray { Count: 3 } bundles ||
                bundles.Any(item => (int?)item["count"] is not > 0) ||
                rewardRow["probItemBundles"] is not JArray { Count: 0 })
                throw new InvalidDataException("Marble rank III changed its first-pass or separate Hunter Mode reward.");

            return new JObject
            {
                ["palesent"] = palesentId, ["palesentLevel"] = (int)enemy!["level"]!,
                ["phaseEvent"] = phaseEvent, ["phaseAction"] = phaseAction,
                ["clearTask"] = taskId, ["clearCondition"] = clearCondition, ["firstReward"] = reward,
            };
        }

        private static void ValidateMarbleHandoff(JToken sharedScript, ulong palecore, ulong palesent, string phaseEvent, string phaseAction)
        {
            var sharedMap = sharedScript["actionMap"]?["dataMap"];
            var sharedNodes = ((JArray?)sharedMap?["actionList"] ?? new JArray()).ToDictionary(row => (int)row["_ID"]!);
            var headers = (JArray?)sharedMap?["headerList"] ?? new JArray();
            var death = headers.SingleOrDefault(row => (string?)row["$type"] == "Beyond_Gameplay_Actions_LevelEvent_OnSpecificEntityDie" &&
                (ulong?)row["_filterEntity"]?["constValue"]?["logicId"] == palecore);
            JToken? SharedNode(int? id) => id is int row && sharedNodes.TryGetValue(row, out var node) ? node : null;
            var phaseSplit = SharedNode((int?)death?["_nextID"]);
            var phaseNode = SharedNode((int?)Only(phaseSplit?["_idList"]));
            var playsTransition = false;
            for (var step = 0; step < 8 && phaseNode != null; step++)
            {
                if ((string?)phaseNode["$type"] == "Beyond_Gameplay_Actions_PlayCutsceneAction" &&
                    (string?)phaseNode["_cutsceneId"]?["constValue"] == "cutscene_e3m5_2" &&
                    (bool?)phaseNode["_shouldWaitForFinish"]?["constValue"] == true) playsTransition = true;
                if ((string?)phaseNode["$type"] == "Beyond_Gameplay_Actions_CallServer") break;
                phaseNode = SharedNode((int?)phaseNode["_nextID"]);
            }
            var finish = headers.SingleOrDefault(row => (string?)row["$type"] == "Beyond_Gameplay_Actions_LevelEvent_OnTeleportFinish" &&
                (string?)row["actionId"]?["constValue"] == phaseAction);
            var show = SharedNode((int?)finish?["_nextID"]);
            var waitForEnemy = SharedNode((int?)SharedNode((int?)show?["_nextID"])?["_nextID"]);
            if ((string?)phaseSplit?["$type"] != "Beyond_Gameplay_Actions_Split" || !playsTransition ||
                (string?)phaseNode?["_eventName"]?["constValue"] != phaseEvent ||
                (bool?)phaseNode?["_waitForCallback"] != true || (bool?)phaseNode?["_withEventArgs"] != false ||
                (string?)waitForEnemy?["$type"] != "Beyond_Gameplay_Actions_WaitForEntityStart" ||
                (ulong?)waitForEnemy?["_target"]?["constValue"]?["logicId"] != palesent)
                throw new InvalidDataException("Marble's Palecore defeat, phase callback or Palesent finish action changed.");
        }
    }
}

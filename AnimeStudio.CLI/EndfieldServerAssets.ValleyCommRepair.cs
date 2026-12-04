#nullable enable
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private const string CommBoardQuest = "e1m3_q#44";
        private const string CommFixedQuest = "e1m3_q#45";
        private const string CommRepairBridge = "e1m3_q#65";
        private const string CommFixedProperty = "comm_fixed";

        internal static JObject ValleyCommRepair(string jsonDir)
        {
            const string missionId = "e1m3";
            const string levelId = "map01_lv001";
            const string boardCondition = "5b7e1e0a";
            const string fixedCondition = "a38a8398";
            const ulong boardActorId = 2100130040;
            const ulong terminalActorId = 2100130029;
            const ulong scriptId = 2100130002;
            const string boardTemplate = "int_fix_empty";
            const string terminalTemplate = "int_001_comm_terminal";
            var result = new JObject { ["route"] = JValue.CreateNull() };
            var missionPath = Path.Combine(jsonDir, "MissionRuntimeAsset", missionId + ".json");
            if (!File.Exists(missionPath)) return result;

            var mission = Data(missionPath);
            var quests = Pairs(mission["questDic"], missionPath).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var path = (mission["mainPathQuests"] as JArray)?.Values<string>().ToArray() ?? Array.Empty<string>();
            if (!quests.ContainsKey(CommBoardQuest) && !quests.ContainsKey(CommFixedQuest) && !path.Contains(CommBoardQuest) && !path.Contains(CommFixedQuest))
                return result;

            var start = Array.IndexOf(path, ValleyCommIntroQuest);
            if ((string?)mission["missionId"] != missionId || (string?)mission["levelId"] != levelId || (int?)mission["scope"] != 0 ||
                start < 0 || !path.Skip(start).Take(4).SequenceEqual(new[] { ValleyCommIntroQuest, CommBoardQuest, CommRepairBridge, CommFixedQuest }) ||
                !quests.ContainsKey(ValleyCommIntroQuest) || !quests.TryGetValue(CommRepairBridge, out var bridge) ||
                (string?)bridge["questId"] != CommRepairBridge || (int?)bridge["objectiveConditionNum"] != 0 ||
                bridge["objectiveList"] is not JArray { Count: 0 } || (string?)bridge["rewardId"] != "" || (bool?)bridge["overrideLevelId"] != false ||
                (string?)Only(bridge["prevQuestIdList"]) != CommBoardQuest)
                throw new InvalidDataException("The comm station repair no longer follows the authored introduction, board objective and empty bridge.");

            var board = Objective(CommBoardQuest, ValleyCommIntroQuest, boardCondition, ServerPlaceholder);
            var fixedObjective = Objective(CommFixedQuest, CommRepairBridge, fixedCondition, "Beyond.Gameplay.CheckLevelScriptPropertyBool, Gameplay.Beyond");
            var tracker = Only(board["trackingInfoList"]);
            if ((int?)board["condition"]?["_comparer"]?["constValue"] != 0 || (int?)board["condition"]?["_progressToCompare"]?["constValue"] != 1 ||
                (string?)tracker?["$type"] != "Beyond.Gameplay.EntityTrackingInfo, Gameplay.Beyond" || (bool?)tracker["useFilterCondition"] != false ||
                (string?)tracker["sceneId"] != levelId || (bool?)tracker["trackScriptEntity"] != false || (ulong?)tracker["entityLogicId"] != boardActorId % 100000000)
                throw new InvalidDataException("The comm station board objective no longer tracks its authored repair actor.");
            var repaired = fixedObjective["condition"]!;
            if ((string?)repaired["_mapId"]?["constValue"] != levelId || (ulong?)repaired["_scriptId"]?["constValue"]?["scriptId"] != scriptId ||
                (string?)repaired["_key"]?["constValue"] != CommFixedProperty || (bool?)repaired["_value"]?["constValue"] != true ||
                (int?)repaired["_comparer"]?["constValue"] != 0)
                throw new InvalidDataException("The comm station repair objective no longer waits for the authored script property.");

            var scene = Data(Path.Combine(jsonDir, "LevelConfig", levelId + ".json"));
            var layer = Data(Path.Combine(jsonDir, "LevelData", levelId, levelId + "_lv_data_sub_e1m3.json"));
            if ((string?)scene["m_id"] != levelId || (int?)scene["m_scope"] != 1 || (int?)scene["m_idNum"] != 21 ||
                (bool?)scene["m_isDimensionLevel"] != false || (string?)layer["sceneId"] != levelId || (int?)layer["levelIdNum"] != 21)
                throw new InvalidDataException("The comm station repair actors no longer belong to Valley MAIN scene 21.");
            var sceneId = (int)scene["m_idNum"]!;
            var registry = Data(Path.Combine(jsonDir, "GameplayConfig", "WorldEntityRegistry.json"))["worldEntityBriefInfos"];
            var placedBoard = Placed(boardActorId, boardTemplate, 1);
            _ = Placed(terminalActorId, terminalTemplate, 0);
            var locks = (layer["interactiveLockData"] as JArray)?.SingleOrDefault(row => (ulong?)row["logicIdGlobal"] == boardActorId);
            var minigame = Only(locks?["locks"]);
            var boardIds = minigame?["miniGameIds"] as JArray;
            var observer = (placedBoard["componentProperties"] as JArray)?.SingleOrDefault(row => (int?)row[0] == 0)?[1];
            var radius = (observer as JArray)?.SingleOrDefault(row => (string?)row["key"] == "radius")?["value"];
            if ((int?)minigame?["unlockType"] != 2 || (int?)minigame["interactiveId"] != 0 ||
                boardIds == null || !boardIds.Values<string>().SequenceEqual(new[] { "M01L01_guide01", "M01L01_guide02" }) ||
                !BitProperty(placedBoard["properties"], "auto_destroy", 1, 1) || (int?)radius?["type"] != 5 ||
                (int?)Only(radius["valueArray"])?["valueBit64"] is not int radiusBits || !float.IsFinite(BitConverter.Int32BitsToSingle(radiusBits)) ||
                BitConverter.Int32BitsToSingle(radiusBits) <= 0)
                throw new InvalidDataException("The comm station repair no longer has its authored two-board lock and interaction radius.");

            var terminal = Data(Path.Combine(jsonDir, "Interactive", "InteractiveData", "data_" + terminalTemplate + ".json"));
            var terminalKey = Pairs(terminal["propertyKeyToIdMap"], terminalTemplate).SingleOrDefault(row => row.Key == "fixed").Value;
            var animation = terminal["dataMap"];
            var onFixed = (animation?["headerList"] as JArray)?.SingleOrDefault(row =>
                (string?)row["$type"] == "Beyond_Gameplay_Actions_EntityEvent_OnSavePropertyChanged" && (string?)BppcScriptConstant(row, "_propertyKey") == "fixed");
            var animator = (animation?["actionList"] as JArray)?.SingleOrDefault(row => (int?)row["_ID"] == (int?)onFixed?["_nextID"]);
            if ((string?)terminal["id"] != terminalTemplate || (int?)terminalKey != 1 || !BitProperty(terminal["saveProperties"], "fixed", 1, 0) ||
                (string?)animator?["$type"] != "Beyond_Gameplay_Actions_SetAnimatorBool")
                throw new InvalidDataException("The comm station terminal no longer restores its authored fixed animation property.");

            var script = LoadValleyStoryScript(jsonDir, levelId, sceneId, scriptId, out var brief);
            var scriptKey = (brief["propertyIdToKeyMap"] as JArray)?.SingleOrDefault(row => (string?)row[1] == CommFixedProperty);
            if ((int?)brief["maxStage"] != 1 || (long?)brief["dataPath"]?["hash"] != 2525022821862485520L ||
                (ulong?)Only(brief["interactiveActiveRiskEntityIdList"]) != terminalActorId || (int?)scriptKey?[0] != 1 ||
                !BitProperty(brief["properties"], CommFixedProperty, 1, 0) || !CommRepairTaskReady(script))
                throw new InvalidDataException("The comm station repair script no longer owns its initially false property and visual terminal.");
            var (entry, finish, cutscene) = CommRepairActions(script, scriptId);
            result["route"] = new JObject
            {
                ["missionId"] = missionId, ["sceneId"] = sceneId,
                ["boardQuestId"] = CommBoardQuest, ["boardConditionId"] = boardCondition, ["boardPredecessor"] = ValleyCommIntroQuest,
                ["boardActorId"] = boardActorId, ["boardPosition"] = new JArray(CommVector(placedBoard["position"])),
                ["radius"] = BitConverter.Int32BitsToSingle(radiusBits), ["boardIds"] = boardIds.DeepClone(),
                ["fixedQuestId"] = CommFixedQuest, ["fixedConditionId"] = fixedCondition, ["fixedPredecessor"] = CommRepairBridge,
                ["scriptId"] = scriptId, ["scriptPropertyId"] = (int)scriptKey[0]!, ["terminalActorId"] = terminalActorId,
                ["terminalPropertyId"] = (int)terminalKey!, ["startEvent"] = entry, ["finishEvent"] = finish, ["cutsceneId"] = cutscene,
            };
            return result;

            JToken Objective(string id, string predecessor, string condition, string type)
            {
                quests.TryGetValue(id, out var quest);
                var objective = Only(quest?["objectiveList"]);
                if ((string?)quest?["questId"] != id || (bool?)quest["overrideLevelId"] != false || (string?)quest["rewardId"] != "" ||
                    (int?)quest["objectiveConditionNum"] != 1 || (string?)Only(quest["prevQuestIdList"]) != predecessor ||
                    !MainCondition(objective?["condition"], condition, type))
                    throw new InvalidDataException($"The comm station quest {id} no longer has its authored MAIN objective and predecessor.");
                return objective!;
            }

            JToken Placed(ulong id, string template, int createState)
            {
                var row = (layer["interactives"] as JArray)?.SingleOrDefault(value => (ulong?)value["levelLogicId"] == id);
                var world = registry?[id.ToString(CultureInfo.InvariantCulture)];
                var progress = row?["progressLockCondition"];
                if ((string?)row?["entityDataIdKey"] != template || (int?)row["entityType"] != 32 || (int?)row["createState"] != createState ||
                    (bool?)row["isClientOnly"] != false || (bool?)row["isLocked"] != false || (ulong?)row["belongLevelScriptId"] != 0 ||
                    (string?)progress?["$type"] != "Beyond_Gameplay_SimpleConditionCheckMissionState" ||
                    (string?)progress["missionId"] != "e1m2" || (int?)progress["compareOperator"] != 0 || (int?)progress["compareTarget"] != 3 ||
                    (string?)world?["detailId"] != template || (int?)world["entityType"] != 32 ||
                    !CommVectorMatches(CommVector(row["position"]), CommVector(world["position"])))
                    throw new InvalidDataException($"The comm station actor {id} no longer matches its placed template, position and mission gate.");
                return row;
            }
        }

        internal static (string Entry, string Finish, string Cutscene) CommRepairActions(JToken script, ulong scriptId)
        {
            const string entry = "#d7eee1d5";
            const string finish = "#04f62301";
            const string cutscene = "cutscene_e1m3_2";
            var map = script["actionMap"]?["dataMap"];
            var header = (map?["headerList"] as JArray)?.SingleOrDefault(row => (string?)BppcScriptConstant(row, "_eventKey") == entry);
            var getter = (map?["getterList"] as JArray)?.SingleOrDefault(row => (int?)row["_ID"] == 0);
            var nodes = (map?["actionList"] as JArray)?.ToDictionary(row => (int)row["_ID"]!);
            if ((ulong?)script["scriptId"] != scriptId || (int?)script["startType"] != 1 ||
                !Scoped(header, "ScriptEvent_OnCustomEvent", current: false) || (int?)header?["_ID"] != 43 || (int?)header["_nextID"] != 1 ||
                (int?)header["_triggerActiveDuring"] != 0 || (int?)header["_triggerTarget"] != 0 || (bool?)header["_filterMode"] != false ||
                (bool?)BppcScriptConstant(header, "_validate") != true || !Scoped(getter, "GetterBool", current: false) ||
                (int?)getter?["_value"]?["paramSource"] != 300 || (string?)getter["_value"]?["path"] != CommFixedProperty ||
                !Step(1, "CheckBoolIfFalse", 2) || (int?)Node(1)?["_value"]?["paramSource"] != -1 || (int?)Node(1)?["_value"]?["idRef"] != 0 ||
                !Step(2, "StartLevelCustomPerformance", 8) || !Step(8, "BlackScreenFadeIn", 9) || !Step(9, "WaitForSeconds", 10) ||
                !Step(10, "BlackScreenFadeOut", 11) || !Step(11, "PlayCutsceneAction", 12) ||
                (string?)BppcScriptConstant(Node(11), "_cutsceneId") != cutscene || (bool?)BppcScriptConstant(Node(11), "_shouldWaitForFinish") != true ||
                !Step(12, "BlackScreenFadeIn", 3) || !Step(3, "ExitLevelCustomPerformance", 4) || !Step(4, "CallServer", -1) ||
                (string?)BppcScriptConstant(Node(4), "_eventName") != finish || (string?)Node(4)?["_uid"] != "04f62301" ||
                (bool?)Node(4)?["_waitForCallback"] != true || (bool?)Node(4)?["_withEventArgs"] != false || (bool?)Node(4)?["_useCustomEvent"] != false)
                throw new InvalidDataException("The comm station repair must wait for its authored cutscene before the argument-free terminal callback.");

            return ((string)BppcScriptConstant(header, "_eventKey")!, (string)BppcScriptConstant(Node(4), "_eventName")!, (string)BppcScriptConstant(Node(11), "_cutsceneId")!);

            JToken? Node(int id) => nodes?.TryGetValue(id, out var node) == true ? node : null;
            bool Step(int id, string type, int next) => Scoped(Node(id), type, current: true) && (int?)Node(id)?["_nextID"] == next;
            static bool Scoped(JToken? node, string type, bool current) => (string?)node?["$type"] == "Beyond_Gameplay_Actions_" + type &&
                (int?)node["scopeMask"] == 1 && (bool?)node["useCurrentScope"] == current && (bool?)node["useGraphScope"] == true;
        }

        private static bool CommRepairTaskReady(JToken script)
        {
            const string taskId = "f026faca";
            var task = Pairs(script["taskMap"], taskId).SingleOrDefault(row => row.Key == taskId).Value;
            if ((bool?)task?["needManualCheck"] != false || (int?)task["taskType"] != 0 || task["conditionDict"] is not JArray { Count: 3 })
                return false;
            var conditions = Pairs(task["conditionDict"], taskId).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var both = Condition("653a551c", "CombineCondition", main: true);
            var board = Condition("b066b71f", "CheckQuestState", main: false);
            var awaitingRepair = Condition("3185a3a2", "CheckLevelScriptPropertyBool", main: false);
            return (string?)both?["conditionEvalString"] == "{0} and {1}" &&
                (string?)BppcScriptConstant(board, "_questId") == CommBoardQuest && (int?)BppcScriptConstant(board, "_targetQuestState") == 3 &&
                (int?)BppcScriptConstant(board, "_comparer") == 0 && (string?)BppcScriptConstant(awaitingRepair, "_key") == CommFixedProperty &&
                (bool?)BppcScriptConstant(awaitingRepair, "_value") == false && (int?)BppcScriptConstant(awaitingRepair, "_comparer") == 0 &&
                (int?)awaitingRepair?["_mapId"]?["paramSource"] == 1000 && (int?)awaitingRepair["_scriptId"]?["paramSource"] == 1002;

            JToken? Condition(string id, string type, bool main)
            {
                if (!conditions.TryGetValue(id, out var node) || (bool?)node["isMainObjective"] != main ||
                    !MainCondition(node["condition"], id, "Beyond_Gameplay_" + type)) return null;
                return node["condition"];
            }
        }
    }
}

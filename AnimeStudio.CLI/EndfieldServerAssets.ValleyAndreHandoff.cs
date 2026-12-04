#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private const string AndreBasementApproachQuest = "e1m3_q#39";
        private const string AndreBasementQuest = "e1m3_q#22";
        private const string AndreBasementFirstDialogue = "dlg_e1m3_13";
        private const string AndreBasementSecondDialogue = "dlg_e1m3_13d5";

        internal static JObject ValleyAndreHandoff(string tableDir, string jsonDir, string storyDir)
        {
            const string missionId = "e1m3";
            const string levelId = "map01_lv001";
            const string areaId = "e1m3_014";
            const string conditionId = "5317c785";
            const ulong scriptId = 2100130027;
            const int slot = 80001;
            var result = new JObject { ["route"] = JValue.CreateNull() };
            var missionPath = Path.Combine(jsonDir, "MissionRuntimeAsset", missionId + ".json");
            if (!File.Exists(missionPath)) return result;

            var mission = Data(missionPath);
            var quests = Pairs(mission["questDic"], missionPath).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var path = (mission["mainPathQuests"] as JArray)?.Values<string>().ToArray() ?? Array.Empty<string>();
            if (!quests.TryGetValue(AndreBasementQuest, out var quest) && !path.Contains(AndreBasementQuest)) return result;

            var start = Array.IndexOf(path, AndreBasementApproachQuest) - 1;
            var objective = Only(quest?["objectiveList"]);
            var condition = objective?["condition"];
            var tracking = Only(objective?["trackingInfoList"]);
            if ((string?)mission["missionId"] != missionId || (string?)mission["levelId"] != levelId || (int?)mission["scope"] != 0 ||
                start < 0 || !path.Skip(start).Take(3).SequenceEqual(new[] { "e1m3_q#66", AndreBasementApproachQuest, AndreBasementQuest }) ||
                !quests.ContainsKey(AndreBasementApproachQuest) || (string?)quest?["questId"] != AndreBasementQuest ||
                (bool?)quest["overrideLevelId"] != false || (string?)quest["rewardId"] != "" || (int?)quest["objectiveConditionNum"] != 1 ||
                (string?)Only(quest["prevQuestIdList"]) != AndreBasementApproachQuest || !MainCondition(condition, conditionId, ServerPlaceholder) ||
                (int?)condition?["_comparer"]?["constValue"] != 0 || (int?)condition["_progressToCompare"]?["constValue"] != 1 ||
                (string?)tracking?["$type"] != "Beyond.Gameplay.MissionAreaTrackingInfo, Gameplay.Beyond" ||
                (string?)tracking["sceneId"] != levelId || (string?)tracking["missionAreaId"] != areaId || (bool?)tracking["useFilterCondition"] != false)
                throw new InvalidDataException("Andre's basement handoff no longer follows the authored Valley arrival or tracks its own MAIN objective.");

            var scene = Data(Path.Combine(jsonDir, "LevelConfig", levelId + ".json"));
            if ((string?)scene["m_id"] != levelId || (int?)scene["m_scope"] != 1 || (int?)scene["m_idNum"] != 21 ||
                (bool?)scene["m_isDimensionLevel"] != false)
                throw new InvalidDataException("Andre's basement handoff no longer belongs to Valley MAIN scene 21.");
            var sceneId = (int)scene["m_idNum"]!;
            var script = LoadValleyStoryScript(jsonDir, levelId, sceneId, scriptId, out var brief);
            if ((int?)brief["maxStage"] != 1 || (long?)brief["dataPath"]?["hash"] != 4591302742071782681L)
                throw new InvalidDataException("Andre's basement handoff no longer has its authored level script brief.");
            var (communication, terminalEvent) = AndreHandoffActions(script, scriptId, slot);
            var (center, yaw, bounds) = BppcLeaderGeometry(script, slot, expectedShape: 1);
            var remote = Data(Path.Combine(tableDir, "RemoteCommonTable.json"))[communication];
            if (remote?["remoteCommSingleDataList"] is not JArray { Count: > 0 } lines ||
                lines.Select((line, index) => (int?)line["index"] == index + 1 &&
                    ((string?)line["singleId"])?.StartsWith(communication + "_", StringComparison.Ordinal) == true).Any(valid => !valid))
                throw new InvalidDataException("Andre's basement remote communication is missing its authored ordered lines.");

            var registryPath = Path.Combine(jsonDir, "GameplayConfig", "DialogIdTable.json");
            var briefByName = Pairs(Data(registryPath)["dialogBriefInfo"], registryPath).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var registry = DialogIds(registryPath);
            var wanted = new[] { AndreBasementFirstDialogue, AndreBasementSecondDialogue };
            var sources = File.ReadLines(Path.Combine(storyDir, EndfieldStoryGraphs.IndexFile))
                .Where(line => line.Contains(AndreBasementFirstDialogue, StringComparison.Ordinal)).Select(JObject.Parse)
                .Where(row => wanted.Contains((string?)row["asset_name"], StringComparer.Ordinal))
                .ToDictionary(row => (string)row["asset_name"]!, StringComparer.Ordinal);
            var first = Dialogue(AndreBasementFirstDialogue, 118, first: true);
            var second = Dialogue(AndreBasementSecondDialogue, 134, first: false);

            result["route"] = new JObject
            {
                ["missionId"] = missionId, ["questId"] = AndreBasementQuest, ["conditionId"] = (string)condition["uniqueId"]!,
                ["predecessor"] = AndreBasementApproachQuest, ["sceneId"] = sceneId, ["scriptId"] = scriptId, ["slot"] = slot,
                ["center"] = new JArray(center), ["yaw"] = yaw, ["half"] = bounds["box"]!.DeepClone(),
                ["firstDialogue"] = first, ["remoteCommId"] = communication, ["secondDialogue"] = second, ["terminalEvent"] = terminalEvent,
            };
            return result;

            JObject Dialogue(string name, int expectedId, bool first)
            {
                if (!briefByName.TryGetValue(name, out var info) || (string?)info["dialogId"] != name || (int?)info["dialogType"] != 2 ||
                    info["npcProxyIds"] is not (null or { Type: JTokenType.Null } or JArray { Count: 0 }) ||
                    !sources.TryGetValue(name, out var source) || (int?)registry["dialogs"]?[name] != expectedId)
                    throw new InvalidDataException($"Andre's basement dialogue {name} no longer has its scripted, proxy-free registry binding.");
                var (options, finish) = AndreHandoffDialogue(ReadDialogueGraph(storyDir, source), registry["options"]!, first);
                return new JObject { ["dialogId"] = (int)registry["dialogs"]![name]!, ["finishId"] = finish, ["options"] = new JArray(options) };
            }
        }

        internal static (string RemoteCommId, string TerminalEvent) AndreHandoffActions(JToken script, ulong scriptId, int slot)
        {
            var map = script["actionMap"]?["dataMap"];
            var header = Only(map?["headerList"]);
            if ((ulong?)script["scriptId"] != scriptId || (int?)script["startType"] != 1 ||
                !Action(header, "ScriptEvent_OnLeaderEnterTriggerVolume", 4, 5, current: false) ||
                (bool?)header?["_filterMode"] != true || (int?)header["_triggerTarget"] != 0 ||
                (bool?)BppcScriptConstant(header, "_validate") != true || (int?)BppcScriptConstant(header, "_triggerSlotIdFilter") != slot ||
                map?["actionList"] is not JArray { Count: 4 } actions ||
                !WaitingDialogue(actions[0], 5, 6, AndreBasementFirstDialogue) ||
                !Action(actions[1], "PlayRemoteComm", 6, 7) || (string?)BppcScriptConstant(actions[1], "_remoteCommId") is not "remotecomm_e1m3_3" ||
                !WaitingDialogue(actions[2], 7, 8, AndreBasementSecondDialogue) || !Action(actions[3], "CallServer", 8, -1) ||
                (string?)actions[3]["_uid"] != "ad503cc2" || (bool?)actions[3]["_waitForCallback"] != true ||
                (bool?)actions[3]["_useCustomEvent"] != false || (bool?)actions[3]["_withEventArgs"] != false ||
                (string?)BppcScriptConstant(actions[3], "_eventName") is not "#ad503cc2")
                throw new InvalidDataException("Andre's basement script no longer waits on both dialogues, the remote communication, and its terminal server callback.");

            return ((string)BppcScriptConstant(actions[1], "_remoteCommId")!, (string)BppcScriptConstant(actions[3], "_eventName")!);

            static bool WaitingDialogue(JToken node, int id, int next, string name) => Action(node, "StartDialogAction", id, next) &&
                (string?)BppcScriptConstant(node, "_dialogId") == name && (bool?)BppcScriptConstant(node, "_shouldWaitForFinish") == true;

            static bool Action(JToken? node, string type, int id, int next, bool current = true) =>
                (string?)node?["$type"] == "Beyond_Gameplay_Actions_" + type && (int?)node["_ID"] == id && (int?)node["_nextID"] == next &&
                (int?)node["scopeMask"] == 1 && (bool?)node["useCurrentScope"] == current && (bool?)node["useGraphScope"] == true;
        }

        internal static (int[] Options, int Finish) AndreHandoffDialogue(JObject graph, JToken numbers, bool first)
        {
            if (first)
            {
                const string firstOption = "option_dlg_e1m3_13_0d5_001";
                const string secondOption = "option_dlg_e1m3_13_1_001";
                string[] types = ["TransitionNode", "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TreeOptionNode",
                    "TransitionNode", "TreeTrunkNode", "TreeTrunkNode", "TransitionNode", "TreeOptionNode", "TreeFinishNode", "TreeExActorNode",
                    "TreeExActorNode", "TreeExActorNode", "TreeExActorNode", "TreeExActorNode", "TreeExActorNode", "TreeExActorNode", "TreeExActorNode",
                    "TreeExSummaryNode"];
                (string?, string?)[] edges = [("0", "1"), ("1", "2"), ("1", "18"), ("1", "19"), ("1", "20"), ("2", "3"), ("2", "16"),
                    ("2", "17"), ("3", "4"), ("3", "15"), ("4", "5"), ("4", "12"), ("4", "13"), ("4", "14"), ("5", "6"), ("6", "7"),
                    ("7", "8"), ("8", "9"), ("9", "10"), ("10", "11")];
                var nodes = RootedDialogueNodes(graph, 2, types, edges, "Andre's first basement dialogue");
                if (!AuthoredDialogueOptions(nodes[5], numbers, (firstOption, 12, 2142)) ||
                    !AuthoredDialogueOptions(nodes[10], numbers, (secondOption, 960, 1149)) || !RefiningFinish(nodes[11], 0))
                    throw new InvalidDataException("Andre's first basement dialogue no longer has its two ordered options and normal finish.");
                return ([(int)numbers[firstOption]!, (int)numbers[secondOption]!], 0);
            }

            const string firstAnswer = "option_dlg_e1m3_13d5_1_001";
            const string secondAnswer = "option_dlg_e1m3_13d5_1_002";
            string[] answerTypes = ["TreeTrunkNode", "TreeTrunkNode", "TransitionNode", "TreeOptionNode", "TransitionNode", "TreeTrunkNode",
                "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TreeFinishNode",
                "TreeExActorNode", "TreeExActorNode", "TransitionNode", "TreeTrunkNode", "TreeExActorNode", "TreeExSummaryNode"];
            (string?, string?)[] answerEdges = [("0", "1"), ("0", "18"), ("1", "2"), ("2", "3"), ("3", "4"), ("3", "15"),
                ("4", "5"), ("5", "6"), ("5", "14"), ("6", "7"), ("7", "8"), ("8", "9"), ("9", "10"), ("10", "11"), ("10", "13"),
                ("11", "12"), ("15", "16"), ("16", "6"), ("16", "17")];
            var answer = RootedDialogueNodes(graph, 2, answerTypes, answerEdges, "Andre's second basement dialogue");
            if (!AuthoredDialogueOptions(answer[3], numbers, (firstAnswer, 17, 257), (secondAnswer, 37, 241)) || !RefiningFinish(answer[12], 0))
                throw new InvalidDataException("Andre's second basement dialogue no longer has two alternative choices leading to the same finish.");
            return ([(int)numbers[firstAnswer]!, (int)numbers[secondAnswer]!], 0);
        }
    }
}

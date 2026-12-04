#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private const string ValleyCommIntroQuest = "e1m3_q#41";
        private const string ValleyCommIntroDialogue = "dlg_e1m3_14";

        internal static JObject ValleyQinHandoff(string jsonDir, string storyDir)
        {
            const string missionId = "e1m3";
            const string levelId = "map01_lv001";
            const string predecessor = "e1m3_q#42";
            const string conditionId = "39ff9200";
            const ulong scriptId = 2100130043;
            const int slot = 80001;
            var result = new JObject { ["route"] = JValue.CreateNull() };
            var missionPath = Path.Combine(jsonDir, "MissionRuntimeAsset", missionId + ".json");
            if (!File.Exists(missionPath)) return result;

            var mission = Data(missionPath);
            var quests = Pairs(mission["questDic"], missionPath).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var path = (mission["mainPathQuests"] as JArray)?.Values<string>().ToArray() ?? Array.Empty<string>();
            if (!quests.TryGetValue(ValleyCommIntroQuest, out var quest) && !path.Contains(ValleyCommIntroQuest)) return result;

            var start = Array.IndexOf(path, predecessor);
            var objective = Only(quest?["objectiveList"]);
            var condition = objective?["condition"];
            var tracking = Only(objective?["trackingInfoList"]);
            if ((string?)mission["missionId"] != missionId || (string?)mission["levelId"] != levelId || (int?)mission["scope"] != 0 ||
                start < 0 || !path.Skip(start).Take(2).SequenceEqual(new[] { predecessor, ValleyCommIntroQuest }) ||
                !quests.ContainsKey(predecessor) || (string?)quest?["questId"] != ValleyCommIntroQuest ||
                (bool?)quest["overrideLevelId"] != false || (string?)quest["rewardId"] != "" || (int?)quest["objectiveConditionNum"] != 1 ||
                (string?)Only(quest["prevQuestIdList"]) != predecessor || !MainCondition(condition, conditionId, ServerPlaceholder) ||
                (int?)condition?["_comparer"]?["constValue"] != 0 || (int?)condition["_progressToCompare"]?["constValue"] != 1 ||
                (string?)tracking?["$type"] != "Beyond.Gameplay.PosTrackingInfo, Gameplay.Beyond" ||
                (string?)tracking["sceneId"] != levelId || (bool?)tracking["useFilterCondition"] != false)
                throw new InvalidDataException("The comm station introduction no longer follows the authored MAIN arrival and position objective.");

            var scene = Data(Path.Combine(jsonDir, "LevelConfig", levelId + ".json"));
            if ((string?)scene["m_id"] != levelId || (int?)scene["m_scope"] != 1 || (int?)scene["m_idNum"] != 21 ||
                (bool?)scene["m_isDimensionLevel"] != false)
                throw new InvalidDataException("The comm station introduction no longer belongs to Valley MAIN scene 21.");
            var sceneId = (int)scene["m_idNum"]!;
            var script = LoadValleyStoryScript(jsonDir, levelId, sceneId, scriptId, out var brief);
            var active = Only(script["activeShapeList"]);
            if ((int?)brief["maxStage"] != 1 || (long?)brief["dataPath"]?["hash"] != 6356146424469772614L ||
                (int?)active?["type"] != 2 || !CommVectorMatches(CommVector(active["offset"]), CommVector(tracking["trackingPos"])))
                throw new InvalidDataException("The comm station introduction's level script no longer matches the quest tracking position.");
            var (travel, validationId, terminalEvent) = CommIntroActions(script, scriptId, slot);
            var (center, yaw, bounds) = BppcLeaderGeometry(script, slot, expectedShape: 1);
            var validation = Data(Path.Combine(jsonDir, "GameplayConfig", "LevelScriptTeleportValidationDataTable.json"))
                ["teleportValidationDatas"]?[validationId];
            var (landingPosition, landingYaw) = CommIntroLanding(travel, validation, levelId, validationId);

            var registryPath = Path.Combine(jsonDir, "GameplayConfig", "DialogIdTable.json");
            var dialogBrief = Pairs(Data(registryPath)["dialogBriefInfo"], registryPath).SingleOrDefault(row => row.Key == ValleyCommIntroDialogue).Value;
            var registry = DialogIds(registryPath);
            var source = File.ReadLines(Path.Combine(storyDir, EndfieldStoryGraphs.IndexFile))
                .Where(line => line.Contains(ValleyCommIntroDialogue, StringComparison.Ordinal)).Select(JObject.Parse)
                .SingleOrDefault(row => (string?)row["asset_name"] == ValleyCommIntroDialogue);
            if (source == null || (string?)dialogBrief?["dialogId"] != ValleyCommIntroDialogue || (int?)dialogBrief["dialogType"] != 2 ||
                dialogBrief["npcProxyIds"] is not (null or { Type: JTokenType.Null } or JArray { Count: 0 }) ||
                (int?)registry["dialogs"]?[ValleyCommIntroDialogue] != 168)
                throw new InvalidDataException("The comm station introduction no longer has its scripted, proxy-free dialogue binding.");

            var optionPaths = CommIntroOptions(ReadDialogueGraph(storyDir, source), registry["options"]!);
            result["route"] = new JObject
            {
                ["missionId"] = missionId, ["questId"] = ValleyCommIntroQuest, ["conditionId"] = (string)condition["uniqueId"]!,
                ["predecessor"] = predecessor, ["sceneId"] = sceneId, ["scriptId"] = scriptId, ["slot"] = slot,
                ["center"] = new JArray(center), ["yaw"] = yaw, ["half"] = bounds["box"]!.DeepClone(),
                ["dialogue"] = new JObject { ["dialogId"] = (int)registry["dialogs"]![ValleyCommIntroDialogue]!, ["finishId"] = 0, ["optionPaths"] = optionPaths },
                ["validationId"] = validationId, ["landingPosition"] = new JArray(landingPosition), ["landingYaw"] = landingYaw,
                ["terminalEvent"] = terminalEvent,
            };
            return result;
        }

        internal static (JToken Travel, string ValidationId, string TerminalEvent) CommIntroActions(JToken script, ulong scriptId, int slot)
        {
            const string validationId = "TpForLs_2100130043_54772412";
            const string terminal = "#8c31e97d";
            var map = script["actionMap"]?["dataMap"];
            var header = Only(map?["headerList"]);
            if ((ulong?)script["scriptId"] != scriptId || (int?)script["startType"] != 1 ||
                !Action(header, "ScriptEvent_OnLeaderEnterTriggerVolume", 4, 5, current: false) ||
                (bool?)header?["_filterMode"] != true || (int?)header["_triggerTarget"] != 0 ||
                (bool?)BppcScriptConstant(header, "_validate") != true || (int?)BppcScriptConstant(header, "_triggerSlotIdFilter") != slot ||
                map?["actionList"] is not JArray { Count: 2 } actions || !Action(actions[0], "StartDialogAndTeleportAction", 5, 6) ||
                (string?)actions[0]["_uid"] != "54772412" || (int?)actions[0]["levelIdStr"]?["paramSource"] != 1000 ||
                (int?)BppcScriptConstant(actions[0], "teleportUIType") != 0 || (string?)BppcScriptConstant(actions[0], "teleportId") != validationId ||
                (string?)BppcScriptConstant(actions[0], "_dialogId") != ValleyCommIntroDialogue || !Action(actions[1], "CallServer", 6, -1) ||
                (string?)actions[1]["_uid"] != "8c31e97d" || (bool?)actions[1]["_waitForCallback"] != true ||
                (bool?)actions[1]["_useCustomEvent"] != false || (bool?)actions[1]["_withEventArgs"] != false ||
                (string?)BppcScriptConstant(actions[1], "_eventName") != terminal)
                throw new InvalidDataException("The comm station introduction must follow its authored leader touch, dialogue, teleport and argument-free terminal callback.");

            return (actions[0], (string)BppcScriptConstant(actions[0], "teleportId")!, (string)BppcScriptConstant(actions[1], "_eventName")!);

            static bool Action(JToken? node, string type, int id, int next, bool current = true) =>
                (string?)node?["$type"] == "Beyond_Gameplay_Actions_" + type && (int?)node["_ID"] == id && (int?)node["_nextID"] == next &&
                (int?)node["scopeMask"] == 1 && (bool?)node["useCurrentScope"] == current && (bool?)node["useGraphScope"] == true;
        }

        internal static (float[] Position, float Yaw) CommIntroLanding(JToken travel, JToken? validation, string levelId, string validationId)
        {
            if ((string?)validation?["id"] != validationId || (ulong?)validation["subDataParentId"] != 2100130000 ||
                (string?)validation["sceneId"] != levelId || (int?)validation["teleportReason"] != 1002 ||
                (int?)validation["uiTypeOut"] != 0 || (float?)validation["deviation"] != 0f)
                throw new InvalidDataException("The comm station introduction is missing its authored reason-1002 teleport validation.");
            var position = CommVector(validation["position"]);
            var rotation = CommVector(validation["rotationEuler"]);
            if (rotation[0] != 0f || rotation[2] != 0f || !CommVectorMatches(position, CommVector(BppcScriptConstant(travel, "position"))) ||
                !CommVectorMatches(rotation, CommVector(BppcScriptConstant(travel, "rotationEuler"))))
                throw new InvalidDataException("The comm station action and teleport validation disagree about the authored landing pose.");
            return (position, rotation[1]);
        }

        internal static JArray CommIntroOptions(JObject graph, JToken numbers)
        {
            string[] types = ["TreeTrunkNode", "TreeTrunkNode", "TreeExActorNode", "TreeExActorNode", "TreeExActorNode", "TreeTrunkNode",
                "TreeExActorNode", "TreeExActorNode", "TreeTrunkNode", "TreeTrunkNode", "TransitionNode", "TreeOptionNode", "TreeTrunkNode",
                "TreeExActorNode", "TreeTrunkNode", "TransitionNode", "TreeOptionNode", "TransitionNode", "TreeTrunkNode", "TreeTrunkNode",
                "TreeTrunkNode", "TransitionNode", "TreeOptionNode", "TransitionNode", "TreeTrunkNode", "TransitionNode", "TreeOptionNode",
                "TransitionNode", "TransitionNode", "TreeTrunkNode", "TreeTrunkNode", "TreeFinishNode", "TreeExActorNode", "TreeExActorNode",
                "TreeExActorNode", "TreeExActorNode", "TreeExActorNode", "TreeExActorNode", "TreeExActorNode", "TreeExActorNode", "TreeExSummaryNode"];
            (string?, string?)[] edges = [("0", "1"), ("0", "40"), ("1", "2"), ("1", "3"), ("1", "4"), ("1", "5"), ("5", "6"),
                ("5", "7"), ("5", "8"), ("8", "9"), ("9", "10"), ("9", "38"), ("9", "39"), ("10", "11"), ("11", "12"), ("12", "13"),
                ("12", "14"), ("14", "15"), ("14", "37"), ("15", "16"), ("16", "17"), ("17", "18"), ("18", "19"), ("19", "20"),
                ("20", "21"), ("20", "35"), ("20", "36"), ("21", "22"), ("22", "23"), ("23", "24"), ("24", "25"), ("24", "34"),
                ("25", "26"), ("26", "27"), ("26", "27"), ("27", "28"), ("28", "29"), ("29", "30"), ("29", "33"), ("30", "31"), ("30", "32")];
            var nodes = RootedDialogueNodes(graph, 2, types, edges, "The comm station introduction");
            const string first = "option_dlg_e1m3_14_1_001";
            const string second = "option_dlg_e1m3_14_1d5_001";
            const string third = "option_dlg_e1m3_14_1d7_001";
            const string a = "option_dlg_e1m3_14_2_001";
            const string b = "option_dlg_e1m3_14_2_002";
            if (!AuthoredDialogueOptions(nodes[11], numbers, (first, 4823, 137)) || !AuthoredDialogueOptions(nodes[16], numbers, (second, 4824, 2062)) ||
                !AuthoredDialogueOptions(nodes[22], numbers, (third, 4822, 2063)) ||
                !AuthoredDialogueOptions(nodes[26], numbers, (a, 963, 16), (b, 966, 1150)) || !RefiningFinish(nodes[31], 0))
                throw new InvalidDataException("The comm station introduction no longer has three ordered choices and two alternative answers with the same ordinary finish.");

            return new JArray(Path(a), Path(b));
            JArray Path(string last) => new((int)numbers[first]!, (int)numbers[second]!, (int)numbers[third]!, (int)numbers[last]!);
        }

        private static float[] CommVector(JToken? value)
        {
            var coordinates = new[] { "x", "y", "z" }.Select(axis => (float?)value?[axis] ?? float.NaN).ToArray();
            return coordinates.All(float.IsFinite) ? coordinates : throw new InvalidDataException("The comm station introduction has an invalid position or rotation.");
        }

        private static bool CommVectorMatches(float[] left, float[] right) => left.Zip(right).All(pair => MathF.Abs(pair.First - pair.Second) < 0.001f);
    }
}

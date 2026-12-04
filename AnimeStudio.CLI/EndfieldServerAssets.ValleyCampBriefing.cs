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
        private const string ValleyCampMission = "e1m6";
        private const string ValleyCampArrivalQuest = "e1m6_q#0d5";
        private const string ValleyCampBriefingQuest = "e1m6_q#1";
        private const string ValleyCampFightQuest = "e1m6_q#2";
        private const string ValleyCampBriefingCondition = "641d1492";
        private const string ValleyCampFightCondition = "c96bf77e";
        private const string ValleyCampBriefingDialogue = "dlg_e1m6_1";
        private const string ValleyCampBriefingEvent = "#63ab9c1c";
        private const ulong ValleyCampBriefingScript = 200000064;
        private const int ValleyCampDoneProperty = 1;
        private static readonly (ulong LogicId, string Template, int Level)[] ValleyCampEnemies =
        [
            (200001402, "eny_0029_lbmob", 14),
            (200001403, "eny_0033_lbhunt", 14),
            (200001404, "eny_0029_lbmob", 14),
            (200001621, "eny_0029_lbmob", 14),
            (200001622, "eny_0033_lbhunt", 14),
            (200001623, "eny_0029_lbmob", 14),
            (200001624, "eny_0029_lbmob", 14),
        ];

        internal static JObject ValleyCampBriefing(string tableDir, string jsonDir, string storyDir)
        {
            var result = new JObject { ["route"] = JValue.CreateNull() };
            var missionDir = Path.Combine(jsonDir, "MissionRuntimeAsset");
            var path = Path.Combine(missionDir, ValleyCampMission + ".json");
            if (!File.Exists(path)) return result;
            var mission = Data(path);
            var quests = Pairs(mission["questDic"], path).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            string[] opening = [ValleyCampArrivalQuest, ValleyCampBriefingQuest, ValleyCampFightQuest];
            if ((string?)mission["missionId"] != ValleyCampMission || (int?)mission["missionType"] != 0 || (int?)mission["scope"] != 0 ||
                (int?)mission["missionChapterBitmask"] != 1 || (string?)mission["levelId"] != ValleyPassDestination ||
                mission["mainPathQuests"] is not JArray main || !main.Values<string>().Take(opening.Length).SequenceEqual(opening) ||
                opening.Select((id, i) => BridgeChainQuest(quests.GetValueOrDefault(id), id, i == 0 ? null : opening[i - 1], 1)).Any(valid => !valid))
                throw new InvalidDataException("The Valley Camp mission no longer starts with its authored arrival, briefing and battle.");
            ValidateValleyPassAcceptance(missionDir, ValleyCampMission, ValleyPassDestination);
            ValleyPassLayer(jsonDir, ValleyPassDestination, ValleyPassDestinationScene, ValleyCampMission);

            var arrival = ValleyPassArrival(quests[ValleyCampArrivalQuest], jsonDir, ValleyPassDestination,
                ValleyPassDestinationScene, 200020000, "ma_e1m6_1", "9db6a719", ValleyCampMission);
            var objective = Only(quests[ValleyCampBriefingQuest]["objectiveList"]);
            var condition = objective?["condition"];
            var tracker = Only(objective?["trackingInfoList"]);
            if (!MainCondition(condition, ValleyCampBriefingCondition, "Beyond.Gameplay.CheckTalkOptionFinish, Gameplay.Beyond") ||
                (string?)condition?["_dialogId"]?["constValue"] != ValleyCampBriefingDialogue || (int?)condition?["_finishId"]?["constValue"] != -1 ||
                (string?)tracker?["$type"] != "Beyond.Gameplay.PosTrackingInfo, Gameplay.Beyond" ||
                (string?)tracker["sceneId"] != ValleyPassDestination || (bool?)tracker["useFilterCondition"] != false ||
                !CommVectorMatches(CommVector(tracker["trackingPos"]), arrival["center"]!.Values<float>().ToArray()))
                throw new InvalidDataException("The Valley Camp briefing no longer checks the authored dialogue at the arrival area.");

            var baseLayer = Data(Path.Combine(jsonDir, "LevelData", ValleyPassDestination, ValleyPassDestination + "_lv_data.json"));
            var brief = (baseLayer["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(row =>
                row is JArray { Count: 2 } && (ulong?)row[0] == ValleyCampBriefingScript)?[1];
            var prop = Only(brief?["propertyIdToKeyMap"]);
            var script = Data(Path.Combine(jsonDir, "LevelScriptData", ValleyPassDestination, "200000064.json"));
            if ((string?)baseLayer["sceneId"] != ValleyPassDestination || (int?)baseLayer["levelIdNum"] != ValleyPassDestinationScene ||
                (ulong?)brief?["scriptId"] != ValleyCampBriefingScript || (ulong?)brief["parentLevelScriptId"] != 0 ||
                (int?)brief["levelScriptType"] != 0 || (int?)brief["maxStage"] != 1 || (long?)brief["dataPath"]?["hash"] != 7912364698111061546L ||
                prop is not JArray { Count: 2 } || (int?)prop[0] != ValleyCampDoneProperty || (string?)prop[1] != "done" ||
                !BitProperty(brief["properties"], "done", 1, 0) || (ulong?)script["scriptId"] != ValleyCampBriefingScript ||
                (ulong?)script["parentLevelScriptId"] != 0 || (int?)script["levelScriptType"] != 0 || (int?)script["maxStage"] != 0 ||
                (int?)script["startType"] != 1 || (int?)script["endType"] != 1 ||
                script["startShapeList"] is not (null or { Type: JTokenType.Null } or JArray { Count: 0 }))
                throw new InvalidDataException("The Valley Camp briefing no longer has its manual base-scene script and false done property.");

            var volume = Only(script["triggerVolumes"]);
            if (volume is not JArray { Count: 2 } || (int?)volume[0] != ValleyPassSlot ||
                volume[1] is not JObject data || (string?)data["$type"] != "Beyond_Gameplay_LevelScriptTriggerVolumeDataForLeader" ||
                (int?)data["slotId"] != ValleyPassSlot || (int?)data["exitShapeStartIndex"] != 1 || (int?)data["triggerCountLimit"] != 0 ||
                (bool?)data["waitSrvRes"] != false || (bool?)data["triggerOnPole"] != false || (bool?)data["usePointCheck"] != false ||
                (bool?)data["enterCheckOnGround"] != false || data["shapeList"] is not JArray { Count: 2 } shapes)
                throw new InvalidDataException("The Valley Camp briefing no longer has its repeatable leader enter and leave volumes.");
            var (enterCenter, enterHalf, enterYaw) = ValleyCampBox(shapes[0]);
            var (exitCenter, exitHalf, exitYaw) = ValleyCampBox(shapes[1]);
            var (activationCenter, activationRadius) = BridgeInspectionSphere(script["activeShapeList"], 70f);
            if (!CommVectorMatches(enterCenter, exitCenter) || !CommVectorMatches(enterCenter, activationCenter) || enterYaw != exitYaw ||
                !enterHalf.Zip(exitHalf).All(pair => pair.First < pair.Second))
                throw new InvalidDataException("The Valley Camp briefing leave box no longer encloses the matching enter box and activation center.");

            ValidateValleyCampBriefingGraph(script);
            var dialogue = ReadValleyPassScriptedDialogue(jsonDir, storyDir, ValleyCampBriefingDialogue, 46, out _);
            var nodes = RootedDialogueNodes(dialogue, 2,
                ["TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TreeFinishNode", "TreeExActorNode",
                    "TreeExCameraNode", "TreeExActorNode", "TreeExActorNode", "TreeExCameraNode"],
                [("0", "1"), ("0", "10"), ("1", "2"), ("1", "7"), ("1", "8"), ("1", "9"), ("2", "3"), ("2", "6"), ("3", "4"), ("4", "5")],
                "The Valley Camp briefing dialogue");
            if (!RefiningFinish(nodes[5], 0))
                throw new InvalidDataException("The Valley Camp briefing dialogue no longer has its single option-free finish.");

            var fight = Only(quests[ValleyCampFightQuest]["objectiveList"])!["condition"]!;
            var target = ValleyCampFightTarget(fight);
            result["route"] = new JObject
            {
                ["missionId"] = ValleyCampMission, ["levelId"] = ValleyPassDestination, ["sceneId"] = ValleyPassDestinationScene,
                ["briefing"] = new JObject
                {
                    ["questId"] = ValleyCampBriefingQuest, ["predecessor"] = ValleyCampArrivalQuest, ["conditionId"] = ValleyCampBriefingCondition,
                    ["scriptId"] = ValleyCampBriefingScript, ["volumeSlot"] = ValleyPassSlot,
                    ["enterCenter"] = new JArray(enterCenter), ["enterHalf"] = new JArray(enterHalf), ["enterYaw"] = enterYaw,
                    ["exitCenter"] = new JArray(exitCenter), ["exitHalf"] = new JArray(exitHalf), ["exitYaw"] = exitYaw,
                    ["activationCenter"] = new JArray(activationCenter), ["activationRadius"] = activationRadius,
                    ["doneProperty"] = ValleyCampDoneProperty, ["callbackEvent"] = ValleyCampBriefingEvent, ["dialogId"] = 46,
                    ["dialogFinishIds"] = new JArray(0), ["dialogOptionPaths"] = new JArray { new JArray() },
                },
                ["encounter"] = new JObject
                {
                    ["questId"] = ValleyCampFightQuest, ["predecessor"] = ValleyCampBriefingQuest, ["conditionId"] = ValleyCampFightCondition,
                    ["comparator"] = (int)fight["_comparer"]!["constValue"]!, ["target"] = target,
                    ["enemies"] = ExportValleyPassBaseEnemies(tableDir, jsonDir, ValleyCampEnemies, respawnable: false),
                },
            };
            return result;
        }

        private static (float[] Center, float[] Half, float Yaw) ValleyCampBox(JToken shape)
        {
            var center = CommVector(shape["position"]);
            var angles = CommVector(shape["rotation"]);
            var half = CommVector(shape["size"]).Select(size => size * 0.5f).ToArray();
            if ((int?)shape["shapeType"] != 1 || angles[0] != 0f || angles[2] != 0f || half.Any(size => size <= 0f))
                throw new InvalidDataException("The Valley Camp briefing has unsupported box geometry.");
            return (center, half, angles[1]);
        }

        private static int ValleyCampFightTarget(JToken fight) =>
            ValleyPassFixedFightTarget(fight, ValleyCampFightQuest, ValleyCampFightCondition, ValleyCampEnemies, killAll: true);

        private static void ValidateValleyCampBriefingGraph(JToken script)
        {
            var map = script["actionMap"]?["dataMap"];
            if (map?["headerList"] is not JArray { Count: 2 } headers || map["getterList"] is not JArray { Count: 2 } getters ||
                map["actionList"] is not JArray { Count: 21 } actions)
                throw new InvalidDataException("The Valley Camp briefing has a different action graph.");
            var h = headers.ToDictionary(node => (int)node["_ID"]!);
            var g = getters.ToDictionary(node => (int)node["_ID"]!);
            var a = actions.ToDictionary(node => (int)node["_ID"]!);
            var leave = h.GetValueOrDefault(0);
            var enter = h.GetValueOrDefault(4);
            var stage = g.GetValueOrDefault(2);
            var compare = g.GetValueOrDefault(3);
            if (!Header(leave, "ScriptEvent_OnLeaderLeaveTriggerVolume", 0, "e995487c", 1) ||
                (bool?)BppcScriptConstant(leave, "_validate") != true ||
                !Header(enter, "ScriptEvent_OnLeaderEnterTriggerVolume", 4, "5e8da986", 5) ||
                (int?)enter?["_validate"]?["paramSource"] != -1 || (int?)enter?["_validate"]?["idRef"] != 3 ||
                !BridgeInspectionNode(stage, "GetLevelScriptStage", 2, false) || !CurrentScript(stage?["_scriptPtr"]) ||
                !BridgeInspectionNode(compare, "IntEqual", 3, false) || (int?)compare?["_valueA"]?["paramSource"] != -1 ||
                (int?)compare?["_valueA"]?["idRef"] != 2 || (int?)BppcScriptConstant(compare, "_valueB") != 0)
                throw new InvalidDataException("The Valley Camp briefing no longer uses the authored stage-zero leader enter and leave headers.");

            (int Id, string Type, string Uid, int Next)[] sequence =
            [
                (1, "ManualEndLevelScript", "e6ffdf5e", -1), (5, "ManualStartLevelScript", "cb73be29", 6),
                (6, "CheckBoolIfFalse", "d1c9758b", 7), (7, "StartLevelCustomPerformance", "35115663", 8),
                (8, "WaitForSeconds", "f7d5ca4f", 9), (9, "Split", "04455cc9", -1), (10, "BlackScreenFadeInAndOut", "46480457", -1),
                (11, "WaitForSeconds", "b5ee32be", 12), (12, "ToggleClearScreen", "de67bc82", 13),
                (13, "BlendToCameraTransformWithoutBack", "79a6d7f9", 14), (14, "BlendToCameraTransformWithoutBack", "1601b52d", 15),
                (15, "BlendToCameraTransformWithoutBack", "6e89f66c", 16), (16, "BlendToCameraTransformWithoutBack", "3b1884e5", 17),
                (17, "BlendToCameraTransformWithoutBack", "a2ea99a1", 18), (18, "BlendToCameraTransformWithoutBack", "b74b8ca2", 19),
                (19, "BlackScreenFadeIn", "b5e0a569", 20), (20, "ToggleClearScreen", "182b9c7e", 21), (21, "BlendOutFromCamera", "83964934", 22),
                (22, "StartDialogAction", "6e150a17", 23), (23, "ExitLevelCustomPerformance", "dd986a8c", 24),
            ];
            if (!sequence.All(step => Node(a.GetValueOrDefault(step.Id), step.Type, step.Id, step.Uid, step.Next, step.Id != 9)) ||
                !ManualScope(a[1]) || !ManualScope(a[5]) || (int?)a[6]["_value"]?["paramSource"] != 300 ||
                (string?)a[6]["_value"]?["path"] != "done" || (bool?)a[6]["_value"]?["constValue"] != false ||
                (string?)a[7]["_handle"]?["path"] != "$7@_handle" || (int?)a[7]["_handle"]?["paramTarget"] != 0 ||
                (float?)BppcScriptConstant(a[8], "_seconds") != 0.5f || (float?)BppcScriptConstant(a[11], "_seconds") != 1f ||
                a[9]["_idList"] is not JArray branches || !branches.Values<int>().SequenceEqual(new[] { 10, 11 }) ||
                (string?)BppcScriptConstant(a[22], "_dialogId") != ValleyCampBriefingDialogue ||
                (bool?)BppcScriptConstant(a[22], "_shouldWaitForFinish") != true || (int?)a[23]["_handle"]?["paramSource"] != 100 ||
                (string?)a[23]["_handle"]?["path"] != "$7@_handle" || !BridgeInspectionCallback(a.GetValueOrDefault(24), 24, ValleyCampBriefingEvent))
                throw new InvalidDataException("The Valley Camp briefing no longer links manual start, the done guard, the awaited dialogue and the terminal callback.");

            static bool Node(JToken? node, string type, int id, string uid, int next, bool current) =>
                BridgeInspectionNode(node, type, id, current) && (string?)node?["_uid"] == uid && (int?)node["_nextID"] == next;
            static bool Header(JToken? node, string type, int id, string uid, int next) => Node(node, type, id, uid, next, false) &&
                (bool?)node?["_filterMode"] == true && (int?)node["_triggerTarget"] == 0 && (int?)node["_triggerActiveDuring"] == 0 &&
                (int?)BppcScriptConstant(node, "_triggerSlotIdFilter") == ValleyPassSlot;
            static bool ManualScope(JToken node) => (int?)node["levelId"]?["paramSource"] == 1000 && CurrentScript(node["scriptId"]);
            static bool CurrentScript(JToken? ptr) => (int?)ptr?["paramSource"] == 1002 &&
                (int?)ptr["constValue"]?["scriptId"] == 0 && (int?)ptr["constValue"]?["levelId"] == 0;
        }
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private const string ValleyPassMission = "e1m5";
        private const string ValleyPassPreviousMission = "e1m4";
        private const string ValleyPassSource = "map01_lv001";
        private const string ValleyPassDestination = "map01_lv002";
        private const int ValleyPassSourceScene = 21;
        private const int ValleyPassDestinationScene = 2;
        private const ulong ValleyPassScript = 200010009;
        private const int ValleyPassSlot = 80001;
        private const string ValleyPassCallback = "#8e52d936";
        private const string ValleyPassDialogue = "dlg_e1m5_0d5";
        private const string ValleyPassApproachQuest = "e1m5_q#1";
        private const string ValleyPassApproachCondition = "b6ba0ec2";
        private const string ValleyPassArrivalQuest = "e1m5_q#2";
        private const string ValleyPassArrivalCondition = "34d1a8ec";

        internal static JObject ValleyPassEntry(string jsonDir, string storyDir)
        {
            var result = new JObject { ["route"] = JValue.CreateNull() };
            var missionDir = Path.Combine(jsonDir, "MissionRuntimeAsset");
            var quests = ValleyPassQuests(jsonDir);
            if (quests == null) return result;

            var q2 = quests[ValleyPassArrivalQuest]["objectiveList"]![0]!;
            var condition = q2["condition"];
            if (!MainCondition(condition, ValleyPassArrivalCondition, ServerPlaceholder) ||
                (int?)condition?["_comparer"]?["constValue"] != 0 || (int?)condition?["_progressToCompare"]?["constValue"] != 1 ||
                (string?)Only(q2["trackingInfoList"])?["sceneId"] != ValleyPassDestination)
                throw new InvalidDataException("The Valley Pass entry quest no longer has its MAIN destination placeholder.");

            var previous = Data(Path.Combine(missionDir, ValleyPassPreviousMission + ".json"));
            if ((string?)previous["missionId"] != ValleyPassPreviousMission || (int?)previous["missionType"] != 0 ||
                (int?)previous["missionChapterBitmask"] != 1 || (string?)previous["levelId"] != ValleyPassSource)
                throw new InvalidDataException("The Valley Pass entry no longer follows the Valley bridge mission.");
            ValidateValleyPassAcceptance(missionDir, ValleyPassPreviousMission, ValleyPassSource);
            ValidateValleyPassAcceptance(missionDir, ValleyPassMission, ValleyPassDestination);

            ValleyPassLayer(jsonDir, ValleyPassSource, ValleyPassSourceScene, ValleyPassPreviousMission);
            var destinationLayer = ValleyPassLayer(jsonDir, ValleyPassDestination, ValleyPassDestinationScene, ValleyPassMission);
            ValleyPassArrival(quests[ValleyPassApproachQuest], jsonDir, ValleyPassSource, ValleyPassSourceScene,
                2100170000, "ma_e1m5_1", ValleyPassApproachCondition);
            var map = Data(Path.Combine(jsonDir, "MapConfig", "map01.json"));
            var (gridSide, levels) = ValleyPassGrid(map);
            var brief = (destinationLayer["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(pair =>
                pair is JArray { Count: 2 } && (ulong?)pair[0] == ValleyPassScript)?[1];
            var script = Data(Path.Combine(jsonDir, "LevelScriptData", ValleyPassDestination,
                FormattableString.Invariant($"{ValleyPassScript}.json")));
            if ((ulong?)brief?["scriptId"] != ValleyPassScript ||
                (int?)brief["levelScriptType"] != 1 || (int?)brief["maxStage"] != 1 ||
                (long?)brief["dataPath"]?["hash"] != -2816506125590082564L || (ulong?)brief["parentLevelScriptId"] != 0 ||
                (ulong?)script["scriptId"] != ValleyPassScript || (ulong?)script["parentLevelScriptId"] != 0 ||
                (int?)script["startType"] != 1 || (int?)script["endType"] != 1 || (int?)script["maxStage"] != 0 ||
                script["startShapeList"] is not (null or { Type: JTokenType.Null } or JArray { Count: 0 }))
                throw new InvalidDataException("The Valley Pass entry script no longer matches the destination mission layer.");
            var startDialog = ValleyPassLeaderAction(script, "35fad27d", "StartDialogAction", "046a842a", ValleyPassDialogue, ValleyPassCallback);
            if ((bool?)BppcScriptConstant(startDialog, "_shouldWaitForFinish") != true)
                throw new InvalidDataException("The Valley Pass entry script no longer waits for its dialogue to finish.");
            var (volumeCenter, volumeYaw, bounds) = BppcLeaderGeometry(script, ValleyPassSlot, expectedShape: 1);
            var (activationCenter, activationRadius) = BridgeInspectionSphere(script["activeShapeList"], 58f);
            if (!CommVectorMatches(activationCenter, volumeCenter))
                throw new InvalidDataException("The Valley Pass activation sphere no longer surrounds the leader volume at its center.");

            var registryPath = Path.Combine(jsonDir, "GameplayConfig", "DialogIdTable.json");
            var registryTable = Data(registryPath);
            var dialogBrief = Pairs(registryTable["dialogBriefInfo"], registryPath)
                .SingleOrDefault(row => row.Key == ValleyPassDialogue).Value;
            var registry = DialogIds(registryPath);
            var dialogSource = File.ReadLines(Path.Combine(storyDir, EndfieldStoryGraphs.IndexFile))
                .Where(line => line.Contains(ValleyPassDialogue, StringComparison.Ordinal)).Select(JObject.Parse)
                .SingleOrDefault(row => (string?)row["asset_name"] == ValleyPassDialogue);
            if (dialogSource == null || (string?)dialogBrief?["dialogId"] != ValleyPassDialogue || (int?)dialogBrief["dialogType"] != 2 ||
                dialogBrief["npcProxyIds"] is not (null or { Type: JTokenType.Null } or JArray { Count: 0 }) ||
                (int?)registry["dialogs"]?[ValleyPassDialogue] is not 154 ||
                (registryTable["dialogNumToStr"] as JArray)?.Count(row => row is JArray { Count: 2 } &&
                    (int?)row[0] == 154 && (string?)row[1] == ValleyPassDialogue) != 1)
                throw new InvalidDataException("The Valley Pass entry no longer has its scripted, proxy-free dialogue binding.");

            var (paths, finishes) = ValleyPassDialoguePaths(ReadDialogueGraph(storyDir, dialogSource), registry["options"]!);
            result["route"] = new JObject
            {
                ["missionId"] = ValleyPassMission, ["previousMissionId"] = ValleyPassPreviousMission,
                ["approachQuestId"] = ValleyPassApproachQuest, ["approachConditionId"] = ValleyPassApproachCondition,
                ["arrivalQuestId"] = ValleyPassArrivalQuest, ["arrivalConditionId"] = ValleyPassArrivalCondition,
                ["sourceLevelId"] = ValleyPassSource, ["sourceScene"] = ValleyPassSourceScene,
                ["destinationLevelId"] = ValleyPassDestination, ["destinationScene"] = ValleyPassDestinationScene,
                ["gridSide"] = gridSide, ["levelIds"] = new JArray(levels), ["scriptId"] = ValleyPassScript, ["volumeSlot"] = ValleyPassSlot,
                ["volumeCenter"] = new JArray(volumeCenter), ["volumeHalf"] = bounds["box"]!.DeepClone(), ["volumeYaw"] = volumeYaw,
                ["activationCenter"] = new JArray(activationCenter), ["activationRadius"] = activationRadius,
                ["callbackEvent"] = ValleyPassCallback, ["dialogId"] = (int)registry["dialogs"]![ValleyPassDialogue]!,
                ["dialogFinishIds"] = finishes, ["dialogOptionPaths"] = paths,
            };
            return result;
        }

        private static void AddValleyPassArrivals(string jsonDir, JObject routes)
        {
            var quests = ValleyPassQuests(jsonDir);
            if (quests == null) return;
            ValleyPassLayer(jsonDir, ValleyPassSource, ValleyPassSourceScene, ValleyPassPreviousMission);
            ValleyPassLayer(jsonDir, ValleyPassDestination, ValleyPassDestinationScene, ValleyPassMission);
            routes.Add(ValleyPassApproachQuest, ValleyPassArrival(quests[ValleyPassApproachQuest], jsonDir, ValleyPassSource,
                ValleyPassSourceScene, 2100170000, "ma_e1m5_1", ValleyPassApproachCondition));
            AddDestination("e1m5_q#3", "ma_e1m5_3", "56c60534");
            AddDestination("e1m5_q#4", "ma_e1m5_4", "7435986b");
            AddDestination("e1m5_q#4d5", "ma_e1m5_4d5", "38ea9270");
            AddValleyPassRoadArrival(jsonDir, quests, routes);

            void AddDestination(string quest, string area, string condition) =>
                routes.Add(quest, ValleyPassArrival(quests[quest], jsonDir, ValleyPassDestination,
                    ValleyPassDestinationScene, 200010000, area, condition));
        }

        private static Dictionary<string, JToken>? ValleyPassQuests(string jsonDir)
        {
            var path = Path.Combine(jsonDir, "MissionRuntimeAsset", ValleyPassMission + ".json");
            if (!File.Exists(path)) return null;
            var mission = Data(path);
            string[] expected = [ValleyPassApproachQuest, ValleyPassArrivalQuest, "e1m5_q#3", "e1m5_q#4", "e1m5_q#4d5"];
            var quests = Pairs(mission["questDic"], path).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            if ((string?)mission["missionId"] != ValleyPassMission || (string?)mission["levelId"] != ValleyPassDestination ||
                (int?)mission["missionType"] != 0 || (int?)mission["scope"] != 0 || (int?)mission["missionChapterBitmask"] != 1 ||
                mission["mainPathQuests"] is not JArray main || !main.Values<string>().Take(expected.Length).SequenceEqual(expected) ||
                expected.Select((id, i) => BridgeChainQuest(quests.GetValueOrDefault(id), id, i == 0 ? null : expected[i - 1], 1)).Any(valid => !valid))
                throw new InvalidDataException("The Valley Pass mission no longer has the authored five opening quests in order.");
            return quests;
        }

        private static void ValidateValleyPassAcceptance(string missionDir, string mission, string level)
        {
            var meta = Data(Path.Combine(missionDir, mission + "_meta.json"));
            var accept = meta["acceptMode"];
            if ((string?)meta["missionId"] != mission || (int?)meta["missionType"] != 0 || (int?)accept?["mode"] != 2 ||
                (string?)accept["levelId"] != level || (int?)accept["missionType"] != 0)
                throw new InvalidDataException($"{mission} no longer uses automatic acceptance for its authored MAIN level.");
        }

        private static JToken ValleyPassLayer(string jsonDir, string levelId, int scene, string mission)
        {
            var level = Data(Path.Combine(jsonDir, "LevelConfig", levelId + ".json"));
            var layer = Data(Path.Combine(jsonDir, "LevelData", levelId, levelId + "_lv_data_sub_" + mission + ".json"));
            if ((string?)level["m_id"] != levelId || (string?)level["m_mapIdStr"] != "map01" || (int?)level["m_idNum"] != scene ||
                (int?)level["m_scope"] != 1 || (bool?)level["m_isDimensionLevel"] != false ||
                (string?)layer["sceneId"] != levelId || (int?)layer["levelIdNum"] != scene)
                throw new InvalidDataException($"{levelId} does not match its authored Valley Pass scene and mission layer.");
            return layer;
        }

        private static JObject ValleyPassArrival(JToken quest, string jsonDir, string level, int scene, ulong parent, string areaId,
            string conditionId, string missionId = ValleyPassMission)
        {
            var objective = quest["objectiveList"]![0]!;
            var condition = objective["condition"];
            var tracker = Only(objective["trackingInfoList"]);
            if (!MainCondition(condition, conditionId, "Beyond.Gameplay.ReachDestination, Gameplay.Beyond") ||
                (string?)condition?["_mapId"]?["constValue"] != level || (string?)condition?["_areaId"]?["constValue"] != areaId ||
                (string?)tracker?["sceneId"] != level || ((string?)tracker["$type"] == "Beyond.Gameplay.MissionAreaTrackingInfo, Gameplay.Beyond" &&
                    (string?)tracker["missionAreaId"] != areaId))
                throw new InvalidDataException($"{quest["questId"]} no longer has the authored Valley Pass arrival condition.");
            var area = Data(Path.Combine(jsonDir, "GameplayConfig", "MissionAreaTable.json"))
                ["m_areas"]?[scene.ToString(CultureInfo.InvariantCulture)]?[areaId];
            var shape = area?["shape"];
            if ((string?)area?["missionAreaId"] != areaId || (ulong?)area["subDataParentId"] != parent ||
                (bool?)area["activeOnTravelLine"] != false || (int?)shape?["type"] != 1)
                throw new InvalidDataException($"{areaId} no longer matches its authored Valley Pass scene and box.");
            var center = CommVector(shape["position"]);
            var angles = CommVector(shape["eulerAngles"]);
            var half = CommVector(shape["size"]).Select(v => v * 0.5f).ToArray();
            if (angles[0] != 0f || angles[2] != 0f || half.Any(v => v <= 0f))
                throw new InvalidDataException($"{areaId} has unsupported Valley Pass box geometry.");
            return new JObject
            {
                ["missionId"] = missionId, ["conditionId"] = conditionId, ["sceneId"] = scene, ["center"] = new JArray(center),
                ["bounds"] = new JObject { ["orientedBox"] = new JObject { ["half"] = new JArray(half), ["yaw"] = angles[1] } },
            };
        }

        internal static (int Side, int[] Levels) ValleyPassGrid(JToken map)
        {
            if ((string?)map["mapIdStr"] != "map01" || (int?)map["sideGridNum"] is not int side || side is <= 0 or > 64 ||
                map["levelIds"] is not JArray placed || placed.Count != (long)side * side || placed.Any(id => id.Type != JTokenType.Integer))
                throw new InvalidDataException("The Valley Pass map has an invalid level grid.");
            var levels = placed.Values<int>().ToArray();
            if (levels.Any(id => id < 0) || !Enumerable.Range(0, levels.Length).Any(i => levels[i] == ValleyPassSourceScene &&
                ((i % side > 0 && levels[i - 1] == ValleyPassDestinationScene) || (i % side < side - 1 && levels[i + 1] == ValleyPassDestinationScene) ||
                 (i >= side && levels[i - side] == ValleyPassDestinationScene) || (i + side < levels.Length && levels[i + side] == ValleyPassDestinationScene))))
                throw new InvalidDataException("The Valley Pass map no longer gives the two scenes a cardinal boundary.");
            return (side, levels);
        }

        private static JToken ValleyPassLeaderAction(JToken script, string headerUid, string actionType, string actionUid, string dialogue, string callbackEvent)
        {
            var map = script["actionMap"]?["dataMap"];
            var enter = Only(map?["headerList"]);
            if (map?["getterList"] is not JArray { Count: 2 } getters || map["actionList"] is not JArray { Count: 2 } actions)
                throw new InvalidDataException("The Valley Pass leader entry has an unsupported action graph.");
            var equals = getters.SingleOrDefault(row => (int?)row["_ID"] == 1);
            var stage = getters.SingleOrDefault(row => (int?)row["_ID"] == 0);
            var dialog = actions.SingleOrDefault(row => (int?)row["_ID"] == 3);
            var callback = actions.SingleOrDefault(row => (int?)row["_ID"] == 4);
            if (!BridgeInspectionNode(enter, "ScriptEvent_OnLeaderEnterTriggerVolume", 2, false) || (string?)enter?["_uid"] != headerUid ||
                (int?)enter["_nextID"] != 3 || (int?)enter["_triggerActiveDuring"] != 0 || (int?)enter["_triggerTarget"] != 0 ||
                (bool?)enter["_filterMode"] != true || (int?)BppcScriptConstant(enter, "_triggerSlotIdFilter") != ValleyPassSlot ||
                (int?)enter["_validate"]?["paramSource"] != -1 || (int?)enter["_validate"]?["idRef"] != 1 ||
                !BridgeInspectionNode(equals, "IntEqual", 1, false) || (int?)equals?["_valueA"]?["paramSource"] != -1 ||
                (int?)equals?["_valueA"]?["idRef"] != 0 || (int?)BppcScriptConstant(equals, "_valueB") != 0 ||
                !BridgeInspectionNode(stage, "GetLevelScriptStage", 0, false) || (int?)stage?["_scriptPtr"]?["paramSource"] != 1002 ||
                (int?)stage?["_scriptPtr"]?["constValue"]?["scriptId"] != 0 || (int?)stage?["_scriptPtr"]?["constValue"]?["levelId"] != 0 ||
                !BridgeInspectionNode(dialog, actionType, 3, true) || (string?)dialog?["_uid"] != actionUid ||
                (int?)dialog["_nextID"] != 4 || (string?)BppcScriptConstant(dialog, "_dialogId") != dialogue ||
                !BridgeInspectionCallback(callback, 4, callbackEvent))
                throw new InvalidDataException($"Valley Pass script {script["scriptId"]} no longer binds stage-zero leader entry to {dialogue} and {callbackEvent}.");
            return dialog;
        }

        internal static (JArray Paths, JArray Finishes) ValleyPassDialoguePaths(JObject graph, JToken options)
        {
            const string first = "option_dlg_e1m5_0d5_1_001";
            const string alternative = "option_dlg_e1m5_0d5_1_002";
            const string second = "option_dlg_e1m5_0d5_2_003";
            const string prefix = "Beyond.Gameplay.Dialog";
            string[] path = ["0", "1", "6", "7", "8", "9", "10", "11", "14", "15", "16", "17", "20", "23", "24", "25", "26", "29", "30", "31", "32"];
            string[] types = ["TransitionNode", "TreeTrunkNode", "TreeTrunkNode", "TransitionNode", "TransitionNode", "TreeOptionNode",
                "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TransitionNode", "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode",
                "TransitionNode", "TreeOptionNode", "TransitionNode", "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TreeFinishNode"];
            (string?, string?)[] edges = path.Zip(path.Skip(1)).Select(edge => ((string?)edge.First, (string?)edge.Second))
                .Append(("9", "10")).OrderBy(edge => edge.Item1, StringComparer.Ordinal).ToArray();
            if ((int?)graph["derivedData"]?["_dialogType"] != 2 || graph["nodes"] is not JArray nodes || graph["connections"] is not JArray links)
                throw new InvalidDataException("The Valley Pass dialogue is missing its authored rooted graph.");
            var timeline = nodes.Where(node => (string?)node["$type"] is not (prefix + "TreeExActorNode" or prefix + "TreeExSummaryNode") &&
                (string?)node["$id"] != null).ToDictionary(node => (string)node["$id"]!, StringComparer.Ordinal);
            var actual = links.Select(edge => ((string?)edge["_sourceNode"]?["$ref"], (string?)edge["_targetNode"]?["$ref"]))
                .Where(edge => edge.Item1 != null && edge.Item2 != null && timeline.ContainsKey(edge.Item1) && timeline.ContainsKey(edge.Item2))
                .OrderBy(edge => edge.Item1, StringComparer.Ordinal);
            var firstOptions = timeline.GetValueOrDefault("9");
            var secondOptions = timeline.GetValueOrDefault("24");
            var finish = timeline.GetValueOrDefault("32");
            if (timeline.Count != path.Length || !path.Zip(types).All(node => (string?)timeline.GetValueOrDefault(node.First)?["$type"] == prefix + node.Second) ||
                !actual.SequenceEqual(edges) ||
                nodes.Count(node => (string?)node["$type"] == prefix + "TreeOptionNode") != 2 ||
                nodes.Count(node => (string?)node["$type"] == prefix + "TreeFinishNode") != 1 ||
                (string?)firstOptions?["$type"] != prefix + "TreeOptionNode" || (string?)secondOptions?["$type"] != prefix + "TreeOptionNode" ||
                (string?)finish?["$type"] != prefix + "TreeFinishNode" || !RefiningFinish(finish, 0) ||
                !AuthoredDialogueOptions(firstOptions, options, (first, 68, 115), (alternative, 69, 88)) ||
                !AuthoredDialogueOptions(secondOptions, options, (second, 67, 3470)))
                throw new InvalidDataException("The Valley Pass dialogue no longer has two authored first choices and the shared second choice and finish.");

            return (new JArray(new JArray((int)options[first]!, (int)options[second]!),
                new JArray((int)options[alternative]!, (int)options[second]!)), new JArray((int?)finish["finishId"] ?? 0));
        }
    }
}

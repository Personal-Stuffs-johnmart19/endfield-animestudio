#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject WulingCity(string json, string tables, string story, JToken mission, JToken dialogs)
        {
            const string map = "map02_lv001", quest = "e5m1_q#20", condition = "67cdd32d";
            const string actor = "adaxier_map02_e5m1dukou", dialogue = "dlg_e5m1_6";
            const string callback = "#97ed0bb3", teleport = "TpForLs_10100060008_efb9ffdc";
            const ulong scriptId = 10100060008, parent = 10100060000;
            const int slot = 80001;

            var objective = Condition(mission, "e5m1", 20, 7, "GameConditionServerPlaceHolder");
            var item = mission["questDic"]![quest]!["objectiveList"]![0]!;
            var target = Only(item["trackingInfoList"]);
            if ((string?)objective["uniqueId"] != condition || (int?)Value(objective, "_comparer") != 3 ||
                (int?)Value(objective, "_progressToCompare") != 1 || (string?)target?["sceneId"] != map ||
                (string?)target["npcProxyId"] != actor)
                throw new InvalidDataException("The Wuling City dock introduction no longer follows q7 or tracks Adaxier.");

            var layer = Data(Path.Combine(json, "LevelData", map, map + "_lv_data_sub_e5m1.json"));
            var brief = ((JArray)layer["levelScriptBriefDataDict"]!).OfType<JArray>().Single(pair => (ulong?)pair[0] == scriptId)[1];
            var script = Data(Path.Combine(json, "LevelScriptData", map, scriptId + ".json"));
            if ((string?)layer["sceneId"] != map || (int?)brief["levelScriptType"] != 1 || (int?)brief["maxStage"] != 3 ||
                (int?)script["startType"] != 1)
                throw new InvalidDataException("The Wuling City dock script no longer mounts as an active part of the authored story.");

            var nodes = script["actionMap"]!["dataMap"]!;
            var enter = Node("headerList", 15, "ScriptEvent_OnLeaderEnterTriggerVolume");
            var query = Node("getterList", 13, "GetLevelScriptStage");
            var zero = Node("getterList", 14, "IntEqual");
            var move = Node("actionList", 16, "SetEnablePlayerMove");
            var cue = Node("actionList", 17, "StartLevelCustomPerformance");
            var hud = Node("actionList", 18, "ToggleClearScreenButRadio");
            var fork = Node("actionList", 19, "Split");
            var look = Node("actionList", 20, "LevelCameraLookAt");
            var walk = Node("actionList", 24, "MainCharMoveTo");
            var close = Node("actionList", 25, "ExitLevelCustomPerformance");
            var show = Node("actionList", 26, "ToggleClearScreenButRadio");
            var release = Node("actionList", 27, "SetEnablePlayerMove");
            var play = Node("actionList", 28, "StartDialogAndTeleportAction");
            var output = Node("actionList", 29, "Split");
            var report = Node("actionList", 31, "CallServer");
            if ((int?)Value(enter, "_triggerSlotIdFilter") != slot || (int?)enter["_validate"]?["idRef"] != (int?)zero["_ID"] ||
                (int?)zero["_valueA"]?["idRef"] != (int?)query["_ID"] || (int?)Value(zero, "_valueB") != 0 ||
                (int?)query["_scriptPtr"]?["paramSource"] != 1002 || !Chain(enter, move, cue, hud, fork) ||
                !Includes(fork, look) || !Includes(fork, walk) || (string?)Value(look, "npcProxyId1") != actor ||
                !Chain(walk, close, show, release, play, output) || (bool?)Value(release, "_enable") != true ||
                (string?)Value(play, "_dialogId") != dialogue || (string?)Value(play, "teleportId") != teleport ||
                !Includes(output, report) || (string?)Value(report, "_eventName") != callback ||
                (bool?)report["_withEventArgs"] != false || (bool?)report["_waitForCallback"] != true ||
                (bool?)report["_useCustomEvent"] != false)
                throw new InvalidDataException("The authored Adaxier sequence no longer returns control before its dialogue teleport and callback.");

            var volume = ((JArray)script["triggerVolumes"]!).OfType<JArray>().Single(row => (int?)row[0] == slot)[1];
            var body = Only(volume["shapeList"])!;
            var center = CommVector(body["position"]);
            var rotation = CommVector(body["rotation"]);
            var half = CommVector(body["size"]).Select(value => value / 2).ToArray();
            if ((int?)body["shapeType"] != 1 || half.Any(value => !float.IsFinite(value) || value <= 0) ||
                (int?)volume["triggerCountLimit"] != 1 || (bool?)volume["waitSrvRes"] != false)
                throw new InvalidDataException("The authored Adaxier leader volume changed.");

            var placement = Data(Path.Combine(json, "GameplayConfig", "LevelScriptTeleportValidationDataTable.json"))
                ["teleportValidationDatas"]?[teleport];
            if ((string?)placement?["id"] != teleport || (string?)placement["sceneId"] != map ||
                (int?)placement["teleportReason"] != 1002 || (ulong?)placement["subDataParentId"] != parent ||
                (float?)placement["deviation"] != 0)
                throw new InvalidDataException("The Adaxier cinematic teleport moved from the authored Wuling City route.");

            var manifest = File.ReadLines(Path.Combine(story, EndfieldStoryGraphs.IndexFile)).Select(JObject.Parse).Single(row =>
                (string?)row["asset_name"] == dialogue);
            var graph = ReadDialogueGraph(story, manifest);
            var ordered = (JArray)graph["nodes"]!;
            if (ordered.Count != 2 || (string?)ordered[0]["$type"] != "Beyond.Gameplay.DialogTreeCinematicNode" ||
                (string?)ordered[0]["_actionData"]?["name"] != "dlgtl_e5m1_6_sub_1" ||
                (string?)ordered[1]["$type"] != "Beyond.Gameplay.DialogTreeFinishNode" ||
                ((int?)ordered[1]["finishId"] ?? 0) != 0 || (int?)dialogs[dialogue] is not int wire)
                throw new InvalidDataException("The Wuling City dock cinematic no longer has its authored single finish.");

            return new JObject
            {
                ["questId"] = quest, ["conditionId"] = condition, ["scriptId"] = scriptId, ["slot"] = slot,
                ["sceneId"] = 101, ["callback"] = callback, ["dialogId"] = wire, ["teleportId"] = teleport,
                ["center"] = new JArray(center), ["rotation"] = new JArray(rotation), ["half"] = new JArray(half),
                ["raft"] = WulingRaftVariable(json, tables, story, mission, dialogs),
            };

            JObject Node(string list, int id, string kind) =>
                ((JArray)nodes[list]!).OfType<JObject>().Single(row => (int?)row["_ID"] == id &&
                    (string?)row["$type"] == "Beyond_Gameplay_Actions_" + kind);

            static bool Chain(params JObject[] chain) =>
                chain.Zip(chain.Skip(1)).All(pair => (int?)pair.First["_nextID"] == (int?)pair.Second["_ID"]);

            static bool Includes(JObject split, JObject action) =>
                ((JArray)split["_idList"]!).Any(id => (int?)id == (int?)action["_ID"]);
        }

        private static JObject WulingRaftVariable(string json, string tables, string story, JToken mission, JToken dialogs)
        {
            const string key = "e5m1_adaxier_zhufa_state", quest = "e5m1_q#8", condition = "97da5257";
            const string map = "map02_lv001";
            const long raft = 10100020341;
            var objective = Condition(mission, "e5m1", 8, 20, "CheckClientGlobalVar");
            var declaration = Data(Path.Combine(tables, "GlobalVarTable.json"))[key];
            var number = Data(Path.Combine(tables, "StrIdNumTable.json"))["client_game_var_string_id"]?["dic"]?[key];
            if ((string?)objective["uniqueId"] != condition || (string?)Value(objective, "_key") != key ||
                (int?)Value(objective, "_comparer") != 0 || (int?)Value(objective, "_targetValue") != 1 ||
                (bool?)declaration?["bClientOp"] != true || (long?)declaration["defaultValue"] != 0 ||
                (int?)number is not int wire)
                throw new InvalidDataException("The first Wuling raft unlock must use the authored client game variable.");

            var level = Data(Path.Combine(json, "LevelData", map, map + "_lv_data_sub_01.json"));
            var configs = ((JArray)level["levelWideConfigs"]!).OfType<JArray>().SelectMany(section => ((JArray)section[1]).OfType<JArray>()).ToArray();
            var placement = configs.Single(row => (long?)row[1]["bambooRaftLogicId"] == raft);
            var docks = (JArray)configs.Single(row => (string?)row[0] == (string?)placement[0] &&
                row[1]["bambooRaftDockInfo"] is JArray)[1]["bambooRaftDockInfo"]!;
            if (docks.Count != 2 || docks.Any(dock =>
                (string?)dock["filterCondition"]?["$type"] != "Beyond_Gameplay_SimpleConditionCheckGlobalVar" ||
                (string?)dock["filterCondition"]?["globalVarName"] != key ||
                (int?)dock["filterCondition"]?["compareOperator"] != 0 ||
                (int?)dock["filterCondition"]?["compareTarget"] != 1))
                throw new InvalidDataException("The Wuling docks no longer share the q8 client variable filter.");

            return new JObject
            {
                ["questId"] = quest, ["conditionId"] = condition, ["variable"] = key, ["wireId"] = wire, ["value"] = 1,
                ["ride"] = WulingRaftRide(json, story, mission, dialogs, level, placement, docks, raft),
            };
        }
    }
}

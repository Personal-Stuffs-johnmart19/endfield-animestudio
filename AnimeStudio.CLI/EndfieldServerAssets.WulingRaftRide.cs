#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject WulingRaftRide(string json, string story, JToken mission, JToken dialogs, JToken level, JArray raft, JArray docks, long raftId)
        {
            const string map = "map02_lv001", quest = "e5m1_q#9", condition = "a0d55221";
            const string dialog = "dlg_e5m1_7", teleport = "TpForLs_10100060008_a8f862e6";
            const string patrol = "#1f06f963", board = "#cf4e2eb6", arrive = "#ef320571", finish = "#0074c26f";
            const long script = 10100060008, parent = 10100060000;
            const int splineId = 20038, slot = 80004;

            var objective = Condition(mission, "e5m1", 9, 8, "GameConditionServerPlaceHolder");
            var task = ((JArray)Data(Path.Combine(json, "NonGeneratedConfigs", "BambooRaftTaskTable.json"))["data"]!)
                .OfType<JArray>().Single(row => (long?)row[0] == raftId)[1];
            var taskRow = ((JArray)task["questConfigs"]!).OfType<JArray>().Single();
            if ((string?)objective["uniqueId"] != condition || (int?)Value(objective, "_comparer") != 0 ||
                (int?)Value(objective, "_progressToCompare") != 3 || (string?)taskRow[0] != quest ||
                (string?)taskRow[1]["questId"] != quest || (int?)taskRow[1]["state"] != 2 ||
                (int?)raft[1]["movingSplineId"] != splineId)
                throw new InvalidDataException("The Wuling raft route no longer belongs to the authored q9 target.");

            var spline = ((JArray)level["splines"]!).Single(row => (int?)row["splineId"] == splineId);
            var knots = (JArray)spline["knots"]!;
            if ((bool?)spline["closed"] != false || knots.Count != 10 ||
                CommVector(spline["position"]).Any(value => value != 0) ||
                CommVector(spline["rotation"]).Any(value => value != 0) ||
                (int?)docks[0]["nodeIndex"] != 0 || (int?)docks[1]["nodeIndex"] != 9 ||
                (long?)docks[0]["bambooRaftDockLogicId"] != 10100020799 ||
                (long?)docks[1]["bambooRaftDockLogicId"] != 10100020797)
                throw new InvalidDataException("The Wuling quest raft changed its authored outbound spline or docks.");

            var data = Data(Path.Combine(json, "LevelScriptData", map, script + ".json"));
            var graph = data["actionMap"]!["dataMap"]!;
            var onPatrol = Node("headerList", 41, "LevelEvent_OnProxyPatrolCheckpointReach");
            var attach = Node("actionList", 42, "EntityAttachToParent");
            var patrolSplit = Node("actionList", 43, "Split");
            var patrolRadio = Node("actionList", 44, "PlayRadio");
            var patrolReport = Node("actionList", 45, "CallServer");
            var interaction = Node("headerList", 96, "EntityEvent_OnUIInteract");
            var riverClear = Node("getterList", 95, "BooleanCompare");
            var onArrival = Node("headerList", 72, "ScriptEvent_OnLeaderEnterTriggerVolume");
            var arrivalSplit = Node("actionList", 73, "Split");
            var performance = Node("actionList", 74, "StartLevelCustomPerformance");
            var stageSwitch = Node("actionList", 80, "SwitchInt");
            var play = Node("actionList", 82, "StartDialogAndTeleportAction");
            var close = Node("actionList", 75, "ExitLevelCustomPerformance");
            var gait = Node("actionList", 76, "RestoreCharacterGait");

            if ((int?)Value(onPatrol, "_filteredPatrolId") != 60003 || (int?)Value(onPatrol, "_filteredPointIndex") != 2 ||
                (string?)Value(onPatrol, "_targetProxy") != "adaxier_map02_e5m1dukou" || !Next(onPatrol, attach) ||
                (long?)Value(attach, "_parent")?["logicId"] != raftId ||
                !Next(attach, patrolSplit) || !((JArray)patrolSplit["_idList"]!).Select(id => (int)id).SequenceEqual([44]) ||
                !Next(patrolRadio, patrolReport) || !Reports(patrolReport, patrol) ||
                (long?)Value(interaction, "_targetEntity")?["logicId"] != raftId ||
                (int?)Value(interaction, "_optionIndexFilter") != 1 || (int?)interaction["_validate"]?["idRef"] != 95 ||
                (int?)Value(riverClear, "_comparer") != 0 || (string?)riverClear["_valueA"]?["path"] != "river" ||
                (int?)riverClear["_valueA"]?["paramSource"] != 300 || (bool?)Value(riverClear, "_valueB") != false ||
                !Next(interaction, Node("actionList", 97, "CallServer")) || !Reports(Node("actionList", 97, "CallServer"), board) ||
                (int?)Value(onArrival, "_triggerSlotIdFilter") != slot || !Next(onArrival, arrivalSplit) ||
                !((JArray)arrivalSplit["_idList"]!).Select(id => (int)id).SequenceEqual([74, 83]) ||
                !Reports(Node("actionList", 83, "CallServer"), arrive) || !Next(performance, stageSwitch) ||
                !((JArray)stageSwitch["_caseValueList"]!).Select(id => (int)id).SequenceEqual([0, 1, 2]) ||
                (int?)stageSwitch["_caseIDList"]?[2] != 82 || (string?)Value(play, "_dialogId") != dialog ||
                (string?)Value(play, "teleportId") != teleport || !Next(play, close) || !Next(close, gait) ||
                !Next(gait, Node("actionList", 77, "CallServer")) || !Reports(Node("actionList", 77, "CallServer"), finish))
                throw new InvalidDataException("The Wuling raft board, arrival, or dock cinema callback sequence changed.");

            var volume = ((JArray)data["triggerVolumes"]!).OfType<JArray>().Single(row => (int?)row[0] == slot)[1];
            var shape = Only(volume["shapeList"])!;
            var endCenter = CommVector(shape["position"]);
            var destination = CommVector(knots[9]["Position"]);
            var radius = (float?)shape["radius"] ?? 0;
            if ((int?)shape["shapeType"] != 2 || radius <= 0 ||
                (bool?)volume["waitSrvRes"] != false || destination.Zip(endCenter, (a, b) => (a - b) * (a - b)).Sum() > radius * radius)
                throw new InvalidDataException("The raft's last spline node no longer intersects the authored exit volume.");

            var layer = Data(Path.Combine(json, "LevelData", map, map + "_lv_data_sub_e5m1.json"));
            var brief = ((JArray)layer["levelScriptBriefDataDict"]!).OfType<JArray>().Single(row => (long?)row[0] == script)[1];
            var river = ((JArray)brief["propertyIdToKeyMap"]!).OfType<JArray>().Single(row => (string?)row[1] == "river");
            if ((int?)brief["maxStage"] != 3 || (int?)river[0] is not int riverProperty)
                throw new InvalidDataException("The trip's river boolean or final authored stage changed.");

            var validation = Data(Path.Combine(json, "GameplayConfig", "LevelScriptTeleportValidationDataTable.json"))
                ["teleportValidationDatas"]?[teleport];
            if ((string?)validation?["sceneId"] != map || (int?)validation["teleportReason"] != 1002 ||
                (long?)validation["subDataParentId"] != parent || (float?)validation["deviation"] != 0)
                throw new InvalidDataException("The Wuling raft's dock cinema teleport moved from its authored destination.");

            var manifest = File.ReadLines(Path.Combine(story, EndfieldStoryGraphs.IndexFile)).Select(JObject.Parse).Single(row =>
                (string?)row["asset_name"] == dialog);
            var nodes = (JArray)ReadDialogueGraph(story, manifest)["nodes"]!;
            if (nodes.Count != 2 || (string?)nodes[0]["$type"] != "Beyond.Gameplay.DialogTreeCinematicNode" ||
                (string?)nodes[0]["_actionData"]?["name"] != "dlgtl_e5m1_7_sub_1" ||
                (string?)nodes[1]["$type"] != "Beyond.Gameplay.DialogTreeFinishNode" || ((int?)nodes[1]["finishId"] ?? 0) != 0 ||
                (int?)dialogs[dialog] is not int wire)
                throw new InvalidDataException("The raft's dock film no longer has its authored single finish.");

            return new JObject
            {
                ["questId"] = quest, ["conditionId"] = condition, ["target"] = 3,
                ["raftId"] = raftId, ["splineId"] = splineId, ["riverProperty"] = riverProperty,
                ["outboundStart"] = new JArray(CommVector(knots[0]["Position"])),
                ["outboundEnd"] = new JArray(destination), ["arrivalCenter"] = new JArray(endCenter),
                ["arrivalRadius"] = radius, ["arrivalSlot"] = slot,
                ["dialogId"] = wire, ["teleportId"] = teleport,
                ["patrolEvent"] = patrol, ["boardEvent"] = board, ["arrivalEvent"] = arrive, ["finishEvent"] = finish,
            };

            JObject Node(string list, int id, string kind) =>
                ((JArray)graph[list]!).OfType<JObject>().SingleOrDefault(row => (int?)row["_ID"] == id &&
                    (string?)row["$type"] == "Beyond_Gameplay_Actions_" + kind) ??
                throw new InvalidDataException($"Missing authored raft action {id} ({kind}) in {list}.");

            static bool Next(JObject a, JObject b) => (int?)a["_nextID"] == (int?)b["_ID"];
            static bool Reports(JObject report, string key) => (string?)Value(report, "_eventName") == key &&
                (bool?)report["_waitForCallback"] == true && (bool?)report["_withEventArgs"] == false &&
                (bool?)report["_useCustomEvent"] == false;
        }
    }
}

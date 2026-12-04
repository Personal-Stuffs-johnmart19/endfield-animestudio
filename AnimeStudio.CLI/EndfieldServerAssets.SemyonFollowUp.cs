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
        private const string SemyonFollowUpQuest = "e1m3_q#76";
        private const string SemyonFollowUpDialogue = "dlg_e1m3_10d5";

        private static JObject SemyonFollowUp(string jsonDir, string levelId, int sceneId, JObject graph, JToken numbers,
            IReadOnlyDictionary<string, JToken> briefs)
        {
            const ulong scriptId = 2100130049;
            const int slot = 80001;
            const string validationId = "TpForLs_2100130049_dccc8c27";
            const string taskId = "0528a6dd";
            const string taskConditionId = "843e8f58";
            const string taskValue = "lt:p:" + taskId + ":" + taskConditionId;
            const string taskMax = "lt:mp:" + taskId + ":" + taskConditionId;
            var script = LoadValleyStoryScript(jsonDir, levelId, sceneId, scriptId, out var brief);
            var task = Only(script["taskMap"]);
            var taskObjective = Only(task?[1]?["conditionDict"]);
            var taskCondition = taskObjective?[1]?["condition"];
            if ((ulong?)script["scriptId"] != scriptId || (int?)script["startType"] != 1 || (int?)brief["maxStage"] != 1 ||
                (long?)brief["dataPath"]?["hash"] != 969827340458911959L ||
                !BindsProperty(1, taskValue) || !BindsProperty(1026, taskMax) ||
                !BitProperty(brief["properties"], taskValue, 3, 0) || !BitProperty(brief["properties"], taskMax, 3, 1) ||
                (string?)task?[0] != taskId || (bool?)task[1]?["needManualCheck"] != false || (int?)task[1]?["taskType"] != 0 ||
                (string?)taskObjective?[0] != taskConditionId || (bool?)taskObjective[1]?["isMainObjective"] != true ||
                !MainCondition(taskCondition, taskConditionId, "Beyond_Gameplay_CheckTalkOptionFinish") ||
                (string?)BppcScriptConstant(taskCondition, "_dialogId") != SemyonFollowUpDialogue ||
                (int?)BppcScriptConstant(taskCondition, "_finishId") != -1)
                throw new InvalidDataException("Semyon's follow-up script no longer records the authored dialogue in its separate level task.");

            var map = script["actionMap"]?["dataMap"];
            var header = Only(map?["headerList"]);
            var travel = Only(map?["actionList"]);
            if (!MainAction(header, "ScriptEvent_OnLeaderEnterTriggerVolume", false) ||
                (int?)header?["_ID"] != 5 || (int?)header["_nextID"] != 6 || (int?)header["_triggerTarget"] != 0 ||
                (bool?)BppcScriptConstant(header, "_validate") != true || (int?)BppcScriptConstant(header, "_triggerSlotIdFilter") != slot ||
                !MainAction(travel, "StartDialogAndTeleportAction", true) || (int?)travel?["_ID"] != 6 || (int?)travel["_nextID"] != -1 ||
                (string?)travel["_uid"] != "dccc8c27" || (int?)travel["levelIdStr"]?["paramSource"] != 1000 ||
                (int?)BppcScriptConstant(travel, "teleportUIType") != 0 || (string?)BppcScriptConstant(travel, "teleportId") != validationId ||
                (string?)BppcScriptConstant(travel, "_dialogId") != SemyonFollowUpDialogue)
                throw new InvalidDataException("Semyon's follow-up leader touch no longer starts the authored dialogue and same-scene teleport.");
            var (center, yaw, bounds) = BppcLeaderGeometry(script, slot, expectedShape: 1);

            var validation = Data(Path.Combine(jsonDir, "GameplayConfig", "LevelScriptTeleportValidationDataTable.json"))
                ["teleportValidationDatas"]?[validationId];
            if ((string?)validation?["id"] != validationId || (ulong?)validation["subDataParentId"] != 2100130000 ||
                (string?)validation["sceneId"] != levelId || (int?)validation["teleportReason"] != 1002 ||
                (int?)validation["uiTypeOut"] != 0 || (float?)validation["deviation"] != 0f)
                throw new InvalidDataException("Semyon's follow-up teleport is missing its mounted reason-1002 validation.");
            var position = Vector(validation["position"]);
            var rotation = Vector(validation["rotationEuler"]);
            if (rotation[0] != 0f || rotation[2] != 0f ||
                !Matches(position, Vector(BppcScriptConstant(travel, "position"))) ||
                !Matches(rotation, Vector(BppcScriptConstant(travel, "rotationEuler"))))
                throw new InvalidDataException("Semyon's follow-up action and validation disagree about the landing pose.");

            var info = briefs.GetValueOrDefault(SemyonFollowUpDialogue);
            if ((int?)numbers["dialogs"]?[SemyonFollowUpDialogue] != 893 || (int?)info?["dialogType"] != 2 ||
                info["npcProxyIds"] is not (null or { Type: JTokenType.Null } or JArray { Count: 0 }))
                throw new InvalidDataException("Semyon's follow-up dialogue no longer has the authored scripted registry entry.");
            var nodes = RootedDialogueNodes(graph, 2, ["TreeTrunkNode", "TreeTrunkNode", "TreeFinishNode", "TreeExSummaryNode"],
                [("0", "1"), ("0", "3"), ("1", "2")], "Semyon's follow-up dialogue");
            if (!RefiningFinish(nodes[2], 0))
                throw new InvalidDataException("Semyon's follow-up dialogue no longer has one choice-free finish.");

            return new JObject
            {
                ["questId"] = SemyonFollowUpQuest, ["conditionId"] = "0caf2611", ["predecessor"] = SemyonWeaponQuest,
                ["scriptId"] = scriptId, ["slot"] = slot, ["center"] = new JArray(center), ["yaw"] = yaw, ["half"] = bounds["box"]!.DeepClone(),
                ["dialogId"] = (int)numbers["dialogs"]![SemyonFollowUpDialogue]!, ["finishId"] = 0,
                ["validationId"] = validationId, ["landingPosition"] = new JArray(position), ["landingYaw"] = rotation[1],
            };

            bool BindsProperty(int id, string key) => (brief["propertyIdToKeyMap"] as JArray)?.Any(row =>
                row is JArray { Count: 2 } && (int?)row[0] == id && (string?)row[1] == key) == true;
            static bool MainAction(JToken? node, string type, bool current) => (string?)node?["$type"] == "Beyond_Gameplay_Actions_" + type &&
                (int?)node["scopeMask"] == 1 && (bool?)node["useCurrentScope"] == current && (bool?)node["useGraphScope"] == true;
            static bool Matches(float[] left, float[] right) => left.Zip(right).All(pair => MathF.Abs(pair.First - pair.Second) < 0.001f);
            static float[] Vector(JToken? value)
            {
                var coordinates = new[] { "x", "y", "z" }.Select(axis => (float?)value?[axis] ?? float.NaN).ToArray();
                return coordinates.All(float.IsFinite) ? coordinates : throw new InvalidDataException("Semyon's follow-up has an invalid teleport pose.");
            }
        }
    }
}

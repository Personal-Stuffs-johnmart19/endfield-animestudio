#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private const ulong BppcExitScript = 2100130031;
        private const int BppcExitSlot = 80001;
        private const int BppcExitWallAction = 20;
        private const int BppcExitWallSlot = 80003;
        private const int BppcExitWallEnabledStage = 1;
        private const int BppcExitWallDisabledStage = 2;
        private const float BppcExitDelaySeconds = 4f;
        private const string BppcExitImmediateEvent = "#9d960693";
        private const string BppcExitDelayedEvent = "#518e4df4";

        private static JObject BppcExitRoute(string jsonDir, string missionId, string level, int scene, string questId,
            string conditionId, string predecessor, string followUpQuestId)
        {
            var script = LoadValleyStoryScript(jsonDir, level, scene, BppcExitScript, out var brief);
            var layer = Data(Path.Combine(jsonDir, "LevelData", level, level + "_lv_data_sub_e1m3.json"));
            var wall = (layer["airWalls"] as JArray)?.SingleOrDefault(row =>
                (ulong?)row["scriptId"] == BppcExitScript && (int?)row["slotId"] == BppcExitWallSlot);
            if ((int?)brief["maxStage"] != 3 || (bool?)wall?["defaultOn"] != false ||
                wall["polyLineWalls"] is not JArray { Count: 1 })
                throw new InvalidDataException("The BPPC exit no longer has its authored stages and script-owned air wall.");

            var (center, yaw, bounds) = BppcExitTrigger(script);
            return new JObject
            {
                ["missionId"] = missionId, ["questId"] = questId, ["conditionId"] = conditionId, ["predecessor"] = predecessor,
                ["followUpQuestId"] = followUpQuestId,
                ["value"] = 1, ["sceneId"] = scene, ["scriptId"] = BppcExitScript, ["triggerSlot"] = BppcExitSlot,
                ["center"] = new JArray(center), ["yaw"] = yaw, ["bounds"] = bounds,
                ["immediateEvent"] = BppcExitImmediateEvent, ["delayedEvent"] = BppcExitDelayedEvent, ["delaySeconds"] = BppcExitDelaySeconds,
                ["wallActionId"] = BppcExitWallAction, ["wallSlot"] = BppcExitWallSlot,
                ["wallEnabledStage"] = BppcExitWallEnabledStage, ["wallDisabledStage"] = BppcExitWallDisabledStage,
            };
        }

        internal static (float[] Center, float Yaw, JObject Bounds) BppcExitTrigger(JToken script)
        {
            var map = script["actionMap"]?["dataMap"];
            if ((ulong?)script["scriptId"] != BppcExitScript || (int?)script["startType"] != 1 || (int?)script["endType"] != 1 ||
                map?["headerList"] is not JArray headers || map["actionList"] is not JArray actions || map["getterList"] is not JArray getters)
                throw new InvalidDataException("The BPPC exit is no longer a manual level script.");

            var entry = Header("ScriptEvent_OnLeaderEnterTriggerVolume", "_triggerSlotIdFilter", BppcExitSlot);
            var intro = Branches(Next(entry, "Split", current: false), "BlendToCameraTransformWithoutBack", "WaitForSeconds");
            var firstRadio = Next(intro[1], "Play3DRadioAndWait");
            var patrolBranches = Branches(Next(firstRadio, "Split", current: false), "Play3DRadio", "WaitForSeconds");
            var patrol = Next(patrolBranches[1], "EnemyPatrolStart");
            var blend = Next(patrol, "BlendOutFromCamera");
            var wall = Next(blend, "AirWallEnable");
            if ((int?)intro[0]["_nextID"] != -1 || (float?)BppcScriptConstant(intro[1], "_seconds") != 0.5f ||
                (string?)BppcScriptConstant(firstRadio, "_radioId") != "radio_e1m3_14d5" ||
                (int?)patrolBranches[0]["_nextID"] != -1 || (string?)BppcScriptConstant(patrolBranches[0], "_radioId") != "radio_e1m3_35" ||
                (float?)BppcScriptConstant(patrolBranches[1], "_seconds") != 1f ||
                (int?)wall["_ID"] != BppcExitWallAction || !Wall(wall, true))
                throw new InvalidDataException("The BPPC exit no longer enables its air wall after the radio and patrol sequence.");

            // Both branches start after wall activation. The four-second branch runs independently of the immediate reply.
            var callbacks = Branches(Next(wall, "Split", current: false), "WaitForSeconds", "CallServer");
            if ((float?)BppcScriptConstant(callbacks[0], "_seconds") != BppcExitDelaySeconds ||
                !Callback(Next(callbacks[0], "CallServer"), BppcExitDelayedEvent) || !Callback(callbacks[1], BppcExitImmediateEvent))
                throw new InvalidDataException("The BPPC exit no longer reaches its immediate and delayed waiting callbacks.");

            var active = Header("ScriptEvent_OnScriptActive");
            var stageChanged = Header("ScriptEvent_OnScriptStageChanged", "_newStageFilter", BppcExitWallDisabledStage);
            var stages = Next(active, "SwitchInt", current: false);
            var stageGetterId = (int?)stages["_value"]?["idRef"];
            var stageGetter = getters.SingleOrDefault(node => (int?)node["_ID"] == stageGetterId);
            if ((int?)stages["_value"]?["paramSource"] != -1 || !Is(stageGetter, "GetLevelScriptStage", current: false) ||
                (int?)stageGetter?["_scriptPtr"]?["paramSource"] != 1002 || (int?)stages["_nextID"] != -1 ||
                (int?)stages["_defaultID"] != 0 || stages["_caseValueList"] is not JArray cases ||
                !cases.Values<int>().SequenceEqual(new[] { 0, BppcExitWallEnabledStage, BppcExitWallDisabledStage }) ||
                stages["_caseIDList"] is not JArray { Count: 3 } links || (int?)links[0] != -1)
                throw new InvalidDataException("The BPPC exit no longer restores its air wall from the current script stage.");
            var enabled = Action(links[1], "AirWallEnable");
            var disabled = Action(links[2], "AirWallEnable");
            if (!Wall(enabled, true) || (int?)enabled["_nextID"] != -1 || !Wall(disabled, false) ||
                (int?)disabled["_nextID"] != -1 || !ReferenceEquals(Next(stageChanged, "AirWallEnable"), disabled))
                throw new InvalidDataException("The BPPC exit no longer enables its air wall at stage 1 and disables it at stage 2.");

            return BppcLeaderGeometry(script, BppcExitSlot, expectedShape: 1);

            JToken Header(string type, string? filter = null, JToken? value = null)
            {
                var header = headers.SingleOrDefault(node => Is(node, type, current: false) &&
                    (filter == null || JToken.DeepEquals(BppcScriptConstant(node, filter), value)));
                if (header == null || (bool?)header["_filterMode"] != (filter != null) ||
                    (bool?)BppcScriptConstant(header, "_validate") != true || (int?)header["_triggerTarget"] != 0)
                    throw new InvalidDataException($"The BPPC exit is missing its {type} header.");
                return header;
            }

            JToken Action(JToken? id, string type, bool current = true)
            {
                var node = actions.SingleOrDefault(candidate => (int?)candidate["_ID"] == (int?)id);
                if (node == null || !Is(node, type, current) || (type != "Split" && node["_idList"] is JArray { Count: > 0 }))
                    throw new InvalidDataException($"The BPPC exit no longer reaches {type} on its authored branch.");
                return node;
            }

            JToken Next(JToken node, string type, bool current = true) => Action(node["_nextID"], type, current);

            JToken[] Branches(JToken split, string first, string second)
            {
                if ((int?)split["_nextID"] != -1 || split["_idList"] is not JArray { Count: 2 } links)
                    throw new InvalidDataException("The BPPC exit split no longer has its two authored branches.");
                return [Action(links[0], first), Action(links[1], second)];
            }

            static bool Is(JToken? node, string type, bool current) =>
                (string?)node?["$type"] == "Beyond_Gameplay_Actions_" + type && (int?)node["scopeMask"] == 1 &&
                (bool?)node["useCurrentScope"] == current && (bool?)node["useGraphScope"] == true;

            static bool Wall(JToken node, bool enable)
            {
                var pointer = BppcScriptConstant(node, "_airWallPtr");
                return (bool?)pointer?["useSlotId"] == true && (ulong?)pointer["logicId"] == 0 && (int?)pointer["slotId"] == BppcExitWallSlot &&
                    (bool?)BppcScriptConstant(node, "_enable") == enable;
            }

            static bool Callback(JToken node, string name) => (int?)node["_nextID"] == -1 && (string?)node["_uid"] == name[1..] &&
                (string?)BppcScriptConstant(node, "_eventName") == name && (bool?)node["_useCustomEvent"] == false &&
                (bool?)node["_withEventArgs"] == false && (bool?)node["_waitForCallback"] == true;
        }
    }
}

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
        private const string DirectorMessageQuest = "e1m3_q#23";
        private const ulong DirectorMessageScript = 2100130048;
        private const string DirectorMessageDialogue = "dlg_e1m3_8";
        private const string DirectorMessageRemote = "remotecomm_e1m3_2";

        internal static JObject DirectorMessageBindings(JToken script, JToken brief, JToken? validation, string level)
        {
            const int slot = 80001;
            const string startEvent = "#9222d2d4";
            const string startAction = "91c0967c";
            const string taskId = "5b66b06c";
            const string taskConditionId = "d26777ef";
            var graph = script["actionMap"]?["dataMap"];
            if ((ulong?)script["scriptId"] != DirectorMessageScript || (int?)script["startType"] != 1 || (int?)script["endType"] != 1 ||
                (int?)brief["maxStage"] != 2 || graph?["headerList"] is not JArray { Count: 3 } headers || graph["actionList"] is not JArray actions)
                throw new InvalidDataException("Director Qin's message no longer uses its authored manual storyline script.");

            var tasks = Pairs(script["taskMap"], "Director Qin script tasks").ToArray();
            if (tasks.Length != 1 || tasks[0].Key != taskId || (bool?)tasks[0].Value["needManualCheck"] != false)
                throw new InvalidDataException("Director Qin's message no longer tracks its authored script task.");
            var conditions = Pairs(tasks[0].Value["conditionDict"], "Director Qin task conditions").ToArray();
            var check = conditions.Length == 1 ? conditions[0].Value : null;
            var taskCondition = check?["condition"];
            if ((bool?)check?["isMainObjective"] != true || conditions[0].Key != taskConditionId ||
                (string?)taskCondition?["uniqueId"] != taskConditionId || (string?)taskCondition["$type"] != "Beyond_Gameplay_CheckTalkOptionFinish" ||
                !Main(taskCondition, false) || (string?)BppcScriptConstant(taskCondition, "_dialogId") != OrigocrustDialogue ||
                (int?)BppcScriptConstant(taskCondition, "_finishId") != 0 ||
                !TaskProperty(1, $"lt:p:{taskId}:{taskConditionId}", 0) || !TaskProperty(1026, $"lt:mp:{taskId}:{taskConditionId}", 1))
                throw new InvalidDataException("Director Qin's script no longer waits for Andre's authenticated Origocrust dialogue finish.");

            var byId = actions.ToDictionary(action => (int)action["_ID"]!);
            var exit = Header("LevelEvent_OnDialogExit", true);
            var exitActions = Branch(exit, "BlackScreenFadeIn", "CallServer");
            if ((string?)BppcScriptConstant(exit, "_filteredDialogId") != OrigocrustDialogue ||
                (int?)BppcScriptConstant(exit, "_filteredFinishId") != 0 || !Fade(exitActions[0]) || !Callback(exitActions[1], startEvent))
                throw new InvalidDataException("Andre's Origocrust dialogue no longer fades before its waiting Director Qin callback.");

            var touch = Header("ScriptEvent_OnLeaderEnterTriggerVolume", true);
            var arrive = Header("LevelEvent_OnTeleportFinish", false);
            if ((int?)BppcScriptConstant(touch, "_triggerSlotIdFilter") != slot || (int?)touch["_triggerTarget"] != 0 ||
                (string?)BppcScriptConstant(arrive, "actionId") != startAction || (int?)arrive["_triggerTarget"] != 0)
                throw new InvalidDataException("Director Qin's message no longer has its authored leader trigger and teleport-finish filter.");
            var rows = Pairs(validation, "Director Qin teleport validations").ToLookup(pair => pair.Key, StringComparer.Ordinal);
            var (touchBinding, position, angles) = Outcome(touch, "25eae239", "#41fe1c3f");
            var (arrivalBinding, afterArrival, arrivalAngles) = Outcome(arrive, "ca0c03d3", "#e2e0953a");
            if (!afterArrival.SequenceEqual(position) || !arrivalAngles.SequenceEqual(angles) || angles[0] != 0 || angles[2] != 0)
                throw new InvalidDataException("Director Qin's message branches no longer share the authored landing pose.");
            var (center, yaw, bounds) = BppcLeaderGeometry(script, slot, expectedShape: 1);
            return new JObject
            {
                ["scriptId"] = DirectorMessageScript, ["triggerSlot"] = slot, ["center"] = new JArray(center), ["yaw"] = yaw, ["bounds"] = bounds,
                // This action identifies the authored arrival header. The preceding retail teleport writer is unavailable.
                ["startEvent"] = startEvent, ["startAction"] = startAction, ["remoteCommId"] = DirectorMessageRemote,
                ["landingPosition"] = new JArray(position), ["landingYaw"] = angles[1], ["touch"] = touchBinding, ["arrival"] = arrivalBinding,
            };

            bool TaskProperty(int id, string key, int expected)
            {
                var mapping = (brief["propertyIdToKeyMap"] as JArray)?.SingleOrDefault(pair => pair is JArray { Count: 2 } && (int?)pair[0] == id);
                var property = (brief["properties"] as JArray)?.SingleOrDefault(row => (string?)row["key"] == key);
                return (string?)mapping?[1] == key && (int?)property?["value"]?["type"] == 3 &&
                    property["value"]?["valueArray"] is JArray { Count: 1 } values && (int?)values[0]["valueBit64"] == expected;
            }

            JToken Header(string type, bool filtered)
            {
                var header = headers.SingleOrDefault(node => Is(node, type, false));
                if (header == null || (bool?)BppcScriptConstant(header, "_validate") != true || (bool?)header["_filterMode"] != filtered)
                    throw new InvalidDataException($"Director Qin's message is missing its {type} header.");
                return header;
            }

            JToken[] Branch(JToken header, params string[] types)
            {
                var branch = new JToken[types.Length];
                var node = header;
                for (var index = 0; index < types.Length; index++)
                {
                    var action = (int?)node["_nextID"] is int next ? byId.GetValueOrDefault(next) : null;
                    if (!Is(action, types[index], true) || action!["_idList"] is JArray { Count: > 0 })
                        throw new InvalidDataException($"Director Qin's message no longer reaches {types[index]} in order.");
                    branch[index] = node = action;
                }
                if ((int?)node["_nextID"] != -1)
                    throw new InvalidDataException("Director Qin's message branch no longer ends at the authored callback.");
                return branch;
            }

            (JObject Binding, float[] Position, float[] Angles) Outcome(JToken header, string actionId, string terminalEvent)
            {
                var outcome = Branch(header, "BlackScreenFadeIn", "StartLevelCustomPerformance", "SetEnablePlayerMove", "WaitForSeconds",
                    "BlackScreenFadeOut", "WaitForSeconds", "PlayRemoteComm", "StartDialogAndTeleportAction", "SetEnablePlayerMove",
                    "ExitLevelCustomPerformance", "BlackScreenFadeIn", "CallServer");
                var travel = outcome[7];
                var pos = Vector(BppcScriptConstant(travel, "position"));
                var rot = Vector(BppcScriptConstant(travel, "rotationEuler"));
                var id = $"TpForLs_{DirectorMessageScript}_{actionId}";
                var validationRow = rows[id].SingleOrDefault().Value;
                if (!Fade(outcome[0]) || (bool?)BppcScriptConstant(outcome[2], "_enable") != false ||
                    (float?)BppcScriptConstant(outcome[3], "_seconds") != 0.2f || (float?)BppcScriptConstant(outcome[5], "_seconds") != 0.3f ||
                    (string?)BppcScriptConstant(outcome[6], "_remoteCommId") != DirectorMessageRemote || (string?)travel["_uid"] != actionId ||
                    (string?)BppcScriptConstant(travel, "_dialogId") != DirectorMessageDialogue || (int?)travel["levelIdStr"]?["paramSource"] != 1000 ||
                    (int?)BppcScriptConstant(travel, "teleportUIType") != 0 || (string?)BppcScriptConstant(travel, "teleportId") != id ||
                    (bool?)BppcScriptConstant(outcome[8], "_enable") != true || !Fade(outcome[10]) || !Callback(outcome[11], terminalEvent) ||
                    (string?)validationRow?["id"] != id || (string?)validationRow["sceneId"] != level ||
                    (int?)validationRow["teleportReason"] != 1002 || (int?)validationRow["uiTypeOut"] != 0 ||
                    (ulong?)validationRow["subDataParentId"] != 2100130000 || !Coincident(validationRow["position"], pos) ||
                    !Coincident(validationRow["rotationEuler"], rot))
                    throw new InvalidDataException($"Director Qin's message branch {actionId} no longer matches its remote dialogue, local teleport, and waiting callback.");
                return (new JObject { ["clientAction"] = actionId, ["terminalEvent"] = terminalEvent, ["validationId"] = id }, pos, rot);
            }

            static bool Main(JToken? node, bool current) => (int?)node?["scopeMask"] == 1 &&
                (bool?)node["useCurrentScope"] == current && (bool?)node["useGraphScope"] == true;
            static bool Is(JToken? node, string type, bool current) =>
                (string?)node?["$type"] == "Beyond_Gameplay_Actions_" + type && Main(node, current);
            static bool Fade(JToken node) => (bool?)BppcScriptConstant(node, "_black") == true &&
                (bool?)BppcScriptConstant(node, "_blockInput") == true && (float?)BppcScriptConstant(node, "_duration") == 0f;
            static bool Callback(JToken node, string name) => (string?)node["_uid"] == name[1..] &&
                (string?)BppcScriptConstant(node, "_eventName") == name && (bool?)node["_waitForCallback"] == true &&
                (bool?)node["_useCustomEvent"] == false && (bool?)node["_withEventArgs"] == false;
            static bool Coincident(JToken? raw, float[] authored) => Vector(raw).Zip(authored).All(axis => Math.Abs(axis.First - axis.Second) <= 0.0001f);
            static float[] Vector(JToken? row)
            {
                var values = new[] { "x", "y", "z" }.Select(axis => (float?)row?[axis] ?? float.NaN).ToArray();
                if (!values.All(float.IsFinite)) throw new InvalidDataException("Director Qin's message has an invalid landing vector.");
                return values;
            }
        }
    }
}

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
        private const string SubPacLessonQuest = "e1m6_q#5";
        private const string SubPacLessonPredecessor = "e1m6_q#3";
        private const string SubPacLessonCondition = "a946d96e";
        private const ulong SubPacLessonScript = 200020000;
        private const string SubPacLessonCallback = "#236df247";

        private static JObject ExportSubPacLesson(string jsonDir, JToken layer, IReadOnlyDictionary<string, JToken> quests)
        {
            var quest = quests.GetValueOrDefault(SubPacLessonQuest);
            var condition = Only(quest?["objectiveList"])?["condition"];
            if (!BridgeChainQuest(quest, SubPacLessonQuest, SubPacLessonPredecessor, 1) ||
                !MainCondition(condition, SubPacLessonCondition, "Beyond.Gameplay.CheckLevelScriptPropertyBool, Gameplay.Beyond") ||
                (string?)condition?["_mapId"]?["constValue"] != ValleyPassDestination ||
                (ulong?)condition["_scriptId"]?["constValue"]?["scriptId"] != SubPacLessonScript ||
                (string?)condition["_key"]?["constValue"] != "done" ||
                (bool?)condition["_value"]?["constValue"] != true || (int?)condition["_comparer"]?["constValue"] != 0)
                throw new InvalidDataException("The Valley Sub-PAC introduction no longer requires the authored done property.");

            var brief = (layer["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(pair =>
                pair is JArray { Count: 2 } && (ulong?)pair[0] == SubPacLessonScript)?[1];
            if ((ulong?)brief?["scriptId"] != SubPacLessonScript ||
                (long?)brief["dataPath"]?["hash"] != 4941217297688674427L || (ulong?)brief["parentLevelScriptId"] != 0 ||
                (int?)brief["levelScriptType"] != 1 || (int?)brief["maxStage"] != 3 ||
                brief["properties"] is not JArray { Count: 4 } || brief["propertyIdToKeyMap"] is not JArray { Count: 4 } keys)
                throw new InvalidDataException("The Valley Sub-PAC introduction script brief changed.");

            var script = Data(Path.Combine(jsonDir, "LevelScriptData", ValleyPassDestination, $"{SubPacLessonScript}.json"));
            var (active, activeRadius) = BridgeInspectionSphere(script["activeShapeList"], 125f);
            const int outerSlot = 80002;
            const int innerSlot = 80003;
            var (outerCenter, _, outerBounds) = BppcLeaderGeometry(script, outerSlot, 2);
            var (innerCenter, _, innerBounds) = BppcLeaderGeometry(script, innerSlot, 2);
            var map = script["actionMap"]?["dataMap"];
            var header = Only(map?["headerList"]);
            if ((ulong?)script["scriptId"] != SubPacLessonScript || (ulong?)script["parentLevelScriptId"] != 0 ||
                (int?)script["startType"] != 0 || (int?)script["endType"] != 0 ||
                script["triggerVolumes"] is not JArray { Count: 2 } ||
                !SubPacNode(header, "ScriptEvent_OnLeaderEnterTriggerVolume", 6, "6850c5bb", 7, current: false) ||
                (int?)BppcScriptConstant(header, "_triggerSlotIdFilter") != innerSlot ||
                (bool?)BppcScriptConstant(header, "_validate") != true || (bool?)header?["_filterMode"] != true ||
                (int?)header["_triggerActiveDuring"] != 0 || (int?)header["_triggerTarget"] != 0 ||
                map?["getterList"] is not JArray { Count: 0 } || map["actionList"] is not JArray { Count: 5 } actions ||
                !SubPacNode(actions[0], "ToggleClearScreen", 7, "9d94f3e7", 8, current: true) ||
                (bool?)BppcScriptConstant(actions[0], "_isShow") != false ||
                !SubPacNode(actions[1], "BlendToCameraTransformWithoutBack", 8, "7dac0101", 9, current: true) ||
                !SubPacNode(actions[2], "BlendOutFromCamera", 9, "67963e63", 10, current: true) ||
                !SubPacNode(actions[3], "ToggleClearScreen", 10, "94a2b07a", 11, current: true) ||
                (bool?)BppcScriptConstant(actions[3], "_isShow") != true ||
                !BridgeInspectionCallback(actions[4], 11, SubPacLessonCallback))
                throw new InvalidDataException("The Valley Sub-PAC introduction no longer ends its camera sequence with the authored inner-volume callback.");

            const string taskId = "1cd676f8";
            const string taskCondition = "1bcff5e7";
            var tasks = Pairs(script["taskMap"], "Sub-PAC introduction tasks").ToDictionary(row => row.Key, row => row.Value);
            var task = tasks.GetValueOrDefault(taskId);
            var guide = task is null ? null : Pairs(task["conditionDict"], "Sub-PAC introduction task conditions")
                .SingleOrDefault(row => row.Key == taskCondition).Value?["condition"];
            if ((string?)guide?["$type"] != "Beyond_Gameplay_CheckGuideGroupComplete" ||
                (string?)guide["uniqueId"] != taskCondition ||
                (string?)BppcScriptConstant(guide, "_guideGroupId") != "guide_group_depot_unloader_e1m6" ||
                (int?)BppcScriptConstant(guide, "_completeType") != 0)
                throw new InvalidDataException("The Valley Sub-PAC introduction no longer has its separate Depot Unloader guide task.");

            int Property(string name, int type, long expected)
            {
                var value = SubPacProperty(brief["properties"], name);
                var key = keys.SingleOrDefault(pair => pair is JArray { Count: 2 } && (string?)pair[1] == name);
                if ((int?)value?["type"] != type || (long?)Only(value["valueArray"])?["valueBit64"] != expected ||
                    (int?)key?[0] is not int id || id <= 0)
                    throw new InvalidDataException($"The Valley Sub-PAC introduction property {name} changed.");
                return id;
            }

            return new JObject
            {
                ["questId"] = SubPacLessonQuest, ["predecessor"] = SubPacLessonPredecessor, ["conditionId"] = SubPacLessonCondition,
                ["scriptId"] = SubPacLessonScript, ["callbackEvent"] = SubPacLessonCallback,
                ["activationCenter"] = new JArray(active), ["activationRadius"] = activeRadius,
                ["outer"] = new JObject { ["slot"] = outerSlot, ["center"] = new JArray(outerCenter), ["radius"] = (float)outerBounds["sphere"]! },
                ["inner"] = new JObject { ["slot"] = innerSlot, ["center"] = new JArray(innerCenter), ["radius"] = (float)innerBounds["sphere"]! },
                ["doneProperty"] = Property("done", 1, 0), ["guideProperty"] = Property("guide", 1, 0),
                ["taskProgressProperty"] = Property($"lt:p:{taskId}:{taskCondition}", 3, 0),
                ["taskTargetProperty"] = Property($"lt:mp:{taskId}:{taskCondition}", 3, 1),
            };
        }
    }
}

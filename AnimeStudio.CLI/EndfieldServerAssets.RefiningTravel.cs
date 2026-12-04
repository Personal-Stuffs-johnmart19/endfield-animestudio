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
        private const ulong RefiningTravelScript = 2100130030;
        private const string RefiningExitEvent = "#e6e4d087";
        private const string RefiningArrivalEvent = "#50706585";
        private const string RefiningArrivalAction = "90e65373";

        private static JObject LoadRefiningTravel(string json, string level, int scene, string exitQuestId,
            JToken exitCondition, string arrivalQuestId, string dialogue)
        {
            var script = LoadValleyStoryScript(json, level, scene, RefiningTravelScript);
            var table = Path.Combine(json, "GameplayConfig", "GuideTeleportValidationDataTable.json");
            return RefiningTravel(script, dialogue, level, Data(table)["teleportValidationDatas"], exitQuestId,
                (string)exitCondition["uniqueId"]!, arrivalQuestId);
        }

        internal static JObject RefiningTravel(JToken script, string dialogue, string level, JToken? poses,
            string exitQuestId, string exitConditionId, string arrivalQuestId)
        {
            var map = script["actionMap"]?["dataMap"];
            if ((ulong?)script["scriptId"] != RefiningTravelScript || (int?)script["startType"] != 1 ||
                map?["headerList"] is not JArray headers || map["actionList"] is not JArray actions)
                throw new InvalidDataException("The Refining Unit travel script is not a manual Valley script.");
            var byId = actions.ToDictionary(action => (int)action["_ID"]!);
            var exitHeader = headers.SingleOrDefault(header => Is(header, "LevelEvent_OnDialogExit", false) &&
                (string?)Constant(header, "_filteredDialogId") == dialogue);
            var exitFade = Next(exitHeader);
            var exit = Next(exitFade);
            if ((bool?)exitHeader?["_filterMode"] != true || (bool?)Constant(exitHeader, "_validate") != true ||
                (int?)Constant(exitHeader, "_filteredFinishId") != -1 ||
                !Fade(exitFade) || !Callback(exit, RefiningExitEvent))
                throw new InvalidDataException("The Andre dialogue exit no longer fades before its waiting travel callback.");

            var arrivalHeader = headers.SingleOrDefault(header => Is(header, "LevelEvent_OnTeleportFinish", false) &&
                (string?)Constant(header, "actionId") == RefiningArrivalAction);
            var arrivalFade = Next(arrivalHeader);
            var performance = Next(arrivalFade);
            var split = Next(performance);
            var arrival = (split?["_idList"] as JArray)?.Values<int>()
                .Select(id => byId.GetValueOrDefault(id)).SingleOrDefault(action => Callback(action, RefiningArrivalEvent));
            if ((bool?)arrivalHeader?["_filterMode"] != false || (bool?)Constant(arrivalHeader, "_validate") != true ||
                !Fade(arrivalFade) || !Is(performance, "StartLevelCustomPerformance", true) ||
                !Is(split, "Split", false) || (int?)split?["_nextID"] != -1 || arrival == null)
                throw new InvalidDataException("The Refining Unit teleport finish no longer starts the expected arrival performance and callback.");

            const string guidePrefix = "TpForGd_guide_group_open_shared_building_";
            var guideIds = new[] { "17dfc373", "1f7fe839", "933d08ec" }.Select(suffix => guidePrefix + suffix).ToArray();
            var rows = Pairs(poses, "Shared Building guide teleport validations").ToLookup(pair => pair.Key, StringComparer.Ordinal);
            var pose = rows[guideIds[0]].SingleOrDefault().Value;
            if (!guideIds.All(id =>
            {
                var row = rows[id].SingleOrDefault().Value;
                return (string?)row?["id"] == id && (string?)row["sceneId"] == level &&
                    (int?)row["teleportReason"] == 1003 && (ulong?)row["subDataParentId"] == 0 &&
                    Coincident(row["position"], pose?["position"]) && Coincident(row["rotationEuler"], pose?["rotationEuler"]);
            }))
                throw new InvalidDataException("The three Shared Building guide variants no longer share the same Valley pose.");

            // These authored guide rows supply a provisional landing. The story script does not specify that pose.
            return new JObject
            {
                ["scriptId"] = RefiningTravelScript,
                ["exitEvent"] = RefiningExitEvent,
                ["arrivalEvent"] = RefiningArrivalEvent,
                ["arrivalAction"] = RefiningArrivalAction,
                ["exitQuestId"] = exitQuestId,
                ["exitConditionId"] = exitConditionId,
                ["arrivalQuestId"] = arrivalQuestId,
                ["landingValidationId"] = guideIds[0],
            };

            JToken? Next(JToken? node) => (int?)node?["_nextID"] is int id ? byId.GetValueOrDefault(id) : null;

            static JToken? Constant(JToken? node, string field) =>
                (int?)node?[field]?["paramSource"] == 0 ? node[field]?["constValue"] : null;
            static bool Is(JToken? node, string type, bool current) =>
                (string?)node?["$type"] == "Beyond_Gameplay_Actions_" + type && (int?)node["scopeMask"] == 1 &&
                (bool?)node["useCurrentScope"] == current && (bool?)node["useGraphScope"] == true;
            static bool Fade(JToken? node) => Is(node, "BlackScreenFadeIn", true) &&
                (bool?)Constant(node, "_black") == true && (bool?)Constant(node, "_blockInput") == true;
            static bool Callback(JToken? node, string name) => Is(node, "CallServer", true) &&
                (string?)node!["_uid"] == name[1..] && (string?)Constant(node, "_eventName") == name &&
                (bool?)node["_useCustomEvent"] == false && (bool?)node["_withEventArgs"] == false &&
                (bool?)node["_waitForCallback"] == true && (int?)node["_nextID"] == -1;
            static bool Coincident(JToken? row, JToken? basis) => new[] { "x", "y", "z" }.All(axis =>
                (float?)row?[axis] is float coordinate && float.IsFinite(coordinate) && coordinate == (float?)basis?[axis]);
        }
    }
}

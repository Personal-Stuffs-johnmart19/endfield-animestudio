#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private const ulong BridgeLoweringScript = 2100170009;
        private const string BridgeLoweringCondition = "c841756e";
        private const int BridgeLoweringSlot = 80001;
        private const string BridgeLoweringAction = "30ce631c";
        private const string BridgeLoweringBegin = "#44685d61";
        private const string BridgeLoweringBlackout = "#e2e0953a";
        private const string BridgeLoweringResume = "#7d739247";
        private const string BridgeLoweringArrival = "#6c17b86f";

        private static JObject BridgeLowering(string jsonDir, JToken missionLayer, JToken? quest)
        {
            ValidateBridgeLoweringObjective(quest);
            var script = BridgeInspectionScriptData(jsonDir, missionLayer, BridgeLoweringScript, 1, 6116301298028816091L, out _, maxStage: 2);
            var (activeCenter, activeRadius) = BridgeInspectionSphere(script["activeShapeList"], 125f);
            var volume = BridgeLoweringVolume(script);
            var shape = Only(volume?["shapeList"]);
            if ((int?)script["endType"] != 1 || script["startShapeList"]?.Type != JTokenType.Null ||
                (bool?)script["allowStartOnTravelPole"] != false || (int?)shape?["shapeType"] != 2 ||
                (float?)shape["radius"] != 25f || CommVector(shape["rotation"]).Any(angle => angle != 0f))
                throw new InvalidDataException("The bridge-lowering script no longer uses its authored leader sphere.");
            var triggerCenter = CommVector(shape["position"]);
            ValidateBridgeLoweringActions(script);

            var (landing, rotation) = BridgeLoweringLanding(jsonDir, missionLayer);
            if (DistanceSquared(landing, triggerCenter) >= 25f * 25f || DistanceSquared(landing, activeCenter) >= activeRadius * activeRadius)
                throw new InvalidDataException("The adjacent authored landing is outside the bridge-lowering volumes.");

            return new JObject
            {
                ["questId"] = BridgeRepairFollowUp, ["conditionId"] = BridgeLoweringCondition, ["scriptId"] = BridgeLoweringScript,
                ["activationCenter"] = new JArray(activeCenter), ["activationRadius"] = activeRadius, ["triggerSlot"] = BridgeLoweringSlot,
                ["triggerCenter"] = new JArray(triggerCenter), ["triggerRadius"] = (float)shape["radius"]!,
                ["beginEvent"] = BridgeLoweringBegin, ["blackoutEvent"] = BridgeLoweringBlackout, ["resumeEvent"] = BridgeLoweringResume,
                ["arrivalEvent"] = BridgeLoweringArrival, ["actionId"] = BridgeLoweringAction,
                ["landingPosition"] = new JArray(landing), ["landingRotation"] = new JArray(rotation),
            };

            static float DistanceSquared(float[] from, float[] to) => from.Zip(to).Sum(pair =>
                (pair.First - pair.Second) * (pair.First - pair.Second));
        }

        internal static void ValidateBridgeLoweringObjective(JToken? quest)
        {
            var condition = Only(quest?["objectiveList"])?["condition"];
            if (!BridgeChainQuest(quest, BridgeRepairFollowUp, BridgeRepairQuest, 1) || (bool?)quest?["overrideLevelId"] != false ||
                !MainCondition(condition, BridgeLoweringCondition, ServerPlaceholder) || (int?)condition?["_comparer"]?["constValue"] != 3 ||
                (int?)condition?["_progressToCompare"]?["constValue"] != 1)
                throw new InvalidDataException("The MAIN bridge-lowering objective no longer follows the two-part repair.");
        }

        private static JToken? BridgeLoweringVolume(JToken script)
        {
            var entry = Only(script["triggerVolumes"]);
            var volume = entry?[1];
            return (int?)entry?[0] == BridgeLoweringSlot && (int?)volume?["slotId"] == BridgeLoweringSlot &&
                (string?)volume["$type"] == "Beyond_Gameplay_LevelScriptTriggerVolumeDataForLeader" &&
                (bool?)volume["triggerOnPole"] == false && (bool?)volume["enterCheckOnGround"] == false &&
                (int?)volume["triggerCountLimit"] == 1 && (bool?)volume["usePointCheck"] == false &&
                (bool?)volume["waitSrvRes"] == false ? volume : null;
        }

        private static void ValidateBridgeLoweringActions(JToken script)
        {
            const string cutscene = "cutscene_e1m4_bridgedown";
            var graph = script["actionMap"]?["dataMap"];
            var headers = graph?["headerList"] as JArray;
            var actions = graph?["actionList"] as JArray;
            var getters = graph?["getterList"] as JArray;
            var teleport = Node(headers, 11);
            var preload = Node(actions, 6);
            var split = Node(actions, 16);
            var play = Node(actions, 19);
            var black = Node(actions, 20);
            if (headers is not { Count: 4 } || actions is not { Count: 10 } || getters is not { Count: 2 } ||
                !Header(5, "ScriptEvent_OnScriptActive", 6, filtered: false) ||
                !BridgeInspectionNode(preload, "PreloadCutsceneAction", 6, true) || (int?)preload?["_nextID"] != -1 ||
                (string?)BppcScriptConstant(preload, "_cutsceneId") != cutscene ||
                !Header(7, "ScriptEvent_OnLeaderEnterTriggerVolume", 8, filtered: true) || !StageSwitch(8, 24, -1, 9) ||
                !BridgeInspectionCallback(Node(actions, 9), 9, BridgeLoweringResume) ||
                !Header(11, "LevelEvent_OnTeleportFinish", 12, filtered: false) ||
                (string?)BppcScriptConstant(teleport, "actionId") != BridgeLoweringAction ||
                !BridgeInspectionCallback(Node(actions, 12), 12, BridgeLoweringArrival) ||
                !Header(14, "ScriptEvent_OnLeaderEnterTriggerVolume", 15, filtered: true) || !StageSwitch(15, 23, 16, -1) ||
                !BridgeInspectionNode(split, "Split", 16, false) || (int?)split?["_nextID"] != -1 ||
                split?["_idList"] is not JArray branches || !branches.Values<int>().SequenceEqual(new[] { 17, 19 }) ||
                !BridgeInspectionCallback(Node(actions, 17), 17, BridgeLoweringBegin) ||
                !BridgeInspectionNode(play, "PlayCutsceneAction", 19, true) || (int?)play?["_nextID"] != 20 ||
                (string?)BppcScriptConstant(play, "_cutsceneId") != cutscene || (bool?)BppcScriptConstant(play, "_shouldWaitForFinish") != false ||
                !BridgeInspectionNode(black, "BlackScreenFadeIn", 20, true) || (int?)black?["_nextID"] != 21 ||
                (bool?)BppcScriptConstant(black, "_black") != true || (bool?)BppcScriptConstant(black, "_blockInput") != true ||
                (float?)BppcScriptConstant(black, "_duration") != 0f ||
                !BridgeInspectionCallback(Node(actions, 21), 21, BridgeLoweringBlackout))
                throw new InvalidDataException("The bridge-lowering cutscene, staged callbacks or teleport receiver changed.");

            bool Header(int id, string type, int next, bool filtered)
            {
                var header = Node(headers, id);
                return BridgeInspectionNode(header, type, id, false) && (int?)header?["_nextID"] == next &&
                    (int?)header["_triggerActiveDuring"] == 0 && (int?)header["_triggerTarget"] == 0 &&
                    (bool?)BppcScriptConstant(header, "_validate") == true && (bool?)header["_filterMode"] == filtered &&
                    (!filtered || (int?)BppcScriptConstant(header, "_triggerSlotIdFilter") == BridgeLoweringSlot);
            }

            bool StageSwitch(int id, int getterId, int stageZero, int stageOne)
            {
                var node = Node(actions, id);
                var getter = Node(getters, getterId);
                var pointer = getter?["_scriptPtr"];
                return BridgeInspectionNode(node, "SwitchInt", id, false) && (int?)node?["_nextID"] == -1 &&
                    (int?)node["_defaultID"] == 0 && (int?)node["_value"]?["paramSource"] == -1 &&
                    (int?)node["_value"]?["idRef"] == getterId && node["_caseValueList"] is JArray values &&
                    values.Values<int>().SequenceEqual(new[] { 0, 1 }) && node["_caseIDList"] is JArray cases &&
                    cases.Values<int>().SequenceEqual(new[] { stageZero, stageOne }) && BridgeInspectionNode(getter, "GetLevelScriptStage", getterId, false) &&
                    (int?)pointer?["paramSource"] == 1002 && (int?)pointer["constValue"]?["scriptId"] == 0 && (int?)pointer["constValue"]?["levelId"] == 0;
            }

            static JToken? Node(JArray? rows, int id) => rows?.SingleOrDefault(row => (int?)row["_ID"] == id);
        }

        private static (float[] Position, float[] Rotation) BridgeLoweringLanding(string jsonDir, JToken missionLayer)
        {
            const ulong adjacentScript = 2100170013;
            const string adjacentAction = "c5e67111";
            const string validationId = "TpForLs_2100170013_c5e67111";
            var adjacent = BridgeInspectionScriptData(jsonDir, missionLayer, adjacentScript, 1, 5118727601580296586L, out _);
            var graph = adjacent["actionMap"]?["dataMap"];
            var action = (graph?["actionList"] as JArray)?.SingleOrDefault(row => (int?)row["_ID"] == 6);
            var shape = Only(BridgeLoweringVolume(adjacent)?["shapeList"]);
            var validation = Data(Path.Combine(jsonDir, "GameplayConfig", "LevelScriptTeleportValidationDataTable.json"))["teleportValidationDatas"]?[validationId];
            if (!BridgeInspectionNode(action, "StartDialogAndTeleportAction", 6, true) || (string?)action?["_uid"] != adjacentAction ||
                (int?)action["levelIdStr"]?["paramSource"] != 1000 || (string?)BppcScriptConstant(action, "_dialogId") != "dlg_e1m4_5" ||
                (string?)BppcScriptConstant(action, "teleportId") != validationId || (int?)BppcScriptConstant(action, "teleportUIType") != 2 ||
                (string?)validation?["id"] != validationId || (string?)validation["sceneId"] != BridgeLevel ||
                (int?)validation["teleportReason"] != 1002 || (ulong?)validation["subDataParentId"] != 2100170000 ||
                (float?)validation["deviation"] != 0f || (int?)validation["uiTypeOut"] != 2 ||
                (int?)shape?["shapeType"] != 1 || CommVector(shape["rotation"]).Any(angle => angle != 0f))
                throw new InvalidDataException("The independently authored post-bridge teleport no longer provides a validated fallback landing.");

            var position = CommVector(BppcScriptConstant(action, "position"));
            var rotation = CommVector(BppcScriptConstant(action, "rotationEuler"));
            var center = CommVector(shape["position"]);
            var size = CommVector(shape["size"]);
            if (!CommVectorMatches(position, CommVector(validation["position"])) || !CommVectorMatches(rotation, CommVector(validation["rotationEuler"])) ||
                !position.Zip(center).Zip(size).All(pair => MathF.Abs(pair.First.First - pair.First.Second) < pair.Second / 2f))
                throw new InvalidDataException("The adjacent authored landing no longer matches validation or its trigger box.");

            // 30ce631c has a receiver in 0009, but its authored destination has not been recovered.
            // The server uses the verified 0013 pose for its own 0009 flight and leaves the 0013 action separate.
            return (position, rotation);
        }
    }
}

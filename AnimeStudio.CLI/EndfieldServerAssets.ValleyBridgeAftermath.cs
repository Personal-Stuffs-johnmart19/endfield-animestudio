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
        private const int BridgeAftermathStage = 2;
        private const string BridgeCinematicEvent = "#f5fd5bf1";
        private const string BridgeArrivalEvent = "#2da349ce";
        private const string BridgeArrivalAction = "c80b4b68";

        internal static JObject ValleyBridgeAftermath(string jsonDir)
        {
            var result = new JObject { ["route"] = JValue.CreateNull() };
            var missionPath = Path.Combine(jsonDir, "MissionRuntimeAsset", BridgeMission + ".json");
            if (!File.Exists(missionPath)) return result;

            var mission = Data(missionPath);
            var quests = Pairs(mission["questDic"], missionPath).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var path = (mission["mainPathQuests"] as JArray)?.Values<string>().ToArray() ?? Array.Empty<string>();
            var quest = quests.GetValueOrDefault(BridgeAftermathQuest);
            if (quest == null && !path.Contains(BridgeAftermathQuest)) return result;

            if ((string?)mission["missionId"] != BridgeMission || (string?)mission["levelId"] != BridgeLevel || (int?)mission["scope"] != 0 ||
                !path.Take(4).SequenceEqual(new[] { BridgeApproachQuest, BridgeEncounterQuest, BridgeAftermathQuest, BridgeWaveQuest }) ||
                !BridgeChainQuest(quests.GetValueOrDefault(BridgeEncounterQuest), BridgeEncounterQuest, BridgeApproachQuest, 1) ||
                !BridgeChainQuest(quest, BridgeAftermathQuest, BridgeEncounterQuest, 0) ||
                !BridgeChainQuest(quests.GetValueOrDefault(BridgeWaveQuest), BridgeWaveQuest, BridgeAftermathQuest, 1))
                throw new InvalidDataException("The Valley aftermath is no longer the authored empty quest between the fixed encounter and the wave.");

            var script = LoadBridgeStoryScript(jsonDir, out _, out var brief);
            ValidateBridgeAftermathActions(script);
            var (center, yaw, bounds) = BppcLeaderGeometry(script, BridgeApproachSlot, expectedShape: 1);
            var (position, rotation) = BridgeAftermathPose(brief);
            result["route"] = new JObject
            {
                ["missionId"] = BridgeMission, ["sceneId"] = BridgeScene, ["scriptId"] = BridgeEncounterScript,
                ["questId"] = BridgeAftermathQuest, ["predecessor"] = BridgeEncounterQuest, ["successor"] = BridgeWaveQuest,
                ["triggerSlot"] = BridgeApproachSlot, ["center"] = new JArray(center), ["yaw"] = yaw, ["half"] = bounds["box"]!.DeepClone(),
                ["stage"] = BridgeAftermathStage, ["cinematicEvent"] = BridgeCinematicEvent, ["arrivalEvent"] = BridgeArrivalEvent,
                ["arrivalAction"] = BridgeArrivalAction, ["landingPosition"] = new JArray(position), ["landingRotation"] = new JArray(rotation),
            };
            return result;
        }

        internal static (float[] Position, float[] Rotation) BridgeAftermathPose(JToken brief)
        {
            const string position = "TeleportPos";
            const string rotation = "TeleportRot";
            var ids = (brief["propertyIdToKeyMap"] as JArray)?.ToDictionary(row => (int)row[0]!, row => (string)row[1]!);
            if (ids?.GetValueOrDefault(1027) != position || ids.GetValueOrDefault(1028) != rotation)
                throw new InvalidDataException("The Valley aftermath lost its authored landing pose properties.");
            var angles = BppcLayerVector(brief, rotation);
            if (angles[0] != 0 || angles[2] != 0)
                throw new InvalidDataException("The Valley aftermath landing rotation must use the authored yaw only.");
            return (BppcLayerVector(brief, position), angles);
        }

        internal static void ValidateBridgeAftermathActions(JToken script)
        {
            var map = script["actionMap"]?["dataMap"];
            var headers = (map?["headerList"] as JArray)?.ToDictionary(node => (int)node["_ID"]!);
            var actions = (map?["actionList"] as JArray)?.ToDictionary(node => (int)node["_ID"]!);
            var getter = (map?["getterList"] as JArray)?.SingleOrDefault(node => (int?)node["_ID"] == 73);
            var enter = headers?.GetValueOrDefault(18);
            var arrive = headers?.GetValueOrDefault(66);
            var stage = Action(19);
            if (!Header(enter, "ScriptEvent_OnLeaderEnterTriggerVolume", "d404c74e", 19, true) ||
                (int?)BppcScriptConstant(enter, "_triggerSlotIdFilter") != BridgeApproachSlot ||
                !Is(stage, "SwitchInt", current: false) || (int?)stage?["_nextID"] != -1 || (int?)stage["_defaultID"] != 0 ||
                stage["_caseValueList"] is not JArray values || !values.Values<int>().SequenceEqual(new[] { BridgeAftermathStage, 3 }) ||
                stage["_caseIDList"] is not JArray branches || !branches.Values<int>().SequenceEqual(new[] { 20, 36 }) ||
                (int?)stage["_value"]?["paramSource"] != -1 || (int?)stage["_value"]?["idRef"] != 73 ||
                !Is(getter, "GetLevelScriptStage", current: false) || (int?)getter?["_scriptPtr"]?["paramSource"] != 1002)
                throw new InvalidDataException("The Valley aftermath no longer starts from the matching leader volume and current-script stage 2.");

            (int Id, string Type, int Next)[] sequence =
            [
                (20, "WaitForSeconds", 21), (21, "StartLevelCustomPerformance", 30), (30, "SetEnablePlayerAction", 31),
                (31, "SetEnablePlayerMove", 32), (33, "PlayCutsceneAction", 22),
                (22, "ExitLevelCustomPerformance", 23), (23, "PlayCutsceneAction", 24), (24, "BlackScreenFadeIn", 25),
                (25, "SetEnablePlayerAction", 26), (26, "SetEnablePlayerMove", 27), (27, "PostAudioCue", 28),
            ];
            if (!sequence.All(step => Step(step.Id, step.Type, step.Next)) ||
                (float?)BppcScriptConstant(Action(20), "_seconds") != 1f ||
                !Split(32, 33, 34) || !Cutscene(33, "cutscene_e1m4_newenemies") ||
                (string?)Action(22)?["_handle"]?["path"] != "$21@_handle" || !Cutscene(23, "cutscene_e1m4_1") ||
                !Callback(28, BridgeCinematicEvent))
                throw new InvalidDataException("The Valley aftermath no longer plays the two authored cutscenes before its argument-free cinematic callback.");

            if (!Header(arrive, "LevelEvent_OnTeleportFinish", "d8413cd7", 67, false) ||
                (string?)BppcScriptConstant(arrive, "actionId") != BridgeArrivalAction ||
                !Split(67, 68, 70) || !Callback(68, BridgeArrivalEvent) ||
                !Step(70, "BlackScreenFadeIn", 71) || !Step(71, "WaitForSeconds", 72) || !Step(72, "BlackScreenFadeOut", -1))
                throw new InvalidDataException("The Valley aftermath arrival callback no longer comes from the authored teleport alongside the fade.");

            JToken? Action(int id) => actions?.GetValueOrDefault(id);
            bool Step(int id, string type, int next) => Is(Action(id), type, current: true) && (int?)Action(id)?["_nextID"] == next;
            bool Split(int id, int first, int second)
            {
                var node = Action(id);
                return Is(node, "Split", current: false) && (int?)node?["_nextID"] == -1 &&
                    node["_idList"] is JArray links && links.Values<int>().SequenceEqual(new[] { first, second });
            }
            bool Cutscene(int id, string name) => (string?)BppcScriptConstant(Action(id), "_cutsceneId") == name &&
                (bool?)BppcScriptConstant(Action(id), "_shouldWaitForFinish") == true;
            bool Callback(int id, string name)
            {
                var node = Action(id);
                return Step(id, "CallServer", -1) && (string?)node?["_uid"] == name[1..] && (string?)BppcScriptConstant(node, "_eventName") == name &&
                    (bool?)node["_useCustomEvent"] == false && (bool?)node["_waitForCallback"] == true && (bool?)node["_withEventArgs"] == false;
            }
            static bool Header(JToken? node, string type, string uid, int next, bool filter) =>
                Is(node, type, current: false) && (string?)node?["_uid"] == uid && (int?)node["_nextID"] == next &&
                (bool?)node["_filterMode"] == filter && (int?)node["_triggerActiveDuring"] == 0 && (int?)node["_triggerTarget"] == 0 &&
                (bool?)BppcScriptConstant(node, "_validate") == true;
            static bool Is(JToken? node, string type, bool current) =>
                (string?)node?["$type"] == "Beyond_Gameplay_Actions_" + type && (int?)node["scopeMask"] == 1 &&
                (bool?)node["useCurrentScope"] == current && (bool?)node["useGraphScope"] == true;
        }
    }
}

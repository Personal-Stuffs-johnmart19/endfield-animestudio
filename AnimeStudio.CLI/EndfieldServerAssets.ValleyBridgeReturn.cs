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
        private const string BridgeReturnSuccessor = "e1m4_q#2";
        private const string BridgeReturnDialogue = "dlg_e1m4_3";
        private const string BridgeReturnOption = "option_dlg_e1m4_3_1_001";
        private const int BridgeReturnStage = 3;
        private const int BridgeReturnDialogueId = 75;
        private const int BridgeReturnOptionId = 1414;
        private const string BridgeReleaseValidation = "TpForLs_2100170005_0e610ca6";
        private const string BridgeReentryValidation = "TpForLs_2100170005_e2f1e971";
        private const string BridgeReleaseEvent = "#cc101bac";
        private const string BridgeReentryEvent = "#14ff237a";

        internal static JObject ValleyBridgeReturn(string jsonDir, string storyDir)
        {
            var result = new JObject { ["route"] = JValue.CreateNull() };
            var missionPath = Path.Combine(jsonDir, "MissionRuntimeAsset", BridgeMission + ".json");
            if (!File.Exists(missionPath)) return result;

            var mission = Data(missionPath);
            var quests = Pairs(mission["questDic"], missionPath).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var path = (mission["mainPathQuests"] as JArray)?.Values<string>().ToArray() ?? Array.Empty<string>();
            var quest = quests.GetValueOrDefault(BridgeWaveFollowUpQuest);
            if (quest == null && !path.Contains(BridgeWaveFollowUpQuest)) return result;
            if ((string?)mission["missionId"] != BridgeMission || (string?)mission["levelId"] != BridgeLevel || (int?)mission["scope"] != 0 ||
                !path.Skip(3).Take(3).SequenceEqual(new[] { BridgeWaveQuest, BridgeWaveFollowUpQuest, BridgeReturnSuccessor }) ||
                !BridgeChainQuest(quests.GetValueOrDefault(BridgeWaveQuest), BridgeWaveQuest, BridgeAftermathQuest, 1) ||
                !BridgeChainQuest(quest, BridgeWaveFollowUpQuest, BridgeWaveQuest, 0) ||
                !BridgeChainQuest(quests.GetValueOrDefault(BridgeReturnSuccessor), BridgeReturnSuccessor, BridgeWaveFollowUpQuest, 1))
                throw new InvalidDataException("The Valley bridge return no longer follows the wave and precedes the switch quest.");

            var script = LoadBridgeStoryScript(jsonDir, out _, out _);
            var active = Only(script["activeShapeList"]);
            if ((int?)active?["type"] != 2 || (float?)active["radius"] is not float radius || !float.IsFinite(radius) || radius <= 0f)
                throw new InvalidDataException("The Valley bridge return lost its authored script activation sphere.");
            var (center, yaw, bounds) = BppcLeaderGeometry(script, BridgeApproachSlot, expectedShape: 1);
            var (release, reentry) = BridgeReturnActions(script);
            var teleports = Data(Path.Combine(jsonDir, "GameplayConfig", "LevelScriptTeleportValidationDataTable.json"))["teleportValidationDatas"];
            var (position, rotation) = BridgeReturnLanding(release, teleports?[BridgeReleaseValidation], BridgeReleaseValidation);
            var (returnPosition, returnRotation) = BridgeReturnLanding(reentry, teleports?[BridgeReentryValidation], BridgeReentryValidation);
            if (!position.SequenceEqual(returnPosition) || !rotation.SequenceEqual(returnRotation))
                throw new InvalidDataException("The Valley bridge return routes no longer share one authored landing.");

            var registryPath = Path.Combine(jsonDir, "GameplayConfig", "DialogIdTable.json");
            var registry = DialogIds(registryPath);
            var brief = Pairs(Data(registryPath)["dialogBriefInfo"], registryPath).SingleOrDefault(row => row.Key == BridgeReturnDialogue).Value;
            var source = File.ReadLines(Path.Combine(storyDir, EndfieldStoryGraphs.IndexFile))
                .Where(line => line.Contains(BridgeReturnDialogue, StringComparison.Ordinal)).Select(JObject.Parse)
                .SingleOrDefault(row => (string?)row["asset_name"] == BridgeReturnDialogue);
            if ((string?)brief?["dialogId"] != BridgeReturnDialogue || (int?)brief["dialogType"] != 2 ||
                brief["npcProxyIds"] is not (null or { Type: JTokenType.Null } or JArray { Count: 0 }) ||
                (int?)registry["dialogs"]?[BridgeReturnDialogue] != BridgeReturnDialogueId || source == null)
                throw new InvalidDataException("The Valley bridge return lost its scripted, proxy-free dialogue binding.");
            var (option, finish) = BridgeReturnChoice(ReadDialogueGraph(storyDir, source), registry["options"]!);
            result["route"] = new JObject
            {
                ["missionId"] = BridgeMission, ["sceneId"] = BridgeScene, ["scriptId"] = BridgeEncounterScript,
                ["questId"] = BridgeWaveFollowUpQuest, ["predecessor"] = BridgeWaveQuest, ["successor"] = BridgeReturnSuccessor,
                ["stage"] = BridgeReturnStage, ["triggerSlot"] = BridgeApproachSlot,
                ["center"] = new JArray(center), ["yaw"] = yaw, ["half"] = bounds["box"]!.DeepClone(),
                ["activationCenter"] = new JArray(CommVector(active["offset"])), ["activationRadius"] = radius,
                ["dialogId"] = BridgeReturnDialogueId, ["optionId"] = option, ["finishId"] = finish,
                ["landingPosition"] = new JArray(position), ["landingRotation"] = new JArray(rotation),
                ["release"] = new JObject { ["validationId"] = BridgeReleaseValidation, ["event"] = BridgeReleaseEvent },
                ["reentry"] = new JObject { ["validationId"] = BridgeReentryValidation, ["event"] = BridgeReentryEvent },
            };
            return result;
        }

        private static (JToken Release, JToken Reentry) BridgeReturnActions(JToken script)
        {
            var map = script["actionMap"]?["dataMap"];
            var headers = (map?["headerList"] as JArray)?.ToDictionary(node => (int)node["_ID"]!);
            var actions = (map?["actionList"] as JArray)?.ToDictionary(node => (int)node["_ID"]!);
            var getter = (map?["getterList"] as JArray)?.SingleOrDefault(node => (int?)node["_ID"] == 73);
            var stageChanged = headers?.GetValueOrDefault(74);
            var leaderEnter = headers?.GetValueOrDefault(18);
            var stageSwitch = Action(19);
            var release = Action(76);
            var reentry = Action(36);
            if (!Header(stageChanged, "ScriptEvent_OnScriptStageChanged", "108224d5", 75) ||
                (int?)BppcScriptConstant(stageChanged, "_newStageFilter") != BridgeReturnStage ||
                !Step(75, "BlackScreenFadeOut", 76) || !Step(77, "BlackScreenFadeIn", 78) ||
                !Travel(release, "0e610ca6", BridgeReleaseValidation, 77) || !Callback(78, BridgeReleaseEvent))
                throw new InvalidDataException("The Valley bridge return no longer starts its first dialogue on the native stage-three signal.");
            if (!Header(leaderEnter, "ScriptEvent_OnLeaderEnterTriggerVolume", "d404c74e", 19) ||
                (int?)BppcScriptConstant(leaderEnter, "_triggerSlotIdFilter") != BridgeApproachSlot ||
                !Is(stageSwitch, "SwitchInt", current: false) || (int?)stageSwitch?["_nextID"] != -1 ||
                stageSwitch["_caseValueList"] is not JArray stages || !stages.Values<int>().SequenceEqual(new[] { BridgeAftermathStage, BridgeReturnStage }) ||
                stageSwitch["_caseIDList"] is not JArray branches || !branches.Values<int>().SequenceEqual(new[] { 20, 36 }) ||
                (int?)stageSwitch["_value"]?["paramSource"] != -1 || (int?)stageSwitch["_value"]?["idRef"] != 73 ||
                !Is(getter, "GetLevelScriptStage", current: false) || (int?)getter?["_scriptPtr"]?["paramSource"] != 1002 ||
                !Travel(reentry, "e2f1e971", BridgeReentryValidation, 37) || !Callback(37, BridgeReentryEvent))
                throw new InvalidDataException("The Valley bridge return no longer has its separate stage-three leader reentry route.");
            return (release!, reentry!);

            JToken? Action(int id) => actions?.GetValueOrDefault(id);
            bool Step(int id, string type, int next) => Is(Action(id), type, current: true) && (int?)Action(id)?["_nextID"] == next;
            bool Callback(int id, string name)
            {
                var action = Action(id);
                return Step(id, "CallServer", -1) && (string?)action?["_uid"] == name[1..] &&
                    (string?)BppcScriptConstant(action, "_eventName") == name && (bool?)action["_useCustomEvent"] == false &&
                    (bool?)action["_waitForCallback"] == true && (bool?)action["_withEventArgs"] == false;
            }
            static bool Travel(JToken? node, string action, string validation, int next) =>
                Is(node, "StartDialogAndTeleportAction", current: true) && (string?)node?["_uid"] == action && (int?)node["_nextID"] == next &&
                (string?)BppcScriptConstant(node, "_dialogId") == BridgeReturnDialogue && (int?)node["levelIdStr"]?["paramSource"] == 1000 &&
                (string?)BppcScriptConstant(node, "teleportId") == validation && (int?)BppcScriptConstant(node, "teleportUIType") == 0;
            static bool Header(JToken? node, string type, string uid, int next) =>
                Is(node, type, current: false) && (string?)node?["_uid"] == uid && (int?)node["_nextID"] == next &&
                (int?)node["_triggerActiveDuring"] == 0 && (int?)node["_triggerTarget"] == 0 && (bool?)node["_filterMode"] == true &&
                (bool?)BppcScriptConstant(node, "_validate") == true;
            static bool Is(JToken? node, string type, bool current) =>
                (string?)node?["$type"] == "Beyond_Gameplay_Actions_" + type && (int?)node["scopeMask"] == 1 &&
                (bool?)node["useCurrentScope"] == current && (bool?)node["useGraphScope"] == true;
        }

        private static (float[] Position, float[] Rotation) BridgeReturnLanding(JToken travel, JToken? validation, string id)
        {
            if ((string?)validation?["id"] != id || (ulong?)validation["subDataParentId"] != 2100170000 ||
                (string?)validation["sceneId"] != BridgeLevel || (int?)validation["teleportReason"] != 1002 ||
                (int?)validation["uiTypeOut"] != 0 || (float?)validation["deviation"] != 0f ||
                (bool?)validation["keepAnim"] != false || (bool?)validation["keepCam"] != false)
                throw new InvalidDataException($"The Valley bridge return lost its reason-1002 validation for {id}.");
            var position = CommVector(BppcScriptConstant(travel, "position"));
            var rotation = CommVector(BppcScriptConstant(travel, "rotationEuler"));
            if (!CommVectorMatches(position, CommVector(validation["position"])) || !CommVectorMatches(rotation, CommVector(validation["rotationEuler"])) ||
                rotation[0] != 0f || rotation[2] != 0f)
                throw new InvalidDataException($"Valley bridge return travel disagrees with the authored landing {id}.");
            return (position, rotation);
        }

        internal static (int Option, int Finish) BridgeReturnChoice(JObject graph, JToken numbers)
        {
            const string prefix = "Beyond.Gameplay.Dialog";
            string[] chain = ["0", "1", "2", "3", "4", "5", "6", "7", "10", "13", "14", "17", "21", "25", "29", "30"];
            if ((int?)graph["derivedData"]?["_dialogType"] != 2 || graph["nodes"] is not JArray nodes || graph["connections"] is not JArray edges)
                throw new InvalidDataException("The Valley bridge return has no scripted dialogue graph.");
            var controls = nodes.Where(node => (string?)node["$type"] is not (prefix + "TreeExActorNode" or prefix + "TreeExSummaryNode"))
                .ToDictionary(node => (string)node["$id"]!, StringComparer.Ordinal);
            var authoredEdges = chain.Zip(chain.Skip(1), (source, target) => (Source: (string?)source, Target: (string?)target));
            if (controls.Count != chain.Length || !chain.All(controls.ContainsKey) ||
                !chain.All(id => (string?)controls[id]["$type"] == (prefix + (id switch
                {
                    "0" or "3" or "29" => "TransitionNode", "4" => "TreeOptionNode", "30" => "TreeFinishNode", _ => "TreeTrunkNode",
                }))) ||
                !edges.Select(edge => (Source: (string?)edge["_sourceNode"]?["$ref"], Target: (string?)edge["_targetNode"]?["$ref"]))
                    .Where(link => link.Target != null && controls.ContainsKey(link.Target)).SequenceEqual(authoredEdges) ||
                !AuthoredDialogueOptions(controls["4"], numbers, (BridgeReturnOption, 34, BridgeReturnOptionId)) || !RefiningFinish(controls["30"], 0))
                throw new InvalidDataException("The Valley bridge return no longer requires the one authored choice and finish.");
            return ((int)numbers[BridgeReturnOption]!, 0);
        }
    }
}

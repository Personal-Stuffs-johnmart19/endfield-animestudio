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
        private const string SubPacTutorialQuest = "e1m6_q#3";
        private const string SubPacTutorialPredecessor = "e1m6_q#2d5";
        private const string SubPacTutorialCondition = "512234b1";
        private const ulong SubPacTutorialScript = 200020011;
        private const string SubPacTutorialPrelude = "dlg_e1m6_3";
        private const string SubPacTutorialDialogue = "dlg_e1m6_5";
        private const string SubPacTutorialCallback = "#4dd905da";
        private const string SubPacTutorialTravel = "898d3b02";
        private const string SubPacTutorialValidation = "TpForLs_200020011_" + SubPacTutorialTravel;

        private static JObject? ExportSubPacTutorial(string jsonDir, string storyDir)
        {
            var missionDir = Path.Combine(jsonDir, "MissionRuntimeAsset");
            var path = Path.Combine(missionDir, ValleyCampMission + ".json");
            if (!File.Exists(path)) return null;
            var mission = Data(path);
            var quests = Pairs(mission["questDic"], path).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var main = (mission["mainPathQuests"] as JArray)?.Values<string>().ToArray();
            var quest = quests.GetValueOrDefault(SubPacTutorialQuest);
            if (quest == null && main?.Contains(SubPacTutorialQuest) != true) return null;
            if ((string?)mission["missionId"] != ValleyCampMission || (int?)mission["missionType"] != 0 ||
                (int?)mission["scope"] != 0 || (int?)mission["missionChapterBitmask"] != 1 ||
                (string?)mission["levelId"] != ValleyPassDestination ||
                main?.Skip(5).Take(3).SequenceEqual(new[] { SubPacCinematicQuest, SubPacTutorialPredecessor, SubPacTutorialQuest }) != true ||
                !BridgeChainQuest(quests.GetValueOrDefault(SubPacTutorialPredecessor), SubPacTutorialPredecessor, SubPacCinematicQuest, 1) ||
                !BridgeChainQuest(quest, SubPacTutorialQuest, SubPacTutorialPredecessor, 1))
                throw new InvalidDataException("The Valley Sub-PAC tutorial no longer follows the authored placement quest.");

            ValidateValleyPassAcceptance(missionDir, ValleyCampMission, ValleyPassDestination);
            var layer = ValleyPassLayer(jsonDir, ValleyPassDestination, ValleyPassDestinationScene, ValleyCampMission);
            var tracker = SubPacTracking(quest!, SubPacTutorialCondition);
            return new JObject { ["missionId"] = ValleyCampMission, ["approach"] = ExportSubPacTutorial(jsonDir, storyDir, layer, tracker) };
        }

        private static JObject ExportSubPacTutorial(string jsonDir, string storyDir, JToken layer, JToken tracker)
        {
            var script = ValleyPassRoadScript(jsonDir, layer, SubPacTutorialScript, 343694969389325272L);
            var brief = (layer["levelScriptBriefDataDict"] as JArray)!.Single(row => (ulong?)row[0] == SubPacTutorialScript)[1]!;
            var (center, yaw, bounds) = BppcLeaderGeometry(script, ValleyPassSlot, expectedShape: 1);
            var (active, radius) = BridgeInspectionSphere(script["activeShapeList"], 125f);
            var tracking = CommVector(tracker["trackingPos"]);
            if ((string?)tracker["$type"] != "Beyond.Gameplay.PosTrackingInfo, Gameplay.Beyond" ||
                (float?)tracker["guidingArea"] != 0f || !CommVectorMatches(center, active) || !CommVectorMatches(center, tracking) ||
                yaw != 0f || !bounds["box"]!.Values<float>().SequenceEqual(new[] { 12.5f, 5f, 12.5f }) ||
                script["triggerVolumes"] is not JArray { Count: 1 })
                throw new InvalidDataException("The Valley Sub-PAC tutorial no longer uses its authored box, tracker and activation sphere.");

            var map = script["actionMap"]?["dataMap"];
            var header = Only(map?["headerList"]);
            if (!SubPacNode(header, "ScriptEvent_OnLeaderEnterTriggerVolume", 4, "ebed2fe2", 5, current: false) ||
                (int?)BppcScriptConstant(header, "_triggerSlotIdFilter") != ValleyPassSlot ||
                (bool?)BppcScriptConstant(header, "_validate") != true || (bool?)header?["_filterMode"] != true ||
                (int?)header?["_triggerActiveDuring"] != 0 || (int?)header?["_triggerTarget"] != 0 ||
                map?["getterList"] is not JArray { Count: 0 } || map["actionList"] is not JArray { Count: 4 } actions)
                throw new InvalidDataException("The Valley Sub-PAC tutorial no longer starts from its leader-volume header.");
            if (!SubPacCinematicFade(actions[0], "BlackScreenFadeOut", 5, "891e45e2", 6) ||
                (int?)BppcScriptConstant(actions[0], "_transitionStyle") != 0)
                throw new InvalidDataException("The Valley Sub-PAC tutorial lost its initial blocked-input fade.");
            if (!SubPacNode(actions[1], "StartDialogAction", 6, "83ef64e6", 7, current: true) ||
                (string?)BppcScriptConstant(actions[1], "_dialogId") != SubPacTutorialPrelude ||
                (bool?)BppcScriptConstant(actions[1], "_shouldWaitForFinish") != true ||
                (bool?)BppcScriptConstant(actions[1], "overrideBeforeMaskConfig") != true ||
                (bool?)BppcScriptConstant(actions[1], "overrideAfterMaskConfig") != true ||
                !SubPacTutorialMask(actions[1], afterFadeOut: 0f))
                throw new InvalidDataException("The Valley Sub-PAC tutorial prelude no longer has its authored wait and fade masks.");
            if (!SubPacNode(actions[2], "StartDialogAndTeleportAction", 7, SubPacTutorialTravel, 8, current: true) ||
                (string?)BppcScriptConstant(actions[2], "_dialogId") != SubPacTutorialDialogue)
                throw new InvalidDataException("The Valley Sub-PAC tutorial no longer uses its second dialogue and teleport action.");
            if (!SubPacTutorialMask(actions[2], afterFadeOut: 0.5f))
                throw new InvalidDataException("The Valley Sub-PAC tutorial lost its travel fade masks.");
            if (!BridgeInspectionCallback(actions[3], 8, SubPacTutorialCallback))
                throw new InvalidDataException("The Valley Sub-PAC tutorial lost its waiting callback.");

            var prelude = SubPacTutorialSpeech(jsonDir, storyDir, beforeTravel: true);
            var dialogue = SubPacTutorialSpeech(jsonDir, storyDir, beforeTravel: false);
            dialogue["questId"] = SubPacTutorialQuest;
            dialogue["predecessor"] = SubPacTutorialPredecessor;
            dialogue["conditionId"] = SubPacTutorialCondition;
            dialogue["scriptId"] = SubPacTutorialScript;
            dialogue["volumeSlot"] = ValleyPassSlot;
            dialogue["volumeCenter"] = new JArray(center);
            dialogue["bounds"] = new JObject { ["orientedBox"] = new JObject { ["half"] = bounds["box"]!.DeepClone(), ["yaw"] = yaw } };
            dialogue["activationCenter"] = new JArray(active);
            dialogue["activationRadius"] = radius;
            dialogue["callbackEvent"] = SubPacTutorialCallback;
            dialogue["teleport"] = SubPacTutorialLanding(jsonDir, actions[2], brief);
            dialogue["prelude"] = prelude;
            return dialogue;
        }

        private static bool SubPacTutorialMask(JToken action, float afterFadeOut)
        {
            return Mask("beforeMask", 0f, 0.5f) && Mask("afterMask", 0.5f, afterFadeOut);

            bool Mask(string field, float fadeIn, float fadeOut)
            {
                var mask = BppcScriptConstant(action, field);
                return (int?)mask?["maskType"] == 1 && (float?)mask?["fadeInDuration"] == fadeIn &&
                    (float?)mask?["fadeOutDuration"] == fadeOut;
            }
        }

        private static JObject SubPacTutorialLanding(string jsonDir, JToken action, JToken brief)
        {
            const string posKey = "BeltTutorialStart_Pos";
            const string rotKey = "BeltTutorialStart_Rot";
            var validation = Data(Path.Combine(jsonDir, "GameplayConfig", "LevelScriptTeleportValidationDataTable.json"))
                ["teleportValidationDatas"]?[SubPacTutorialValidation];
            var keys = (brief["propertyIdToKeyMap"] as JArray)?.ToDictionary(row => (int)row[0]!, row => (string?)row[1]);
            if ((int?)action["levelIdStr"]?["paramSource"] != 1000 ||
                (string?)BppcScriptConstant(action, "teleportId") != SubPacTutorialValidation ||
                (int?)BppcScriptConstant(action, "teleportUIType") != 2 ||
                (int?)action["position"]?["paramSource"] != 200 || (string?)action["position"]?["path"] != posKey ||
                (int?)action["rotationEuler"]?["paramSource"] != 200 || (string?)action["rotationEuler"]?["path"] != rotKey ||
                keys?.GetValueOrDefault(1025) != posKey || keys.GetValueOrDefault(1026) != rotKey ||
                (string?)validation?["id"] != SubPacTutorialValidation || (ulong?)validation["subDataParentId"] != 200020000 ||
                (string?)validation["sceneId"] != ValleyPassDestination || (int?)validation["teleportReason"] != ValleyPassRoadReason ||
                (int?)validation["uiTypeOut"] != 2 || (float?)validation["deviation"] != 0f ||
                (bool?)validation["keepAnim"] != false || (bool?)validation["keepCam"] != false)
                throw new InvalidDataException("The Valley Sub-PAC tutorial no longer uses its authored same-scene factory teleport.");

            var position = BppcLayerVector(brief, posKey);
            var rotation = BppcLayerVector(brief, rotKey);
            if (!CommVectorMatches(position, CommVector(validation["position"])) ||
                !CommVectorMatches(rotation, CommVector(validation["rotationEuler"])))
                throw new InvalidDataException("The Valley Sub-PAC tutorial teleport properties and validator disagree on landing.");

            return new JObject
            {
                ["validationId"] = SubPacTutorialValidation, ["actionId"] = SubPacTutorialTravel, ["reason"] = ValleyPassRoadReason,
                ["position"] = new JArray(position), ["rotation"] = new JArray(rotation),
            };
        }

        private static JObject SubPacTutorialSpeech(string jsonDir, string storyDir, bool beforeTravel)
        {
            const string prefix = "Beyond.Gameplay.Dialog";
            var name = beforeTravel ? SubPacTutorialPrelude : SubPacTutorialDialogue;
            var number = beforeTravel ? 922 : 923;
            var optionNode = beforeTravel ? "6" : "4";
            var finishNode = beforeTravel ? "9" : "12";
            var option = beforeTravel ? (Id: "option_dlg_e1m6_3_1_001", Logic: 36, Wire: 1166)
                : (Id: "option_dlg_e1m6_5_1_001", Logic: 972, Wire: 1167);
            string[] chain = beforeTravel ? ["0", "1", "3", "4", "5", "6", "7", "8", "9"]
                : ["0", "2", "3", "4", "5", "6", "7", "8", "9", "10", "11", "12"];
            var graph = ReadValleyPassScriptedDialogue(jsonDir, storyDir, name, number, out var options);
            if ((int?)graph["derivedData"]?["_dialogType"] != 2 || graph["nodes"] is not JArray nodes || graph["connections"] is not JArray edges)
                throw new InvalidDataException($"The Valley Sub-PAC tutorial dialogue {name} lost its scripted graph.");
            var controls = nodes.Where(node => (string?)node["$type"] is not (prefix + "TreeExActorNode" or prefix + "TreeExSummaryNode"))
                .ToDictionary(node => (string)node["$id"]!, StringComparer.Ordinal);
            var authoredEdges = chain.Zip(chain.Skip(1), (source, target) => (Source: (string?)source, Target: (string?)target));
            if (controls.Count != chain.Length || !chain.All(controls.ContainsKey) ||
                !chain.All(id => (string?)controls[id]["$type"] == prefix +
                    (id == optionNode ? "TreeOptionNode" : id == finishNode ? "TreeFinishNode" : "TreeTrunkNode")) ||
                !edges.Select(edge => (Source: (string?)edge["_sourceNode"]?["$ref"], Target: (string?)edge["_targetNode"]?["$ref"]))
                    .Where(link => link.Target != null && controls.ContainsKey(link.Target)).SequenceEqual(authoredEdges) ||
                !AuthoredDialogueOptions(controls[optionNode], options, option) || !RefiningFinish(controls[finishNode], 0))
                throw new InvalidDataException($"The Valley Sub-PAC tutorial dialogue {name} lost its authored choice or finish.");

            return new JObject { ["dialogId"] = number, ["dialogFinishIds"] = new JArray(0),
                ["dialogOptionPaths"] = new JArray { new JArray(option.Wire) } };
        }
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private const string SubPacBeaconQuest = "e1m6_q#2d1";
        private const string SubPacCinematicQuest = "e1m6_q#2d3";
        private const string SubPacBeaconCondition = "de0cbc1e";
        private const string SubPacCinematicCondition = "694e5931";
        private const ulong SubPacBeaconActor = 200020010;
        private const ulong SubPacBeaconScript = 200020014;
        private const ulong SubPacCinematicScript = 200020007;
        private const int SubPacActorProperty = 1025;
        private const string SubPacActorTemplate = "int_mission_beacon_high";
        private const string SubPacEvent = "sethub";
        private const string SubPacInteractText = "lang_int_factory_hub_activate_option";
        private const string SubPacBeaconCallback = "#4cfe2c18";
        private const string SubPacCinematicCallback = "#d34b6bec";
        private const string SubPacCinematicDialogue = "dlg_e1m6_hub1";

        internal static JObject ValleySubPac(string tableDir, string jsonDir, string storyDir, string guideAssets)
        {
            var result = new JObject { ["route"] = JValue.CreateNull() };
            var missionDir = Path.Combine(jsonDir, "MissionRuntimeAsset");
            var path = Path.Combine(missionDir, ValleyCampMission + ".json");
            if (!File.Exists(path)) return result;
            var mission = Data(path);
            var quests = Pairs(mission["questDic"], path).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var main = (mission["mainPathQuests"] as JArray)?.Values<string>().ToArray();
            if (!quests.ContainsKey(SubPacBeaconQuest) && !quests.ContainsKey(SubPacCinematicQuest) &&
                main?.Contains(SubPacBeaconQuest) != true && main?.Contains(SubPacCinematicQuest) != true) return result;
            string[] opening = [ValleyCampArrivalQuest, ValleyCampBriefingQuest, ValleyCampFightQuest, ValleyCampOutpostQuest, SubPacBeaconQuest, SubPacCinematicQuest];
            if ((string?)mission["missionId"] != ValleyCampMission || (int?)mission["missionType"] != 0 || (int?)mission["scope"] != 0 ||
                (int?)mission["missionChapterBitmask"] != 1 || (string?)mission["levelId"] != ValleyPassDestination ||
                main?.Take(opening.Length).SequenceEqual(opening) != true ||
                !BridgeChainQuest(quests.GetValueOrDefault(ValleyCampOutpostQuest), ValleyCampOutpostQuest, ValleyCampFightQuest, 1) ||
                !BridgeChainQuest(quests.GetValueOrDefault(SubPacBeaconQuest), SubPacBeaconQuest, ValleyCampOutpostQuest, 1) ||
                !BridgeChainQuest(quests.GetValueOrDefault(SubPacCinematicQuest), SubPacCinematicQuest, SubPacBeaconQuest, 1))
                throw new InvalidDataException("The Valley Sub-PAC no longer follows the authored outpost, beacon and cinematic quest chain.");
            ValidateValleyPassAcceptance(missionDir, ValleyCampMission, ValleyPassDestination);
            var layer = ValleyPassLayer(jsonDir, ValleyPassDestination, ValleyPassDestinationScene, ValleyCampMission);
            var beaconTracking = SubPacTracking(quests[SubPacBeaconQuest], SubPacBeaconCondition);
            var cinematicTracking = SubPacTracking(quests[SubPacCinematicQuest], SubPacCinematicCondition);
            var route = new JObject
            {
                ["missionId"] = ValleyCampMission, ["levelId"] = ValleyPassDestination, ["sceneId"] = ValleyPassDestinationScene,
                ["beacon"] = ExportSubPacBeacon(jsonDir, layer, beaconTracking),
                ["cinematic"] = ExportSubPacCinematic(jsonDir, storyDir, layer, cinematicTracking),
            };
            if (quests.ContainsKey(SubPacDeploymentQuest) || main?.Contains(SubPacDeploymentQuest) == true)
                route.Add("deployment", ExportSubPacDeployment(tableDir, jsonDir, quests));
            if (quests.ContainsKey(SubPacLessonQuest) || main?.Contains(SubPacLessonQuest) == true)
                route.Add("lesson", ExportSubPacLesson(jsonDir, layer, quests, guideAssets));
            if (quests.ContainsKey(SubPacDefenseKitQuest) || main?.Contains(SubPacDefenseKitQuest) == true)
            {
                route.Add("defenseSupply", ExportSubPacDefenseSupply(tableDir, quests));
                route.Add("defense", ExportSubPacDefense(tableDir, jsonDir, quests));
            }
            if (quests.ContainsKey(SubPacDefenseReportQuest) || main?.Contains(SubPacDefenseReportQuest) == true)
                route.Add("defenseReport", ExportSubPacDefenseReport(jsonDir, storyDir, quests));
            if (quests.ContainsKey(DefenseCinematicQuest) || main?.Contains(DefenseCinematicQuest) == true)
                route.Add("defenseEncounter", ExportDefenseEncounter(jsonDir, quests));
            if (quests.ContainsKey(SettlementGuideQuest) || main?.Contains(SettlementGuideQuest) == true)
                route.Add("settlement", ExportValleySettlement(tableDir, guideAssets, quests));
            if (quests.ContainsKey(SettlementReportQuest) || main?.Contains(SettlementReportQuest) == true)
                route.Add("settlementHandoff", ExportSettlementHandoff(jsonDir, storyDir, quests));
            result["route"] = route;
            return result;
        }

        private static JToken SubPacTracking(JToken quest, string conditionId)
        {
            var objective = Only(quest["objectiveList"]);
            var condition = objective?["condition"];
            var tracker = Only(objective?["trackingInfoList"]);
            if (!MainCondition(condition, conditionId, ServerPlaceholder) || (int?)condition?["_comparer"]?["constValue"] != 0 ||
                (int?)condition?["_progressToCompare"]?["constValue"] != 1 || (string?)tracker?["sceneId"] != ValleyPassDestination ||
                (bool?)tracker["useFilterCondition"] != false)
                throw new InvalidDataException($"{quest["questId"]} no longer has its authored Sub-PAC placeholder and tracker.");
            return tracker;
        }

        private static JObject ExportSubPacBeacon(string jsonDir, JToken layer, JToken tracker)
        {
            var actor = (layer["interactives"] as JArray)?.SingleOrDefault(item => (ulong?)item["levelLogicId"] == SubPacBeaconActor);
            var world = Data(Path.Combine(jsonDir, "GameplayConfig", "WorldEntityRegistry.json"))
                ["worldEntityBriefInfos"]?[SubPacBeaconActor.ToString(CultureInfo.InvariantCulture)];
            var missionLock = actor?["progressLockCondition"];
            var observer = (actor?["componentProperties"] as JArray)?.SingleOrDefault(entry => entry is JArray { Count: 2 } && (int?)entry[0] == 0)?[1];
            var radius = SubPacProperty(observer, "radius");
            if ((string?)tracker["$type"] != "Beyond.Gameplay.EntityTrackingInfo, Gameplay.Beyond" || (bool?)tracker["trackScriptEntity"] != false ||
                (ulong?)tracker["entityLogicId"] != SubPacBeaconActor % 100_000_000UL || (ulong?)tracker["scriptId"] != 0 ||
                (ulong?)tracker["entitySlotId"] != 0 || (ulong?)actor?["belongLevelScriptId"] != 0 || (int?)actor["entityType"] != 32 ||
                (string?)actor["entityDataIdKey"] != SubPacActorTemplate || (int?)actor["createState"] != 1 || (bool?)actor["isClientOnly"] != false ||
                (string?)missionLock?["$type"] != "Beyond_Gameplay_SimpleConditionCheckMissionState" || (string?)missionLock["missionId"] != ValleyPassMission ||
                (int?)missionLock["compareOperator"] != 0 || (int?)missionLock["compareTarget"] != 3 ||
                !BitProperty(observer, "shape", 3, 2) || (int?)radius?["type"] != 5 ||
                (long?)Only(radius["valueArray"])?["valueBit64"] is not long radiusBits ||
                !BitProperty(actor["properties"], "state", 3, 0) ||
                !SubPacTextProperty(actor["properties"], "eventName", 7, SubPacEvent) ||
                !SubPacTextProperty(actor["properties"], "InteractText", 28, SubPacInteractText) ||
                (int?)world?["entityType"] != 32 || (string?)world["detailId"] != SubPacActorTemplate)
                throw new InvalidDataException("The Valley Sub-PAC beacon no longer matches its disabled world actor, tracker and interaction properties.");
            var range = BitConverter.Int32BitsToSingle(checked((int)radiusBits));
            var position = CommVector(actor["position"]);
            var rotation = CommVector(actor["rotation"]);
            if (range != 8f || !CommVectorMatches(position, CommVector(world["position"])) || !CommVectorMatches(rotation, CommVector(world["rotation"])))
                throw new InvalidDataException("The Valley Sub-PAC beacon has a different interaction radius or transform.");
            ValidateSubPacTemplate(jsonDir);

            var brief = (layer["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(row =>
                row is JArray { Count: 2 } && (ulong?)row[0] == SubPacBeaconScript)?[1];
            var reference = Only(brief?["propertyIdToKeyMap"]);
            var script = ValleyPassRoadScript(jsonDir, layer, SubPacBeaconScript, 7823411138380358682L);
            if (reference is not JArray { Count: 2 } || (int?)reference[0] != SubPacActorProperty || (string?)reference[1] != "int_narrative" ||
                !BitProperty(brief?["properties"], "int_narrative", 13, (long)SubPacBeaconActor) ||
                (ulong?)Only(brief?["refWorldEntityIdList"]) != SubPacBeaconActor ||
                (ulong?)Only(brief?["interactiveActiveRiskEntityIdList"]) != SubPacBeaconActor || script["triggerVolumes"] is not JArray { Count: 0 })
                throw new InvalidDataException("The Valley Sub-PAC beacon is no longer owned by its custom-event script.");
            var (center, activationRadius) = BridgeInspectionSphere(script["activeShapeList"], 58f);
            var map = script["actionMap"]?["dataMap"];
            var trigger = Only(map?["headerList"]);
            if (!CommVectorMatches(center, position) || !SubPacNode(trigger, "LevelEvent_OnCustomEvent", 4, "fe95e0bc", 5, current: false) ||
                (string?)BppcScriptConstant(trigger, "_eventKey") != SubPacEvent || (bool?)BppcScriptConstant(trigger, "_validate") != true ||
                (bool?)trigger?["_filterMode"] != false || (int?)trigger["_triggerActiveDuring"] != 0 ||
                (string?)trigger["_eventArgsPtr"]?["path"] != "$4@_eventArgsPtr" ||
                map?["getterList"] is not JArray { Count: 0 } || map["actionList"] is not JArray { Count: 2 } actions ||
                !SubPacNode(actions[0], "BlackScreenFadeIn", 5, "29317dc7", 6, current: true) ||
                (bool?)BppcScriptConstant(actions[0], "_black") != true || (bool?)BppcScriptConstant(actions[0], "_blockInput") != true ||
                !BridgeInspectionCallback(actions[1], 6, SubPacBeaconCallback))
                throw new InvalidDataException("The Valley Sub-PAC beacon event no longer routes through the authored fade and terminal callback.");
            return new JObject
            {
                ["questId"] = SubPacBeaconQuest, ["predecessor"] = ValleyCampOutpostQuest, ["conditionId"] = SubPacBeaconCondition,
                ["actorId"] = SubPacBeaconActor, ["templateId"] = SubPacActorTemplate, ["position"] = new JArray(position),
                ["rotation"] = new JArray(rotation), ["radius"] = range, ["scriptId"] = SubPacBeaconScript, ["actorProperty"] = SubPacActorProperty,
                ["activationCenter"] = new JArray(center), ["activationRadius"] = activationRadius, ["callbackEvent"] = SubPacBeaconCallback,
                ["eventName"] = SubPacEvent, ["interactTextKey"] = SubPacInteractText,
            };
        }

        private static void ValidateSubPacTemplate(string jsonDir)
        {
            const string templateId = "int_mission_beacon";
            var dir = Path.Combine(jsonDir, "Interactive");
            var path = Path.Combine(dir, "InteractiveTable.json");
            var variant = Pairs(Data(path)["interactiveDataDict"], path).SingleOrDefault(row => row.Key == SubPacActorTemplate).Value;
            var template = Data(Path.Combine(dir, "InteractiveData", "data_int_mission_beacon.json"));
            var keys = Pairs(template["propertyKeyToIdMap"], templateId).ToDictionary(row => row.Key, row => (int)row.Value, StringComparer.Ordinal);
            if ((string?)variant?["templateId"] != templateId || (string?)template["id"] != templateId || keys.GetValueOrDefault("state") != 7 ||
                keys.GetValueOrDefault("eventName") != 1026 || keys.GetValueOrDefault("InteractText") != 1027 ||
                !BitProperty(template["saveProperties"], "state", 3, 0) ||
                !SubPacTextProperty(template["configProperties"], "eventName", 7, "") ||
                !SubPacTextProperty(template["configProperties"], "InteractText", 28, "CS_INTERACT_DEFAULT_OPTION"))
                throw new InvalidDataException("The Valley Sub-PAC beacon no longer uses the authored interactive template properties.");
            var map = template["dataMap"];
            var header = (map?["headerList"] as JArray)?.SingleOrDefault(node => (int?)node["_ID"] == 0);
            var getter = Only(map?["getterList"]);
            var actions = (map?["actionList"] as JArray)?.ToDictionary(node => (int)node["_ID"]!);
            var gate = actions?.GetValueOrDefault(1);
            var args = actions?.GetValueOrDefault(2);
            var assign = actions?.GetValueOrDefault(3);
            var raise = actions?.GetValueOrDefault(4);
            var interact = actions?.GetValueOrDefault(5);
            if (!SubPacNode(header, "EntityEvent_OnUIInteract", 0, "6d6cfa9a", 1, current: false) ||
                (int?)BppcScriptConstant(header, "_optionIndexFilter") != 1 || (bool?)BppcScriptConstant(header, "_validate") != true ||
                (bool?)header?["_filterMode"] != false || (int?)header["_triggerActiveDuring"] != 0 || (int?)header["_triggerTarget"] != 0 ||
                (int?)header["_optionIndex"]?["paramTarget"] != 0 || (string?)header["_optionIndex"]?["path"] != "$0@_optionIndex" ||
                !BridgeInspectionNode(getter, "StringIsNullOrEmpty", 7, false) || (int?)getter?["_value"]?["paramSource"] != 200 ||
                (string?)getter?["_value"]?["path"] != "eventName" || !SubPacNode(gate, "CheckBoolIfFalse", 1, "c8a08fa2", 2, current: true) ||
                (int?)gate?["_value"]?["paramSource"] != -1 || (int?)gate["_value"]?["idRef"] != 7 ||
                !SubPacNode(args, "NewEventArgs", 2, "a525aec2", 3, current: true) ||
                (string?)BppcScriptConstant(args, "_name") != "event_args" || (int?)args?["_eventArgsPtr"]?["paramTarget"] != 0 ||
                (string?)args["_eventArgsPtr"]?["path"] != "$2@_eventArgsPtr" ||
                !SubPacNode(assign, "EventArgsAssignInt", 3, "f44e7a0f", 4, current: true) ||
                !EventArgs(assign) || (string?)BppcScriptConstant(assign, "_key") != "option_index" ||
                (int?)assign?["_value"]?["paramSource"] != 100 || (string?)assign["_value"]?["path"] != "$0@_optionIndex" ||
                !SubPacNode(raise, "RaiseCustomLevelEvent", 4, "9e260015", 5, current: true) || !EventArgs(raise) ||
                (int?)raise?["_eventKey"]?["paramSource"] != 200 || (string?)raise["_eventKey"]?["path"] != "eventName" ||
                !SubPacNode(interact, "CallServerViaTemplate", 5, "d84d8397", -1, current: true) ||
                (int?)BppcScriptConstant(interact, "interactiveOpType") != 0 || (int?)interact?["targetEntity"]?["paramSource"] != 1001)
                throw new InvalidDataException("The Valley Sub-PAC beacon no longer sends option one through its custom event and DefaultInteract.");

            static bool EventArgs(JToken? node) => (int?)node?["_eventArgsPtr"]?["paramSource"] == 100 &&
                (string?)node["_eventArgsPtr"]?["path"] == "$2@_eventArgsPtr";
        }

        private static JObject ExportSubPacCinematic(string jsonDir, string storyDir, JToken layer, JToken tracker)
        {
            var script = ValleyPassRoadScript(jsonDir, layer, SubPacCinematicScript, -1181979536115304005L);
            var (center, yaw, bounds) = BppcLeaderGeometry(script, ValleyPassSlot, expectedShape: 1);
            var half = bounds["box"]!.Values<float>().ToArray();
            var (active, activationRadius) = BridgeInspectionSphere(script["activeShapeList"], 125f);
            if (!CommVectorMatches(center, active) || yaw != 0f || (string?)tracker["$type"] != "Beyond.Gameplay.PosTrackingInfo, Gameplay.Beyond" ||
                !CommVector(tracker["trackingPos"]).Zip(center).Zip(half).All(v => MathF.Abs(v.First.First - v.First.Second) <= v.Second))
                throw new InvalidDataException("The Valley Sub-PAC cinematic no longer uses the authored trigger and nearby tracker.");
            var map = script["actionMap"]?["dataMap"];
            var header = Only(map?["headerList"]);
            if (!SubPacNode(header, "ScriptEvent_OnLeaderEnterTriggerVolume", 3, "20b76ab6", 4, current: false) ||
                (int?)BppcScriptConstant(header, "_triggerSlotIdFilter") != ValleyPassSlot || (bool?)BppcScriptConstant(header, "_validate") != true ||
                (bool?)header?["_filterMode"] != true || (int?)header["_triggerActiveDuring"] != 0 || (int?)header["_triggerTarget"] != 0 ||
                map?["getterList"] is not JArray { Count: 0 } || map["actionList"] is not JArray { Count: 6 } actions ||
                !SubPacCinematicFade(actions[0], "BlackScreenFadeOut", 4, "71a197e5", 5) ||
                !SubPacNode(actions[1], "FacShowForceUpdateSwitch", 5, "4d37356a", 6, current: true) ||
                (bool?)BppcScriptConstant(actions[1], "_isStarted") != true ||
                !SubPacNode(actions[2], "StartDialogAction", 6, "044ef505", 7, current: true) ||
                (string?)BppcScriptConstant(actions[2], "_dialogId") != SubPacCinematicDialogue ||
                (bool?)BppcScriptConstant(actions[2], "_shouldWaitForFinish") != true ||
                !SubPacNode(actions[3], "FacShowForceUpdateSwitch", 7, "f03dccf8", 8, current: true) ||
                (bool?)BppcScriptConstant(actions[3], "_isStarted") != false ||
                !SubPacCinematicFade(actions[4], "BlackScreenFadeIn", 8, "8cc92ecd", 9) ||
                !BridgeInspectionCallback(actions[5], 9, SubPacCinematicCallback))
                throw new InvalidDataException("The Valley Sub-PAC cinematic no longer brackets its dialogue with the authored fades and factory presentation actions.");
            var graph = ReadValleyPassScriptedDialogue(jsonDir, storyDir, SubPacCinematicDialogue, 277, out _);
            var nodes = RootedDialogueNodes(graph, 2,
                ["TransitionNode", "TransitionNode", "TransitionNode", "TransitionNode", "TransitionNode", "TransitionNode", "TreeFinishNode"],
                [("0", "1"), ("1", "2"), ("2", "3"), ("3", "4"), ("4", "5"), ("5", "6")], "The Valley Sub-PAC cinematic");
            if (!RefiningFinish(nodes[6], 0))
                throw new InvalidDataException("The Valley Sub-PAC cinematic no longer has its sole option-free finish.");

            return new JObject
            {
                ["questId"] = SubPacCinematicQuest, ["predecessor"] = SubPacBeaconQuest, ["conditionId"] = SubPacCinematicCondition,
                ["scriptId"] = SubPacCinematicScript, ["volumeSlot"] = ValleyPassSlot, ["volumeCenter"] = new JArray(center),
                ["volumeHalf"] = new JArray(half), ["volumeYaw"] = yaw, ["activationCenter"] = new JArray(active),
                ["activationRadius"] = activationRadius, ["callbackEvent"] = SubPacCinematicCallback, ["dialogId"] = 277,
                ["dialogFinishIds"] = new JArray(0), ["dialogOptionPaths"] = new JArray { new JArray() },
            };
        }

        private static bool SubPacNode(JToken? node, string type, int id, string uid, int next, bool current) =>
            BridgeInspectionNode(node, type, id, current) && (string?)node?["_uid"] == uid && (int?)node["_nextID"] == next;

        private static bool SubPacCinematicFade(JToken node, string type, int id, string uid, int next) =>
            SubPacNode(node, type, id, uid, next, current: true) && (bool?)BppcScriptConstant(node, "_black") == true &&
            (bool?)BppcScriptConstant(node, "_blockInput") == true && (float?)BppcScriptConstant(node, "_duration") == 0f;

        private static JToken? SubPacProperty(JToken? entries, string name) =>
            (entries as JArray)?.SingleOrDefault(row => (string?)row["key"] == name)?["value"];

        private static bool SubPacTextProperty(JToken? entries, string name, int type, string value)
        {
            var prop = SubPacProperty(entries, name);
            return (int?)prop?["type"] == type && (string?)Only(prop["valueArray"])?["valueString"] == value;
        }
    }
}

#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject PrologueHandoff(string json, string story)
        {
            const string source = "indie_dg002", destination = "base01_lv001";
            const string missionId = "e0m0", clearQuest = "e0m0_q#12", exitQuest = "e0m0_q#13";
            const string nextMission = "e0m2", entryQuest = "e0m2_q#2";
            const ulong bossScript = 8700050001, arrivalScript = 9800010002;
            var mission = Data(Path.Combine(json, "MissionRuntimeAsset", missionId + ".json"));
            var exit = mission["questDic"]?[exitQuest];
            var goal = Single(exit?["objectiveList"])?["condition"];
            const string priorQuest = "e0m0_q#11";
            var clearStep = mission["questDic"]?[clearQuest];
            var clear = Single(clearStep?["objectiveList"])?["condition"];
            var next = Data(Path.Combine(json, "MissionRuntimeAsset", nextMission + "_meta.json"));
            var dijiangMission = Data(Path.Combine(json, "MissionRuntimeAsset", nextMission + ".json"));
            var entry = dijiangMission["questDic"]?[entryQuest];
            var entryGoal = Single(entry?["objectiveList"])?["condition"];
            const string serverGoal = "Beyond.Gameplay.GameConditionServerPlaceHolder, Gameplay.Beyond";
            if ((string?)mission["levelId"] != source || (string?)mission["mainPathQuests"]?.Last != exitQuest ||
                (string?)Single(exit?["prevQuestIdList"]) != clearQuest || (int?)exit?["objectiveConditionNum"] != 1 ||
                (string?)exit?["rewardId"] != "" || (string?)goal?["uniqueId"] != "020d8b8a" ||
                (string?)goal?["$type"] != serverGoal || (int?)goal?["_progressToCompare"]?["constValue"] != 1 ||
                (string?)Single(clearStep?["prevQuestIdList"]) != priorQuest || (int?)clearStep?["objectiveConditionNum"] != 1 ||
                (string?)clearStep?["rewardId"] != "" ||
                (string?)clear?["$type"] != serverGoal || (string?)clear?["uniqueId"] != "eb7fee81" ||
                (int?)clear?["_progressToCompare"]?["constValue"] != 1 ||
                (int?)next["acceptMode"]?["mode"] != 2 || (string?)next["acceptMode"]?["levelId"] != destination ||
                entry?["prevQuestIdList"] is not JArray { Count: 0 } || (string?)entryGoal?["$type"] != serverGoal ||
                (string?)entryGoal?["uniqueId"] != "f3d1ff5a" || (int?)entryGoal?["_progressToCompare"]?["constValue"] != 1)
                throw Invalid("quest or mission admission");

            var boss = Script(source, bossScript);
            const ulong bossActor = 8700050000, entrySlot = 80001;
            const string bossTemplate = "eny_0080_reaper";
            var arena = Data(Path.Combine(json, "LevelData", source, source + "_lv_data_sub_03.json"));
            var enemy = (arena["enemies"] as JArray)?.SingleOrDefault(row => (ulong?)row["levelLogicId"] == bossActor);
            var spawn = Node(boss, "actionList", 181, "SpawnPreloadedEntity", 182)["entityId"]?["constValue"];
            var bossEntry = (boss["triggerVolumes"] as JArray)?.SingleOrDefault(pair =>
                pair is JArray { Count: 2 } && (ulong?)pair[0] == entrySlot)?[1];
            var entryBox = Single(bossEntry?["shapeList"]);
            if ((int?)arena["levelIdNum"] != 87 || (string?)arena["sceneId"] != source || (int?)boss["startType"] != 1 ||
                (string?)enemy?["entityDataIdKey"] != bossTemplate || (int?)enemy?["level"] != 50 ||
                (ulong?)enemy?["belongLevelScriptId"] != 0 || (int?)enemy?["createState"] != 3 ||
                (ulong?)spawn?["logicId"] != bossActor || (ulong?)spawn?["slotId"] != 0 || (bool?)spawn?["useSlotId"] != false ||
                (ulong?)BppcScriptConstant(Node(boss, "headerList", 180, "ScriptEvent_OnLeaderEnterTriggerVolume", 181), "_triggerSlotIdFilter") != entrySlot ||
                (int?)Node(boss, "headerList", 180, "ScriptEvent_OnLeaderEnterTriggerVolume", 181)["_triggerActiveDuring"] != 0 ||
                (int?)Node(boss, "headerList", 61, "LevelEvent_OnBattleSignal", 62)["_triggerActiveDuring"] != 0 ||
                (string?)BppcScriptConstant(Node(boss, "actionList", 191, "PlayCutsceneAction", 192), "_cutsceneId") != "cutscene_e0m0_3" ||
                (ulong?)bossEntry?["slotId"] != entrySlot || (int?)bossEntry?["triggerCountLimit"] != 1 ||
                (bool?)bossEntry?["waitSrvRes"] != false || (bool?)bossEntry?["triggerOnPole"] != false ||
                (int?)entryBox?["shapeType"] != 1)
                throw Invalid("Ereignis entry");
            var entrySize = Vector(entryBox?["size"]).Values<float>().Select(value => value * 0.5f).ToArray();
            if (entrySize.Any(value => !float.IsFinite(value) || value <= 0)) throw Invalid("Ereignis entry box");
            const string terminalBuff = "buff_eny_0080_reaper_finishowner";
            var endingSkill = Data(Path.Combine(json, "SkillData", bossTemplate + "_skill_end.json"));
            var endingBuff = Data(Path.Combine(json, "BuffData", terminalBuff + ".json"));
            var finalSignal = (endingSkill as JContainer)?.Descendants().OfType<JObject>().SingleOrDefault(node =>
                (string?)node["$type"] == "Beyond_Gameplay_Core_SendBattleSignalToLevel_Data" &&
                (string?)node["signalId"]?["value"] == "ReaperEnd");
            if ((bool?)finalSignal?["isEnable"] != true || (int?)finalSignal?["serverActionIndex"] != 32 ||
                !(endingBuff as JContainer ?? throw Invalid("Ereignis finish-owner buff")).Descendants().OfType<JObject>().Any(node =>
                    (string?)node["$type"] == "Beyond_Gameplay_Core_FinishOwnerAction_Data" && (bool?)node["isEnable"] == true) ||
                (float?)BppcScriptConstant(Node(boss, "actionList", 64, "WaitForSeconds", 65), "_seconds") != 0.5f ||
                (string?)BppcScriptConstant(Node(boss, "actionList", 65, "AddBuffToTargetFromGodEntity", -1), "_buffId") != terminalBuff ||
                (ulong?)BppcScriptConstant(Node(boss, "actionList", 65, "AddBuffToTargetFromGodEntity", -1), "_target")?["logicId"] != bossActor)
                throw Invalid("Ereignis ending skill or finish-owner branch");

            var terminal = Node(boss, "actionList", 69, "CallServer", -1);
            var split = Node(boss, "actionList", 63, "Split", -1);
            if ((string?)BppcScriptConstant(Node(boss, "headerList", 61, "LevelEvent_OnBattleSignal", 62), "_signalId") != "ReaperEnd" ||
                (string?)BppcScriptConstant(Node(boss, "actionList", 62, "StopLevelSequenceAction", 63), "_levelSeqId") != "levelseq_e0m0_countdown" ||
                !(split["_idList"] as JArray ?? new JArray()).Values<int>().SequenceEqual(new[] { 66, 64 }) ||
                (bool?)BppcScriptConstant(Node(boss, "actionList", 66, "ChangeSkipBossButtonState", 67), "_show") != false ||
                (string?)BppcScriptConstant(Node(boss, "actionList", 67, "PlayCutsceneAction", 68), "_cutsceneId") != "cutscene_e0m0_5" ||
                (bool?)BppcScriptConstant(Node(boss, "actionList", 67, "PlayCutsceneAction", 68), "_shouldWaitForFinish") != true ||
                (bool?)BppcScriptConstant(Node(boss, "actionList", 68, "BlackScreenFadeIn", 69), "_blockInput") != true ||
                (string?)BppcScriptConstant(terminal, "_eventName") != "#dfd48051" ||
                (bool?)terminal["_waitForCallback"] != true || (bool?)terminal["_withEventArgs"] != false ||
                (bool?)terminal["_useCustomEvent"] != false)
                throw Invalid("Ereignis terminal callback");

            var level = Data(Path.Combine(json, "LevelData", destination, destination + "_lv_data_sub_mission_e0m2.json"));
            var brief = (level["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(pair =>
                pair is JArray { Count: 2 } && (ulong?)pair[0] == arrivalScript)?[1] ?? throw Invalid("Dijiang arrival layer");
            if ((string?)level["sceneId"] != destination || (int?)level["levelIdNum"] != 98 ||
                (ulong?)brief["scriptId"] != arrivalScript || (int?)brief["levelScriptType"] != 1)
                throw Invalid("Dijiang arrival scene");
            var position = BppcLayerVector(brief, "PlayerPos");
            var rotation = BppcLayerVector(brief, "PlayerRot");

            var arrival = Script(destination, arrivalScript);
            var volume = (arrival["triggerVolumes"] as JArray)?.SingleOrDefault(pair =>
                pair is JArray { Count: 2 } && (int?)pair[0] == 80001)?[1] ?? throw Invalid("Dijiang leader trigger");
            var shape = Single(volume["shapeList"]) ?? throw Invalid("Dijiang trigger shape");
            var center = Vector(shape["position"]).Values<float>().ToArray();
            var radius = (float?)shape["radius"] ?? float.NaN;
            var dialog = Node(arrival, "actionList", 22, "StartDialogAction", 23);
            if ((int?)BppcScriptConstant(Node(arrival, "headerList", 20, "ScriptEvent_OnLeaderEnterTriggerVolume", 21), "_triggerSlotIdFilter") != 80001 ||
                (string?)BppcScriptConstant(Node(arrival, "actionList", 21, "PreloadCutsceneAction", 22), "_cutsceneId") != "cutscene_e0m2_4" ||
                (string?)BppcScriptConstant(dialog, "_dialogId") != "dlg_e0m2_4" || (bool?)BppcScriptConstant(dialog, "_shouldWaitForFinish") != true ||
                (string?)BppcScriptConstant(Node(arrival, "actionList", 23, "PlayRadio", -1), "_radioId") != "radio_e0m2_1" ||
                (int?)volume["slotId"] != 80001 || (int?)volume["triggerCountLimit"] != 1 || (bool?)volume["waitSrvRes"] != false ||
                (int?)shape["shapeType"] != 2 || !float.IsFinite(radius) || radius <= 0 ||
                position.Zip(center).Sum(pair => (pair.First - pair.Second) * (pair.First - pair.Second)) > radius * radius)
                throw Invalid("Dijiang arrival performance or landing sphere");

            const string arrivalDialogue = "dlg_e0m2_4", bridgeQuest = "e0m2_q#3";
            const string taskId = "df321470", talkCondition = "0ed7b6b1", stageCondition = "3770fe20";
            const ulong bridgeSlot = 80002, cinemaScript = 9800010006;
            var bridge = dijiangMission["questDic"]?[bridgeQuest];
            var bridgeObjective = Single(bridge?["objectiveList"]);
            var approach = Node(arrival, "actionList", 10, "CallServer", -1);
            var approachTrigger = (arrival["triggerVolumes"] as JArray)?.SingleOrDefault(pair =>
                pair is JArray { Count: 2 } && (ulong?)pair[0] == bridgeSlot)?[1];
            var approachBox = Single(approachTrigger?["shapeList"]);
            var approachHalf = Vector(approachBox?["size"]).Values<float>().Select(value => value * 0.5f).ToArray();
            var approachCenter = Vector(approachBox?["position"]).Values<float>().ToArray();
            var tracking = Vector(Single(bridgeObjective?["trackingInfoList"])?["trackingPos"]).Values<float>().ToArray();
            var task = (arrival["taskMap"] as JArray)?.SingleOrDefault(pair =>
                pair is JArray { Count: 2 } && (string?)pair[0] == taskId)?[1];
            JToken? TaskCondition(string id) => (task?["conditionDict"] as JArray)?.SingleOrDefault(pair =>
                pair is JArray { Count: 2 } && (string?)pair[0] == id)?[1]?["condition"];
            var talk = TaskCondition(talkCondition);
            var stage = TaskCondition(stageCondition);
            var gate = Node(arrival, "getterList", 19, "IntCompare", -1);
            var stageGetter = Node(arrival, "getterList", 18, "GetLevelScriptStage", -1);
            if ((int?)arrival["startType"] != 0 || (int?)brief["maxStage"] != 2 ||
                (string?)entry?["rewardId"] != "" || (string?)bridge?["rewardId"] != "" ||
                (string?)Single(bridge?["prevQuestIdList"]) != entryQuest ||
                (string?)bridgeObjective?["condition"]?["$type"] != serverGoal ||
                (string?)bridgeObjective?["condition"]?["uniqueId"] != "f1203a5f" ||
                (int?)bridgeObjective?["condition"]?["_progressToCompare"]?["constValue"] != 1 ||
                (ulong?)BppcScriptConstant(Node(arrival, "headerList", 9, "ScriptEvent_OnLeaderEnterTriggerVolume", 10), "_triggerSlotIdFilter") != bridgeSlot ||
                (string?)BppcScriptConstant(approach, "_eventName") != "#722a655d" || (bool?)approach["_waitForCallback"] != true ||
                (bool?)approach["_withEventArgs"] != false || (bool?)approach["_useCustomEvent"] != false ||
                (ulong?)approachTrigger?["slotId"] != bridgeSlot || (int?)approachTrigger?["triggerCountLimit"] != 1 ||
                (bool?)approachTrigger?["waitSrvRes"] != false || (bool?)approachTrigger?["triggerOnPole"] != false ||
                (int?)approachBox?["shapeType"] != 1 || approachHalf.Any(value => !float.IsFinite(value) || value <= 0) ||
                tracking.Zip(approachCenter, (a, b) => Math.Abs(a - b)).Where((offset, index) => offset > approachHalf[index]).Any() ||
                (int?)Node(arrival, "headerList", 20, "ScriptEvent_OnLeaderEnterTriggerVolume", 21)["_validate"]?["idRef"] != 19 ||
                (int?)BppcScriptConstant(gate, "_comparer") != 4 || (int?)BppcScriptConstant(gate, "_valueB") != 1 ||
                (int?)gate["_valueA"]?["idRef"] != 18 || (int?)stageGetter["_scriptPtr"]?["paramSource"] != 1002 ||
                (string?)talk?["$type"] != "Beyond_Gameplay_CheckTalkOptionFinish" ||
                (string?)BppcScriptConstant(talk!, "_dialogId") != arrivalDialogue ||
                (int?)BppcScriptConstant(talk!, "_finishId") != -1 ||
                (string?)stage?["$type"] != "Beyond_Gameplay_CheckLevelScriptStage" ||
                (int?)BppcScriptConstant(stage!, "_compareOperator") != 4 || (int?)BppcScriptConstant(stage!, "_progressToCompare") != 1 ||
                (int?)stage?["scriptId"]?["paramSource"] != 1002 ||
                !(level["levelScriptBriefDataDict"] as JArray ?? new JArray()).Any(pair =>
                    pair is JArray { Count: 2 } && (ulong?)pair[0] == cinemaScript))
                throw Invalid("Dijiang progression scope");

            var ids = Path.Combine(json, "GameplayConfig", "DialogIdTable.json");
            var (dialogNumber, arrivalFinish) = CinematicDialogue(arrivalDialogue);
            var departure = Departure();

            (int Id, int Finish) CinematicDialogue(string name)
            {
                var id = (int?)DialogIds(ids)["dialogs"]?[name] ?? throw Invalid($"dialogue {name} identity");
                var briefRow = Pairs(Data(ids)["dialogBriefInfo"], ids).SingleOrDefault(row => row.Key == name).Value;
                var sourceRow = File.ReadLines(Path.Combine(story, EndfieldStoryGraphs.IndexFile))
                    .Where(line => line.Contains(name, StringComparison.Ordinal)).Select(JObject.Parse)
                    .SingleOrDefault(row => (string?)row["asset_name"] == name);
                if (sourceRow == null || (int?)briefRow?["dialogType"] != 2)
                    throw Invalid($"dialogue {name} graph");
                var data = ReadDialogueGraph(story, sourceRow);
                var nodes = (data["nodes"] as JArray ?? throw Invalid($"dialogue {name} nodes")).OfType<JObject>().ToArray();
                var ends = nodes.Where(node => (string?)node["$type"] == "Beyond.Gameplay.DialogTreeFinishNode").ToArray();
                if ((int?)data["derivedData"]?["_dialogType"] != 2 ||
                    ends.Length != 1 || ((int?)ends[0]["finishId"] ?? 0) != 0 || ((int?)ends[0]["dialogFinishType"] ?? 0) != 0 ||
                    nodes.Any(node => (string?)node["$type"] == "Beyond.Gameplay.DialogTreeOptionNode"))
                    throw Invalid($"dialogue {name} finish");
                return (id, (int?)ends[0]["finishId"] ?? 0);
            }

            JObject Naming()
            {
                const string namingLevel = "base01_lv002", dialogue = "dlg_e0m2_1";
                const ulong namingScript = 16000010000, slot = 80001;
                var scene = Data(Path.Combine(json, "LevelConfig", namingLevel + ".json"));
                var layer = Data(Path.Combine(json, "LevelData", namingLevel, namingLevel + "_lv_data_sub_mission_e0m2.json"));
                var brief = (layer["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(pair =>
                    pair is JArray { Count: 2 } && (ulong?)pair[0] == namingScript)?[1];
                var script = Script(namingLevel, namingScript);
                var trigger = (script["triggerVolumes"] as JArray)?.SingleOrDefault(pair =>
                    pair is JArray { Count: 2 } && (ulong?)pair[0] == slot)?[1];
                var shapes = trigger?["shapeList"] as JArray;
                var box = shapes?.First;
                var header = Node(script, "headerList", 36, "ScriptEvent_OnLeaderEnterTriggerVolume", 37);
                var prompt = Node(script, "actionList", 15, "SetPlayerName", 16);
                var talk = Node(script, "actionList", 25, "StartDialogAction", 5);
                var fade = Node(script, "actionList", 6, "BlackScreenFadeIn", 7);
                var finish = Node(script, "actionList", 7, "CallServer", -1);
                var nameCheck = Node(script, "getterList", 13, "GetConditionResult", -1)["_condition"];
                if ((int?)scene["m_idNum"] != 160 || (string?)scene["m_id"] != namingLevel ||
                    (int?)scene["m_scope"] != 1 || (bool?)scene["m_isDimensionLevel"] != false ||
                    (int?)layer["levelIdNum"] != 160 || (string?)layer["sceneId"] != namingLevel ||
                    (int?)brief?["levelScriptType"] != 1 || (int?)script["startType"] != 1 ||
                    (ulong?)BppcScriptConstant(header, "_triggerSlotIdFilter") != slot || (int?)header["_triggerActiveDuring"] != 0 ||
                    (ulong?)trigger?["slotId"] != slot || (int?)trigger?["exitShapeStartIndex"] != 1 || shapes?.Count != 2 ||
                    (bool?)trigger?["waitSrvRes"] != false || (bool?)trigger?["triggerOnPole"] != false ||
                    (int?)box?["shapeType"] != 1 || (string?)prompt["_uid"] != "aacf0547" ||
                    (string?)nameCheck?["$type"] != "Beyond_Gameplay_CheckServerGlobalVar" ||
                    (int?)BppcScriptConstant(nameCheck!, "_key") != 100007 ||
                    (int?)BppcScriptConstant(nameCheck!, "_targetValue") != 1 ||
                    (int?)BppcScriptConstant(nameCheck!, "_comparer") != 0 ||
                    (string?)BppcScriptConstant(talk, "_dialogId") != dialogue ||
                    (bool?)BppcScriptConstant(talk, "_shouldWaitForFinish") != true ||
                    (bool?)BppcScriptConstant(fade, "_black") != true ||
                    (bool?)BppcScriptConstant(fade, "_blockInput") != true ||
                    (string?)BppcScriptConstant(finish, "_eventName") != "#78765432" ||
                    (bool?)finish["_waitForCallback"] != true || (bool?)finish["_withEventArgs"] != false ||
                    (bool?)finish["_useCustomEvent"] != false)
                    throw Invalid("naming presentation");

                var center = Vector(box?["position"]);
                var rotation = Vector(box?["rotation"]);
                var half = Vector(box?["size"]).Values<float>().Select(value => value * 0.5f).ToArray();
                var start = Vector(scene["m_playerInitPos"]).Values<float>().ToArray();
                if (rotation.Values<float>().Any(value => value != 0) ||
                    center.Values<float>().Select((value, axis) => Math.Abs(value - start[axis]) < half[axis]).Any(inside => !inside))
                    throw Invalid("naming landing volume");
                var (dialogId, dialogueFinish) = CinematicDialogue(dialogue);
                return new JObject
                {
                    ["scene"] = (int)scene["m_idNum"]!, ["sceneKey"] = namingLevel, ["script"] = namingScript, ["slot"] = slot,
                    ["center"] = center, ["rotation"] = rotation, ["half"] = new JArray(half),
                    ["dialog"] = dialogId, ["finish"] = dialogueFinish, ["eventName"] = (string?)BppcScriptConstant(finish, "_eventName"),
                };
            }

            JObject Departure()
            {
                const ulong slot = 80001, area = 9800000001;
                const string firstDialogue = "dlg_e0m2_5", secondDialogue = "dlg_e0m2_6";
                var script = Script(destination, cinemaScript);
                var cinemaBrief = (level["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(pair =>
                    pair is JArray { Count: 2 } && (ulong?)pair[0] == cinemaScript)?[1];
                var trigger = (script["triggerVolumes"] as JArray)?.SingleOrDefault(pair =>
                    pair is JArray { Count: 2 } && (ulong?)pair[0] == slot)?[1];
                var box = Single(trigger?["shapeList"]);
                var center = Vector(box?["position"]);
                var rotation = Vector(box?["rotation"]);
                var half = Vector(box?["size"]).Values<float>().Select(value => value * 0.5f).ToArray();
                var action = Node(script, "actionList", 9, "CallServer", -1);
                var entryHeader = Node(script, "headerList", 0, "ScriptEvent_OnLeaderEnterTriggerVolume", 1);
                if ((int?)script["startType"] != 1 || (int?)cinemaBrief?["levelScriptType"] != 1 ||
                    (int?)entryHeader["_triggerActiveDuring"] != 0 ||
                    (ulong?)BppcScriptConstant(entryHeader, "_triggerSlotIdFilter") != slot ||
                    (ulong?)trigger?["slotId"] != slot || (int?)trigger?["triggerCountLimit"] != 1 ||
                    (bool?)trigger?["waitSrvRes"] != false || (bool?)trigger?["triggerOnPole"] != false ||
                    (int?)box?["shapeType"] != 1 || half.Any(value => !float.IsFinite(value) || value <= 0) ||
                    center.Values<float>().Any(value => !float.IsFinite(value)) ||
                    rotation.Values<float>().Any(value => !float.IsFinite(value)) ||
                    !CheckArea(1, 2, false) || !CheckArea(8, 9, true) ||
                    (int?)Single(Node(script, "actionList", 2, "Split", -1)["_idList"]) != 3 ||
                    !CheckWait(3, "PlayCutsceneAction", "_cutsceneId", "cutscene_e0m2_4") ||
                    !CheckWait(4, "StartDialogAction", "_dialogId", firstDialogue) ||
                    !CheckWait(5, "PlayFmvAction", "_moviePath", "cs_video_e0m2_6") ||
                    !CheckWait(6, "StartDialogAction", "_dialogId", secondDialogue) ||
                    !CheckFade() || (string?)BppcScriptConstant(action, "_eventName") != "#c71a6ee4" ||
                    (bool?)action["_waitForCallback"] != true || (bool?)action["_withEventArgs"] != false ||
                    (bool?)action["_useCustomEvent"] != false)
                    throw Invalid("Dijiang departure performance");

                const string finalQuest = "e0m2_q#4", successor = "e1m1", valley = "map01_lv001";
                var wrapper = dijiangMission["questDic"]?[finalQuest];
                var condition = Single(wrapper?["objectiveList"])?["condition"];
                var successorMeta = Data(Path.Combine(json, "MissionRuntimeAsset", successor + "_meta.json"));
                var successorStory = Data(Path.Combine(json, "MissionRuntimeAsset", successor + ".json"));
                var valleyLevel = Data(Path.Combine(json, "LevelConfig", valley + ".json"));
                if ((string?)Single(dijiangMission["mainPathQuests"]) != finalQuest ||
                    wrapper?["prevQuestIdList"] is not JArray { Count: 0 } || (string?)wrapper?["rewardId"] != "" ||
                    (string?)condition?["$type"] != "Beyond.Gameplay.CheckMissionState, Gameplay.Beyond" ||
                    (string?)condition?["_missionId"]?["constValue"] != nextMission ||
                    (int?)condition?["_targetMissionState"]?["constValue"] != 3 || (int?)condition?["_comparer"]?["constValue"] != 0 ||
                    (int?)successorMeta["acceptMode"]?["mode"] != 2 || (string?)successorMeta["acceptMode"]?["levelId"] != valley ||
                    (string?)successorStory["levelId"] != valley || (int?)valleyLevel["m_idNum"] != 21 ||
                    (int?)valleyLevel["m_scope"] != 1 || (bool?)valleyLevel["m_isDimensionLevel"] != false)
                    throw Invalid("Dijiang successor admission");

                var (firstId, firstFinish) = CinematicDialogue(firstDialogue);
                var (secondId, secondFinish) = CinematicDialogue(secondDialogue);
                return new JObject
                {
                    ["slot"] = slot, ["center"] = center, ["rotation"] = rotation, ["half"] = new JArray(half), ["eventName"] = (string?)BppcScriptConstant(action, "_eventName"),
                    ["firstDialog"] = firstId, ["firstFinish"] = firstFinish, ["secondDialog"] = secondId, ["secondFinish"] = secondFinish,
                    ["questCondition"] = (string?)bridgeObjective!["condition"]!["uniqueId"],
                    ["wrapperQuest"] = finalQuest, ["wrapperCondition"] = (string?)condition!["uniqueId"],
                    ["destinationScene"] = (int)valleyLevel["m_idNum"]!, ["destinationKey"] = valley, ["nextMission"] = successor,
                };

                bool CheckArea(int id, int nextId, bool enabled)
                {
                    var node = Node(script, "actionList", id, "SetFunctionAreaEnable", nextId);
                    return (ulong?)BppcScriptConstant(node, "_functionAreaPtr")?["id"] == area &&
                        (bool?)BppcScriptConstant(node, "_enable") == enabled;
                }

                bool CheckWait(int id, string kind, string field, string value)
                {
                    var node = Node(script, "actionList", id, kind, id + 1);
                    return (string?)BppcScriptConstant(node, field) == value &&
                        (bool?)BppcScriptConstant(node, "_shouldWaitForFinish") == true;
                }

                bool CheckFade()
                {
                    var node = Node(script, "actionList", 7, "BlackScreenFadeIn", 8);
                    return (bool?)BppcScriptConstant(node, "_black") == true &&
                        (bool?)BppcScriptConstant(node, "_blockInput") == true &&
                        (int?)BppcScriptConstant(node, "_transitionStyle") == 0 &&
                        (float?)BppcScriptConstant(node, "_duration") == 0;
                }
            }

            return new JObject
            {
                ["originScene"] = 87, ["scriptId"] = bossScript, ["eventName"] = (string?)BppcScriptConstant(terminal, "_eventName"),
                ["missionId"] = missionId, ["clearQuest"] = clearQuest, ["exitQuest"] = exitQuest, ["exitCondition"] = (string?)goal["uniqueId"],
                ["encounter"] = new JObject
                {
                    ["priorQuest"] = priorQuest, ["clearCondition"] = (string?)clear!["uniqueId"], ["actor"] = bossActor,
                    ["template"] = bossTemplate, ["level"] = (int)enemy!["level"]!, ["entrySlot"] = entrySlot,
                    ["center"] = Vector(entryBox?["position"]), ["rotation"] = Vector(entryBox?["rotation"]), ["half"] = new JArray(entrySize),
                },
                ["destinationScene"] = (int)level["levelIdNum"]!, ["destinationKey"] = destination,
                ["position"] = new JArray(position), ["rotation"] = new JArray(rotation), ["arrivalScript"] = arrivalScript, ["arrivalSlot"] = 80001,
                ["nextMission"] = nextMission, ["entryQuest"] = entryQuest,
                ["naming"] = Naming(),
                ["dijiang"] = new JObject
                {
                    ["dialog"] = dialogNumber, ["finish"] = arrivalFinish, ["entryCondition"] = (string?)entryGoal!["uniqueId"],
                    ["arrivalCenter"] = new JArray(center), ["arrivalRadius"] = radius, ["bridgeSlot"] = bridgeSlot,
                    ["bridgeCenter"] = new JArray(approachCenter), ["bridgeRotation"] = Vector(approachBox?["rotation"]),
                    ["bridgeHalf"] = new JArray(approachHalf), ["bridgeEvent"] = (string?)BppcScriptConstant(approach, "_eventName"),
                    ["bridgeQuest"] = bridgeQuest, ["cinemaScript"] = cinemaScript,
                    ["task"] = taskId, ["talkCondition"] = talkCondition, ["stageCondition"] = stageCondition,
                    ["arrivalStage"] = (int?)BppcScriptConstant(gate, "_valueB"),
                    ["departure"] = departure,
                },
            };

            JToken Script(string levelName, ulong id)
            {
                var script = Data(Path.Combine(json, "LevelScriptData", levelName, $"{id}.json"));
                return (ulong?)script["scriptId"] == id ? script : throw Invalid($"script {id}");
            }
            static JToken Node(JToken script, string collection, int id, string kind, int nextId)
            {
                var node = (script["actionMap"]?["dataMap"]?[collection] as JArray)?.SingleOrDefault(x => (int?)x["_ID"] == id);
                return (string?)node?["$type"] == "Beyond_Gameplay_Actions_" + kind && ((int?)node["_nextID"] ?? -1) == nextId
                    ? node : throw Invalid($"action {id}");
            }
            static JToken? Single(JToken? array) => array is JArray { Count: 1 } ? array[0] : null;
            static InvalidDataException Invalid(string part) => new($"Cold Start handoff changed its authored {part}.");
        }
    }
}

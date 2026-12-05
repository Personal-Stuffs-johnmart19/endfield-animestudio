#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject PrologueHandoff(string json)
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
            var entry = Data(Path.Combine(json, "MissionRuntimeAsset", nextMission + ".json"))["questDic"]?[entryQuest];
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
            };

            JToken Script(string levelName, ulong id)
            {
                var script = Data(Path.Combine(json, "LevelScriptData", levelName, $"{id}.json"));
                return (ulong?)script["scriptId"] == id ? script : throw Invalid($"script {id}");
            }
            static JToken Node(JToken script, string collection, int id, string kind, int nextId)
            {
                var node = (script["actionMap"]?["dataMap"]?[collection] as JArray)?.SingleOrDefault(x => (int?)x["_ID"] == id);
                return (string?)node?["$type"] == "Beyond_Gameplay_Actions_" + kind && (int?)node["_nextID"] == nextId
                    ? node : throw Invalid($"action {id}");
            }
            static JToken? Single(JToken? array) => array is JArray { Count: 1 } ? array[0] : null;
            static InvalidDataException Invalid(string part) => new($"Cold Start handoff changed its authored {part}.");
        }
    }
}

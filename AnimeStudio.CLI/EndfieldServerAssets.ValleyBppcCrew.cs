#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private const int BppcCrewSlot = 80001;
        private static readonly BppcCrewVisit TrappedCrew = new("e1m3_q#57", "e1m3_q#58", "e1m3_q#73", "d9b24c8b",
            2100130042, "dlg_e1m3_5", 126, "#a0582423", "#51fe17c9", "7964adc9");
        private static readonly BppcCrewVisit EmergencyRepairs = new("e1m3_q#73", "e1m3_q#74", "e1m3_q#50", "9b98d78e",
            2100130046, "dlg_e1m3_5d5", 901, "#e2e0953a", "#d8b7c3e5", "bf732ebd");

        private readonly record struct BppcCrewVisit(string Predecessor, string QuestId, string Successor, string ConditionId, ulong ScriptId,
            string Dialogue, int DialogId, string DepartEvent, string ArrivalEvent, string ArrivalAction);

        internal static JObject ValleyBppcCrew(string jsonDir, string storyDir)
        {
            const string missionId = "e1m3";
            const string levelId = "map01_lv001";
            const int sceneId = 21;
            const int progress = 1;
            var missionFile = Path.Combine(jsonDir, "MissionRuntimeAsset", missionId + ".json");
            if (!File.Exists(missionFile))
                return new JObject { ["crew"] = JValue.CreateNull(), ["repair"] = JValue.CreateNull() };

            var mission = Data(missionFile);
            var path = (mission["mainPathQuests"] as JArray)?.Values<string>().ToArray() ?? Array.Empty<string>();
            if ((string?)mission["missionId"] != missionId || (string?)mission["levelId"] != levelId ||
                (int?)mission["scope"] != 0)
                throw new InvalidDataException("The BPPC crew quests no longer belong to their authored mission.");

            var level = Data(Path.Combine(jsonDir, "LevelConfig", levelId + ".json"));
            if ((string?)level["m_id"] != levelId || (int?)level["m_idNum"] != sceneId || (int?)level["m_scope"] != 1 ||
                (bool?)level["m_isDimensionLevel"] != false)
                throw new InvalidDataException("The BPPC crew quests no longer take place in the MAIN Valley scene.");
            var quests = Pairs(mission["questDic"], missionFile).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var hasRepair = quests.ContainsKey(EmergencyRepairs.QuestId) || path.Contains(EmergencyRepairs.QuestId, StringComparer.Ordinal);
            var exitObjectives = hasRepair ? ExitObjectives() : null;

            var result = new JObject
            {
                ["crew"] = Route(TrappedCrew),
                ["repair"] = hasRepair ? Route(EmergencyRepairs) : JValue.CreateNull(),
            };
            if (exitObjectives != null)
            {
                result["exitObjectives"] = exitObjectives;
                result["exit"] = BppcExitRoute(jsonDir, missionId, levelId, sceneId, (string)exitObjectives[0]["questId"]!,
                    (string)exitObjectives[0]["conditionId"]!, EmergencyRepairs.QuestId, (string)exitObjectives[1]["questId"]!);
            }
            if (quests.ContainsKey(BppcAmbushFollowUp) || path.Contains(BppcAmbushFollowUp, StringComparer.Ordinal))
                result["ambush"] = BppcAmbushEvidence(jsonDir, levelId, sceneId, quests, path);
            return result;

            JArray ExitObjectives()
            {
                var repair = EmergencyRepairs.QuestId;
                var exit = EmergencyRepairs.Successor;
                const string landbreakers = "e1m3_q#69";
                const string exitCondition = "c480f25b";
                const string landbreakersCondition = "2533377e";
                var index = Array.IndexOf(path, repair);
                if (index < 0 || !path.Skip(index + 1).Take(2).SequenceEqual(new[] { exit, landbreakers }))
                    throw new InvalidDataException("The BPPC exit must follow emergency repairs and lead to the Landbreaker encounter.");
                Objective(exit, repair, exitCondition, 3, 1);
                Objective(landbreakers, exit, landbreakersCondition, 3, 2);
                return new JArray(
                    new JObject { ["questId"] = exit, ["conditionId"] = exitCondition },
                    new JObject { ["questId"] = landbreakers, ["conditionId"] = landbreakersCondition });
            }

            JObject Route(BppcCrewVisit visit)
            {
                var index = Array.IndexOf(path, visit.Predecessor);
                if (index < 0 || !path.Skip(index + 1).Take(2).SequenceEqual(new[] { visit.QuestId, visit.Successor }) ||
                    !quests.TryGetValue(visit.Successor, out var following) || (string?)following["questId"] != visit.Successor ||
                    following["prevQuestIdList"] is not JArray { Count: 1 } follows || (string?)follows[0] != visit.QuestId)
                    throw new InvalidDataException($"BPPC quest {visit.QuestId} no longer has its authored neighbours.");
                var objective = Objective(visit.QuestId, visit.Predecessor, visit.ConditionId, 0, progress);
                if ((string?)objective["description"]?["key"] != "objective_e1m3_12d5_001")
                    throw new InvalidDataException($"BPPC quest {visit.QuestId} has a different objective description.");

                var repair = visit.ScriptId == EmergencyRepairs.ScriptId;
                var script = LoadValleyStoryScript(jsonDir, levelId, sceneId, visit.ScriptId, out var brief);
                var (center, yaw, bounds) = BppcCrewTrigger(script, repair);
                var (dialogId, finishId) = BppcCrewDialog(Path.Combine(jsonDir, "GameplayConfig", "DialogIdTable.json"), storyDir, repair);
                var route = new JObject
                {
                    ["missionId"] = missionId, ["questId"] = visit.QuestId, ["conditionId"] = visit.ConditionId,
                    ["predecessor"] = visit.Predecessor, ["value"] = progress, ["sceneId"] = sceneId,
                    ["scriptId"] = visit.ScriptId, ["triggerSlot"] = BppcCrewSlot, ["center"] = new JArray(center),
                    ["yaw"] = yaw, ["bounds"] = bounds, ["dialogId"] = dialogId, ["finishId"] = finishId,
                    ["departEvent"] = visit.DepartEvent, ["arrivalEvent"] = visit.ArrivalEvent, ["arrivalAction"] = visit.ArrivalAction,
                };
                // The authored MoveToPos is a local landing candidate. The callback carries no retail destination.
                if (repair)
                    route["landingPosition"] = new JArray(BppcRepairLanding(brief));
                return route;
            }

            JToken Objective(string questId, string predecessor, string conditionId, int comparer, int value)
            {
                if (!quests.TryGetValue(questId, out var quest) || (string?)quest["questId"] != questId ||
                    (bool?)quest["overrideLevelId"] != false || (string?)quest["rewardId"] != "" || (int?)quest["objectiveConditionNum"] != 1 ||
                    quest["prevQuestIdList"] is not JArray { Count: 1 } previous || (string?)previous[0] != predecessor ||
                    quest["objectiveList"] is not JArray { Count: 1 } objectives ||
                    objectives[0]["condition"] is not JObject condition || (string?)condition["$type"] != ServerPlaceholder ||
                    (string?)condition["uniqueId"] != conditionId || (int?)condition["scopeMask"] != 1 ||
                    (bool?)condition["useCurrentScope"] != false || (bool?)condition["useGraphScope"] != true ||
                    (int?)condition["_comparer"]?["constValue"] != comparer || (int?)condition["_progressToCompare"]?["constValue"] != value)
                    throw new InvalidDataException($"BPPC quest {questId} no longer has its authored MAIN objective or predecessor.");
                return objectives[0];
            }
        }

        internal static float[] BppcRepairLanding(JToken brief)
        {
            var property = (brief["propertyIdToKeyMap"] as JArray)?.SingleOrDefault(row =>
                row is JArray { Count: 2 } && (int?)row[0] == 1025);
            if ((string?)property?[1] != "MoveToPos")
                throw new InvalidDataException("The BPPC emergency-repairs script no longer binds MoveToPos to property 1025.");
            return BppcLayerVector(brief, "MoveToPos");
        }

        internal static (int DialogId, int FinishId) BppcCrewDialog(string registryPath, string storyDir, bool repair = false)
        {
            var visit = repair ? EmergencyRepairs : TrappedCrew;
            var registry = DialogIds(registryPath);
            var brief = Pairs(Data(registryPath)["dialogBriefInfo"], registryPath).SingleOrDefault(row => row.Key == visit.Dialogue).Value;
            var source = File.ReadLines(Path.Combine(storyDir, EndfieldStoryGraphs.IndexFile))
                .Where(line => !string.IsNullOrWhiteSpace(line)).Select(JObject.Parse)
                .SingleOrDefault(row => (string?)row["asset_name"] == visit.Dialogue);
            if (source == null || (string?)brief?["dialogId"] != visit.Dialogue || (int?)brief["dialogType"] != 2 ||
                brief["npcProxyIds"] is not (null or { Type: JTokenType.Null } or JArray { Count: 0 }) ||
                (int?)registry["dialogs"]?[visit.Dialogue] != visit.DialogId)
                throw new InvalidDataException($"BPPC dialogue {visit.Dialogue} no longer has its scripted, proxy-free registry entry.");
            var dialogue = ReadDialogueGraph(storyDir, source);
            var finish = RefiningDialogueFinish(dialogue, visit.Dialogue);
            if ((int?)dialogue["derivedData"]?["_dialogType"] != 2 || finish != 0)
                throw new InvalidDataException($"BPPC dialogue {visit.Dialogue} no longer has its scripted type and finish.");
            return (visit.DialogId, finish);
        }

        internal static (float[] Center, float Yaw, JObject Bounds) BppcCrewTrigger(JToken script, bool repair = false)
        {
            var visit = repair ? EmergencyRepairs : TrappedCrew;
            var map = script["actionMap"]?["dataMap"];
            if ((ulong?)script["scriptId"] != visit.ScriptId || (int?)script["startType"] != 1 || (int?)script["endType"] != 1 ||
                map?["headerList"] is not JArray headers || map["actionList"] is not JArray actions)
                throw new InvalidDataException($"The BPPC crew visit {visit.ScriptId} is no longer a manual level script.");
            var enter = Header("ScriptEvent_OnLeaderEnterTriggerVolume", "_triggerSlotIdFilter", BppcCrewSlot, filtered: true);
            var arrive = Header("LevelEvent_OnTeleportFinish", "actionId", visit.ArrivalAction, filtered: false);
            JToken[] departure;
            if (repair)
                departure = Branch(enter, "StartDialogAction", "BlackScreenFadeIn", "CallServer");
            else
            {
                var dialogueEnter = Header("LevelEvent_OnDialogEnter", "_filteredDialogId", visit.Dialogue, filtered: true);
                Branch(dialogueEnter, "ExitLevelCustomPerformance", "RestoreCharacterGait", "RemoveCameraControlState", "RemoveCameraControlState");
                var performance = Branch(enter, "StartLevelCustomPerformance", "SetCharacterGait", "LevelCameraLookAt", "AddCameraControlState",
                    "WaitForSeconds", "StartDialogAction", "BlackScreenFadeIn", "CallServer");
                if ((float?)BppcScriptConstant(performance[4], "_seconds") != 3.2f)
                    throw new InvalidDataException("The BPPC trapped-crew performance no longer has its authored wait.");
                departure = performance[5..];
            }
            var arrival = Branch(arrive, repair ? "BlackScreenFadeIn" : "BlackScreenFadeInAndOut", "CallServer");
            var dialogue = departure[0];
            if ((string?)BppcScriptConstant(dialogue, "_dialogId") != visit.Dialogue ||
                (bool?)BppcScriptConstant(dialogue, "_shouldWaitForFinish") != true ||
                dialogue["_existingEnemy"] is { Type: not JTokenType.Null } ||
                !BlackHold(departure[1]) || !(repair ? BlackHold(arrival[0]) : CrewFade(arrival[0])) ||
                !Callback(departure[2], visit.DepartEvent) || !Callback(arrival[1], visit.ArrivalEvent))
                throw new InvalidDataException($"BPPC crew visit {visit.ScriptId} no longer waits for its dialogue, fades and callbacks.");
            return BppcLeaderGeometry(script, BppcCrewSlot, expectedShape: 1);

            JToken Header(string type, string filter, JToken value, bool filtered)
            {
                var header = headers.SingleOrDefault(node => Is(node, type, current: false) && JToken.DeepEquals(BppcScriptConstant(node, filter), value));
                if (header == null || (bool?)header["_filterMode"] != filtered || (bool?)BppcScriptConstant(header, "_validate") != true)
                    throw new InvalidDataException($"The BPPC trapped-crew script is missing its {type} header.");
                return header;
            }

            JToken[] Branch(JToken header, params string[] types)
            {
                var branch = new JToken[types.Length];
                var node = header;
                for (var i = 0; i < types.Length; i++)
                {
                    var next = (int?)node["_nextID"];
                    var action = actions.SingleOrDefault(candidate => (int?)candidate["_ID"] == next);
                    if (action == null || !Is(action, types[i], current: true) || action["_idList"] is JArray { Count: > 0 })
                        throw new InvalidDataException($"The BPPC trapped-crew script no longer reaches {types[i]} in order.");
                    branch[i] = node = action;
                }
                if ((int?)node["_nextID"] != -1)
                    throw new InvalidDataException("A BPPC trapped-crew branch no longer ends at its expected action.");
                return branch;
            }

            static bool Is(JToken? node, string type, bool current) =>
                (string?)node?["$type"] == "Beyond_Gameplay_Actions_" + type && (int?)node["scopeMask"] == 1 &&
                (bool?)node["useCurrentScope"] == current && (bool?)node["useGraphScope"] == true;
            static bool Callback(JToken node, string name) => (string?)node["_uid"] == name[1..] &&
                (string?)BppcScriptConstant(node, "_eventName") == name && (bool?)node["_useCustomEvent"] == false &&
                (bool?)node["_withEventArgs"] == false && (bool?)node["_waitForCallback"] == true;
            static bool BlackHold(JToken node) => (bool?)BppcScriptConstant(node, "_black") == true &&
                (bool?)BppcScriptConstant(node, "_blockInput") == true && (float?)BppcScriptConstant(node, "_duration") == 0f;
            static bool CrewFade(JToken node) => (bool?)BppcScriptConstant(node, "_isBlack") == true &&
                (bool?)BppcScriptConstant(node, "_isBlock") == true && (float?)BppcScriptConstant(node, "_fadeInTime") == 0f &&
                (float?)BppcScriptConstant(node, "_fadeWaitTime") == 0f && (float?)BppcScriptConstant(node, "_fadeOutTime") == 0.5f;
        }
    }
}

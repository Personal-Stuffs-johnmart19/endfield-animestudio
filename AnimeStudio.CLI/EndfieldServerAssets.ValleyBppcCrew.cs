#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private const ulong BppcCrewScript = 2100130042;
        private const int BppcCrewSlot = 80001;
        private const string BppcCrewDialogue = "dlg_e1m3_5";
        private const string BppcCrewDeparture = "#a0582423";
        private const string BppcCrewArrival = "#51fe17c9";
        private const string BppcCrewArrivalAction = "7964adc9";

        internal static JObject ValleyBppcCrew(string jsonDir, string storyDir)
        {
            const string missionId = "e1m3";
            const string levelId = "map01_lv001";
            const int sceneId = 21;
            const string predecessor = "e1m3_q#57";
            const string questId = "e1m3_q#58";
            const string successor = "e1m3_q#73";
            const string conditionId = "d9b24c8b";
            const int progress = 1;
            var missionFile = Path.Combine(jsonDir, "MissionRuntimeAsset", missionId + ".json");
            if (!File.Exists(missionFile))
                return new JObject { ["crew"] = JValue.CreateNull() };

            var mission = Data(missionFile);
            var path = (mission["mainPathQuests"] as JArray)?.Values<string>().ToArray() ?? Array.Empty<string>();
            var index = Array.IndexOf(path, predecessor);
            if ((string?)mission["missionId"] != missionId || (string?)mission["levelId"] != levelId ||
                (int?)mission["scope"] != 0 || index < 0 ||
                !path.Skip(index + 1).Take(2).SequenceEqual(new[] { questId, successor }))
                throw new InvalidDataException("The BPPC trapped-crew main quest sequence changed.");
            var quests = Pairs(mission["questDic"], missionFile).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            if (!quests.TryGetValue(successor, out var following) || (string?)following["questId"] != successor ||
                following["prevQuestIdList"] is not JArray { Count: 1 } follows || (string?)follows[0] != questId ||
                !quests.TryGetValue(questId, out var quest) || (string?)quest["questId"] != questId || (bool?)quest["overrideLevelId"] != false ||
                (string?)quest["rewardId"] != "" || (int?)quest["objectiveConditionNum"] != 1 ||
                quest["prevQuestIdList"] is not JArray { Count: 1 } previous || (string?)previous[0] != predecessor ||
                quest["objectiveList"] is not JArray { Count: 1 } objectives ||
                (string?)objectives[0]["description"]?["key"] != "objective_e1m3_12d5_001" ||
                objectives[0]["condition"] is not JObject condition || (string?)condition["$type"] != ServerPlaceholder ||
                (string?)condition["uniqueId"] != conditionId || (int?)condition["scopeMask"] != 1 ||
                (bool?)condition["useCurrentScope"] != false || (bool?)condition["useGraphScope"] != true ||
                (int?)condition["_comparer"]?["constValue"] != 0 || (int?)condition["_progressToCompare"]?["constValue"] != progress)
                throw new InvalidDataException("The BPPC trapped-crew quest no longer has its authored predecessors and MAIN objective.");

            var level = Data(Path.Combine(jsonDir, "LevelConfig", levelId + ".json"));
            if ((string?)level["m_id"] != levelId || (int?)level["m_idNum"] != sceneId || (int?)level["m_scope"] != 1 ||
                (bool?)level["m_isDimensionLevel"] != false)
                throw new InvalidDataException("The BPPC trapped-crew quest no longer takes place in the MAIN Valley scene.");
            var script = LoadValleyStoryScript(jsonDir, levelId, sceneId, BppcCrewScript);
            var (center, yaw, bounds) = BppcCrewTrigger(script);
            var (dialogId, finishId) = BppcCrewDialog(Path.Combine(jsonDir, "GameplayConfig", "DialogIdTable.json"), storyDir);

            return new JObject
            {
                ["crew"] = new JObject
                {
                    ["missionId"] = missionId, ["questId"] = questId, ["conditionId"] = conditionId,
                    ["predecessor"] = predecessor, ["value"] = progress, ["sceneId"] = sceneId,
                    ["scriptId"] = BppcCrewScript, ["triggerSlot"] = BppcCrewSlot, ["center"] = new JArray(center),
                    ["yaw"] = yaw, ["bounds"] = bounds, ["dialogId"] = dialogId, ["finishId"] = finishId,
                    ["departEvent"] = BppcCrewDeparture, ["arrivalEvent"] = BppcCrewArrival, ["arrivalAction"] = BppcCrewArrivalAction,
                },
            };
        }

        internal static (int DialogId, int FinishId) BppcCrewDialog(string registryPath, string storyDir)
        {
            var registry = DialogIds(registryPath);
            var brief = Pairs(Data(registryPath)["dialogBriefInfo"], registryPath).SingleOrDefault(row => row.Key == BppcCrewDialogue).Value;
            var source = File.ReadLines(Path.Combine(storyDir, EndfieldStoryGraphs.IndexFile))
                .Where(line => !string.IsNullOrWhiteSpace(line)).Select(JObject.Parse)
                .SingleOrDefault(row => (string?)row["asset_name"] == BppcCrewDialogue);
            if (source == null || (string?)brief?["dialogId"] != BppcCrewDialogue || (int?)brief["dialogType"] != 2 ||
                brief["npcProxyIds"] is not (null or { Type: JTokenType.Null } or JArray { Count: 0 }) ||
                (int?)registry["dialogs"]?[BppcCrewDialogue] is not int dialogueId || dialogueId != 126)
                throw new InvalidDataException("The BPPC trapped-crew dialogue no longer has its scripted, proxy-free registry entry.");
            var dialogue = ReadDialogueGraph(storyDir, source);
            var finish = RefiningDialogueFinish(dialogue, BppcCrewDialogue);
            if ((int?)dialogue["derivedData"]?["_dialogType"] != 2 || finish != 0)
                throw new InvalidDataException("The BPPC trapped-crew dialogue no longer has its scripted type and finish.");
            return (dialogueId, finish);
        }

        internal static (float[] Center, float Yaw, JObject Bounds) BppcCrewTrigger(JToken script)
        {
            var map = script["actionMap"]?["dataMap"];
            if ((ulong?)script["scriptId"] != BppcCrewScript || (int?)script["startType"] != 1 || (int?)script["endType"] != 1 ||
                map?["headerList"] is not JArray headers || map["actionList"] is not JArray actions)
                throw new InvalidDataException("The BPPC trapped-crew visit is no longer a manual level script.");
            var enter = Header("ScriptEvent_OnLeaderEnterTriggerVolume", "_triggerSlotIdFilter", BppcCrewSlot, filtered: true);
            var dialogueEnter = Header("LevelEvent_OnDialogEnter", "_filteredDialogId", BppcCrewDialogue, filtered: true);
            var arrive = Header("LevelEvent_OnTeleportFinish", "actionId", BppcCrewArrivalAction, filtered: false);
            var departure = Branch(enter, "StartLevelCustomPerformance", "SetCharacterGait", "LevelCameraLookAt", "AddCameraControlState",
                "WaitForSeconds", "StartDialogAction", "BlackScreenFadeIn", "CallServer");
            Branch(dialogueEnter, "ExitLevelCustomPerformance", "RestoreCharacterGait", "RemoveCameraControlState", "RemoveCameraControlState");
            var arrival = Branch(arrive, "BlackScreenFadeInAndOut", "CallServer");
            var dialogue = departure[5];
            var departureFade = departure[6];
            var arrivalFade = arrival[0];
            if ((float?)BppcScriptConstant(departure[4], "_seconds") != 3.2f ||
                (string?)BppcScriptConstant(dialogue, "_dialogId") != BppcCrewDialogue ||
                (bool?)BppcScriptConstant(dialogue, "_shouldWaitForFinish") != true ||
                dialogue["_existingEnemy"] is { Type: not JTokenType.Null } ||
                (bool?)BppcScriptConstant(departureFade, "_black") != true || (bool?)BppcScriptConstant(departureFade, "_blockInput") != true ||
                (float?)BppcScriptConstant(departureFade, "_duration") != 0f ||
                (bool?)BppcScriptConstant(arrivalFade, "_isBlack") != true || (bool?)BppcScriptConstant(arrivalFade, "_isBlock") != true ||
                (float?)BppcScriptConstant(arrivalFade, "_fadeInTime") != 0f || (float?)BppcScriptConstant(arrivalFade, "_fadeWaitTime") != 0f ||
                (float?)BppcScriptConstant(arrivalFade, "_fadeOutTime") != 0.5f ||
                !Callback(departure[7], BppcCrewDeparture) || !Callback(arrival[1], BppcCrewArrival))
                throw new InvalidDataException("The BPPC trapped-crew visit no longer waits for its dialogue, fades and callbacks.");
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
        }
    }
}

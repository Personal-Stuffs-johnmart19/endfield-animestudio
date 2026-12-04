#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private const ulong ValleyBppcArrivalScript = 2100130032;
        private const ulong ValleyBppcFollowUpScript = 2100130056;
        private const int ValleyBppcTriggerSlot = 80001;
        private const string ValleyBppcDialogue = "dlg_e1m3_4d5";
        private const string ValleyBppcChoice = "option_dlg_e1m3_4d5_1_001";
        private const string ValleyBppcDeparture = "#1a5b5735";
        private const string ValleyBppcArrivalAction = "c1ef5ac9";
        private const string ValleyBppcArrivalEvent = "#7efcd79f";

        internal static JObject ValleyBppcArrival(string jsonDir, string storyDir)
        {
            const string missionId = "e1m3";
            const string levelId = "map01_lv001";
            const int sceneId = 21;
            const string predecessor = "e1m3_q#55";
            const string approachQuest = "e1m3_q#68";
            const string approachCondition = "536e59d2";
            const string arrivalQuest = "e1m3_q#70";
            const string checkpointQuest = "e1m3_q#59";
            var missionFile = Path.Combine(jsonDir, "MissionRuntimeAsset", missionId + ".json");
            if (!File.Exists(missionFile))
                return new JObject { ["arrival"] = JValue.CreateNull() };

            var mission = Data(missionFile);
            var path = (mission["mainPathQuests"] as JArray)?.Values<string>().ToArray() ?? Array.Empty<string>();
            var gateIndex = Array.IndexOf(path, predecessor);
            if ((string?)mission["missionId"] != missionId || (string?)mission["levelId"] != levelId ||
                (int?)mission["scope"] != 0 || gateIndex < 0 ||
                !path.Skip(gateIndex + 1).Take(3).SequenceEqual(new[] { approachQuest, arrivalQuest, checkpointQuest }))
                throw new InvalidDataException("The BPPC arrival main quest sequence changed.");
            var quests = Pairs(mission["questDic"], missionFile).ToLookup(row => row.Key, StringComparer.Ordinal);
            CheckQuest(approachQuest, predecessor, approachCondition);
            CheckQuest(arrivalQuest, approachQuest);
            CheckQuest(checkpointQuest, arrivalQuest, "e7a10dbb");

            var level = Data(Path.Combine(jsonDir, "LevelConfig", levelId + ".json"));
            var layer = Data(Path.Combine(jsonDir, "LevelData", levelId, levelId + "_lv_data_sub_e1m3.json"));
            if ((string?)level["m_id"] != levelId || (int?)level["m_idNum"] != sceneId || (int?)level["m_scope"] != 1 ||
                (bool?)level["m_isDimensionLevel"] != false || (string?)layer["sceneId"] != levelId || (int?)layer["levelIdNum"] != sceneId)
                throw new InvalidDataException("The BPPC arrival is no longer in the MAIN Valley mission layer.");
            var arrivalBrief = Brief(ValleyBppcArrivalScript);
            var followUp = Brief(ValleyBppcFollowUpScript);
            var position = BppcLayerVector(arrivalBrief, "TeleportPos");
            var rotation = BppcLayerVector(arrivalBrief, "TeleportRot");
            if (!position.SequenceEqual(BppcLayerVector(followUp, "TeleportPos")) ||
                !BppcLayerVector(arrivalBrief, "MoveToPos").SequenceEqual(BppcLayerVector(followUp, "MoveToPos")))
                throw new InvalidDataException("The two BPPC mission scripts no longer agree on the travel and follow-up poses.");
            var graph = Data(Path.Combine(jsonDir, "LevelScriptData", levelId, FormattableString.Invariant($"{ValleyBppcArrivalScript}.json")));
            var (center, radius) = BppcArrivalTrigger(graph);

            var registryPath = Path.Combine(jsonDir, "GameplayConfig", "DialogIdTable.json");
            var registry = DialogIds(registryPath);
            var dialogueBrief = Pairs(Data(registryPath)["dialogBriefInfo"], registryPath).SingleOrDefault(row => row.Key == ValleyBppcDialogue).Value;
            var source = File.ReadLines(Path.Combine(storyDir, EndfieldStoryGraphs.IndexFile))
                .Where(line => !string.IsNullOrWhiteSpace(line)).Select(JObject.Parse)
                .SingleOrDefault(row => (string?)row["asset_name"] == ValleyBppcDialogue);
            if (source == null || (string?)dialogueBrief?["dialogId"] != ValleyBppcDialogue || (int?)dialogueBrief["dialogType"] != 2 ||
                (int?)registry["dialogs"]?[ValleyBppcDialogue] is not int dialogueId || dialogueId <= 0 ||
                (int?)registry["options"]?[ValleyBppcChoice] is not int optionId || optionId <= 0)
                throw new InvalidDataException("The BPPC arrival dialogue or option is missing from its registry.");
            var dialogue = ReadDialogueGraph(storyDir, source);
            var finish = RefiningDialogueFinish(dialogue, ValleyBppcDialogue, requiredOption: ValleyBppcChoice);
            if ((int?)dialogue["derivedData"]?["_dialogType"] != 2 || finish != 0)
                throw new InvalidDataException("The BPPC arrival dialogue no longer has its scripted type and finish.");

            return new JObject
            {
                ["arrival"] = new JObject
                {
                    ["missionId"] = missionId, ["sceneId"] = sceneId, ["predecessor"] = predecessor,
                    ["approachQuestId"] = approachQuest, ["approachConditionId"] = approachCondition, ["arrivalQuestId"] = arrivalQuest,
                    ["scriptId"] = ValleyBppcArrivalScript, ["triggerSlot"] = ValleyBppcTriggerSlot,
                    ["triggerCenter"] = new JArray(center), ["triggerRadius"] = radius,
                    ["dialogId"] = dialogueId, ["finishId"] = finish, ["optionIds"] = new JArray(optionId),
                    ["departureEvent"] = ValleyBppcDeparture, ["arrivalAction"] = ValleyBppcArrivalAction, ["arrivalEvent"] = ValleyBppcArrivalEvent,
                    ["position"] = new JArray(position), ["rotation"] = new JArray(rotation),
                },
            };

            void CheckQuest(string id, string previous, string? conditionId = null)
            {
                var quest = quests[id].SingleOrDefault().Value;
                var count = conditionId == null ? 0 : 1;
                if ((string?)quest?["questId"] != id || (bool?)quest["overrideLevelId"] != false ||
                    (string?)quest["rewardId"] != "" || (int?)quest["objectiveConditionNum"] != count ||
                    quest["prevQuestIdList"] is not JArray { Count: 1 } prev || (string?)prev[0] != previous ||
                    quest["objectiveList"] is not JArray objectives || objectives.Count != count)
                    throw new InvalidDataException($"The BPPC arrival quest {id} no longer matches its predecessor and objectives.");
                if (count == 0)
                    return;
                var condition = objectives[0]["condition"];
                if ((string?)condition?["$type"] != ServerPlaceholder || (string?)condition["uniqueId"] != conditionId ||
                    (int?)condition["scopeMask"] != 1 || (bool?)condition["useCurrentScope"] != false ||
                    (bool?)condition["useGraphScope"] != true || (int?)condition["_comparer"]?["constValue"] != 3 ||
                    (int?)condition["_progressToCompare"]?["constValue"] != 1)
                    throw new InvalidDataException($"The BPPC arrival quest {id} no longer waits for its MAIN server objective.");
            }

            JToken Brief(ulong id)
            {
                var brief = (layer["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(pair =>
                    pair is JArray { Count: 2 } && (ulong?)pair[0] == id)?[1];
                if ((ulong?)brief?["scriptId"] != id || (int?)brief["levelScriptType"] != 1)
                    throw new InvalidDataException($"BPPC script {id} is missing from the Valley mission layer.");
                return brief;
            }
        }

        private static float[] BppcLayerVector(JToken brief, string key)
        {
            var property = (brief["properties"] as JArray)?.SingleOrDefault(row => (string?)row["key"] == key)?["value"];
            if ((int?)property?["type"] != 11 || property["valueArray"] is not JArray { Count: 3 } values)
                throw new InvalidDataException($"The BPPC level script is missing Vector3 {key}.");
            var floats = values.Select(value => BitConverter.Int32BitsToSingle((int)value["valueBit64"]!)).ToArray();
            if (!floats.All(float.IsFinite))
                throw new InvalidDataException($"The BPPC level script has invalid Vector3 {key}.");
            return floats;
        }

        internal static (float[] Center, float Radius) BppcArrivalTrigger(JToken script)
        {
            var map = script["actionMap"]?["dataMap"];
            if ((ulong?)script["scriptId"] != ValleyBppcArrivalScript || (int?)script["startType"] != 1 ||
                map?["headerList"] is not JArray headers || map["actionList"] is not JArray actions)
                throw new InvalidDataException("The BPPC arrival is not its expected manual level script.");
            var enter = headers.SingleOrDefault(node => Is(node, "ScriptEvent_OnLeaderEnterTriggerVolume", false) &&
                (int?)Constant(node, "_triggerSlotIdFilter") == ValleyBppcTriggerSlot);
            var arrive = headers.SingleOrDefault(node => Is(node, "LevelEvent_OnTeleportFinish", false) &&
                (string?)Constant(node, "actionId") == ValleyBppcArrivalAction);
            var onEnter = Branch(enter, "BlackScreenFadeIn", "BlackScreenFadeOut", "PlayDialogAndHideSceneObjectAction", "BlackScreenFadeIn", "CallServer");
            var onArrival = Branch(arrive, "BlackScreenFadeIn", "WaitForSeconds", "BlackScreenFadeOut", "CallServer");
            var dialogue = onEnter[2];
            if ((bool?)enter?["_filterMode"] != true || (bool?)arrive?["_filterMode"] != false ||
                (bool?)Constant(enter, "_validate") != true || (bool?)Constant(arrive, "_validate") != true ||
                (string?)Constant(dialogue, "_dialogId") != ValleyBppcDialogue ||
                Constant(dialogue, "_hideInteractive") is not JArray { Count: 1 } hidden ||
                (ulong?)hidden[0]["logicId"] != 2100021157 || (bool?)hidden[0]["useSlotId"] != false ||
                Constant(dialogue, "_hideSceneObject") is not JArray { Count: 0 } ||
                !Fade(onEnter[0], 0.5f) || !Fade(onEnter[1], 0f) || !Fade(onEnter[3], 0f) ||
                !Fade(onArrival[0], 0f) || (float?)Constant(onArrival[1], "_seconds") != 0.2f || !Fade(onArrival[2], 0.5f) ||
                !Callback(onEnter[4], ValleyBppcDeparture) || !Callback(onArrival[3], ValleyBppcArrivalEvent))
                throw new InvalidDataException("The BPPC entry and arrival no longer reach their expected dialogue, fades and callbacks.");
            var volume = (script["triggerVolumes"] as JArray)?.SingleOrDefault(pair =>
                pair is JArray { Count: 2 } && (int?)pair[0] == ValleyBppcTriggerSlot)?[1];
            if ((string?)volume?["$type"] != "Beyond_Gameplay_LevelScriptTriggerVolumeDataForLeader" ||
                (int?)volume["slotId"] != ValleyBppcTriggerSlot || (int?)volume["triggerCountLimit"] != 1 ||
                (bool?)volume["waitSrvRes"] != false || (bool?)volume["triggerOnPole"] != false ||
                volume["shapeList"] is not JArray { Count: 1 } shapes ||
                (int?)shapes[0]["shapeType"] != 2 || (float?)shapes[0]["radius"] != 5f)
                throw new InvalidDataException("The BPPC arrival no longer uses a one-shot leader sphere.");
            var shape = shapes[0];
            var axes = new[] { "x", "y", "z" };
            var center = axes.Select(axis => (float?)shape["position"]?[axis] ?? float.NaN).ToArray();
            if (!center.All(float.IsFinite) || axes.Any(axis => (float?)shape["rotation"]?[axis] != 0f))
                throw new InvalidDataException("The BPPC arrival trigger has an invalid pose.");
            return (center, (float)shape["radius"]!);

            JToken[] Branch(JToken? header, params string[] types)
            {
                var branch = new JToken[types.Length];
                var node = header;
                for (var index = 0; index < types.Length; index++)
                {
                    var next = (int?)node?["_nextID"];
                    node = actions.SingleOrDefault(action => (int?)action["_ID"] == next);
                    if (!Is(node, types[index], true) || node?["_idList"] is JArray { Count: > 0 })
                        throw new InvalidDataException($"The BPPC arrival script no longer reaches {types[index]} in order.");
                    branch[index] = node!;
                }
                if ((int?)node?["_nextID"] != -1)
                    throw new InvalidDataException("The BPPC arrival callback is no longer terminal.");
                return branch;
            }

            static bool Is(JToken? node, string type, bool current) =>
                (string?)node?["$type"] == "Beyond_Gameplay_Actions_" + type && (int?)node["scopeMask"] == 1 &&
                (bool?)node["useCurrentScope"] == current && (bool?)node["useGraphScope"] == true;
            static JToken? Constant(JToken? node, string field) =>
                (int?)node?[field]?["paramSource"] == 0 ? node[field]?["constValue"] : null;
            static bool Fade(JToken node, float seconds) => (bool?)Constant(node, "_black") == true &&
                (bool?)Constant(node, "_blockInput") == true && (float?)Constant(node, "_duration") == seconds;
            static bool Callback(JToken node, string name) => (string?)node["_uid"] == name[1..] &&
                (string?)Constant(node, "_eventName") == name && (bool?)node["_useCustomEvent"] == false &&
                (bool?)node["_withEventArgs"] == false && (bool?)node["_waitForCallback"] == true;
        }
    }
}

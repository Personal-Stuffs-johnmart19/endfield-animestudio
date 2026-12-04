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
        private const string CommFinaleQuest = "e1m3_q#46";
        private const string CommDebriefDialogue = "dlg_e1m3_15";
        private const string CommFarewellDialogue = "dlg_e1m3_16";
        private const string CommDebriefValidation = "TpForLs_2100130002_c7b02631";

        internal static JObject ValleyCommFinale(string jsonDir, string storyDir, string guideDir, Action<string>? reportOmission = null)
        {
            const string missionId = "e1m3";
            const string levelId = "map01_lv001";
            const string conditionId = "cc968178";
            const ulong scriptId = 2100130002;
            var result = new JObject { ["route"] = JValue.CreateNull() };
            var missionPath = Path.Combine(jsonDir, "MissionRuntimeAsset", missionId + ".json");
            if (!File.Exists(missionPath)) return result;

            var mission = Data(missionPath);
            var quests = Pairs(mission["questDic"], missionPath).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var path = (mission["mainPathQuests"] as JArray)?.Values<string>().ToArray() ?? Array.Empty<string>();
            if (!quests.TryGetValue(CommFinaleQuest, out var quest) && !path.Contains(CommFinaleQuest)) return result;

            var condition = Only(quest?["objectiveList"])?["condition"];
            if ((string?)mission["missionId"] != missionId || (string?)mission["levelId"] != levelId || (int?)mission["scope"] != 0 ||
                !path.TakeLast(2).SequenceEqual(new[] { CommFixedQuest, CommFinaleQuest }) || !quests.ContainsKey(CommFixedQuest) ||
                (string?)quest?["questId"] != CommFinaleQuest || (bool?)quest["overrideLevelId"] != false || (string?)quest["rewardId"] != "" ||
                (int?)quest["objectiveConditionNum"] != 1 || (string?)Only(quest["prevQuestIdList"]) != CommFixedQuest ||
                !MainCondition(condition, conditionId, "Beyond.Gameplay.CheckTalkOptionFinish, Gameplay.Beyond") ||
                (string?)condition?["_dialogId"]?["constValue"] != CommFarewellDialogue || (int?)condition["_finishId"]?["constValue"] != -1)
                throw new InvalidDataException("The Valley finale no longer requires the farewell dialogue after the comm station repair.");
            var (production, equipment) = CommFinaleGuides(guideDir);
            if (production == null || equipment == null)
            {
                reportOmission?.Invoke($"ValleyCommFinale: q46 route omitted because its converted equipment guides are absent from {guideDir}. Use --guide-assets.");
                return result;
            }

            var scene = Data(Path.Combine(jsonDir, "LevelConfig", levelId + ".json"));
            if ((string?)scene["m_id"] != levelId || (int?)scene["m_scope"] != 1 || (int?)scene["m_idNum"] != 21 || (bool?)scene["m_isDimensionLevel"] != false)
                throw new InvalidDataException("The communications finale no longer belongs to Valley MAIN scene 21.");
            var sceneId = (int)scene["m_idNum"]!;
            var script = LoadValleyStoryScript(jsonDir, levelId, sceneId, scriptId, out var brief);
            var active = Only(script["activeShapeList"]);
            if ((int?)brief["maxStage"] != 1 || (long?)brief["dataPath"]?["hash"] != 2525022821862485520L ||
                (int?)active?["type"] != 2 || (float?)active["radius"] is not float activationRadius ||
                !float.IsFinite(activationRadius) || activationRadius <= 0f || !CommFinaleTasks(script))
                throw new InvalidDataException("The communications finale's mounted script brief or authored local task predicates changed.");
            var activationCenter = CommVector(active["offset"]);
            var (travel, debriefEvent, finishEvent, farewellEvent) = CommFinaleActions(script, scriptId);
            var validation = Data(Path.Combine(jsonDir, "GameplayConfig", "LevelScriptTeleportValidationDataTable.json"))
                ["teleportValidationDatas"]?[CommDebriefValidation];
            var (position, yaw) = CommFinaleLanding(travel, brief, validation, levelId);

            var registryPath = Path.Combine(jsonDir, "GameplayConfig", "DialogIdTable.json");
            var briefs = Pairs(Data(registryPath)["dialogBriefInfo"], registryPath).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var registry = DialogIds(registryPath);
            var sources = File.ReadLines(Path.Combine(storyDir, EndfieldStoryGraphs.IndexFile))
                .Where(line => line.Contains(CommDebriefDialogue, StringComparison.Ordinal) || line.Contains(CommFarewellDialogue, StringComparison.Ordinal))
                .Select(JObject.Parse).ToLookup(row => (string?)row["asset_name"], StringComparer.Ordinal);
            result["route"] = new JObject
            {
                ["missionId"] = missionId, ["sceneId"] = sceneId, ["questId"] = CommFinaleQuest, ["conditionId"] = (string)condition!["uniqueId"]!,
                ["predecessor"] = CommFixedQuest, ["scriptId"] = scriptId,
                ["activationCenter"] = new JArray(activationCenter), ["activationRadius"] = activationRadius,
                ["commFixedPropertyId"] = Flag(CommFixedProperty, 1), ["testVarPropertyId"] = Flag("test_var", 14),
                ["debriefPropertyId"] = Flag("dlg15", 47), ["farewellPropertyId"] = Flag("dlg16", 48),
                ["debrief"] = new JObject
                {
                    ["entryEvent"] = debriefEvent, ["dialogue"] = Dialogue(CommDebriefDialogue, 130, farewell: false),
                    ["validationId"] = CommDebriefValidation, ["landingPosition"] = new JArray(position), ["landingYaw"] = yaw,
                    ["uiType"] = (int)validation!["uiTypeOut"]!, ["finishEvent"] = finishEvent,
                },
                ["farewell"] = new JObject { ["entryEvent"] = farewellEvent, ["dialogue"] = Dialogue(CommFarewellDialogue, 894, farewell: true) },
                ["productionGuide"] = production, ["equipmentGuide"] = equipment,
            };
            return result;

            int Flag(string key, int expected)
            {
                var property = (brief["propertyIdToKeyMap"] as JArray)?.SingleOrDefault(row => (string?)row[1] == key);
                if ((int?)property?[0] != expected || !BitProperty(brief["properties"], key, 1, 0))
                    throw new InvalidDataException($"The communications finale is missing its initially false script flag {key}.");
                return (int)property[0]!;
            }

            JObject Dialogue(string name, int expectedId, bool farewell)
            {
                var source = sources[name].SingleOrDefault();
                if (!briefs.TryGetValue(name, out var info) || (string?)info["dialogId"] != name || (int?)info["dialogType"] != 2 ||
                    info["npcProxyIds"] is not (null or { Type: JTokenType.Null } or JArray { Count: 0 }) ||
                    (int?)registry["dialogs"]?[name] != expectedId || source == null)
                    throw new InvalidDataException($"The communications finale dialogue {name} no longer has its scripted, proxy-free registry binding.");
                var options = CommFinaleOptions(ReadDialogueGraph(storyDir, source), registry["options"]!, farewell);
                return new JObject { ["dialogId"] = (int)registry["dialogs"]![name]!, ["finishId"] = 0, ["options"] = new JArray(options) };
            }
        }

        internal static (JToken Travel, string Debrief, string Finish, string Farewell) CommFinaleActions(JToken script, ulong scriptId)
        {
            const string debrief = "#569efbd3";
            const string finish = "#21f450c5";
            const string farewell = "#b5d4e17e";
            var map = script["actionMap"]?["dataMap"];
            var headers = (map?["headerList"] as JArray)?.ToDictionary(row => (int)row["_ID"]!);
            var actions = (map?["actionList"] as JArray)?.ToDictionary(row => (int)row["_ID"]!);
            var travel = Node(27);
            var last = Node(17);
            if ((ulong?)script["scriptId"] != scriptId || (int?)script["startType"] != 1 ||
                !Header(21, 22, debrief) || !Header(16, 17, farewell) ||
                !Step(22, "StartLevelCustomPerformance", 26) || !Step(26, "BlackScreenFadeOut", 27) ||
                !Step(27, "StartDialogAndTeleportAction", 23) || (string?)travel?["_uid"] != "c7b02631" ||
                (int?)travel["levelIdStr"]?["paramSource"] != 1000 || (string?)BppcScriptConstant(travel, "teleportId") != CommDebriefValidation ||
                (string?)BppcScriptConstant(travel, "_dialogId") != CommDebriefDialogue || (int?)BppcScriptConstant(travel, "teleportUIType") != 2 ||
                (int?)travel["position"]?["paramSource"] != 200 || (string?)travel["position"]?["path"] != "ResPose_130002_4" ||
                !Step(23, "ExitLevelCustomPerformance", 24) || (string?)Node(23)?["_handle"]?["path"] != "$22@_handle" ||
                !Step(24, "CallServer", -1) || (string?)BppcScriptConstant(Node(24), "_eventName") != finish || (string?)Node(24)?["_uid"] != "21f450c5" ||
                (bool?)Node(24)?["_waitForCallback"] != true || (bool?)Node(24)?["_withEventArgs"] != false || (bool?)Node(24)?["_useCustomEvent"] != false ||
                !Step(17, "StartDialogAction", -1) || (string?)BppcScriptConstant(last, "_dialogId") != CommFarewellDialogue ||
                (bool?)BppcScriptConstant(last, "_shouldWaitForFinish") != true)
                throw new InvalidDataException("The communications finale no longer has its authored debrief travel, waiting callback and separate farewell dialogue.");

            return (travel, debrief, finish, farewell);

            JToken? Node(int id) => actions?.GetValueOrDefault(id);
            bool Header(int id, int next, string key)
            {
                var node = headers?.GetValueOrDefault(id);
                return Scoped(node, "ScriptEvent_OnCustomEvent", false) && (int?)node?["_nextID"] == next &&
                    (int?)node["_triggerActiveDuring"] == 0 && (int?)node["_triggerTarget"] == 0 && (bool?)node["_filterMode"] == false &&
                    (bool?)BppcScriptConstant(node, "_validate") == true && (string?)BppcScriptConstant(node, "_eventKey") == key;
            }
            bool Step(int id, string type, int next) => Scoped(Node(id), type, true) && (int?)Node(id)?["_nextID"] == next;
            static bool Scoped(JToken? node, string type, bool current) => (string?)node?["$type"] == "Beyond_Gameplay_Actions_" + type &&
                (int?)node["scopeMask"] == 1 && (bool?)node["useCurrentScope"] == current && (bool?)node["useGraphScope"] == true;
        }

        internal static (float[] Position, float Yaw) CommFinaleLanding(JToken travel, JToken brief, JToken? validation, string levelId)
        {
            if ((string?)validation?["id"] != CommDebriefValidation || (ulong?)validation["subDataParentId"] != 2100130000 ||
                (string?)validation["sceneId"] != levelId || (int?)validation["teleportReason"] != 1002 ||
                (int?)validation["uiTypeOut"] != 2 || (float?)validation["deviation"] != 0f)
                throw new InvalidDataException("The communications debrief is missing its authored reason-1002 teleport validation.");
            var position = CommVector(validation["position"]);
            var rotation = CommVector(validation["rotationEuler"]);
            if (rotation[0] != 0f || rotation[2] != 0f || !CommVectorMatches(position, BppcLayerVector(brief, "ResPose_130002_4")) ||
                !CommVectorMatches(rotation, CommVector(BppcScriptConstant(travel, "rotationEuler"))))
                throw new InvalidDataException("The debrief's authored script transform does not match its teleport validation.");
            return (position, rotation[1]);
        }

        private static bool CommFinaleTasks(JToken script)
        {
            var tasks = Pairs(script["taskMap"], "communications finale").ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            var bypass = Conditions("eab18ee2", "04992256", "{0} and {1}");
            var debrief = Conditions("8fdd1912", "5ca24052", "{0} and not {1}");
            var farewell = Conditions("231ea615", "8c7f5e11", "{0} and {1}");
            var unseen = Leaf(farewell, "8ba1c002", "CompareInteractivePropertyBool");
            return Property(bypass, "e386f397", "test_var", true) && Property(bypass, "377bb996", "dlg15", false) &&
                Guide(debrief, "224be151") && Property(debrief, "96be8b2e", "dlg15", true) && Guide(farewell, "90ba97f9") &&
                (int?)BppcScriptConstant(unseen, "_operator") == 0 && (bool?)BppcScriptConstant(unseen, "_valueB") == false &&
                (int?)unseen?["_valueA"]?["paramSource"] == 19 && (string?)unseen["_valueA"]?["path"] == "dlg16";

            Dictionary<string, JToken>? Conditions(string taskId, string root, string expression)
            {
                var task = tasks.GetValueOrDefault(taskId);
                if ((bool?)task?["needManualCheck"] != false || (int?)task["taskType"] != 0 || task["conditionDict"] is not JArray { Count: 3 })
                    return null;
                var rows = Pairs(task["conditionDict"], taskId).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
                var head = rows.GetValueOrDefault(root);
                return (bool?)head?["isMainObjective"] == true && MainCondition(head["condition"], root, "Beyond_Gameplay_CombineCondition") &&
                    (string?)head["condition"]?["conditionEvalString"] == expression ? rows : null;
            }
            static JToken? Leaf(Dictionary<string, JToken>? rows, string id, string type)
            {
                var row = rows?.GetValueOrDefault(id);
                return (bool?)row?["isMainObjective"] == false && MainCondition(row["condition"], id, "Beyond_Gameplay_" + type)
                    ? row["condition"] : null;
            }
            static bool Guide(Dictionary<string, JToken>? rows, string id)
            {
                var condition = Leaf(rows, id, "CheckGuideGroupComplete");
                return (string?)BppcScriptConstant(condition, "_guideGroupId") == CommEquipmentGuide && (int?)BppcScriptConstant(condition, "_completeType") == 0;
            }
            static bool Property(Dictionary<string, JToken>? rows, string id, string flag, bool value)
            {
                var condition = Leaf(rows, id, "CheckLevelScriptPropertyBool");
                return (string?)BppcScriptConstant(condition, "_key") == flag && (bool?)BppcScriptConstant(condition, "_value") == value &&
                    (int?)BppcScriptConstant(condition, "_comparer") == 0 && (int?)condition?["_mapId"]?["paramSource"] == 1000 &&
                    (int?)condition["_scriptId"]?["paramSource"] == 1002;
            }
        }

        internal static int[] CommFinaleOptions(JObject graph, JToken numbers, bool farewell)
        {
            const string prefix = "Beyond.Gameplay.Dialog";
            var selection = farewell ? "11" : "7";
            var finish = farewell ? "15" : "14";
            (string?, string?)[] path = farewell
                ? [("0", "1"), ("1", "2"), ("2", "3"), ("3", "4"), ("4", "5"), ("5", "6"), ("6", "7"), ("7", "8"),
                    ("8", "10"), ("10", "11"), ("11", "12"), ("11", "16"), ("12", "13"), ("13", "14"), ("14", "15"), ("16", "13")]
                : [("0", "1"), ("1", "2"), ("2", "3"), ("3", "4"), ("4", "6"), ("6", "7"), ("7", "8"), ("7", "8"),
                    ("8", "9"), ("9", "10"), ("10", "11"), ("11", "12"), ("12", "13"), ("13", "14")];
            if ((int?)graph["derivedData"]?["_dialogType"] != 2 || graph["nodes"] is not JArray nodes || graph["connections"] is not JArray edges ||
                nodes.Select((node, index) => (string?)node["$id"] == index.ToString(CultureInfo.InvariantCulture)).Any(matches => !matches))
                throw new InvalidDataException("The communications finale dialogue lost its authored scripted graph.");
            var controls = new Dictionary<string, JToken>(StringComparer.Ordinal);
            foreach (var node in nodes)
            {
                var type = (string?)node["$type"];
                if (type is prefix + "TreeExActorNode" or prefix + "TreeExCameraNode" or prefix + "TreeExSummaryNode") continue;
                var id = (string)node["$id"]!;
                var validType = id == selection ? type == prefix + "TreeOptionNode" : id == finish ? type == prefix + "TreeFinishNode" :
                    type is prefix + "TreeTrunkNode" or prefix + "TransitionNode";
                if (!validType)
                    throw new InvalidDataException("The communications finale dialogue has an unexpected control node.");
                controls.Add(id, node);
            }
            var links = edges.Select(edge => ((string?)edge["_sourceNode"]?["$ref"], (string?)edge["_targetNode"]?["$ref"]));
            var required = path.Select(pair => pair.Item1!).Concat(path.Select(pair => pair.Item2!)).ToHashSet(StringComparer.Ordinal);
            if (controls.Count != required.Count || !required.All(controls.ContainsKey) ||
                !links.Where(pair => pair.Item2 != null && controls.ContainsKey(pair.Item2)).SequenceEqual(path) ||
                !RefiningFinish(controls[finish], 0))
                throw new InvalidDataException("The communications finale dialogue no longer has its two converging answer paths.");
            var first = farewell ? ("option_dlg_e1m3_16_1_001", 973, 1151) : ("option_dlg_e1m3_15_1_001", 44, 161);
            var second = farewell ? ("option_dlg_e1m3_16_1_002", 974, 1152) : ("option_dlg_e1m3_15_1_002", 969, 70);
            if (!AuthoredDialogueOptions(controls[selection], numbers, first, second))
                throw new InvalidDataException("The communications finale dialogue options no longer match their authored branch IDs.");
            return [(int)numbers[first.Item1]!, (int)numbers[second.Item1]!];
        }
    }
}

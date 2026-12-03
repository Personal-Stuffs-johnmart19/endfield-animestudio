#nullable enable
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject ValleyRelayTutorial(string json, string tables, string guides)
        {
            const string missionId = "e1m2";
            const string levelId = "map01_lv001";
            const string groupId = "guide_group_hub_power_hint_1";
            const string guideQuest = "e1m2_q#28";
            const string linkQuest = "e1m2_q#19";
            const string coreArea = "CoreSitePosition";
            const ulong scriptId = 2100060006;
            var missionPath = Path.Combine(json, "MissionRuntimeAsset", missionId + ".json");
            if (!File.Exists(missionPath))
                return new JObject { ["tutorial"] = JValue.CreateNull() };

            var mission = Data(missionPath);
            var level = Data(Path.Combine(json, "LevelConfig", levelId + ".json"));
            var sceneId = (int)level["m_idNum"]!;
            Require((string?)mission["missionId"] == missionId && (string?)mission["levelId"] == levelId &&
                (string?)level["m_id"] == levelId && sceneId == (int)(scriptId / 100_000_000), "mission scene");
            var quests = Pairs(mission["questDic"], missionPath).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            var start = Checkpoint(quests[guideQuest], "e1m2_q#7", "FirstPolePosition", 1);
            var link = Checkpoint(quests[linkQuest], guideQuest, coreArea, 2);

            var script = Data(Path.Combine(json, "LevelScriptData", levelId, scriptId.ToString(CultureInfo.InvariantCulture) + ".json"));
            Require((ulong?)script["scriptId"] == scriptId, "script identity");
            var actions = script["actionMap"]!["dataMap"]!;
            var list = ((JArray)actions["actionList"]!).GroupBy(action => (int)action["_ID"]!).ToDictionary(group => group.Key, group =>
            {
                var action = group.First();
                Require(group.All(row => JToken.DeepEquals(action, row)), $"conflicting definitions of action {group.Key}");
                return action;
            });
            var headers = (JArray)actions["headerList"]!;
            // The zero-stage enter branch calls the server. The stage-one branch starts the PAC highlighting sequence.
            var entry = headers.Where(h => IsAction(h, "ScriptEvent_OnLeaderEnterTriggerVolume"))
                .Select(h => (Header: h, Switch: list[(int)h["_nextID"]!]))
                .Single(h => IsAction(h.Switch, "SwitchInt") &&
                    ((JArray)h.Switch["_caseValueList"]!).Values<int>().SequenceEqual(new[] { 0 }));
            var entryCallback = list[(int)((JArray)entry.Switch["_caseIDList"]!).Single()];
            var slot = (ulong)Value(entry.Header, "_triggerSlotIdFilter")!;
            var volume = ((JArray)script["triggerVolumes"]!).Cast<JArray>().Single(row => (ulong)row[0] == slot)[1];
            var sphere = ((JArray)volume["shapeList"]!).Single();
            Require((ulong?)volume["slotId"] == slot && (int?)sphere["shapeType"] == 2 &&
                (bool?)volume["triggerOnPole"] == false && (bool?)volume["waitSrvRes"] == false, "entry sphere");

            var stage = headers.Single(h => IsAction(h, "ScriptEvent_OnScriptStageChanged") && (int?)Value(h, "_newStageFilter") == 1);
            var split = list[(int)stage["_nextID"]!];
            var branches = ((JArray)split["_idList"]!).Values<int>().Select(id => list[id]).ToArray();
            var highlight = branches.Single(a => IsAction(a, "FacHighlightBuilding"));
            var visual = branches.Single(a => IsAction(a, "StartLevelCustomPerformance"));
            for (int depth = 0; !IsAction(visual, "Split") && depth < list.Count; depth++)
                visual = list[(int)visual["_nextID"]!];
            var linkCallback = list[(int)((JArray)visual["_idList"]!).Single()];
            Require((string?)Value(highlight, "_instKey") == "map01_lv001_sp_hub_1", "highlighted PAC");

            var tasks = Pairs(script["taskMap"], "Valley relay task map").ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            var guideTask = Task(tasks["c9724f0e"], "Beyond_Gameplay_CheckGuideGroupComplete");
            Require((string?)Value(guideTask, "_guideGroupId") == groupId && (int?)Value(guideTask, "_completeType") == 0, "manual guide task");
            var linkTask = Task(tasks["64b4dda7"], "Beyond_Gameplay_Conditions_CheckIsInFacLinkingMode");
            Require((bool?)Value(linkTask, "_isInFacLinkingMode") == true && (int?)Value(linkTask, "_targetFacLinkingModeType") == 1, "PowerPole linking task");
            ValidatePowerGuide(guides, groupId, missionId);

            var areas = Data(Path.Combine(json, "GameplayConfig", "MissionAreaTable.json"))["m_areas"]!;
            var interaction = areas[sceneId.ToString(CultureInfo.InvariantCulture)]![coreArea]!;
            var core = interaction["shape"]!;
            Require((ulong?)interaction["subDataParentId"] == 2100060000 && (int?)core["type"] == 2 &&
                (bool?)interaction["activeOnTravelLine"] == false, "PAC interaction sphere");

            const string relay = "power_pole_2";
            const string placeQuest = "e1m2_q#21";
            const string wireQuest = "e1m2_q#14";
            const string resonanceQuest = "e1m2_q#22";
            const string relayArea = "FirstPolePosition";
            const string quickbarGroup = "guide_group_ppole_qkbar";
            const string placeGroup = "guide_group_ppole_place";
            const string placeTaskId = "60c9c839";
            var placeCondition = Checkpoint(quests[placeQuest], linkQuest, relayArea, 3);
            var wireCondition = Checkpoint(quests[wireQuest], placeQuest, null, 1);
            var resonanceCondition = Checkpoint(quests[resonanceQuest], wireQuest, null, 1);
            const string transmissionPredecessor = "e1m2_q#8";
            const string transmissionQuest = "e1m2_q#11";
            var transmissionCondition = Checkpoint(quests[transmissionQuest], transmissionPredecessor, null, 1);
            var bridge = quests[transmissionPredecessor];
            var transmission = quests[transmissionQuest]["objectiveList"]![0]!;
            var transmissionTracking = ((JArray)transmission["trackingInfoList"]!).Single();
            Require((int?)bridge["objectiveConditionNum"] == 0 && (string?)bridge["rewardId"] == "" &&
                bridge["objectiveList"] is JArray { Count: 0 } &&
                ((JArray)bridge["prevQuestIdList"]!).Values<string>().SequenceEqual(new[] { resonanceQuest }) &&
                (int?)Value(transmission["condition"]!, "_comparer") == 0 &&
                (string?)transmissionTracking["sceneId"] == levelId && transmissionTracking["trackingPos"] is JObject &&
                (string?)transmission["description"]?["key"] == (string?)quests[resonanceQuest]["objectiveList"]![0]!["description"]?["key"],
                "Resonance Tower transmission sequence");
            var wireTracking = ((JArray)quests[wireQuest]["objectiveList"]![0]!["trackingInfoList"]!).Single();
            Require((string?)wireTracking["sceneId"] == levelId && wireTracking["trackingPos"] is JObject, "first wire tracking point");
            var placeTask = Task(tasks[placeTaskId], "Beyond_Gameplay_CheckGuideGroupComplete");
            Require((string?)Value(placeTask, "_guideGroupId") == placeGroup && (int?)Value(placeTask, "_completeType") == 0, "relay placement task");
            var wiring = headers.Single(h => IsAction(h, "ScriptEvent_OnScriptStageChanged") && (int?)Value(h, "_newStageFilter") == 2);
            var wireBranches = ((JArray)list[(int)wiring["_nextID"]!]["_idList"]!).Values<int>().Select(id => list[id]).ToArray();
            var wireCallback = wireBranches.Single(a => IsAction(a, "CallServer"));
            var light = wireBranches.Single(a => IsAction(a, "FacHighlightBuilding"));
            Require((string?)Value(list[(int)light["_nextID"]!], "_buildingId") == relay, "highlighted relay");
            var connected = headers.Single(h => IsAction(h, "ScriptEvent_OnScriptStageChanged") && (int?)Value(h, "_newStageFilter") == 3);
            var connectedCallback = list[(int)connected["_nextID"]!];
            const string modeTaskId = "fc8e828d";
            const string idleTaskId = "90e8fc78";
            var wireMode = Task(tasks[modeTaskId], "Beyond_Gameplay_Conditions_CheckIsInFacLinkingMode", manualCheck: true);
            var idleTask = Task(tasks[idleTaskId], "Beyond_Gameplay_CheckBuildingStateInArea");
            Require((bool?)Value(wireMode, "_isInFacLinkingMode") == true && (int?)Value(wireMode, "_targetFacLinkingModeType") == 1, "wire linking mode");
            // FCBuildingStateShowType.Idle = 1. A connected relay has no active production recipe.
            Require((int?)Value(idleTask, "_facStateType") == 1 && (int?)Value(idleTask, "_targetCount") == 1 &&
                (string?)Value(idleTask, "_facBuildingId") == relay && (string?)Value(idleTask, "_targetMapId") == levelId &&
                (string?)Value(idleTask, "_targetAreaId") == "FactoryWholeArea", "relay idle task");
            var custom = headers.Where(h => IsAction(h, "ScriptEvent_OnCustomEvent")).ToArray();
            var highlightHeader = custom.Single(h => IsAction(list[(int)h["_nextID"]!], "IfElseAction"));
            var checkMode = list[(int)highlightHeader["_nextID"]!];
            var taskGetter = ((JArray)actions["getterList"]!).Single(g => (int?)g["_ID"] == (int?)checkMode["_condition"]?["idRef"]);
            Require(IsAction(taskGetter, "GetScriptTaskObjectiveIsCompleted") &&
                (string?)Value(taskGetter, "_taskKey")?["key"] == modeTaskId && (int?)Value(taskGetter, "_objectiveEnum") == 0, "linking highlight condition");
            var highlightRelay = list[(int)list[(int)checkMode["_onTrueID"]!]["_nextID"]!];
            var acceptHint = list[(int)highlightRelay["_nextID"]!];
            var clearHeader = custom.Single(h => IsAction(list[(int)h["_nextID"]!], "FacHighlightBuildingInArea"));
            var clearRelay = list[(int)clearHeader["_nextID"]!];
            var clearPac = list[(int)clearRelay["_nextID"]!];
            Require(IsAction(highlightRelay, "FacHighlightBuildingInArea") && (string?)Value(highlightRelay, "_buildingId") == relay &&
                (bool?)Value(highlightRelay, "_active") == true && IsAction(acceptHint, "ManuallyAcceptClientGuideGroup") &&
                (string?)Value(acceptHint, "_groupId") == "guide_group_hub_link_hint_2" &&
                (string?)Value(clearRelay, "_buildingId") == relay && (bool?)Value(clearRelay, "_active") == false &&
                IsAction(clearPac, "FacHighlightBuilding") && (bool?)Value(clearPac, "_active") == false, "wire guide events");
            var relayLimits = ReadRelayWireLimits(json, tables, "sp_hub_1", relay);
            var resonance = ReadResonanceLinkPoint(json, levelId, sceneId, wireQuest);

            var building = Read(Path.Combine(tables, "FactoryBuildingTable.json"))[relay]!;
            var buildingItem = Read(Path.Combine(tables, "FactoryBuildingItemReverseTable.json"))[relay]!;
            var itemId = (string)buildingItem["itemId"]!;
            const string extensionReward = "reward_quest_e1m2_pole";
            var reward = Read(Path.Combine(tables, "RewardTable.json"))[extensionReward]!;
            var pack = ((JArray)reward["itemBundles"]!).Single();
            var chain = Data(Path.Combine(json, "LevelScriptData", levelId, "2100060010.json"));
            var chainTasks = Pairs(chain["taskMap"], "Valley relay-chain tasks").ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            var firstExtension = Task(chainTasks["3e9763ad"], "Beyond_Gameplay_CheckBuildingStateInArea");
            var secondExtension = Task(chainTasks["5a867ea3"], "Beyond_Gameplay_CheckBuildingStateInArea");
            Require((string?)reward["rewardId"] == extensionReward && (string?)pack["id"] == itemId && (int?)pack["count"] == 2 &&
                reward["probItemBundles"] is JArray { Count: 0 } &&
                new[] { firstExtension, secondExtension }.All(task => (string?)Value(task, "_facBuildingId") == relay &&
                    (string?)Value(task, "_targetMapId") == levelId && (int?)Value(task, "_facStateType") == 10) &&
                (int?)Value(firstExtension, "_targetCount") == 2 && (int?)Value(secondExtension, "_targetCount") == 3,
                "three-tower route and two-kit story bundle");
            var range = building["range"]!;
            var size = new[] { "width", "height", "depth" }.Select(key => (int)range[key]!).ToArray();
            Require((string?)building["id"] == relay && (string?)buildingItem["buildingId"] == relay &&
                (int?)building["type"] == 2 && (bool?)building["needPower"] == true && RangeOriginIsZero(range) &&
                (int?)building["limitType"] == 0 &&
                ((JArray)building["placeDomains"]!).Values<string>().Contains("domain_1") &&
                ((JArray)building["placeLevels"]!).Count == 0 &&
                size.All(n => n is > 0 and <= 32), "relay definition");
            var (center, radius) = ValidateRelayGuides(guides, quickbarGroup, placeGroup, relay, itemId);
            var area = areas[sceneId.ToString(CultureInfo.InvariantCulture)]![relayArea]!;
            var box = area["shape"]!;
            var room = new[] { "x", "y", "z" }.Select(axis => (float)box["size"]![axis]!).Min() * 0.5f;
            var displacement = center.Zip(Vector(box).Values<float>(), (a, b) => (a - b) * (a - b)).Sum();
            Require((int?)box["type"] == 1 && (ulong?)area["subDataParentId"] == 2100060000 &&
                (bool?)area["activeOnTravelLine"] == false && MathF.Sqrt(displacement) + radius <= room, "relay placement target lies inside its quest area");

            return new JObject { ["tutorial"] = new JObject
            {
                ["missionId"] = missionId, ["sceneId"] = sceneId, ["scriptId"] = scriptId,
                ["commissionQuest"] = "e1m2_q#7", ["guideQuest"] = guideQuest, ["guideCondition"] = start, ["guideTarget"] = 1,
                ["linkQuest"] = linkQuest, ["linkCondition"] = link, ["linkTarget"] = 2,
                ["groupId"] = groupId, ["entryEvent"] = Callback(entryCallback), ["linkEvent"] = Callback(linkCallback),
                ["linkStage"] = (int)Value(stage, "_newStageFilter")!,
                ["guideTaskId"] = "c9724f0e", ["guideTaskCondition"] = (string)guideTask["uniqueId"]!,
                ["linkTaskId"] = "64b4dda7", ["linkTaskCondition"] = (string)linkTask["uniqueId"]!,
                ["entryCenter"] = Vector(sphere), ["entryRadius"] = Radius(sphere),
                ["coreCenter"] = Vector(core), ["coreRadius"] = Radius(core),
                ["placement"] = new JObject
                {
                    ["questId"] = placeQuest, ["conditionId"] = placeCondition, ["target"] = 3,
                    ["wireQuest"] = wireQuest, ["wireCondition"] = wireCondition,
                    ["quickbarGroup"] = quickbarGroup, ["placeGroup"] = placeGroup,
                    ["taskId"] = placeTaskId, ["taskCondition"] = (string)placeTask["uniqueId"]!,
                    ["stage"] = (int)Value(wiring, "_newStageFilter")!, ["stageEvent"] = Callback(wireCallback),
                    ["templateId"] = relay, ["itemId"] = itemId, ["size"] = new JArray(size),
                    ["extensionReward"] = extensionReward,
                    ["needPower"] = (bool)building["needPower"]!, ["powerCost"] = (long)building["powerConsume"]!,
                    ["center"] = new JArray(center), ["radius"] = radius,
                    ["wire"] = new JObject
                    {
                        ["target"] = 1, ["maxLength"] = relayLimits.Source, ["relayMaxLength"] = relayLimits.Relay,
                        ["modeTaskId"] = modeTaskId, ["modeCondition"] = (string)wireMode["uniqueId"]!,
                        ["idleTaskId"] = idleTaskId, ["idleCondition"] = (string)idleTask["uniqueId"]!,
                        ["highlightEvent"] = (string)Value(highlightHeader, "_eventKey")!,
                        ["clearEvent"] = (string)Value(clearHeader, "_eventKey")!,
                        ["connectedStage"] = (int)Value(connected, "_newStageFilter")!,
                        ["connectedEvent"] = Callback(connectedCallback),
                        ["resonanceQuest"] = resonanceQuest, ["resonanceCondition"] = resonanceCondition,
                        ["resonance"] = resonance,
                        ["transmission"] = new JObject
                        {
                            ["predecessor"] = transmissionPredecessor, ["questId"] = transmissionQuest,
                            ["conditionId"] = transmissionCondition, ["target"] = 1,
                        },
                    },
                },
            } };

            static bool RangeOriginIsZero(JToken range) => new[] { "x", "y", "z" }.All(axis => (int?)range[axis] == 0);
            static JToken? Value(JToken record, string key) => record[key]?["constValue"];
            static bool IsAction(JToken record, string name) => (string?)record["$type"] == "Beyond_Gameplay_Actions_" + name;
            static void Require(bool ready, string subject)
            {
                if (!ready) throw new InvalidDataException($"Valley relay tutorial has a changed {subject}.");
            }
            static string Checkpoint(JToken quest, string predecessor, string? area, int target)
            {
                var objective = ((JArray)quest["objectiveList"]!).Single();
                var condition = objective["condition"]!;
                Require((int?)quest["objectiveConditionNum"] == 1 && (string?)quest["rewardId"] == "" &&
                    ((JArray)quest["prevQuestIdList"]!).Values<string>().SequenceEqual(new[] { predecessor }) &&
                    (string?)condition["$type"] == ServerPlaceholder && (int?)Value(condition, "_progressToCompare") == target &&
                    (area == null || ((JArray)objective["trackingInfoList"]!).Any(info => (string?)info["missionAreaId"] == area)),
                    "power transmission objective");
                return (string)condition["uniqueId"]!;
            }
            static JToken Task(JToken task, string type, bool manualCheck = false)
            {
                var entry = ((JArray)task["conditionDict"]!).Cast<JArray>().Single();
                var condition = entry[1]["condition"]!;
                Require((bool?)task["needManualCheck"] == manualCheck && (bool?)entry[1]["isMainObjective"] == true &&
                    (string?)condition["$type"] == type && (string?)condition["uniqueId"] == (string?)entry[0], "task condition");
                return condition;
            }
            static JArray Vector(JToken shape)
            {
                var values = new[] { "x", "y", "z" }.Select(axis => (float)shape["position"]![axis]!).ToArray();
                Require(values.All(float.IsFinite), "sphere position");
                return new JArray(values);
            }
            static float Radius(JToken shape)
            {
                var radius = (float)shape["radius"]!;
                Require(radius > 0 && float.IsFinite(radius), "sphere radius");
                return radius;
            }
            static string Callback(JToken action)
            {
                Require(IsAction(action, "CallServer") && (bool?)action["_waitForCallback"] == true &&
                    (bool?)action["_withEventArgs"] == false && (string?)Value(action, "_eventName") is { Length: > 1 }, "server callback");
                return (string)Value(action, "_eventName")!;
            }
        }

        private static (float Source, float Relay) ReadRelayWireLimits(string json, string tables, string source, string target)
        {
            var wrappers = Read(Path.Combine(tables, "InteractiveFacWrapperTable.json"));
            return (Endpoint(source), Endpoint(target));

            float Endpoint(string building)
            {
                var template = (string?)wrappers[building]?["interactiveTemplateId"];
                if (string.IsNullOrEmpty(template) || Path.GetFileName(template) != template)
                    throw new InvalidDataException($"Missing factory wrapper for {building}.");
                var data = Data(Path.Combine(json, "Interactive", "InteractiveData", "data_" + template + ".json"));
                var properties = ((JArray)data["configProperties"]!).ToDictionary(p => (string)p["key"]!, p => p["value"]!);
                if ((string?)data["id"] != template || Bits("allow_output", 1) != 1 || Bits("ignore_in_power_net", 1) != 1)
                    throw new InvalidDataException($"Factory wrapper {template} changed its wire flags.");
                var length = BitConverter.Int32BitsToSingle(checked((int)Bits("max_length", 5)));
                if (!float.IsFinite(length) || length <= 0)
                    throw new InvalidDataException($"Factory wrapper {template} has an invalid wire limit.");
                return length;

                long Bits(string key, int type)
                {
                    var value = properties[key];
                    if ((int?)value["type"] != type || value["valueArray"] is not JArray values || values.Count != 1)
                        throw new InvalidDataException($"Factory wrapper {template} changed property {key}.");
                    return (long)values[0]["valueBit64"]!;
                }
            }
        }

        private static JObject ReadResonanceLinkPoint(string json, string level, int scene, string prerequisite)
        {
            const ulong actor = 2100060084;
            const string template = "int_power_pole_link_point";
            var layer = Data(Path.Combine(json, "LevelData", level, level + "_lv_data_sub_e1m2.json"));
            var entry = ((JArray)layer["interactives"]!).Single(row => (ulong?)row["levelLogicId"] == actor);
            var gate = entry["progressLockCondition"]!;
            var init = ((JArray)entry["properties"]!).Single(p => (string?)p["key"] == "state")["value"]!;
            var wrapper = Data(Path.Combine(json, "Interactive", "InteractiveData", "data_" + template + ".json"));
            var prop = ((JArray)wrapper["propertyKeyToIdMap"]!).Single(p => (string?)p[0] == "state");
            if ((int?)layer["levelIdNum"] != scene || (string?)layer["sceneId"] != level ||
                (string?)entry["entityDataIdKey"] != template || (bool?)entry["isClientOnly"] != false ||
                (bool?)entry["isLocked"] != false || (int?)entry["createState"] != 0 ||
                (ulong?)entry["belongLevelScriptId"] != 0 || (string?)gate["questId"] != prerequisite ||
                (int?)gate["compareOperator"] != 0 || (int?)gate["compareTarget"] != 3 ||
                (int?)init["type"] != 3 || (long?)((JArray)init["valueArray"]!).Single()["valueBit64"] != 0 ||
                (string?)wrapper["id"] != template || (int?)prop[1] <= 0)
                throw new InvalidDataException("The decoded Resonance Tower changed its actor, gate or state.");

            var observer = ((JArray)entry["componentProperties"]!).Single(c => (int?)c[0] == 0)[1]!;
            var shape = Property("shape", 3, 1).Single();
            var offset = Property("center", 11, 3).Select(BitsToFloat).ToArray();
            var size = Property("size", 11, 3).Select(BitsToFloat).ToArray();
            var position = new[] { "x", "y", "z" }.Select(axis => (float)entry["position"]![axis]!).ToArray();
            var rotation = entry["rotation"]!;
            var yaw = (float)rotation["y"]!;
            if (shape != 1 || (float?)rotation["x"] != 0 || (float?)rotation["z"] != 0 ||
                !float.IsFinite(yaw) || !position.All(float.IsFinite) || !offset.All(float.IsFinite) ||
                size.Any(value => !float.IsFinite(value) || value <= 0))
                throw new InvalidDataException("The Resonance Tower trigger is no longer a valid yaw-rotated box.");
            return new JObject
            {
                ["actorId"] = actor, ["templateId"] = template, ["questTarget"] = 1, ["stateProperty"] = (int)prop[1]!,
                ["position"] = new JArray(position), ["yaw"] = yaw,
                ["observerOffset"] = new JArray(offset), ["observerSize"] = new JArray(size),
            };

            long[] Property(string key, int type, int count)
            {
                var value = observer.Single(p => (string?)p["key"] == key)["value"]!;
                var values = (JArray)value["valueArray"]!;
                if ((int?)value["type"] != type || values.Count != count)
                    throw new InvalidDataException($"The Resonance Tower changed its {key} trigger property.");
                return values.Select(v => (long)v["valueBit64"]!).ToArray();
            }
            static float BitsToFloat(long bits) => BitConverter.Int32BitsToSingle(checked((int)bits));
        }

        private static (float[] Center, float Radius) ValidateRelayGuides(string folder, string quickbar, string place, string relay, string item)
        {
            var assets = Directory.EnumerateFiles(folder, "guide_group_ppole_*.json", SearchOption.AllDirectories)
                .Select(Read).ToLookup(asset => (string?)asset["m_Name"], StringComparer.Ordinal);
            float[]? center = null;
            float radius = 0;
            foreach (var suffix in new[] { "", "_ct", "_mb" })
            {
                var pins = Load(quickbar, suffix);
                var placement = Load(place, suffix);
                var rules = placement.References.Values;
                var prepare = rules.Single(rule => RuleIs(rule, "OnFacPrepareBuildingEnterArea", "Beyond.Gameplay.Conditions"));
                var position = prepare["data"]?["_worldPos"]?["constValue"];
                var variantCenter = new[] { "x", "y", "z" }.Select(axis => (float)position![axis]!).ToArray();
                var variantRadius = (float)prepare["data"]!["_range"]!["constValue"]!;
                var start = Combined("startCondition", placement.Group, placement.References);
                var close = Combined("closeCondition", placement.Group, placement.References);
                var pinClose = pins.References[(long)pins.Group["closeCondition"]!["rid"]!];
                if (pins.KeyRules.Length != 2 || pins.KeyRules.Any(rule => !Matches(rule, "OnFacQuickBarAddItem", "_itemId", item)) ||
                    !RuleIs(pinClose, "CheckMissionState", "Beyond.Gameplay") ||
                    (string?)pinClose["data"]?["_missionId"]?["constValue"] != "e1m3" ||
                    (int?)pinClose["data"]?["_comparer"]?["constValue"] != 0 ||
                    (int?)pinClose["data"]?["_targetMissionState"]?["constValue"] != 3 ||
                    placement.KeyRules.Length != 1 || !Matches(placement.KeyRules[0], "OnFacPlaceBuilding", "_buildingId", relay) ||
                    !Matches(prepare, "OnFacPrepareBuildingEnterArea", "_buildingId", relay) ||
                    !start.Any(ManualPin) || !start.Any(rule => RuleIs(rule, "InMainHud", "Beyond.Gameplay")) ||
                    !close.Any(ManualPin) || !close.Any(rule => RuleIs(rule, "PlayerHasItem", "Beyond.Gameplay") &&
                        (string?)rule["data"]?["_itemId"]?["constValue"] == item &&
                        (int?)rule["data"]?["_comparer"]?["constValue"] == 0 &&
                        (int?)rule["data"]?["_progressToCompare"]?["constValue"] == 0) ||
                    (float?)prepare["data"]?["_angle"]?["constValue"] != -1 ||
                    !variantCenter.All(float.IsFinite) || !float.IsFinite(variantRadius) || variantRadius <= 0 ||
                    (center != null && !center.SequenceEqual(variantCenter)))
                    throw new InvalidDataException("The device variants changed their Relay Tower tutorial predicates.");
                center = variantCenter;
                radius = Math.Max(radius, variantRadius);
            }
            return (center!, radius);

            bool ManualPin(JToken rule) => RuleIs(rule, "CheckGuideGroupComplete", "Beyond.Gameplay") &&
                (string?)rule["data"]?["_guideGroupId"]?["constValue"] == quickbar &&
                (int?)rule["data"]?["_completeType"]?["constValue"] == 1;

            static JToken[] Combined(string field, JToken group, System.Collections.Generic.Dictionary<long, JToken> references)
            {
                var entry = references[(long)group[field]!["rid"]!];
                var conditions = (JArray?)entry["data"]?["subConditions"];
                if (!RuleIs(entry, "CombineCondition", "Beyond.Gameplay") ||
                    (string?)entry["data"]?["conditionEvalString"] != "{0} and {1}" || conditions?.Count != 2)
                    throw new InvalidDataException($"The Relay Tower guide changed its {field}.");
                return conditions.Select(rule => references[(long)rule["rid"]!]).ToArray();
            }

            (JToken Group, JToken[] KeyRules, System.Collections.Generic.Dictionary<long, JToken> References) Load(string groupId, string suffix)
            {
                var asset = assets[groupId + suffix].Single();
                var group = asset["groupInfo"]!;
                if ((int?)asset["guideScope"] != 1 || (string?)group["id"] != groupId || (int?)group["clientOnly"] != 0 || (int?)group["type"] != 1)
                    throw new InvalidDataException($"Guide {groupId + suffix} is no longer owned by the MAIN server.");
                var refs = ((JArray)asset["references"]!["RefIds"]!).ToDictionary(r => (long)r["rid"]!);
                var keys = ((JArray)asset["stepInfos"]!["_valueData"]!).Where(step => (int?)step["isKeyStep"] == 1)
                    .Select(step => refs[(long)step["finishCondition"]!["rid"]!]).ToArray();
                return (group, keys, refs);
            }
            static bool Matches(JToken rule, string cls, string field, string value) =>
                RuleIs(rule, cls, "Beyond.Gameplay.Conditions") && (string?)rule["data"]?[field]?["constValue"] == value;
        }

        private static void ValidatePowerGuide(string guideFolder, string groupId, string mission)
        {
            var variants = new[] { groupId, groupId + "_ct", groupId + "_mb" };
            var files = Directory.EnumerateFiles(guideFolder, groupId + "_*.json", SearchOption.AllDirectories)
                .Select(Read).ToLookup(asset => (string?)asset["m_Name"], StringComparer.Ordinal);
            foreach (var name in variants)
            {
                var asset = files[name].Single();
                var group = asset["groupInfo"]!;
                var steps = (JArray)asset["stepInfos"]!["_valueData"]!;
                var refs = ((JArray)asset["references"]!["RefIds"]!).ToDictionary(row => (long)row["rid"]!);
                var first = steps.Single(step => (int?)step["id"] == (int?)group["startStepNodeId"]);
                var last = steps.Single(step => (int?)step["id"] == (int?)first["nextStepId"]);
                var finish = refs[(long)last["finishCondition"]!["rid"]!];
                var close = refs[(long)group["closeCondition"]!["rid"]!];
                if ((int?)asset["guideScope"] != 1 || (string?)group["id"] != groupId ||
                    (int?)group["clientOnly"] != 0 || (int?)group["type"] != 1 || (int?)group["autoAcceptWhenComplete"] != 0 ||
                    (long?)group["autoCloseCondition"]?["rid"] != -2 || steps.Count != 2 ||
                    steps.Any(step => (int?)step["isKeyStep"] != 0) || (int?)last["nextStepId"] != -1 ||
                    !RuleIs(finish, "CheckIsInFacLinkingMode", "Beyond.Gameplay.Conditions") ||
                    (int?)finish["data"]?["_isInFacLinkingMode"]?["constValue"] != 1 ||
                    (int?)finish["data"]?["_targetFacLinkingModeType"]?["constValue"] != 1 ||
                    !RuleIs(close, "CheckMissionState", "Beyond.Gameplay") ||
                    (string?)close["data"]?["_missionId"]?["constValue"] != mission ||
                    (int?)close["data"]?["_comparer"]?["constValue"] != 0 ||
                    (int?)close["data"]?["_targetMissionState"]?["constValue"] != 3)
                    throw new InvalidDataException($"Guide {name} no longer finishes when entering PAC power linking mode.");
            }
        }
    }
}

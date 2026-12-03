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
        internal static JObject ValleyPacPlacement(string tables, string json, string storyDir)
        {
            const string missionId = "e1m2";
            const string questId = "e1m2_q#6";
            const string predecessor = "e1m2_q#9";
            const string levelId = "map01_lv001";
            const string chapterId = "domain_1";
            const string instanceKey = "map01_lv001_sp_hub_1";
            const string buildingId = "sp_hub_1";
            const string template = "int_event_trigger";
            const ulong scriptId = 2100060003;
            const uint slot = 40003;
            var missionFile = Path.Combine(json, "MissionRuntimeAsset", missionId + ".json");
            if (!File.Exists(missionFile))
                return new JObject { ["placement"] = JValue.CreateNull() };

            var mission = Object(Data(missionFile), "mission");
            Require((string?)mission["missionId"] == missionId && (string?)mission["levelId"] == levelId, "mission identity");
            var quests = Pairs(mission["questDic"], missionFile).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            var quest = Object(quests[questId], "quest");
            var followUp = Object(quests["e1m2_q#7"], "commissioning quest");
            var condition = SinglePlaceholder(quest, predecessor);
            var followUpCondition = SinglePlaceholder(followUp, questId);

            var layers = Path.Combine(json, "LevelData", levelId);
            var storyLayer = Data(Path.Combine(layers, levelId + "_lv_data_sub_" + missionId + ".json"));
            var script = Pair(storyLayer["levelScriptBriefDataDict"], scriptId);
            Require((ulong?)script["scriptId"] == scriptId, "level script identity");
            var level = Data(Path.Combine(json, "LevelConfig", levelId + ".json"));
            var scene = (int)level["m_idNum"]!;
            Require(scene > 0 && (ulong)scene == scriptId / 100_000_000 &&
                (int?)storyLayer["levelIdNum"] == scene && (string?)level["m_id"] == levelId &&
                (int?)level["m_scope"] == 1 && (bool?)level["m_isDimensionLevel"] == false, "scene identity");
            var mapName = (string?)level["m_mapIdStr"];
            Require(mapName == "map01", "Valley map");
            var map = Data(Path.Combine(json, "MapConfig", mapName + ".json"));
            Require((string?)map["mapIdStr"] == mapName &&
                ((JArray)map["levelIds"]!).Values<int>().Contains(scene), "map scene membership");

            var graph = Data(Path.Combine(json, "LevelScriptData", levelId, scriptId + ".json"));
            var actor = Pair(graph["interactives"], slot);
            Require((ulong?)graph["scriptId"] == scriptId && (ulong?)actor["belongLevelScriptId"] == scriptId &&
                (string?)actor["entityDataIdKey"] == template && (int?)actor["entityType"] == 32 &&
                (int?)actor["createState"] == 1 && (bool?)actor["isClientOnly"] == false, "server-owned prompt");
            var marker = Property(script["properties"], "HubMarker");
            Require((int?)marker["type"] == 11 && marker["valueArray"] is JArray { Count: 3 }, "HubMarker vector");
            var center = ((JArray)marker["valueArray"]!).Select(FloatingBits).ToArray();
            var actorPosition = Vector(actor["position"], "prompt position");
            Require(center.All(float.IsFinite) && center.SequenceEqual(actorPosition) &&
                Vector(actor["rotation"], "prompt rotation").All(v => v == 0), "prompt at HubMarker");
            var registry = Data(Path.Combine(json, "GameplayConfig", "WorldEntityRegistry.json"));
            var identities = (JArray)registry["m_scriptEntityIdList"]!;
            var entries = (JArray)registry["m_scriptEntityBriefInfo"]!;
            Require(identities.Count == entries.Count, "script entity registry");
            var actorIndex = Enumerable.Range(0, identities.Count).Single(i =>
                (ulong?)identities[i]["scriptIdGlobal"] == scriptId && (uint?)identities[i]["slotId"] == slot);
            var registered = entries[actorIndex];
            Require((int?)registered["entityType"] == 32 && (string?)registered["detailId"] == template &&
                Vector(registered["position"], "registry prompt position").Zip(actorPosition, (a, b) => Math.Abs(a - b) < 0.001f).All(v => v),
                "registered script prompt");
            var click = Property(Pair(actor["componentProperties"], 50), "click_option_name_list");
            var observer = Pair(actor["componentProperties"], 0);
            var radius = FloatingBits(Property(observer, "radius")["valueArray"]!.Single());
            Require((string?)click["valueArray"]!.Single()["valueString"] == "lang_int_factory_mainhub_activate_option" &&
                (int?)Property(observer, "shape")["valueArray"]!.Single()["valueBit64"] == 2 &&
                float.IsFinite(radius) && radius > 0, "Place PAC click prompt and sphere");
            var actions = graph["actionMap"]?["dataMap"];
            var trigger = ((JArray)actions!["headerList"]!).Single(h =>
                (string?)h["$type"] == "Beyond_Gameplay_Actions_EntityEvent_OnInteractiveStateChanged" &&
                (uint?)h["_targetEntity"]?["constValue"]?["slotId"] == slot &&
                (bool?)h["_targetEntity"]?["constValue"]?["useSlotId"] == true);
            Require((int?)trigger["_nextID"] >= 0, "native interaction state-change hook");

            var factory = Data(Path.Combine(layers, levelId + "_lv_data_sub_factory.json"));
            var predefined = ((JArray)factory["predefinedParams"]!).Single(p => (string?)p["instKey"] == instanceKey);
            var common = predefined["param"]?["common"];
            Require((int?)factory["levelIdNum"] == scene && predefined["param"]?["hub"] is JObject &&
                (bool?)common?["initialDoNotPlace"] == true && (bool?)common?["disable"] == false &&
                (bool?)common?["initialHide"] == false, "initially unplaced PAC");
            var region = ((JArray)factory["factoryRegions"]!).Single(row => (string?)row["regionId"] == "region_102");
            var panel = ((JArray)region["areas"]!).Single(area => (bool?)area["isMain"] == true);
            var firstTier = ((JArray)panel["levelData"]!).Single(p => (int?)p["level"] == 1);
            var bounds = Object(((JArray)firstTier["levelBounds"]!).Single(), "first-tier bounds");
            var building = Pairs(Read(Path.Combine(tables, "FactoryBuildingTable.json")), "FactoryBuildingTable")
                .Single(p => p.Key == buildingId).Value;
            var hub = Pairs(Read(Path.Combine(tables, "FactoryHubTable.json")), "FactoryHubTable")
                .Single(p => p.Key == buildingId).Value;
            var footprint = building["range"]!;
            var size = new[] { (int)footprint["width"]!, (int)footprint["height"]!, (int)footprint["depth"]! };
            Require((string?)building["id"] == buildingId && (string?)hub["buildingId"] == buildingId &&
                (int?)building["type"] == 1 && (bool?)building["canDelete"] == false &&
                new[] { "x", "y", "z" }.All(key => (int?)footprint[key] == 0) && size.All(n => n > 0), "main hub footprint");
            var min = GridVector(bounds["start"], "panel minimum");
            var extent = GridVector(bounds["size"], "panel size");
            var panelIndex = (int?)panel["index"];
            Require(panelIndex is >= 0 && extent.All(n => n > 0), "main panel index and positive extents");
            // The retail server's transform is unavailable. Center the integer footprint on the authored marker.
            var position = center.Select((value, axis) => checked((int)MathF.Round(
                value - (axis == 1 ? 0 : size[axis] * 0.5f), MidpointRounding.AwayFromZero))).ToArray();
            Require(position.Select((value, axis) => value >= min[axis] && (long)value + size[axis] <= (long)min[axis] + extent[axis])
                .All(inside => inside), "PAC inside first-tier bounds");

            return new JObject { ["placement"] = new JObject
            {
                ["missionId"] = missionId, ["questId"] = questId, ["predecessor"] = predecessor,
                ["conditionId"] = condition, ["followUpQuestId"] = "e1m2_q#7", ["followUpConditionId"] = followUpCondition,
                ["sceneId"] = scene, ["scriptId"] = scriptId, ["slot"] = slot,
                ["actorTemplate"] = template, ["actorPosition"] = new JArray(actorPosition), ["radius"] = radius,
                ["chapterId"] = chapterId, ["mapId"] = (int)map["mapId"]!,
                ["templateId"] = buildingId, ["instKey"] = instanceKey, ["position"] = new JArray(position),
                ["size"] = new JArray(size),
                ["panel"] = new JObject
                {
                    ["index"] = panelIndex, ["level"] = (int)firstTier["level"]!,
                    ["start"] = new JArray(min), ["size"] = new JArray(extent),
                },
                ["needPower"] = (bool)building["needPower"]!, ["powerCost"] = (long)building["powerConsume"]!,
                ["powerGenerate"] = (long)hub["powerGenerate"]!, ["powerStorageCapacity"] = (long)hub["powerStorageCapacity"]!,
                ["inputPorts"] = PortIndices(building["inputPorts"]), ["outputPorts"] = PortIndices(building["outputPorts"]),
                ["commissioning"] = Commissioning(actions, trigger, graph, script, position, size),
            } };

            static int[] GridVector(JToken? token, string field)
            {
                return new[] { "x", "y", "z" }.Select(axis =>
                {
                    var coordinate = token?[axis];
                    Require(coordinate?.Type == JTokenType.Integer, $"{field} {axis} is an integer");
                    return (int)coordinate!;
                }).ToArray();
            }

            JObject Commissioning(JToken actionMap, JToken start, JToken owner, JToken brief, int[] origin, int[] dimensions)
            {
                var byId = ((JArray)actionMap["actionList"]!).ToDictionary(action => (int)action["_ID"]!);
                var headers = (JArray)actionMap["headerList"]!;
                var film = Follow(new[] { (int)start["_nextID"]! }).ToArray();
                var dialogue = film.Single(action => Is(action, "StartDialogAction"));
                var movie = film.Single(action => Is(action, "PlayFmvAction"));
                var filmCallback = film.Single(action => Is(action, "CallServer"));
                Require(Array.IndexOf(film, dialogue) < Array.IndexOf(film, movie) &&
                    Array.IndexOf(film, movie) < Array.IndexOf(film, filmCallback) &&
                    (bool?)Constant(dialogue, "_shouldWaitForFinish") == true &&
                    (bool?)Constant(movie, "_shouldWaitForFinish") == true &&
                    (string?)Constant(movie, "_moviePath") == "cs_video_e1m3_1", "commissioning dialogue and film order");
                var dialogName = (string)Constant(dialogue, "_dialogId")!;
                var dialogRegistry = Path.Combine(json, "GameplayConfig", "DialogIdTable.json");
                var dialogId = (int)DialogIds(dialogRegistry)["dialogs"]![dialogName]!;
                var sources = File.ReadLines(Path.Combine(storyDir, EndfieldStoryGraphs.IndexFile)).Where(line => !string.IsNullOrWhiteSpace(line))
                    .Select(JObject.Parse);
                var dialogGraph = ReadDialogueGraph(storyDir, sources.Single(source => (string?)source["asset_name"] == dialogName));
                var dialogueNodes = (JArray)dialogGraph["nodes"]!;
                var finish = dialogueNodes.Single(node => (string?)node["$type"] == "Beyond.Gameplay.DialogTreeFinishNode");
                Require(((int?)finish["dialogFinishType"] ?? 0) == 0 &&
                    !dialogueNodes.Any(node => (string?)node["$type"] == "Beyond.Gameplay.DialogTreeOptionNode" || node["finishNum"] != null),
                    "commissioning dialogue finish");

                var afterTeleport = headers.Single(header => Is(header, "LevelEvent_OnTeleportFinish"));
                var arrival = Follow(new[] { (int)afterTeleport["_nextID"]! }).ToArray();
                var arrivalCallback = arrival.Single(action => Is(action, "CallServer"));
                var movement = arrival.Single(action => Is(action, "MainCharMoveTo"));
                var movementPoint = (string)movement["_endPos"]!["path"]!;
                var walkEnd = ((JArray)Property(brief["properties"], movementPoint)["valueArray"]!).Select(FloatingBits).ToArray();
                Require((int?)movement["_endPos"]?["paramSource"] == 200 && walkEnd.Length == 3 && walkEnd.All(float.IsFinite), "commissioning walk destination");
                var stage = headers.Single(header => Is(header, "ScriptEvent_OnScriptStageChanged"));
                var airWall = byId[(int)stage["_nextID"]!];
                Require(Is(airWall, "AirWallEnable") && (bool?)Constant(airWall, "_enable") == false, "commissioning stage opens the air wall");
                var actionId = (string)Constant(afterTeleport, "actionId")!;
                Require(!string.IsNullOrWhiteSpace(actionId), "commissioning teleport action");

                const string relayGuide = "guide_group_ppole_place";
                const string hubGuide = "guide_group_hub_power_hint_1";
                var tutorial = Data(Path.Combine(json, "LevelScriptData", levelId, "2100060006.json"));
                var tutorialTasks = Pairs(tutorial["taskMap"], "factory tutorial").SelectMany(task =>
                    Pairs(task.Value["conditionDict"], "factory tutorial conditions"));
                var guides = tutorialTasks.Select(condition => (string?)Constant(condition.Value["condition"]!, "_guideGroupId"))
                    .Where(guide => guide != null).ToHashSet(StringComparer.Ordinal);
                var highlight = ((JArray)tutorial["actionMap"]!["dataMap"]!["actionList"]!).Any(action =>
                    Is(action, "FacHighlightBuilding") && (string?)Constant(action, "_instKey") == instanceKey);
                Require(guides.Contains(relayGuide) && guides.Contains(hubGuide) && highlight, "guide poses belong to the commissioned PAC tutorial");
                var gameplay = Path.Combine(json, "GameplayConfig");
                var validation = Directory.EnumerateFiles(gameplay, "*TeleportValidationDataTable.json").SelectMany(file =>
                    Pairs(Data(file)["teleportValidationDatas"], file)).ToLookup(pair => pair.Key, StringComparer.Ordinal);
                var volume = Pair(owner["triggerVolumes"], 80002);
                var box = ((JArray)volume["shapeList"]!).Single();
                var areaCenter = Vector(box["position"], "commissioning area center");
                var areaSize = Vector(box["size"], "commissioning area size");
                Require((int?)box["shapeType"] == 1 && areaSize.All(value => float.IsFinite(value) && value > 0) &&
                    Vector(box["rotation"], "commissioning area rotation").All(value => value == 0), "commissioning volume");

                var hubPose = GuidePose(hubGuide, new[] { "08eec02d", "1f16dcda", "411e3205" });
                var relayPose = GuidePose(relayGuide, new[] { "aba51aa1", "e06950d7", "e68a30f3" });
                // The story callback has no exact authored landing row. Use a pose from the same PAC tutorial.
                var landing = Fits(hubPose.Position) ? hubPose : relayPose;
                Require(Fits(landing.Position), "commissioning landing outside the placed PAC");
                return new JObject
                {
                    ["dialogId"] = dialogId, ["finishId"] = (int?)finish["finishId"] ?? 0,
                    ["filmEvent"] = Event(filmCallback), ["arrivalEvent"] = Event(arrivalCallback),
                    ["actionId"] = actionId, ["completeStage"] = (int)Constant(stage, "_newStageFilter")!,
                    ["areaCenter"] = new JArray(areaCenter), ["areaSize"] = new JArray(areaSize),
                    ["landing"] = new JArray(landing.Position), ["rotation"] = new JArray(landing.Rotation),
                };

                IEnumerable<JToken> Follow(IEnumerable<int> starts)
                {
                    var pending = new Queue<int>(starts);
                    var seen = new HashSet<int>();
                    while (pending.TryDequeue(out var id))
                    {
                        if (id < 0 || !seen.Add(id)) continue;
                        var action = byId[id];
                        yield return action;
                        if ((int?)action["_nextID"] is int next && next >= 0) pending.Enqueue(next);
                        if (action["_idList"] is JArray children)
                            foreach (var child in children.Values<int>()) pending.Enqueue(child);
                    }
                }
                (float[] Position, float[] Rotation) GuidePose(string guide, string[] suffixes)
                {
                    var rows = suffixes.Select(suffix => "TpForGd_" + guide + "_" + suffix).Select(id => validation[id].Single().Value).ToArray();
                    var pose = Vector(rows[0]["position"], "guide landing");
                    var rotation = Vector(rows[0]["rotationEuler"], "guide facing");
                    Require(rows.All(row => (string?)row["sceneId"] == levelId && (int?)row["teleportReason"] == 1003 &&
                        Vector(row["position"], "guide landing").SequenceEqual(pose) &&
                        Vector(row["rotationEuler"], "guide facing").SequenceEqual(rotation)), "guide device variants have a shared pose");
                    return (pose, rotation);
                }
                bool Fits(float[] pose) => pose.Select((value, axis) => Math.Abs(value - areaCenter[axis]) <= areaSize[axis] * .5f).All(inside => inside) &&
                    !(pose[0] >= origin[0] && pose[0] < origin[0] + dimensions[0] &&
                      pose[2] >= origin[2] && pose[2] < origin[2] + dimensions[2] &&
                      pose[1] + 1.8f > origin[1] && pose[1] < origin[1] + dimensions[1]);
                static bool Is(JToken action, string type) => (string?)action["$type"] == "Beyond_Gameplay_Actions_" + type;
                static JToken? Constant(JToken action, string key) => action[key]?["constValue"];
                static string Event(JToken action)
                {
                    var name = (string)Constant(action, "_eventName")!;
                    Require(name.StartsWith('#') && (bool?)action["_waitForCallback"] == true &&
                        (bool?)action["_withEventArgs"] == false, "commissioning server callback");
                    return name;
                }
            }

            static void Require(bool valid, string source)
            {
                if (!valid)
                    throw new InvalidDataException($"Valley PAC export has a changed {source}.");
            }
            static JObject Object(JToken? item, string source) => item as JObject
                ?? throw new InvalidDataException($"Valley PAC export is missing {source}.");
            static JToken Pair(JToken? entries, ulong key) => ((JArray)entries!).Cast<JArray>().Single(e => (ulong)e[0] == key)[1];
            static JToken Property(JToken? entries, string key) => ((JArray)entries!).Single(e => (string?)e["key"] == key)["value"]!;
            static float[] Vector(JToken? item, string source)
            {
                var value = Object(item, source);
                return new[] { "x", "y", "z" }.Select(key => (float)value[key]!).ToArray();
            }
            static float FloatingBits(JToken value) => BitConverter.Int32BitsToSingle(checked((int)(long)value["valueBit64"]!));
            static JArray PortIndices(JToken? list)
            {
                var indices = ((JArray)list!).Select(p => (int)p["index"]!).ToArray();
                Require(indices.SequenceEqual(Enumerable.Range(0, indices.Length)), "factory port indices");
                return new JArray(indices);
            }
            static string SinglePlaceholder(JObject quest, string prev)
            {
                var condition = ((JArray)quest["objectiveList"]!).Single()["condition"];
                Require((int?)quest["objectiveConditionNum"] == 1 && string.IsNullOrEmpty((string?)quest["rewardId"]) &&
                    ((JArray)quest["prevQuestIdList"]!).Values<string>().SequenceEqual(new[] { prev }) &&
                    (string?)condition?["$type"] == ServerPlaceholder, "server-owned quest objective");
                return (string)condition!["uniqueId"]!;
            }
        }
    }
}

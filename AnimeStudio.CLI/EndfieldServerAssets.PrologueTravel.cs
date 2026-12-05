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
        internal static JObject PrologueTravel(string json)
        {
            const string scene = "indie_dg002";
            const string mission = "e0m0";
            const int sceneId = 87;
            const ulong debrisId = 8700020002, controlsId = 8700000015, poleId = 8700040001;
            const int startSlot = 40010, finishSlot = 40009;
            var sceneData = Data(Path.Combine(json, "LevelConfig", scene + ".json"));
            var missionData = Data(Path.Combine(json, "MissionRuntimeAsset", mission + ".json"));
            if ((string?)sceneData["m_id"] != scene || (int?)sceneData["m_idNum"] != sceneId ||
                (string?)missionData["missionId"] != mission || (string?)missionData["levelId"] != scene ||
                (int?)missionData["propertyKeyToIdMap"]?["haveCrossedDebris"] != 1)
                throw new InvalidDataException("Cold Start no longer has the authored scene and debris property.");

            var quests = missionData["questDic"]!;
            var debrisQuest = Quest(1, "48dfcd60", null);
            var poleQuest = Quest(2, "002e99e1", "e0m0_q#1");
            var target = quests["e0m0_q#2"]!["objectiveList"]![0]!["trackingInfoList"]![0];
            if ((string?)target?["sceneId"] != scene || (int?)target["entitySlotId"] != startSlot ||
                (bool?)target["trackScriptEntity"] != true)
                throw new InvalidDataException("Cold Start no longer tracks the first Travel Pole.");

            var debris = Script(debrisId, startType: 0);
            var controls = Script(controlsId, startType: 1);
            var pole = Script(poleId, startType: 1);
            var begin = Pole(pole, poleId, startSlot, finishSlot);
            var finish = Pole(pole, poleId, finishSlot, null);
            return new JObject
            {
                ["missionId"] = mission, ["sceneId"] = sceneId, ["crossedProperty"] = 1,
                ["debris"] = new JObject
                {
                    ["scriptId"] = debrisId, ["objective"] = debrisQuest,
                    ["steps"] = new JArray
                    {
                        Volume(debris, 80001, 0, 2, "#d9badf2c", "StopLevelSeqLoopSegment", "levelseq_e0m0_002"),
                        Volume(debris, 80002, 9, 11, "#d37ed3ba", "PlayLevelSequenceAction", "levelseq_e0m0_002"),
                        Volume(debris, 80003, 13, 14, "#61ac5a6f"),
                        Volume(debris, 80004, 17, 18, "#6220077c"),
                    }
                },
                ["controls"] = new JObject
                {
                    ["scriptId"] = controlsId,
                    ["dash"] = Control(80002, 45, 3, 5, "#03594704", "guide_control_sprint", 2),
                    ["jump"] = Control(80003, 46, 47, 49, "#e2fbf2c3", "guide_control_jump", 3),
                },
                ["pole"] = new JObject
                {
                    ["scriptId"] = poleId, ["objective"] = poleQuest, ["begin"] = begin, ["finish"] = finish,
                    ["prepare"] = Volume(pole, 80003, 15, 30, "#0fe5efff"),
                    ["reachEvent"] = PoleEvent(67, 77, 74, "Reach", finishSlot, "#fc935e68"),
                    ["exitEvent"] = PoleEvent(0, 11, 8, "Exit", finishSlot, "#4c76ec3c"),
                },
                ["secondPole"] = SecondPole(),
            };

            JObject Quest(int step, string id, string? predecessor)
            {
                var questId = $"{mission}_q#{step}";
                var row = quests[questId];
                var previous = (JArray?)row?["prevQuestIdList"];
                if ((string?)row?["questId"] != questId || (int?)row["objectiveConditionNum"] != 1 ||
                    (string?)row["rewardId"] != "" || previous == null ||
                    (predecessor == null ? previous.Count != 0 : previous.Count != 1 || (string?)previous[0] != predecessor) ||
                    row["objectiveList"] is not JArray { Count: 1 } objectives)
                    throw new InvalidDataException($"Cold Start objective {questId} has changed.");
                var condition = objectives[0]["condition"];
                if ((string?)condition?["$type"] != "Beyond.Gameplay.GameConditionServerPlaceHolder, Gameplay.Beyond" ||
                    (string?)condition["uniqueId"] != id || (int?)condition["_comparer"]?["constValue"] != 0 ||
                    (int?)condition["_progressToCompare"]?["constValue"] != 1)
                    throw new InvalidDataException($"Cold Start objective {questId} is no longer a server placeholder.");
                return new JObject { ["questId"] = questId, ["conditionId"] = id };
            }

            JToken Script(ulong id, int startType)
            {
                var data = Data(Path.Combine(json, "LevelScriptData", scene, FormattableString.Invariant($"{id}.json")));
                if ((ulong?)data["scriptId"] != id || (int?)data["startType"] != startType)
                    throw new InvalidDataException($"Cold Start script {id} has changed identity or startup type.");
                return data;
            }

            JObject SecondPole()
            {
                const ulong scriptId = 8700040013;
                const int triggerSlot = 80002;
                var graph = Script(scriptId, startType: 1);
                var route = new[] { 40007, 40006, 40005, 40004 };
                var approach = Node(graph, "headerList", 2);
                var entry = Node(graph, "actionList", Next(approach));
                var visible = Node(graph, "actionList", 16);
                if (!Action(approach, "ScriptEvent_OnLeaderEnterTriggerVolume") ||
                    (int?)BppcScriptConstant(approach, "_triggerSlotIdFilter") != triggerSlot ||
                    !Action(entry, "Split") || entry["_idList"] is not JArray branches ||
                    !branches.Any(branch => (int?)branch == 8))
                    throw new InvalidDataException("Cold Start second Travel Pole changed its authored approach.");
                for (var id = 8; id < 16; id++)
                {
                    if (Next(Node(graph, "actionList", id)) != id + 1)
                        throw new InvalidDataException("Cold Start second Travel Pole no longer reveals its actors after the approach.");
                }
                foreach (var slot in route.Reverse())
                {
                    if (!Visibility(visible, slot, true))
                        throw new InvalidDataException("Cold Start second Travel Pole no longer reveals the full authored chain.");
                    visible = Node(graph, "actionList", Next(visible));
                }

                var exit = Node(graph, "headerList", 59);
                var branch = Node(graph, "actionList", Next(exit));
                var comparator = Node(graph, "getterList", 74);
                var targetPole = BppcScriptConstant(comparator, "_valueB");
                if (!Action(exit, "LevelEvent_OnTravelPoleExit") || !Action(branch, "IfElseAction") ||
                    (int?)branch["_condition"]?["idRef"] != 74 || !Action(comparator, "EntityCompare") ||
                    (int?)targetPole?["slotId"] != route[^1] || (bool?)targetPole["useSlotId"] != true ||
                    (int?)branch["_onTrueID"] != 63 ||
                    Next(Node(graph, "actionList", 63)) != 64 || Next(Node(graph, "actionList", 64)) != 65)
                    throw new InvalidDataException("Cold Start second Travel Pole changed its terminal exit actor.");
                var hidden = Node(graph, "actionList", 65);
                foreach (var slot in route)
                {
                    if (!Visibility(hidden, slot, false))
                        throw new InvalidDataException("Cold Start second Travel Pole no longer retires its four actors at the landing.");
                    hidden = Node(graph, "actionList", Next(hidden));
                }
                const string callback = "#620ec674";
                RequireCallback(graph, (int)branch["_onTrueID"]!, 70, callback);
                var (center, yaw, shape) = BppcLeaderGeometry(graph, triggerSlot, expectedShape: 1);
                return new JObject
                {
                    ["scriptId"] = scriptId, ["objective"] = Quest(4, "9fc6092a", "e0m0_q#3"), ["exitEvent"] = callback,
                    ["approach"] = new JObject { ["slot"] = triggerSlot, ["center"] = new JArray(center),
                        ["yaw"] = yaw, ["half"] = shape["box"]!.DeepClone() },
                    ["poles"] = new JArray(route.Select((slot, index) =>
                        Pole(graph, scriptId, slot, index < route.Length - 1 ? route[index + 1] : null, automatic: index is 1 or 2))),
                    ["markers"] = new JArray(Actor(graph, scriptId, 40001, "int_empty"), Actor(graph, scriptId, 40002, "int_empty")),
                };
            }

            JObject Control(int slot, int header, int guide, int call, string callback, string group, int mask)
            {
                var node = Node(controls, "actionList", guide);
                var action = Node(controls, "actionList", Next(node));
                if (!Action(node, "ManuallyStartGuideGroup") || (string?)BppcScriptConstant(node, "_groupId") != group ||
                    !Action(action, "SetEnablePlayerAction") || (int?)BppcScriptConstant(action, "_actionMask") != mask ||
                    (bool?)BppcScriptConstant(action, "_enablePlayerInput") != false || Next(action) != call)
                    throw new InvalidDataException($"Cold Start control guide {group} has changed its action mask.");
                return Volume(controls, slot, header, call, callback);
            }

            string PoleEvent(int headerId, int comparator, int call, string eventType, int slot, string callback)
            {
                var header = Node(pole, "headerList", headerId);
                var branch = Node(pole, "actionList", Next(header));
                var actor = BppcScriptConstant(Node(pole, "getterList", comparator), "_valueB");
                if (!Action(header, "LevelEvent_OnTravelPole" + eventType) || !Action(branch, "IfElseAction") ||
                    (int?)branch["_condition"]?["idRef"] != comparator || (int?)actor?["slotId"] != slot ||
                    (bool?)actor["useSlotId"] != true)
                    throw new InvalidDataException($"Cold Start pole callback {callback} has changed its actor filter.");
                RequireCallback(pole, (int)branch["_onTrueID"]!, call, callback);
                return callback;
            }
        }

        private static bool Visibility(JToken action, int slot, bool visible)
        {
            var target = BppcScriptConstant(action, "_entity");
            return Action(action, "InteractiveSetVisible") && (int?)target?["slotId"] == slot &&
                (bool?)target["useSlotId"] == true && (bool?)BppcScriptConstant(action, "_value") == visible;
        }

        private static JToken Slot(JToken script, int slot) =>
            (script["interactives"] as JArray)?.SingleOrDefault(pair => pair is JArray { Count: 2 } && (int?)pair[0] == slot)?[1]
                ?? throw new InvalidDataException($"Cold Start interactive {slot} is missing.");

        private static JObject Actor(JToken script, ulong scriptId, int slot, string template)
        {
            var entry = Slot(script, slot);
            if ((ulong?)entry["belongLevelScriptId"] != scriptId || (string?)entry["entityDataIdKey"] != template ||
                (int?)entry["createState"] != 0 || (bool?)entry["isClientOnly"] != false)
                throw new InvalidDataException($"Cold Start interactive {slot} has changed its authored owner.");
            return new JObject
            {
                ["slot"] = slot, ["template"] = template,
                ["position"] = Vector(entry["position"]), ["rotation"] = Vector(entry["rotation"]),
            };
        }

        private static JObject Pole(JToken script, ulong scriptId, int slot, int? next, bool automatic = false)
        {
            var entry = Slot(script, slot);
            JToken? Property(string key) => (entry["properties"] as JArray)?.SingleOrDefault(row => (string?)row["key"] == key)?["value"];
            var links = Property("target_list");
            var nextLink = Property("target_default_next");
            if (links?["valueArray"] is not JArray values ||
                (next.HasValue ? (int?)links["type"] != 61 || values.Count != 1 || (int?)values[0]["valueBit64"] != next : values.Count != 0) ||
                (automatic && ((int?)nextLink?["type"] != 60 || (int?)Only(nextLink["valueArray"])?["valueBit64"] != next ||
                    (int?)Only(Property("allow_leave")?["valueArray"])?["valueBit64"] != 0 ||
                    (int?)Only(Property("qte_auto_triggered")?["valueArray"])?["valueBit64"] != 1)) ||
                (!next.HasValue && (int?)Only(Property("allow_leave")?["valueArray"])?["valueBit64"] != 1))
                throw new InvalidDataException($"Cold Start pole {slot} has changed its authored connection or departure rule.");
            return Actor(script, scriptId, slot, "int_simple_travel_pole");
        }

        private static JObject Volume(JToken script, int slot, int headerId, int call, string callback, string? sequenceAction = null, string? sequence = null)
        {
            var header = Node(script, "headerList", headerId);
            if (!Action(header, "ScriptEvent_OnLeaderEnterTriggerVolume") || (int?)BppcScriptConstant(header, "_triggerSlotIdFilter") != slot)
                throw new InvalidDataException($"Cold Start volume {slot} has changed its entry filter.");
            var next = Next(header);
            if (sequenceAction != null)
            {
                var node = Node(script, "actionList", next);
                if (!Action(node, sequenceAction) || (string?)BppcScriptConstant(node, "_levelSeqId") != sequence)
                    throw new InvalidDataException($"Cold Start volume {slot} has changed its debris sequence.");
            }
            RequireCallback(script, next, call, callback);
            var (center, yaw, bounds) = BppcLeaderGeometry(script, slot, 1);
            return new JObject { ["slot"] = slot, ["event"] = callback, ["center"] = new JArray(center),
                ["yaw"] = yaw, ["half"] = bounds["box"]!.DeepClone() };
        }

        private static void RequireCallback(JToken script, int first, int call, string callback)
        {
            var remaining = new Stack<int>();
            var visited = new HashSet<int>();
            remaining.Push(first);
            while (remaining.TryPop(out var id))
            {
                if (id < 0 || !visited.Add(id)) continue;
                var node = Node(script, "actionList", id);
                if (id == call && Action(node, "CallServer") && (string?)BppcScriptConstant(node, "_eventName") == callback &&
                    (bool?)node["_waitForCallback"] == true && (bool?)node["_withEventArgs"] == false) return;
                remaining.Push(Next(node));
                if (Action(node, "Split") && node["_idList"] is JArray childIds)
                    foreach (var child in childIds) remaining.Push((int)child);
            }
            throw new InvalidDataException($"Cold Start graph no longer reaches server callback {callback}.");
        }

        private static JToken Node(JToken script, string collection, int id) =>
            script["actionMap"]!["dataMap"]![collection]!.Single(node => (int?)node["_ID"] == id);

        private static int Next(JToken node) => (int?)node["_nextID"] ?? -1;

        private static bool Action(JToken node, string action) =>
            (string?)node["$type"] == "Beyond_Gameplay_Actions_" + action;

        private static JArray Vector(JToken? vector)
        {
            var values = new[] { "x", "y", "z" }.Select(axis => (float?)vector?[axis] ?? float.NaN).ToArray();
            if (!values.All(float.IsFinite)) throw new InvalidDataException("Cold Start pole has an invalid transform.");
            return new JArray(values);
        }
    }
}

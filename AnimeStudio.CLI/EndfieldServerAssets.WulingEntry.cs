#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject WulingEntry(string json, string tables, string story)
        {
            const string missionId = "e5m1";
            const string source = "base01_lv001";
            const string destination = "map02_lv001";
            const string pelica = "pelica_base01_lv001_e5m1back";
            const string boardingDialog = "dlg_e5m1_3";
            const string briefingDialog = "dlg_e5m1_1";
            const string landingDialog = "dlg_e5m1_5";
            const ulong briefingScript = 9800110000;
            const ulong boardingScript = 9800110002;
            const ulong landingScript = 10100060000;
            const int leaderSlot = 80001;

            var sourceLevel = Data(Path.Combine(json, "LevelConfig", source + ".json"));
            var destinationLevel = Data(Path.Combine(json, "LevelConfig", destination + ".json"));
            var missionFile = Path.Combine(json, "MissionRuntimeAsset", missionId + ".json");
            var mission = Data(missionFile);
            var meta = Data(Path.Combine(json, "MissionRuntimeAsset", missionId + "_meta.json"));
            if ((int?)sourceLevel["m_idNum"] != 98 || (int?)destinationLevel["m_idNum"] != 101 ||
                (int?)sourceLevel["m_scope"] != 1 || (int?)destinationLevel["m_scope"] != 1 ||
                (bool?)sourceLevel["m_isDimensionLevel"] != false || (bool?)destinationLevel["m_isDimensionLevel"] != false ||
                (string?)mission["levelId"] != destination || (string?)meta["acceptMode"]?["levelId"] != destination ||
                (int?)meta["acceptMode"]?["mode"] != 2)
                throw new InvalidDataException("The first Wuling journey no longer connects the Dijiang and Wuling MAIN scenes.");

            var gameplay = Path.Combine(json, "GameplayConfig");
            var areas = Data(Path.Combine(gameplay, "MissionAreaTable.json"))["m_areas"]!;
            var approach = Arrival(1, "9281d203", source, 98, briefingScript);
            var firstWalk = Arrival(7, "2bab5ab3", destination, 101, landingScript, previous: 6);

            VerifyPlaceholder(2, 1, "54b4bd5e");
            VerifyPlaceholder(4, 2, "0e708f4e");
            var arrival = Condition(mission, missionId, 6, 4, "CombineCondition");
            if ((string?)arrival["uniqueId"] != "0432998f" || (string?)arrival["conditionEvalString"]?.ToString().Trim() != "{0} and {1}" ||
                arrival["subConditions"] is not JArray { Count: 2 } conditions ||
                !MainCondition(conditions[0], "d5218271", "Beyond.Gameplay.CheckPlayerInMap, Gameplay.Beyond") ||
                (string?)Value((JObject)conditions[0], "_mapId") != destination ||
                !MainCondition(conditions[1], "7c4adde8", "Beyond.Gameplay.CheckLevelScriptStage, Gameplay.Beyond") ||
                (string?)Value((JObject)conditions[1], "levelId") != destination ||
                (ulong?)Value((JObject)conditions[1], "scriptId")?["scriptId"] != landingScript ||
                (int?)Value((JObject)conditions[1], "_compareOperator") != 3 ||
                (int?)Value((JObject)conditions[1], "_progressToCompare") != 1)
                throw new InvalidDataException("The Wuling arrival no longer requires the destination landing stage.");

            var briefing = Script(source, "mission_e5m1", briefingScript, 1);
            var boarding = Script(source, "mission_e5m1", boardingScript, 1);
            var landing = Script(destination, "e5m1", landingScript, 3);
            VerifyLeaderDialogue(briefing, briefingDialog, "#33344f11", landing: false);
            VerifyLeaderDialogue(landing, landingDialog, "#081ca32b", landing: true);
            var exit = Action(boarding, "headerList", "LevelEvent_OnDialogExit");
            var dialogGate = Action(boarding, "getterList", "StringEqual");
            var finishGate = Action(boarding, "getterList", "IntEqual", row => (string?)row["_valueA"]?["path"] == "$6@_finishId");
            var combined = Action(boarding, "getterList", "BoolGetterAnd");
            var check = Action(boarding, "actionList", "CheckBoolIfTrue");
            var fade = Action(boarding, "actionList", "BlackScreenFadeIn");
            var jump = Action(boarding, "actionList", "CallServer");
            if ((int?)exit["_ID"] != 6 || (int?)exit["_nextID"] != (int?)check["_ID"] ||
                (string?)dialogGate["_valueA"]?["path"] != "$6@_dialogId" || (string?)Value(dialogGate, "_valueB") != boardingDialog ||
                (int?)Value(finishGate, "_valueB") != 1 || (int?)combined["_valueA"]?["idRef"] != (int?)dialogGate["_ID"] ||
                (int?)combined["_valueB"]?["idRef"] != (int?)finishGate["_ID"] || (int?)check["_value"]?["idRef"] != (int?)combined["_ID"] ||
                (int?)check["_nextID"] != (int?)fade["_ID"] || (bool?)Value(fade, "_black") != true ||
                (int?)fade["_nextID"] != (int?)jump["_ID"] || !Callback(jump, "#b9261045"))
                throw new InvalidDataException("Pelica's boarding choice no longer gates the authored black screen and server call.");

            var registry = DialogIds(Path.Combine(gameplay, "DialogIdTable.json"));
            var dialogs = registry["dialogs"]!;
            var options = registry["options"]!;
            var manifest = File.ReadLines(Path.Combine(story, EndfieldStoryGraphs.IndexFile)).Select(JObject.Parse)
                .Where(row => (string?)row["asset_name"] is briefingDialog or boardingDialog or landingDialog)
                .ToDictionary(row => (string)row["asset_name"]!, row => row, StringComparer.Ordinal);
            var boardDialog = Dialog(boardingDialog, [0, 1]);
            var boardGraph = ReadDialogueGraph(story, manifest[boardingDialog]);
            var optionNode = ((JArray)boardGraph["nodes"]!).Single(row => (string?)row["$type"] == "Beyond.Gameplay.DialogTreeOptionNode");
            var optionRows = (JArray)optionNode["_normalOptions"]!;
            var links = ((JArray)boardGraph["connections"]!).Where(row =>
                (string?)row["_sourceNode"]?["$ref"] == (string?)optionNode["$id"]).ToArray();
            if (optionRows.Count != 2 || links.Length != 2 || OptionFinish(0) != 1 || OptionFinish(1) != 0)
                throw new InvalidDataException("Pelica's two boarding choices no longer lead to the authored finishes.");
            var actor = ((JArray)boardGraph["derivedData"]!["actors"]!).Single(row => (string?)row["npcProxyId"] == pelica);
            if ((bool?)actor["useNpcProxy"] != true)
                throw new InvalidDataException("The ship boarding conversation no longer uses Pelica's scene proxy.");

            var proxy = NpcProxyDefinitions(gameplay)["proxies"]![pelica]!;
            var npc = proxy["placement"]!;
            var rawNpc = Data(Path.Combine(gameplay, "NpcProxyTable.json"))["dataTable"]![pelica]!;
            if ((int?)proxy["proxyNumId"] is not int proxyNumber || (string?)npc["levelId"] != source ||
                (int?)npc["createState"] != 0 || (bool?)npc["controlByLevelScript"] != false ||
                proxy["dialogueVariants"] is not JArray { Count: 2 } variants || (string?)variants[1]["dialogId"] != boardingDialog ||
                (bool?)rawNpc["overrideInteractRange"] != false)
                throw new InvalidDataException("Pelica's authored boarding proxy no longer offers the second variant.");

            var (introCenter, introBounds) = LeaderVolume(briefing);
            var (landingCenter, landingBounds) = LeaderVolume(landing);
            var spawn = CommVector(destinationLevel["m_playerInitPos"]);
            var delta = spawn.Zip(landingCenter, (axis, center) => (axis - center) * (axis - center)).Sum();
            var radius = (float)landingBounds["sphere"]!;
            if (delta > radius * radius)
                throw new InvalidDataException("The Wuling scene entry lies outside its authored landing dialogue trigger.");

            return new JObject
            {
                ["route"] = new JObject
                {
                    ["missionId"] = missionId,
                    ["approach"] = approach,
                    ["briefing"] = new JObject
                    {
                        ["questId"] = "e5m1_q#2", ["conditionId"] = "54b4bd5e",
                        ["scriptId"] = briefingScript, ["callback"] = "#33344f11", ["dialogId"] = Dialog(briefingDialog, [0]),
                        ["center"] = new JArray(introCenter), ["bounds"] = introBounds,
                    },
                    ["boarding"] = new JObject
                    {
                        ["questId"] = "e5m1_q#4", ["conditionId"] = "0e708f4e",
                        ["scriptId"] = boardingScript, ["callback"] = "#b9261045", ["dialogId"] = boardDialog,
                        ["boardOptionId"] = OptionId(0), ["declineOptionId"] = OptionId(1),
                        ["proxyId"] = pelica, ["proxyNumId"] = proxyNumber, ["slot"] = 2,
                        ["position"] = new JArray(CommVector(rawNpc["position"])),
                    },
                    ["landing"] = new JObject
                    {
                        ["questId"] = "e5m1_q#6", ["conditionId"] = "0432998f",
                        ["scriptId"] = landingScript, ["callback"] = "#081ca32b", ["dialogId"] = Dialog(landingDialog, [0]),
                        ["center"] = new JArray(landingCenter), ["bounds"] = landingBounds,
                        ["destinationScene"] = 101, ["position"] = new JArray(spawn),
                        ["rotation"] = new JArray(CommVector(destinationLevel["m_playerInitRot"])),
                    },
                    ["firstWalk"] = firstWalk,
                    ["city"] = WulingCity(json, tables, story, mission, dialogs),
                    ["bamboo"] = WulingBamboo(json, story, mission, registry),
                },
            };

            JObject Arrival(int number, string id, string level, int scene, ulong script, int? previous = null)
            {
                var questId = $"{missionId}_q#{number}";
                var quest = mission["questDic"]![questId]!;
                var cond = previous is int predecessor ? Condition(mission, missionId, number, predecessor, "ReachDestination")
                    : (JObject)Only(quest["objectiveList"])!["condition"]!;
                var area = areas[scene.ToString()]?["e5m1_001"];
                var shape = area?["shape"];
                if (!MainCondition(cond, id, "Beyond.Gameplay.ReachDestination, Gameplay.Beyond") ||
                    (string?)Value(cond, "_areaId") != "e5m1_001" || (string?)Value(cond, "_mapId") != level ||
                    (ulong?)area?["subDataParentId"] != script || (bool?)area["activeOnTravelLine"] != false ||
                    (int?)shape?["type"] != 2 || (float?)shape["radius"] is not > 0)
                    throw new InvalidDataException($"The authored Wuling journey arrival for {questId} changed.");
                return new JObject
                {
                    ["questId"] = questId, ["conditionId"] = id, ["sceneId"] = scene,
                    ["center"] = new JArray(CommVector(shape["position"])),
                    ["bounds"] = new JObject { ["sphere"] = (float)shape["radius"]! },
                };
            }

            void VerifyPlaceholder(int quest, int predecessor, string id)
            {
                var condition = Condition(mission, missionId, quest, predecessor, "GameConditionServerPlaceHolder");
                if ((string?)condition["uniqueId"] != id || (int?)Value(condition, "_comparer") != 0 ||
                    (int?)Value(condition, "_progressToCompare") != 1)
                    throw new InvalidDataException($"The Wuling journey action for q#{quest} changed.");
            }

            JToken Script(string level, string layer, ulong id, int maxStage)
            {
                var placement = Data(Path.Combine(json, "LevelData", level, $"{level}_lv_data_sub_{layer}.json"));
                var brief = ((JArray)placement["levelScriptBriefDataDict"]!).OfType<JArray>()
                    .Single(row => (ulong?)row[0] == id)[1];
                var script = Data(Path.Combine(json, "LevelScriptData", level, id + ".json"));
                if ((string?)placement["sceneId"] != level || (int?)brief["levelScriptType"] != 1 ||
                    (int?)brief["maxStage"] != maxStage || (ulong?)script["scriptId"] != id || (int?)script["startType"] != 1)
                    throw new InvalidDataException($"The authored travel script {id} moved from {level}.");
                return script;
            }

            static JObject Action(JToken script, string list, string kind, Func<JObject, bool>? matches = null) =>
                ((JArray)script["actionMap"]!["dataMap"]![list]!).OfType<JObject>().Single(row =>
                    (string?)row["$type"] == "Beyond_Gameplay_Actions_" + kind && (matches == null || matches(row)));

            static bool Callback(JObject row, string id) =>
                (string?)Value(row, "_eventName") == id && (bool?)row["_waitForCallback"] == true &&
                (bool?)row["_withEventArgs"] == false && (bool?)row["_useCustomEvent"] == false;

            static void VerifyLeaderDialogue(JToken script, string dialogue, string callback, bool landing)
            {
                var enter = Action(script, "headerList", "ScriptEvent_OnLeaderEnterTriggerVolume", row =>
                    (int?)Value(row, "_triggerSlotIdFilter") == leaderSlot);
                var stage = Action(script, "getterList", "GetLevelScriptStage", row =>
                    (int?)row["_scriptPtr"]?["paramSource"] == 1002 &&
                    (int?)row["_ID"] == (landing ? 0 : 3));
                var stageZero = Action(script, "getterList", "IntEqual", row =>
                    (int?)row["_ID"] == (int?)enter["_validate"]?["idRef"]);
                var play = Action(script, "actionList", "StartDialogAction", row => (string?)Value(row, "_dialogId") == dialogue);
                var fade = Action(script, "actionList", "BlackScreenFadeIn", row => (int?)row["_ID"] == (int?)play["_nextID"] || !landing);
                var call = Action(script, "actionList", "CallServer", row => Callback(row, callback));
                var connected = landing
                    ? ((JArray)Action(script, "actionList", "Split", row =>
                            (int?)row["_ID"] == (int?)enter["_nextID"])["_idList"]!)
                        .Any(id => (int?)id == (int?)play["_ID"]) && Next(play, fade)
                    : Next(enter, play) && Next(play, Action(script, "actionList", "PlayRemoteComm", row => Next(row, fade)));
                if (!connected || (int?)stageZero["_valueA"]?["idRef"] != (int?)stage["_ID"] ||
                    (int?)Value(stageZero, "_valueB") != 0 ||
                    (bool?)Value(play, "_shouldWaitForFinish") != true ||
                    (bool?)Value(fade, "_blockInput") != true || !Next(fade, call) ||
                    (int?)call["_nextID"] != -1)
                    throw new InvalidDataException($"The authored stage-zero flight sequence for {dialogue} changed.");

                static bool Next(JObject action, JObject next) => (int?)action["_nextID"] == (int?)next["_ID"];
            }

            static (float[] Center, JObject Bounds) LeaderVolume(JToken script)
            {
                var row = ((JArray)script["triggerVolumes"]!).OfType<JArray>().Single(pair => (int?)pair[0] == leaderSlot)[1];
                var shape = Only(row["shapeList"])!;
                var center = CommVector(shape["position"]);
                if ((int?)shape["shapeType"] == 2 && (float?)shape["radius"] is > 0 and float radius)
                    return (center, new JObject { ["sphere"] = radius });
                if ((int?)shape["shapeType"] == 1 && CommVector(shape["rotation"]).All(value => value == 0))
                    return (center, new JObject { ["box"] = new JArray(CommVector(shape["size"]).Select(value => value / 2)) });
                throw new InvalidDataException("The authored flight leader volume has an unsupported shape.");
            }

            int OptionId(int index)
            {
                var row = optionRows.Single(row => ((int?)row["index"] ?? 0) == index);
                return (int?)options[(string)row["_optionId"]!] ??
                    throw new InvalidDataException("Missing wire number for a Pelica boarding choice.");
            }

            int OptionFinish(int index)
            {
                var edges = (JArray)boardGraph["connections"]!;
                var target = (string)links[index]["_targetNode"]!["$ref"]!;
                var nodes = (JArray)boardGraph["nodes"]!;
                // This dialog has only a direct decline and a boarding trunk before its finish.
                for (var i = 0; i < 2; ++i)
                {
                    var node = nodes.Single(row => (string?)row["$id"] == target);
                    if ((string?)node["$type"] == "Beyond.Gameplay.DialogTreeFinishNode")
                        return (int?)node["finishId"] ?? 0;
                    var edge = edges.Single(row => (string?)row["_sourceNode"]?["$ref"] == target);
                    target = (string)edge["_targetNode"]!["$ref"]!;
                }
                throw new InvalidDataException("Unexpected Pelica boarding branch.");
            }

            int Dialog(string name, int[] wanted)
            {
                var graph = ReadDialogueGraph(story, manifest[name]);
                var actual = ((JArray)graph["nodes"]!).Where(node => (string?)node["$type"] == "Beyond.Gameplay.DialogTreeFinishNode")
                    .Select(node => (int?)node["finishId"] ?? 0).Order().ToArray();
                if (!actual.SequenceEqual(wanted) || (int?)dialogs[name] is not int wire)
                    throw new InvalidDataException($"The authored travel conversation {name} changed.");
                return wire;
            }
        }
    }
}
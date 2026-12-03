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
        internal static JObject ValleyRelayTutorial(string json, string guides)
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
            } };

            static JToken? Value(JToken record, string key) => record[key]?["constValue"];
            static bool IsAction(JToken record, string name) => (string?)record["$type"] == "Beyond_Gameplay_Actions_" + name;
            static void Require(bool ready, string subject)
            {
                if (!ready) throw new InvalidDataException($"Valley relay tutorial has a changed {subject}.");
            }
            static string Checkpoint(JToken quest, string predecessor, string area, int target)
            {
                var objective = ((JArray)quest["objectiveList"]!).Single();
                var condition = objective["condition"]!;
                Require((int?)quest["objectiveConditionNum"] == 1 && (string?)quest["rewardId"] == "" &&
                    ((JArray)quest["prevQuestIdList"]!).Values<string>().SequenceEqual(new[] { predecessor }) &&
                    (string?)condition["$type"] == ServerPlaceholder && (int?)Value(condition, "_progressToCompare") == target &&
                    ((JArray)objective["trackingInfoList"]!).Any(info => (string?)info["missionAreaId"] == area),
                    "power transmission objective");
                return (string)condition["uniqueId"]!;
            }
            static JToken Task(JToken task, string type)
            {
                var entry = ((JArray)task["conditionDict"]!).Cast<JArray>().Single();
                var condition = entry[1]["condition"]!;
                Require((bool?)task["needManualCheck"] == false && (bool?)entry[1]["isMainObjective"] == true &&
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

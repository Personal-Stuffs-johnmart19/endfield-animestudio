#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject ValleyOpeningFight(string json, string guides)
        {
            const string level = "map01_lv001", quest = "e1m1_q#01", condition = "d5925bb6";
            const string task = "84c70d03", check = "805b0937", reset = "#c83e15a2";
            const ulong scriptId = 2100020060, slot = 80001;
            const string intro = "guide_battle_team_intro", skill = "guide_battle_team_skill", followUp = "guide_battle_team_skillnext";
            var opening = ValleyOpening(json);
            var actors = opening["actors"]!.Values<ulong>().ToArray();
            var story = Data(Path.Combine(json, "MissionRuntimeAsset", "e1m1.json"));
            var combat = story["questDic"]?[quest];
            var objective = Only(combat?["objectiveList"])?["condition"];
            if ((string?)Only(combat?["prevQuestIdList"]) != (string?)opening["questId"] ||
                (string?)combat?["rewardId"] != "" || (string?)objective?["$type"] != ServerPlaceholder ||
                (string?)objective?["uniqueId"] != condition || (int?)objective?["_progressToCompare"]?["constValue"] != 1)
                throw Changed("quest objective");

            var layer = Data(Path.Combine(json, "LevelData", level, level + "_lv_data_sub_02.json"));
            var brief = (layer["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(pair => (ulong?)pair[0] == scriptId)?[1];
            var properties = (JArray?)brief?["properties"] ?? throw Changed("task properties");
            var counts = properties.SingleOrDefault(x => (string?)x["key"] == $"lt:mp:{task}:{check}");
            var progress = (brief?["propertyIdToKeyMap"] as JArray)?.SingleOrDefault(x => (string?)x[1] == $"lt:p:{task}:{check}");
            var script = Data(Path.Combine(json, "LevelScriptData", level, $"{scriptId}.json"));
            var activation = Only(script["activeShapeList"]);
            var entry = Only(script["triggerVolumes"]);
            var volume = entry?[1];
            var sphere = Only(volume?["shapeList"]);
            var enter = Node("headerList", 43, "ScriptEvent_OnLeaderEnterTriggerVolume", 44);
            if ((int?)brief?["maxStage"] != 3 || (int?)brief?["levelScriptType"] != 1 ||
                !(brief?["refWorldEntityIdList"]?.Values<ulong>().SequenceEqual(actors) ?? false) ||
                (ulong?)Only(counts?["value"]?["valueArray"])?["valueBit64"] != (ulong)actors.Length ||
                (int?)progress?[0] is not (> 0) || (ulong?)script["scriptId"] != scriptId ||
                (int?)script["startType"] != 1 || (int?)enter["_triggerActiveDuring"] != 0 ||
                (ulong?)BppcScriptConstant(enter, "_triggerSlotIdFilter") != slot ||
                (ulong?)entry?[0] != slot || (ulong?)volume?["slotId"] != slot || (int?)volume?["triggerCountLimit"] != 1 ||
                (bool?)volume?["waitSrvRes"] != false || (bool?)volume?["triggerOnPole"] != false ||
                (int?)sphere?["shapeType"] != 2 || (int?)activation?["type"] != 2)
                throw Changed("active leader sphere");

            var taskRow = Only(script["taskMap"]);
            var checkRow = Only(taskRow?[1]?["conditionDict"]);
            var killed = checkRow?[1]?["condition"];
            var targets = BppcScriptConstant(killed, "_enemyIds") as JArray;
            var completed = Node("headerList", 97, "LevelEvent_OnQuestStateChanged", 24);
            var disableWall = Node("actionList", 24, "AirWallEnable", -1);
            var resetEvent = Node("actionList", 91, "CallServer", -1);
            if ((string?)taskRow?[0] != task || (string?)checkRow?[0] != check ||
                (string?)killed?["$type"] != "Beyond_Gameplay_CheckMonsterKilled" || (bool?)killed?["needKillAll"] != true ||
                targets == null || !targets.Select(x => (ulong?)x["logicId"] ?? 0).OrderBy(id => id).SequenceEqual(actors.OrderBy(id => id)) ||
                targets.Any(x => (bool?)x["useSlotId"] != false) ||
                (string?)BppcScriptConstant(completed, "_filtedQuestId") != quest ||
                (int?)BppcScriptConstant(completed, "_filtedNewState") != 3 ||
                (bool?)BppcScriptConstant(disableWall, "_enable") != false ||
                (int?)BppcScriptConstant(Node("headerList", 80, "ScriptEvent_OnScriptStageChanged", 81), "_newStageFilter") != 2 ||
                (float?)BppcScriptConstant(Node("actionList", 82, "SetAtbValue", 83), "_atbValue") != 180 ||
                (bool?)BppcScriptConstant(Node("actionList", 83, "BlockBattleMusic", -1), "_block") != false ||
                (int?)BppcScriptConstant(Node("headerList", 52, "ScriptEvent_OnScriptStageChanged", 53), "_newStageFilter") != 3 ||
                (int?)BppcScriptConstant(Node("actionList", 53, "SetCharSkillButtonActive", -1), "_disabledSkills") != 0 ||
                (string?)BppcScriptConstant(resetEvent, "_eventName") != reset || (bool?)resetEvent["_waitForCallback"] != true)
                throw Changed("death task and local release");

            if ((string?)BppcScriptConstant(Node("actionList", 38, "ManuallyAcceptClientGuideGroup", -1), "_groupId") != intro ||
                (string?)BppcScriptConstant(Node("headerList", 0, "LevelEvent_OnGuideGroupComplete", 1), "_guideIdFilter") != intro ||
                (string?)BppcScriptConstant(Node("actionList", 3, "RaiseCustomScriptEvent", 4), "_eventKey") != "UnLockInput" ||
                (string?)BppcScriptConstant(Node("actionList", 4, "ManuallyStartGuideGroup", -1), "_groupId") != skill ||
                (string?)BppcScriptConstant(Node("actionList", 7, "ManuallyStartGuideGroup", -1), "_groupId") != followUp)
                throw Changed("local guide progression");
            foreach (var group in new[] { intro, skill, followUp })
            {
                foreach (var suffix in group == followUp ? new[] { "" } : new[] { "", "_ct", "_mb" })
                {
                    var name = group + suffix;
                    var path = Directory.EnumerateFiles(guides, name + "_p*.json", SearchOption.AllDirectories).SingleOrDefault()
                        ?? throw Changed($"{name} guide export");
                    var guide = JObject.Parse(File.ReadAllText(path));
                    if ((string?)guide["m_Name"] != name || (string?)guide["groupInfo"]?["id"] != group ||
                        (int?)guide["groupInfo"]?["clientOnly"] != 1 || (int?)guide["guideScope"] != 1)
                        throw Changed($"{name} client-only guide");
                }
            }

            return new JObject
            {
                ["scriptId"] = scriptId, ["slot"] = slot, ["questId"] = quest, ["conditionId"] = condition,
                ["taskId"] = task, ["taskCondition"] = check, ["progressProperty"] = (int)progress![0]!, ["resetEvent"] = reset,
                ["center"] = Vector(sphere?["position"]), ["radius"] = Radius(sphere),
                ["activeCenter"] = Vector(activation?["offset"]), ["activeRadius"] = Radius(activation),
            };

            JToken Node(string list, int id, string kind, int next)
            {
                var node = (script["actionMap"]?["dataMap"]?[list] as JArray)?.SingleOrDefault(x => (int?)x["_ID"] == id);
                return (string?)node?["$type"] == "Beyond_Gameplay_Actions_" + kind && ((int?)node["_nextID"] ?? -1) == next
                    ? node : throw Changed($"action {id}");
            }
            static float Radius(JToken? sphere) => (float?)sphere?["radius"] is float radius && radius > 0 && float.IsFinite(radius)
                ? radius : throw Changed("sphere radius");
            static InvalidDataException Changed(string element) => new($"The authored first Valley IV battle {element} changed.");
        }
    }
}

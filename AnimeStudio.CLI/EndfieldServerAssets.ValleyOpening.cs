#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject ValleyOpening(string json)
        {
            const string level = "map01_lv001", mission = "e1m1", previous = "e1m1_q#46";
            const string quest = "e1m1_q#49", next = "e1m1_q#01", condition = "e33a7358", terminal = "#2e5afaee";
            const ulong scriptId = 2100050031, slot = 80001;
            var actors = new ulong[] { 2100021203, 2100021204 };
            var story = Data(Path.Combine(json, "MissionRuntimeAsset", mission + ".json"));
            var performance = story["questDic"]?[quest];
            var objective = Only(performance?["objectiveList"])?["condition"];
            if ((string?)story["levelId"] != level || (int?)story["missionType"] != 0 ||
                (string?)Only(performance?["prevQuestIdList"]) != previous || (string?)performance?["rewardId"] != "" ||
                (string?)objective?["$type"] != ServerPlaceholder || (string?)objective?["uniqueId"] != condition ||
                (int?)objective?["_comparer"]?["constValue"] != 3 || (int?)objective?["_progressToCompare"]?["constValue"] != 1 ||
                (string?)Only(story["questDic"]?[next]?["prevQuestIdList"]) != quest)
                throw Changed("mission");

            var scene = Data(Path.Combine(json, "LevelData", level, level + "_lv_data_sub_e1m1.json"));
            var brief = (scene["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(pair => (ulong?)pair[0] == scriptId)?[1];
            var script = Data(Path.Combine(json, "LevelScriptData", level, $"{scriptId}.json"));
            var header = Node("headerList", 17, "ScriptEvent_OnLeaderEnterTriggerVolume", 18);
            var activation = Only(script["activeShapeList"]);
            var pair = Only(script["triggerVolumes"]);
            var volume = pair?[1];
            var sphere = Only(volume?["shapeList"]);
            if ((int?)scene["levelIdNum"] != 21 || (string?)scene["sceneId"] != level ||
                (int?)brief?["levelScriptType"] != 1 || !Numbers(brief?["refWorldEntityIdList"], actors) ||
                (ulong?)script["scriptId"] != scriptId || (int?)script["startType"] != 1 ||
                (int?)header["_triggerActiveDuring"] != 0 || (ulong?)BppcScriptConstant(header, "_triggerSlotIdFilter") != slot ||
                (ulong?)pair?[0] != slot || (ulong?)volume?["slotId"] != slot || (int?)volume?["triggerCountLimit"] != 1 ||
                (bool?)volume?["waitSrvRes"] != false || (bool?)volume?["triggerOnPole"] != false ||
                (int?)sphere?["shapeType"] != 2 || (int?)activation?["type"] != 2)
                throw Changed("active leader trigger");

            var movie = Node("actionList", 21, "PlayFmvAction", 22);
            var cinematic = Node("actionList", 27, "PlayCutsceneAction", 28);
            var references = cinematic["_existingEnemy"]?["constValue"] as JArray;
            var callback = Node("actionList", 29, "CallServer", -1);
            var start = Node("actionList", 20, "StartLevelCustomPerformance", 21);
            var exit = Node("actionList", 28, "ExitLevelCustomPerformance", 29);
            if (!Numbers(Node("actionList", 18, "Split", -1)["_idList"], new ulong[] { 19, 20 }) ||
                (bool?)BppcScriptConstant(start, "_allowUnstuck") != false ||
                (string?)BppcScriptConstant(movie, "_moviePath") != "cs_video_e1m1_1" ||
                (bool?)BppcScriptConstant(movie, "_shouldWaitForFinish") != true ||
                (bool?)BppcScriptConstant(Node("actionList", 22, "BlackScreenFadeIn", 23), "_blockInput") != true ||
                !Numbers(Node("actionList", 23, "Split", -1)["_idList"], new ulong[] { 26, 24 }) ||
                (bool?)BppcScriptConstant(Node("actionList", 26, "BlackScreenFadeOut", 27), "_black") != true ||
                (string?)BppcScriptConstant(cinematic, "_cutsceneId") != "cutscene_e1m1_2" ||
                (bool?)BppcScriptConstant(cinematic, "_shouldWaitForFinish") != true ||
                references == null || !references.Select(row => (ulong?)row["logicId"] ?? 0).SequenceEqual(actors) ||
                references.Any(row => (bool?)row["useSlotId"] != false || (ulong?)row["slotId"] != 0) ||
                (int?)exit["_handle"]?["paramSource"] != 100 || (string?)exit["_handle"]?["path"] != (string?)start["_handle"]?["path"] ||
                (string?)BppcScriptConstant(callback, "_eventName") != terminal ||
                (bool?)callback["_waitForCallback"] != true || (bool?)callback["_withEventArgs"] != false || (bool?)callback["_useCustomEvent"] != false)
                throw Changed("presentation");

            var enemyLayer = Data(Path.Combine(json, "LevelData", level, level + "_lv_data_sub_02.json"));
            var enemies = (enemyLayer["enemies"] as JArray) ?? throw Changed("actor layer");
            const string template = "eny_0021_agmelee";
            foreach (var (id, pause) in actors.Zip(new[] { Node("actionList", 24, "PauseEnemyAI", 25), Node("actionList", 25, "PauseEnemyAI", -1) }))
            {
                var actor = enemies.SingleOrDefault(row => (ulong?)row["levelLogicId"] == id);
                if ((string?)actor?["entityDataIdKey"] != template || (int?)actor?["level"] != 1 || (int?)actor?["createState"] != 1 ||
                    (ulong?)actor?["belongLevelScriptId"] != 0 || (bool?)BppcScriptConstant(pause, "_pause") != true ||
                    (ulong?)BppcScriptConstant(pause, "_target")?["logicId"] != id)
                    throw Changed("actor");
            }

            return new JObject
            {
                ["sceneId"] = (int)scene["levelIdNum"]!, ["scriptId"] = scriptId, ["slot"] = slot,
                ["missionId"] = mission, ["previousQuest"] = previous, ["questId"] = quest, ["conditionId"] = condition,
                ["nextQuest"] = next, ["callback"] = terminal, ["actors"] = new JArray(actors), ["template"] = template,
                ["center"] = Vector(sphere?["position"]), ["radius"] = Radius(sphere),
                ["activeCenter"] = Vector(activation?["offset"]), ["activeRadius"] = Radius(activation),
            };

            JToken Node(string list, int id, string kind, int nextId)
            {
                var node = (script["actionMap"]?["dataMap"]?[list] as JArray)?.SingleOrDefault(row => (int?)row["_ID"] == id);
                if ((string?)node?["$type"] != "Beyond_Gameplay_Actions_" + kind || ((int?)node["_nextID"] ?? -1) != nextId)
                    throw Changed($"action {id}");
                return node;
            }

            static bool Numbers(JToken? rows, ulong[] expected) => rows is JArray values && values.Values<ulong>().SequenceEqual(expected);
            static float Radius(JToken? row) => (float?)row?["radius"] is float radius && radius > 0 && float.IsFinite(radius)
                ? radius : throw Changed("sphere radius");
            static InvalidDataException Changed(string part) => new($"The authored first Valley IV {part} changed.");
        }
    }
}

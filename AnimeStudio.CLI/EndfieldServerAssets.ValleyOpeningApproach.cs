#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject ValleyOpeningApproach(string json)
        {
            const string level = "map01_lv001", mission = "e1m1", questId = "e1m1_q#02", previous = "e1m1_q#57";
            const string conditionId = "5df74c0f", areaId = "e1m1_02", callback = "#c14f08f6";
            const ulong scriptId = 2100020063, slot = 80001;
            const int scene = 21;
            var story = Data(Path.Combine(json, "MissionRuntimeAsset", mission + ".json"));
            var quests = story["questDic"];
            var quest = quests?[questId];
            var obj = Only(quest?["objectiveList"]);
            var condition = obj?["condition"];
            var track = Only(obj?["trackingInfoList"]);
            if ((string?)story["levelId"] != level || (int?)story["scope"] != 0 ||
                (string?)quest?["questId"] != questId || (string?)quest?["rewardId"] != "" ||
                (int?)quest?["objectiveConditionNum"] != 1 || (string?)Only(quest?["prevQuestIdList"]) != previous ||
                (int?)quests?[previous]?["objectiveConditionNum"] != 0 ||
                (string?)Only(quests?[previous]?["prevQuestIdList"]) != "e1m1_q#53" ||
                !MainCondition(condition, conditionId, "Beyond.Gameplay.ReachDestination, Gameplay.Beyond") ||
                (string?)condition?["_areaId"]?["constValue"] != areaId || (string?)condition?["_mapId"]?["constValue"] != level ||
                (string?)track?["missionAreaId"] != areaId || (string?)track?["sceneId"] != level)
                throw Changed("mission area condition and prerequisite");

            var area = Data(Path.Combine(json, "GameplayConfig", "MissionAreaTable.json"))["m_areas"]?[scene.ToString()]?[areaId];
            var shape = area?["shape"];
            if ((string?)area?["missionAreaId"] != areaId || (ulong?)area?["subDataParentId"] != 2100050000 ||
                (bool?)area?["activeOnTravelLine"] != false || (int?)shape?["type"] != 1)
                throw Changed("ordinary arrival box");

            var layer = Data(Path.Combine(json, "LevelData", level, level + "_lv_data_sub_02.json"));
            var brief = (layer["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(pair => (ulong?)pair[0] == scriptId)?[1];
            var script = Data(Path.Combine(json, "LevelScriptData", level, scriptId + ".json"));
            var activation = Only(script["activeShapeList"]);
            var entry = (script["triggerVolumes"] as JArray)?.SingleOrDefault(pair => (ulong?)pair[0] == slot)?[1];
            var entryShape = Only(entry?["shapeList"]);
            if ((int?)layer["levelIdNum"] != scene || (int?)brief?["levelScriptType"] != 1 || (int?)brief?["maxStage"] != 2 ||
                (ulong?)script["scriptId"] != scriptId || (int?)script["startType"] != 1 || (int?)activation?["type"] != 1 ||
                (ulong?)entry?["slotId"] != slot || (int?)entry?["triggerCountLimit"] != 1 ||
                (bool?)entry?["waitSrvRes"] != false || (bool?)entry?["triggerOnPole"] != false || (int?)entryShape?["shapeType"] != 1 ||
                !MatchesCall(10, 11, slot, callback) || !MatchesCall(17, 18, 80002, "#3eac84df"))
                throw Changed("manual route and separate one-shot callbacks");

            return new JObject
            {
                ["sceneId"] = scene, ["scriptId"] = scriptId, ["slot"] = slot, ["callback"] = callback,
                ["questId"] = questId, ["conditionId"] = conditionId, ["previousQuestId"] = previous,
                ["active"] = Box(activation, "offset", "eulerAngles"),
                ["entry"] = Box(entryShape, "position", "rotation"),
                ["arrival"] = Box(shape, "position", "eulerAngles"),
            };

            bool MatchesCall(int headerId, int actionId, ulong volume, string name)
            {
                var graph = script["actionMap"]?["dataMap"];
                var header = (graph?["headerList"] as JArray)?.SingleOrDefault(node => (int?)node["_ID"] == headerId);
                var action = (graph?["actionList"] as JArray)?.SingleOrDefault(node => (int?)node["_ID"] == actionId);
                return (string?)header?["$type"] == "Beyond_Gameplay_Actions_ScriptEvent_OnLeaderEnterTriggerVolume" &&
                    (int?)header?["_triggerActiveDuring"] == 0 && (int?)header?["_nextID"] == actionId &&
                    (ulong?)BppcScriptConstant(header, "_triggerSlotIdFilter") == volume &&
                    (string?)action?["$type"] == "Beyond_Gameplay_Actions_CallServer" &&
                    (string?)BppcScriptConstant(action, "_eventName") == name && (bool?)action?["_waitForCallback"] == true &&
                    (bool?)action?["_withEventArgs"] == false && ((int?)action?["_nextID"] ?? -1) == -1;
            }

            static JObject Box(JToken? value, string position, string rotation)
            {
                var angles = CommVector(value?[rotation]);
                var half = CommVector(value?["size"]).Select(n => n * 0.5f).ToArray();
                if (angles.Any(n => n != 0) || half.Any(n => n <= 0)) throw Changed("box bounds");
                return new JObject { ["center"] = new JArray(CommVector(value?[position])), ["half"] = new JArray(half) };
            }

            static InvalidDataException Changed(string part) => new($"The authored Valley opening approach {part} changed.");
        }
    }
}

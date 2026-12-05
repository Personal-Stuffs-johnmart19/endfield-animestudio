#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject OldDamTrail(string jsonDir, string storyDir, string levelId, int scene, JToken quest)
        {
            const ulong scriptId = 42200090002;
            const uint slot = 80001;
            const string dialogue = "dlg_c40m1_13";
            const string conditionId = "49ad1e5f";

            var condition = Only(quest["objectiveList"])?["condition"];
            if (!MainCondition(condition, conditionId, ServerPlaceholder) ||
                (int?)condition?["_comparer"]?["constValue"] != 0 ||
                (int?)condition?["_progressToCompare"]?["constValue"] != 1)
                throw new InvalidDataException("The Old Dam trail placeholder changed.");

            var layer = Data(Path.Combine(jsonDir, "LevelData", levelId, levelId + "_lv_data_sub_c40m1.json"));
            var brief = (layer["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(row => (ulong?)row[0] == scriptId)?[1];
            var script = Data(Path.Combine(jsonDir, "LevelScriptData", levelId, $"{scriptId}.json"));
            var activation = Only(script["activeShapeList"]);
            var volumeRow = Only(script["triggerVolumes"]);
            var volume = volumeRow?[1];
            var shape = Only(volume?["shapeList"]);
            var graph = script["actionMap"]?["dataMap"];
            var header = Only(graph?["headerList"]);
            var action = Only(graph?["actionList"]);

            if ((int?)layer["levelIdNum"] != scene || (string?)layer["sceneId"] != levelId || (int?)brief?["levelScriptType"] != 1 ||
                (int?)brief?["maxStage"] != 1 || (ulong?)script["scriptId"] != scriptId || (int?)script["startType"] != 1 ||
                (int?)activation?["type"] != 2 || (float?)activation?["radius"] is not (> 0) ||
                (uint?)volumeRow?[0] != slot || (uint?)volume?["slotId"] != slot ||
                (string?)volume?["$type"] != "Beyond_Gameplay_LevelScriptTriggerVolumeDataForLeader" ||
                (int?)volume?["triggerCountLimit"] != 1 || (bool?)volume?["triggerOnPole"] != false ||
                (bool?)volume?["waitSrvRes"] != false || (int?)shape?["shapeType"] != 2 || (float?)shape?["radius"] is not (> 0) ||
                (string?)header?["$type"] != "Beyond_Gameplay_Actions_ScriptEvent_OnLeaderEnterTriggerVolume" ||
                (int?)header?["_triggerTarget"] != 0 || (uint?)header?["_triggerSlotIdFilter"]?["constValue"] != slot ||
                (bool?)header?["_validate"]?["constValue"] != true || (int?)header?["_nextID"] != (int?)action?["_ID"] ||
                (string?)action?["$type"] != "Beyond_Gameplay_Actions_StartDialogAction" ||
                (string?)action?["_dialogId"]?["constValue"] != dialogue ||
                (bool?)action?["_shouldWaitForFinish"]?["constValue"] != true || (int?)action?["_nextID"] != -1)
                throw new InvalidDataException("The Old Dam trail leader trigger no longer leads to its authored cinematic.");

            var ids = Path.Combine(jsonDir, "GameplayConfig", "DialogIdTable.json");
            var number = (int?)DialogIds(ids)["dialogs"]?[dialogue] ?? throw new InvalidDataException("The Old Dam trail dialogue lacks a wire ID.");
            var source = File.ReadLines(Path.Combine(storyDir, EndfieldStoryGraphs.IndexFile))
                .Where(line => line.Contains(dialogue, StringComparison.Ordinal)).Select(JObject.Parse)
                .SingleOrDefault(row => (string?)row["asset_name"] == dialogue)
                ?? throw new InvalidDataException("The Old Dam trail dialogue is missing from the AnimeStudio story index.");
            var cinematic = ReadDialogueGraph(storyDir, source);
            var nodes = cinematic["nodes"] as JArray;
            if (number != 4127 || (int?)cinematic["derivedData"]?["_dialogType"] != 2 ||
                nodes is not { Count: 2 } || (string?)nodes[0]?["_actionData"]?["name"] != "dlgtl_c40m1_13_sub_1" ||
                (string?)nodes[1]?["$type"] != "Beyond.Gameplay.DialogTreeFinishNode" ||
                ((int?)nodes[1]?["finishId"] ?? 0) != 0 || ((int?)nodes[1]?["dialogFinishType"] ?? 0) != 0)
                throw new InvalidDataException("The Old Dam trail dialogue no longer has its authored default cinematic finish.");

            return new JObject
            {
                ["scriptId"] = scriptId,
                ["slot"] = slot,
                ["center"] = new JArray(MaymayVector(shape?["position"], "Old Dam trail trigger")),
                ["radius"] = (float)shape!["radius"]!,
                ["activationCenter"] = new JArray(MaymayVector(activation?["offset"], "Old Dam trail activation")),
                ["activationRadius"] = (float)activation!["radius"]!,
                ["dialogId"] = number,
                ["finishId"] = 0,
                ["conditionId"] = conditionId,
            };
        }
    }
}

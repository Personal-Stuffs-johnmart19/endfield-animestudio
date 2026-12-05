#nullable enable
using System;
using System.IO;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject OldDamRainbowApproach(string jsonDir, string storyDir, string levelId, int scene, JToken quest, JToken successor)
        {
            const ulong scriptId = 42200090024;
            const uint slot = 80001;
            const int wireId = 4053;
            const string dialogue = "dlg_c40m1_4";
            const string questId = "c40m1_q#12";
            const string conditionId = "469a251c";
            const string areaId = "c40m1_004";
            var objective = Only(quest["objectiveList"]);
            var condition = objective?["condition"];
            if ((string?)quest["questId"] != questId || (string?)Only(quest["prevQuestIdList"]) != "c40m1_q#8" ||
                (string?)successor["questId"] != "c40m1_q#13" || (string?)Only(successor["prevQuestIdList"]) != questId ||
                !string.IsNullOrEmpty((string?)quest["rewardId"]) || !MainCondition(condition, conditionId, ServerPlaceholder) ||
                (int?)condition?["_comparer"]?["constValue"] != 0 || (int?)condition?["_progressToCompare"]?["constValue"] != 1)
                throw new InvalidDataException("The authored Old Dam approach objective changed.");

            var tracking = Only(objective?["trackingInfoList"]);
            var areas = Data(Path.Combine(jsonDir, "GameplayConfig", "MissionAreaTable.json"));
            var area = areas["m_areas"]?[scene.ToString(System.Globalization.CultureInfo.InvariantCulture)]?[areaId];
            if ((string?)tracking?["missionAreaId"] != areaId || (string?)tracking?["sceneId"] != levelId ||
                (ulong?)area?["subDataParentId"] != 42200090000 || (int?)area?["shape"]?["type"] != 2)
                throw new InvalidDataException("The authored Old Dam approach marker changed.");

            var layer = Data(Path.Combine(jsonDir, "LevelData", levelId, levelId + "_lv_data_sub_c40m1.json"));
            JToken? brief = null;
            foreach (var row in layer["levelScriptBriefDataDict"] as JArray ?? new JArray())
                if ((ulong?)row[0] == scriptId) brief = row[1];
            var script = Data(Path.Combine(jsonDir, "LevelScriptData", levelId, $"{scriptId}.json"));
            var activation = Only(script["activeShapeList"]);
            var shape = OldDamLeaderShape(script, slot, 1, 2);
            if ((int?)layer["levelIdNum"] != scene || (string?)layer["sceneId"] != levelId || (int?)brief?["levelScriptType"] != 1 ||
                (int?)brief?["maxStage"] != 1 || (ulong?)script["scriptId"] != scriptId || (int?)script["startType"] != 1 ||
                (int?)script["endType"] != 1 || (int?)activation?["type"] != 2 || (float?)activation?["radius"] is not (> 0) ||
                (float?)shape["radius"] is not (> 0))
                throw new InvalidDataException("The authored Old Dam approach script registration changed.");

            var graph = script["actionMap"]?["dataMap"];
            var header = Only(graph?["headerList"]);
            var action = Only(graph?["actionList"]);
            if ((string?)header?["$type"] != "Beyond_Gameplay_Actions_ScriptEvent_OnLeaderEnterTriggerVolume" ||
                (uint?)header?["_triggerSlotIdFilter"]?["constValue"] != slot || (int?)header?["_validate"]?["idRef"] != 5 ||
                (int?)header?["_nextID"] != 7 || (int?)action?["_ID"] != 7 ||
                (string?)action?["$type"] != "Beyond_Gameplay_Actions_StartDialogAction" ||
                (string?)action?["_dialogId"]?["constValue"] != dialogue || (int?)action?["_nextID"] != -1 ||
                (bool?)action?["_shouldWaitForFinish"]?["constValue"] != false)
                throw new InvalidDataException("The authored Old Dam arrival trigger no longer starts the broken-path dialogue.");

            if (graph?["getterList"] is not JArray { Count: 2 } getters)
                throw new InvalidDataException("The authored Old Dam approach stage guard is missing.");
            var equals = (int?)getters[0]["_ID"] == 5 ? getters[0] : getters[1];
            var stage = (int?)getters[0]["_ID"] == 4 ? getters[0] : getters[1];
            if ((int?)equals["_ID"] != 5 || (string?)equals["$type"] != "Beyond_Gameplay_Actions_IntEqual" ||
                (int?)equals["_valueA"]?["idRef"] != 4 || (int?)equals["_valueB"]?["constValue"] != 0 ||
                (int?)stage["_ID"] != 4 || (string?)stage["$type"] != "Beyond_Gameplay_Actions_GetLevelScriptStage")
                throw new InvalidDataException("The Old Dam approach dialogue no longer starts at stage zero.");

            JToken? source = null;
            foreach (var line in File.ReadLines(Path.Combine(storyDir, EndfieldStoryGraphs.IndexFile)))
            {
                if (!line.Contains(dialogue, StringComparison.Ordinal)) continue;
                var row = JObject.Parse(line);
                if ((string?)row["asset_name"] == dialogue) source = row;
            }
            if (source is not JObject entry)
                throw new InvalidDataException("The broken-path dialogue is absent from the AnimeStudio story index.");
            var tree = ReadDialogueGraph(storyDir, entry);
            var ids = DialogIds(Path.Combine(jsonDir, "GameplayConfig", "DialogIdTable.json"));
            if ((int?)ids["dialogs"]?[dialogue] != wireId || (int?)tree["derivedData"]?["_dialogType"] != 2 ||
                tree["nodes"] is not JArray { Count: 7 } nodes ||
                (string?)nodes[0]["$type"] != "Beyond.Gameplay.DialogTransitionNode" ||
                (string?)nodes[6]["$type"] != "Beyond.Gameplay.DialogTreeFinishNode" ||
                ((int?)nodes[6]["finishId"] ?? 0) != 0 || ((int?)nodes[6]["dialogFinishType"] ?? 0) != 0)
                throw new InvalidDataException("The authored Old Dam approach dialogue or terminal changed.");
            for (int i = 1; i <= 5; i++)
            {
                var line = (string?)nodes[i]["_actorNodeData"]?["mfTrunkActionData"]?["_trunkId"];
                if (line != $"dlg_c40m1_4_{i + 6:D3}")
                    throw new InvalidDataException("The authored Old Dam approach dialogue sequence changed.");
            }

            var result = OldDamEncounterSphere(shape, slot);
            result["scriptId"] = scriptId;
            result["activationCenter"] = new JArray(MaymayVector(activation?["offset"], "Old Dam approach activation"));
            result["activationRadius"] = (float)activation!["radius"]!;
            result["dialogId"] = wireId;
            result["finishId"] = 0;
            result["conditionId"] = conditionId;
            return result;
        }
    }
}

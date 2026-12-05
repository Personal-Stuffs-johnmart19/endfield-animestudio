#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject OldDamDaPan(string jsonDir, string storyDir, string levelId, int scene, JToken quest)
        {
            const ulong scriptId = 42200090005;
            const uint radioSlot = 80001;
            const uint dialogSlot = 80002;
            const uint patrolSlot = 80003;
            const string callback = "#28f9ea04";
            const string dialogue = "dlg_c40m1_9";
            const string warp = "TpForLs_42200090005_321839fb";
            const string proxy = "dapan_map02_v1d7d0_c40m1dizz";

            var objective = Only(quest["objectiveList"])?["condition"];
            if ((string?)quest["questId"] != "c40m1_q#6" || (string?)Only(quest["prevQuestIdList"]) != "c40m1_q#14" ||
                !MainCondition(objective, "c9ac9073", ServerPlaceholder) || !string.IsNullOrEmpty((string?)quest["rewardId"]) ||
                (int?)objective?["_comparer"]?["constValue"] != 0 || (int?)objective?["_progressToCompare"]?["constValue"] != 1)
                throw new InvalidDataException("The authored Old Dam Da Pan objective changed.");

            var layer = Data(Path.Combine(jsonDir, "LevelData", levelId, levelId + "_lv_data_sub_c40m1.json"));
            var brief = (layer["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(row => (ulong?)row[0] == scriptId)?[1];
            var script = Data(Path.Combine(jsonDir, "LevelScriptData", levelId, $"{scriptId}.json"));
            var activation = Only(script["activeShapeList"]);
            if ((int?)layer["levelIdNum"] != scene || (string?)layer["sceneId"] != levelId ||
                (int?)brief?["levelScriptType"] != 1 || (int?)brief?["maxStage"] != 2 ||
                (ulong?)script["scriptId"] != scriptId || (int?)script["startType"] != 1 || (int?)script["endType"] != 1 ||
                (bool?)script["allowStartOnTravelPole"] != false || (int?)activation?["type"] != 2 ||
                (float?)activation?["radius"] is not (> 0))
                throw new InvalidDataException("The authored Old Dam Da Pan script or activation changed.");

            var graph = script["actionMap"]?["dataMap"];
            var change = Node("actionList", 17);
            var radio3d = Node("actionList", 13);
            var radio = Node("actionList", 14);
            if (!Gate(7, radioSlot, 8, 6, 0) || !IsAction(Node("actionList", 8), "SetBool", 9) ||
                !IsAction(Node("actionList", 9), "ExitFacBuildMode", 10) || !SplitContains(10, 11) ||
                !IsAction(Node("actionList", 11), "WaitForSeconds", 12) || !SplitContains(12, 13) ||
                !IsAction(radio3d, "Play3DRadioAndWait", 14) || (string?)radio3d?["_npcProxyId"]?["constValue"] != proxy ||
                (string?)radio3d?["_radioId"]?["constValue"] != "radio_c40m1_15" ||
                !IsAction(radio, "PlayRadioAndWait", 15) || (string?)radio?["_radioId"]?["constValue"] != "radio_c40m1_32" ||
                !IsAction(Node("actionList", 15), "BlackScreenFadeIn", 16) ||
                !IsAction(Node("actionList", 16), "BlendOutFromCamera", 17) ||
                !IsAction(change, "CallServer", -1) || (string?)change?["_eventName"]?["constValue"] != callback ||
                (bool?)change?["_waitForCallback"] != true || (bool?)change?["_withEventArgs"] != false)
                throw new InvalidDataException("Da Pan's radio no longer leads to the authored stage callback.");

            var cutscene = Node("actionList", 28);
            var validation = Data(Path.Combine(jsonDir, "GameplayConfig", "LevelScriptTeleportValidationDataTable.json"));
            var pos = Pairs(validation["teleportValidationDatas"], warp).SingleOrDefault(row => row.Key == warp).Value;
            if (!Gate(26, dialogSlot, 27, 25, 1) || !IsAction(Node("actionList", 27), "BlackScreenFadeOut", 28) ||
                !IsAction(cutscene, "StartDialogAndTeleportAction", -1) || (string?)cutscene?["_dialogId"]?["constValue"] != dialogue ||
                (string?)cutscene?["teleportId"]?["constValue"] != warp || (int?)pos?["teleportReason"] != 1002 ||
                (string?)pos?["sceneId"] != levelId || (ulong?)pos?["subDataParentId"] != 42200090000)
                throw new InvalidDataException("Da Pan's dialogue no longer leads to its authored same-scene landing.");

            var patrol = Node("headerList", 30);
            if (!LeaderEntry(patrol, patrolSlot, 31) || (int?)patrol?["_validate"]?["idRef"] != -1 ||
                !IsAction(Node("actionList", 31), "WaitForNpcProxyReady", 32) ||
                !IsAction(Node("actionList", 32), "NpcProxyPatrolStart", 33))
                throw new InvalidDataException("Da Pan's independent patrol entry changed.");

            var index = File.ReadLines(Path.Combine(storyDir, EndfieldStoryGraphs.IndexFile))
                .Where(line => line.Contains(dialogue, StringComparison.Ordinal)).Select(JObject.Parse)
                .SingleOrDefault(row => (string?)row["asset_name"] == dialogue)
                ?? throw new InvalidDataException("Da Pan's dialogue is missing from the AnimeStudio story index.");
            var cutsceneTree = ReadDialogueGraph(storyDir, index);
            var nodes = cutsceneTree["nodes"] as JArray;
            var ids = DialogIds(Path.Combine(jsonDir, "GameplayConfig", "DialogIdTable.json"));
            if ((int?)ids["dialogs"]?[dialogue] != 4131 || (int?)cutsceneTree["derivedData"]?["_dialogType"] != 2 ||
                nodes is not { Count: 2 } || (string?)nodes[0]?["_actionData"]?["name"] != "dlgtl_c40m1_9_sub_1" ||
                (string?)nodes[1]?["$type"] != "Beyond.Gameplay.DialogTreeFinishNode" ||
                ((int?)nodes[1]?["finishId"] ?? 0) != 0 || ((int?)nodes[1]?["dialogFinishType"] ?? 0) != 0)
                throw new InvalidDataException("Da Pan's cinematic no longer has its authored default finish.");

            return new JObject
            {
                ["scriptId"] = scriptId,
                ["activationCenter"] = new JArray(MaymayVector(activation?["offset"], "Old Dam Da Pan activation")),
                ["activationRadius"] = (float)activation!["radius"]!,
                ["radio"] = Sphere(radioSlot),
                ["dialog"] = Sphere(dialogSlot),
                ["patrol"] = Sphere(patrolSlot),
                ["radioEvent"] = callback,
                ["teleportId"] = warp,
            };

            JToken? Node(string list, int id) => (graph?[list] as JArray)?.SingleOrDefault(node => (int?)node["_ID"] == id);

            static bool IsAction(JToken? node, string name, int next) =>
                (string?)node?["$type"] == "Beyond_Gameplay_Actions_" + name && (int?)node["_nextID"] == next &&
                (int?)node["scopeMask"] == 1 && (bool?)node["useGraphScope"] == true;

            static bool LeaderEntry(JToken? entry, uint slot, int next) =>
                IsAction(entry, "ScriptEvent_OnLeaderEnterTriggerVolume", next) && (int?)entry?["_triggerTarget"] == 0 &&
                (uint?)entry?["_triggerSlotIdFilter"]?["constValue"] == slot;

            bool SplitContains(int id, int target)
            {
                var node = Node("actionList", id);
                return IsAction(node, "Split", -1) && node?["_idList"] is JArray branches && branches.Values<int>().Contains(target);
            }

            bool Gate(int id, uint slot, int next, int getterId, int stage)
            {
                var entry = Node("headerList", id);
                var getter = Node("getterList", getterId);
                var stageGetterId = (int?)getter?["_valueA"]?["idRef"] ?? -1;
                return LeaderEntry(entry, slot, next) && (int?)entry?["_validate"]?["idRef"] == getterId &&
                    (string?)getter?["$type"] == "Beyond_Gameplay_Actions_IntEqual" && (int?)getter?["_valueB"]?["constValue"] == stage &&
                    (string?)Node("getterList", stageGetterId)?["$type"] == "Beyond_Gameplay_Actions_GetLevelScriptStage";
            }

            JObject Sphere(uint slot) => OldDamEncounterSphere(OldDamLeaderShape(script, slot, 1, 2), slot);
        }
    }
}

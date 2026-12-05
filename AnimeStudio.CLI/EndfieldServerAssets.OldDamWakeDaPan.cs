#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject OldDamWakeDaPan(string jsonDir, string storyDir, string levelId, int scene, JToken quest, JToken nextQuest)
        {
            const string Prefix = "Beyond_Gameplay_Actions_";
            const ulong scriptId = 42200090022;
            const string predecessor = "c40m1_q#6";
            const string conditionId = "50cef463";
            const string proxy = "dapan_map02_v1d7d0_c40m1dizz";
            const string manualEvent = "#854130b9";
            const string hitEvent = "#75cbaee4";
            const string dialogue = "dlg_c40m1_10";
            const string teleportId = "TpForLs_42200090022_fc96803a";
            const uint guideSlot = 80001, dialogSlot = 80002, npcSlot = 80003;
            var objective = Only(quest["objectiveList"])?["condition"];
            if ((string?)quest["questId"] != "c40m1_q#7" || (string?)Only(quest["prevQuestIdList"]) != predecessor ||
                (string?)nextQuest["questId"] != "c40m1_q#8" || (string?)Only(nextQuest["prevQuestIdList"]) != "c40m1_q#7" ||
                !MainCondition(objective, conditionId, ServerPlaceholder) || (int?)objective?["_comparer"]?["constValue"] != 0 ||
                (int?)objective?["_progressToCompare"]?["constValue"] != 1 || !string.IsNullOrEmpty((string?)quest["rewardId"]))
                throw new InvalidDataException("The authored Wake Da Pan objective or its quest edge changed.");

            var abilities = Data(Path.Combine(jsonDir, "GameplayConfig", "TempAbilityActivateConditionTable.json"));
            var branches = abilities["SweetPieDrone"]?["subConditions"] as JArray;
            if (branches?.Any(branch => (int?)branch["conditionOperator"] == 0 && (bool?)branch["reverse"] == false &&
                branch["subConditions"] is JArray { Count: 2 } tests &&
                tests.Any(test => (string?)test["checkLevelId"] == levelId) &&
                tests.Any(test => (string?)test["questId"] == predecessor &&
                    (int?)test["compareOperator"] == 0 && (int?)test["compareTarget"] == 3)) != true)
                throw new InvalidDataException("Old Dam's temporary Honey Waffle ability gate changed.");

            var layer = Data(Path.Combine(jsonDir, "LevelData", levelId, levelId + "_lv_data_sub_c40m1.json"));
            var brief = (layer["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(entry => (ulong?)entry[0] == scriptId)?[1];
            var script = Data(Path.Combine(jsonDir, "LevelScriptData", levelId, $"{scriptId}.json"));
            var activation = Only(script["activeShapeList"]);
            if ((int?)layer["levelIdNum"] != scene || (string?)layer["sceneId"] != levelId || (int?)brief?["levelScriptType"] != 1 ||
                (int?)brief?["maxStage"] != 3 || (int?)script["startType"] != 1 || (int?)script["endType"] != 1 ||
                (ulong?)script["scriptId"] != scriptId || (int?)activation?["type"] != 2 || (float?)activation?["radius"] is not (> 0))
                throw new InvalidDataException("The authored Wake Da Pan activation changed.");

            var graph = script["actionMap"]?["dataMap"];
            var manual = Node("headerList", 38);
            var manualStage = Node("getterList", 37);
            var hit = Node("headerList", 26);
            if (!Leader(9, guideSlot, 10) || !Action(10, "Split", -1) ||
                Node("actionList", 10)?["_idList"] is not JArray split || !split.Values<int>().Contains(11) ||
                !Action(11, "BlendToCameraTransformWithoutBack", 12) || !Action(12, "BlendToCameraTransformWithoutBack", 13) ||
                !Action(13, "BlendOutFromCamera", 14) || !Action(14, "SendLuaEvent", -1) ||
                (string?)Node("actionList", 14)?["_eventName"]?["constValue"] != "SHOW_SWEET_PIE_POPTIPS" ||
                !Is(manual, "LevelEvent_OnCustomEvent", 39) || (string?)manual?["_eventKey"]?["constValue"] != "ON_SWEET_PIE_POPTIPS_MANUALLY_CLOSED" ||
                (int?)manual?["_validate"]?["idRef"] != 37 || (int?)manualStage?["_comparer"]?["constValue"] != 0 ||
                (int?)manualStage?["_valueA"]?["idRef"] != 36 || (int?)manualStage?["_valueB"]?["constValue"] != 0 ||
                (string?)Node("getterList", 36)?["$type"] != Prefix + "GetLevelScriptStage" || !Callback(39, manualEvent))
                throw new InvalidDataException("The authored Waffle guide no longer produces its scoped stage-zero callback.");

            var npcStage = Node("getterList", 28);
            var npcState = Node("actionList", 32);
            if (!Is(hit, "LevelEvent_OnSweetPieHitNpc", 27) || (string?)hit?["_targetProxy"]?["constValue"] != proxy ||
                !Callback(27, hitEvent) || !Leader(29, npcSlot, 30) ||
                (int?)Node("headerList", 29)?["_validate"]?["idRef"] != 28 ||
                (string?)npcStage?["$type"] != Prefix + "CheckLevelScriptStage" || (int?)npcStage?["_comparer"]?["constValue"] != 4 ||
                (int?)npcStage?["_value"]?["constValue"] != 2 || !Is(npcState, "NpcProxySetState", -1) ||
                (string?)npcState?["_targetProxy"]?["constValue"] != proxy || (int?)npcState?["_targetState"]?["constValue"] != 2)
                throw new InvalidDataException("The authored Waffle hit no longer targets Da Pan's waking sequence.");

            var action = Node("actionList", 22);
            var validations = Data(Path.Combine(jsonDir, "GameplayConfig", "LevelScriptTeleportValidationDataTable.json"));
            var landing = Pairs(validations["teleportValidationDatas"], teleportId).SingleOrDefault(row => row.Key == teleportId).Value;
            if (!Leader(17, dialogSlot, 18) || !Action(18, "StartLevelCustomPerformance", 20) ||
                !Action(20, "ExitFacBuildMode", 21) || !Action(21, "WaitForSeconds", 22) ||
                !Is(action, "StartDialogAndTeleportAction", 19) || !Action(19, "ExitLevelCustomPerformance", -1) ||
                (string?)action?["_dialogId"]?["constValue"] != dialogue || (string?)action?["teleportId"]?["constValue"] != teleportId ||
                (int?)landing?["teleportReason"] != 1002 || (string?)landing?["sceneId"] != levelId || (ulong?)landing?["subDataParentId"] != 42200090000)
                throw new InvalidDataException("The authored post-hit dialogue no longer leads to its landing.");

            var index = File.ReadLines(Path.Combine(storyDir, EndfieldStoryGraphs.IndexFile))
                .Where(line => line.Contains(dialogue, StringComparison.Ordinal)).Select(JObject.Parse)
                .SingleOrDefault(row => (string?)row["asset_name"] == dialogue)
                ?? throw new InvalidDataException("Wake Da Pan's dialogue is missing from the AnimeStudio story index.");
            var tree = ReadDialogueGraph(storyDir, index);
            var nodes = tree["nodes"] as JArray;
            var finish = nodes?.SingleOrDefault(node => (string?)node["$type"] == "Beyond.Gameplay.DialogTreeFinishNode");
            var ids = DialogIds(Path.Combine(jsonDir, "GameplayConfig", "DialogIdTable.json"));
            if ((int?)ids["dialogs"]?[dialogue] != 4125 || (int?)tree["derivedData"]?["_dialogType"] != 2 ||
                (string?)nodes?[0]?["_actorNodeData"]?["mfTrunkActionData"]?["_trunkId"] != "dlg_c40m1_10_001" ||
                finish == null || ((int?)finish["finishId"] ?? 0) != 0 || ((int?)finish["dialogFinishType"] ?? 0) != 0)
                throw new InvalidDataException("Wake Da Pan's dialogue finish changed.");

            return new JObject
            {
                ["scriptId"] = scriptId,
                ["questId"] = "c40m1_q#7",
                ["conditionId"] = conditionId,
                ["activationCenter"] = new JArray(MaymayVector(activation?["offset"], "Old Dam Waffle activation")),
                ["activationRadius"] = (float)activation!["radius"]!,
                ["guide"] = OldDamEncounterSphere(OldDamLeaderShape(script, guideSlot, 1, 2), guideSlot),
                ["dialog"] = Box(dialogSlot),
                ["npc"] = Box(npcSlot),
                ["manualEvent"] = manualEvent,
                ["hitEvent"] = hitEvent,
                ["teleportId"] = teleportId,
            };

            JToken? Node(string name, int id) => (graph?[name] as JArray)?.SingleOrDefault(entry => (int?)entry["_ID"] == id);
            static bool Is(JToken? node, string type, int next) =>
                (string?)node?["$type"] == Prefix + type && (int?)node?["_nextID"] == next &&
                (int?)node?["scopeMask"] == 1 && (bool?)node?["useGraphScope"] == true;
            bool Action(int id, string type, int next) => Is(Node("actionList", id), type, next);
            bool Leader(int id, uint slot, int next)
            {
                var header = Node("headerList", id);
                return Is(header, "ScriptEvent_OnLeaderEnterTriggerVolume", next) &&
                    (int?)header?["_triggerTarget"] == 0 && (uint?)header?["_triggerSlotIdFilter"]?["constValue"] == slot;
            }
            bool Callback(int id, string name)
            {
                var node = Node("actionList", id);
                return Is(node, "CallServer", -1) && (string?)node?["_eventName"]?["constValue"] == name &&
                    (bool?)node?["_waitForCallback"] == true && (bool?)node?["_withEventArgs"] == false;
            }
            JObject Box(uint slot)
            {
                var shape = OldDamLeaderShape(script, slot, 1, 1);
                var size = MaymayVector(shape["size"], "Old Dam Wake Da Pan volume size");
                if (size.Any(value => !(value > 0)) || MaymayVector(shape["rotation"], "Old Dam Wake Da Pan rotation").Any(value => value != 0))
                    throw new InvalidDataException($"Wake Da Pan volume {slot} changed shape.");
                return new JObject
                {
                    ["slot"] = slot,
                    ["center"] = new JArray(MaymayVector(shape["position"], "Old Dam Wake Da Pan volume center")),
                    ["half"] = new JArray(size.Select(value => 0.5f * value)),
                };
            }
        }
    }
}

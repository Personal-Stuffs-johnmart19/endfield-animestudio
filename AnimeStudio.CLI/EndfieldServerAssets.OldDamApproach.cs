#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject OldDamApproach(string jsonDir, string levelId, int sceneId)
        {
            const ulong scriptId = 23400330001;
            const ulong radioSlot = 80001;
            const ulong dialogSlot = 80002;
            const string callbackName = "#490cc082";
            const string destination = "TpForLs_23400330001_bf35775e";

            var layer = Data(Path.Combine(jsonDir, "LevelData", levelId, levelId + "_lv_data_sub_c40m1.json"));
            var brief = (layer["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(row =>
                row is JArray { Count: 2 } && (ulong?)row[0] == scriptId)?[1];
            var script = Data(Path.Combine(jsonDir, "LevelScriptData", levelId, $"{scriptId}.json"));
            var activation = Only(script["activeShapeList"]);
            if ((int?)layer["levelIdNum"] != sceneId || (string?)layer["sceneId"] != levelId ||
                (int?)brief?["levelScriptType"] != 1 || (int?)brief?["maxStage"] != 2 ||
                (ulong?)script["scriptId"] != scriptId || (int?)script["startType"] != 1 ||
                (int?)script["endType"] != 1 ||
                (int?)activation?["type"] != 2 || (float?)activation?["radius"] is not (> 0))
                throw new InvalidDataException("The authored Old Dam approach activation or stage lifecycle changed.");

            var graph = script["actionMap"]?["dataMap"];
            var radioGate = Node("headerList", 6);
            var dialogGate = Node("headerList", 31);
            var change = Node("actionList", 23);
            var warp = Node("actionList", 32);
            var teleportTable = Data(Path.Combine(jsonDir, "GameplayConfig", "LevelScriptTeleportValidationDataTable.json"));
            var row = Pairs(teleportTable["teleportValidationDatas"], destination)
                .SingleOrDefault(entry => entry.Key == destination).Value;
            if (!Gate(radioGate, radioSlot, 7, 5, 0) || !Gate(dialogGate, dialogSlot, 32, 30, 1) ||
                !Action(Node("actionList", 7), "SetPlayerGait", 8) ||
                !Action(Node("actionList", 8), "Split", -1) ||
                Node("actionList", 8)?["_idList"] is not JArray branches || !branches.Values<int>().Contains(22) ||
                !Action(Node("actionList", 22), "PlayRadioAndWait", 23) ||
                (string?)Node("actionList", 22)?["_radioId"]?["constValue"] != "radio_c40m1_28" ||
                !Action(change, "CallServer", -1) || (string?)change?["_eventName"]?["constValue"] != callbackName ||
                (bool?)change?["_waitForCallback"] != true || (bool?)change?["_withEventArgs"] != false ||
                !Action(warp, "StartDialogAndTeleportAction", -1) || (string?)warp?["_dialogId"]?["constValue"] != "dlg_c40m1_12" ||
                (string?)warp?["teleportId"]?["constValue"] != destination || (int?)row?["teleportReason"] != 1002 ||
                (string?)row?["sceneId"] != levelId || (ulong?)row?["subDataParentId"] != 23400330000 ||
                !Action(Node("headerList", 35), "ScriptEvent_OnScriptComplete", 36) ||
                !Action(Node("actionList", 51), "ShowChapterPanelWaitForFinish", -1))
                throw new InvalidDataException("The Old Dam radio and dialogue no longer lead to their authored callbacks.");

            return new JObject
            {
                ["scriptId"] = scriptId,
                ["activationCenter"] = new JArray(MaymayVector(activation!["offset"], "Old Dam approach activation")),
                ["activationRadius"] = (float)activation["radius"]!,
                ["radio"] = Volume(radioSlot),
                ["dialog"] = Volume(dialogSlot),
                ["radioEvent"] = callbackName,
                ["teleportId"] = destination,
            };

            JToken? Node(string list, int id) => (graph?[list] as JArray)?.SingleOrDefault(node => (int?)node["_ID"] == id);
            static bool Action(JToken? node, string name, int next) =>
                (string?)node?["$type"] == "Beyond_Gameplay_Actions_" + name && (int?)node["_nextID"] == next &&
                (int?)node["scopeMask"] == 1 && (bool?)node["useGraphScope"] == true;

            bool Gate(JToken? node, ulong slot, int next, int getterId, int stage)
            {
                var getter = Node("getterList", getterId);
                return Action(node, "ScriptEvent_OnLeaderEnterTriggerVolume", next) && (int?)node?["_triggerTarget"] == 0 &&
                    (ulong?)node?["_triggerSlotIdFilter"]?["constValue"] == slot && (int?)node?["_validate"]?["idRef"] == getterId &&
                    (string?)getter?["$type"] == "Beyond_Gameplay_Actions_IntEqual" && (int?)getter?["_valueB"]?["constValue"] == stage;
            }

            JObject Volume(ulong slot)
            {
                var pair = (script["triggerVolumes"] as JArray)?.SingleOrDefault(value => (ulong?)value[0] == slot);
                var volume = pair?[1];
                var shape = Only(volume?["shapeList"]);
                if ((string?)volume?["$type"] != "Beyond_Gameplay_LevelScriptTriggerVolumeDataForLeader" ||
                    (ulong?)volume?["slotId"] != slot || (int?)volume?["triggerCountLimit"] != 1 ||
                    (bool?)volume?["waitSrvRes"] != false || (bool?)volume?["triggerOnPole"] != false ||
                    (int?)shape?["shapeType"] != 2 || (float?)shape?["radius"] is not (> 0))
                    throw new InvalidDataException($"The authored Old Dam approach volume {slot} changed.");
                return new JObject
                {
                    ["slot"] = slot,
                    ["center"] = new JArray(MaymayVector(shape?["position"], "Old Dam approach trigger")),
                    ["radius"] = (float)shape!["radius"]!,
                };
            }
        }
    }
}

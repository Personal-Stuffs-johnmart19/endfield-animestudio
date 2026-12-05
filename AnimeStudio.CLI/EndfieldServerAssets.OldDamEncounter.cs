#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject OldDamEncounter(string jsonDir, string levelId, int scene, JToken quest)
        {
            const ulong id = 42200090004;
            const ulong moduleId = 42200090000;
            const string objectiveId = "8a8566e2";
            const string teleportId = "TpForLs_42200090004_f2de9d1c";
            var condition = Only(quest["objectiveList"])?["condition"];
            if ((string?)quest["questId"] != "c40m1_q#5" || (string?)Only(quest["prevQuestIdList"]) != "c40m1_q#4" ||
                !MainCondition(condition, objectiveId, ServerPlaceholder) || !string.IsNullOrEmpty((string?)quest["rewardId"]) ||
                (int?)condition?["_comparer"]?["constValue"] != 0 || (int?)condition?["_progressToCompare"]?["constValue"] != 1)
                throw new InvalidDataException("The authored Old Dam encounter objective changed.");

            var layer = Data(Path.Combine(jsonDir, "LevelData", levelId, levelId + "_lv_data_sub_c40m1.json"));
            var brief = (layer["levelScriptBriefDataDict"] as JArray)?.Single(row => (ulong?)row[0] == id)[1];
            var script = Data(Path.Combine(jsonDir, "LevelScriptData", levelId, $"{id}.json"));
            var activation = Only(script["activeShapeList"]);
            if ((int?)layer["levelIdNum"] != scene || (string?)layer["sceneId"] != levelId || (int?)brief?["levelScriptType"] != 1 ||
                (int?)brief?["maxStage"] != 2 || (ulong?)script["scriptId"] != id || (int?)script["startType"] != 1 ||
                (int?)activation?["type"] != 2 || (float?)activation?["radius"] is not (> 0))
                throw new InvalidDataException("The authored Old Dam encounter activation changed.");

            string[] flagNames = ["is_enabled", "is_completed", "is_activated", "is_failed", "battle_completed", "pass_first_intro", "battle_task_completed"];
            for (int i = 0; i < flagNames.Length; i++)
            {
                int propertyId = i + 3;
                string key = $"@{moduleId}_{flagNames[i]}";
                var flagId = (brief?["propertyIdToKeyMap"] as JArray)?.SingleOrDefault(item => (int?)item[0] == propertyId);
                var flag = (brief?["properties"] as JArray)?.SingleOrDefault(item => (string?)item["key"] == key)?["value"];
                if ((string?)flagId?[1] != key || (int?)flag?["type"] != 1 ||
                    (int?)Only(flag?["valueArray"])?["valueBit64"] != (i == 0 ? 1 : 0))
                    throw new InvalidDataException($"The authored Old Dam encounter flag {key} changed.");
            }

            var pair = Only(script["modules"]);
            var encounter = pair?[1];
            var battle = encounter?["battlePart"];
            var wall = Only(encounter?["airWallPtrList"]);
            if ((ulong?)pair?[0] != moduleId || (ulong?)encounter?["id"] != moduleId ||
                (string?)encounter?["$type"] != "Beyond_Gameplay_EncounterDataV3" || (int?)encounter?["activateMode"] != 1 ||
                (int?)encounter?["activateModeAlter"] != 0 || (int?)encounter?["spawnerId"] != 0 ||
                (bool?)encounter?["disableWhenCompleted"] != true || (int?)battle?["completeMode"] != 0 ||
                (int?)battle?["completeDelayMode"] != 1 || (float?)battle?["completeDelay"] is not (> 0) ||
                (bool?)battle?["dontHideDeadEnemyWhenComplete"] != true || (bool?)wall?["useSlotId"] != true ||
                (ulong?)wall?["logicId"] != id || (uint?)wall?["slotId"] != 90001)
                throw new InvalidDataException("The authored Old Dam encounter module changed.");
            var airWall = (layer["airWalls"] as JArray)?.Single(row => (ulong?)row["scriptId"] == id && (uint?)row["slotId"] == 90001);
            var wallShape = Only(airWall?["polyLineWalls"]);
            var height = wallShape?["heightRange"];
            if ((bool?)airWall?["defaultOn"] != false || wallShape?["posList"] is not JArray wallPoints || wallPoints.Count < 3 ||
                (float?)height?["x"] is not float minHeight || (float?)height?["y"] is not float maxHeight || !(maxHeight > minHeight))
                throw new InvalidDataException("The Old Dam encounter air wall changed.");

            uint triggerSlot = (uint)encounter!["activateTriggerSlotId"]!;
            uint exitSlot = (uint)battle!["exitTriggerSlotId"]!;
            var trigger = OldDamLeaderShape(script, triggerSlot, 0, 3);
            var exit = OldDamLeaderShape(script, exitSlot, 0, 2);
            var dialog = OldDamLeaderShape(script, 80002, 1, 2);
            var size = MaymayVector(trigger["size"], "Old Dam encounter polygon size");
            var rotation = MaymayVector(trigger["rotation"], "Old Dam encounter polygon rotation");
            var points = trigger["polyLinePoints"] as JArray;
            if (triggerSlot != 80001 || exitSlot != 80003 || points is not { Count: 23 } ||
                size.Any(value => !(value > 0)) || rotation.Any(value => value != 0))
                throw new InvalidDataException("The authored Old Dam encounter polygon changed.");

            var slots = (encounter["enemyList"] as JArray)?.Select(actor =>
                (bool?)actor["useSlotId"] == true && (ulong?)actor["logicId"] == 0 ? (uint)actor["slotId"]! : 0U).ToArray();
            if (slots == null || !slots.SequenceEqual(new uint[] { 30001, 30002, 30003, 30004 }))
                throw new InvalidDataException("The Old Dam encounter no longer has its four authored actors.");
            var actors = new JArray();
            foreach (uint slot in slots)
            {
                var actor = ((JArray)script["enemies"]!).Single(row => (uint?)row[0] == slot)[1];
                if ((ulong?)actor?["belongLevelScriptId"] != id || (string?)actor?["entityDataIdKey"] != "eny_0161_mushshd" ||
                    (int?)actor?["entityType"] != 16 || (int?)actor?["createState"] != 2 || (int?)actor?["level"] != 20 ||
                    (bool?)actor?["respawnable"] != true)
                    throw new InvalidDataException($"The Old Dam encounter actor {slot} changed.");
                actors.Add(new JObject
                {
                    ["slotId"] = slot,
                    ["templateId"] = (string)actor!["entityDataIdKey"]!,
                    ["entityType"] = (int)actor["entityType"]!,
                    ["createState"] = (int)actor["createState"]!,
                    ["level"] = (int)actor["level"]!,
                    ["position"] = new JArray(MaymayVector(actor["position"], "Old Dam encounter actor position")),
                    ["rotation"] = new JArray(MaymayVector(actor["rotation"], "Old Dam encounter actor rotation")),
                });
            }
            var graph = script["actionMap"]?["dataMap"];
            var header = (graph?["headerList"] as JArray)?.Single(node => (int?)node["_ID"] == 7);
            var action = (graph?["actionList"] as JArray)?.Single(node => (int?)node["_ID"] == 8);
            var stage = (graph?["getterList"] as JArray)?.Single(node => (int?)node["_ID"] == 6);
            var table = Data(Path.Combine(jsonDir, "GameplayConfig", "LevelScriptTeleportValidationDataTable.json"));
            var landing = Pairs(table["teleportValidationDatas"], teleportId).SingleOrDefault(row => row.Key == teleportId).Value;
            if ((string?)header?["$type"] != "Beyond_Gameplay_Actions_ScriptEvent_OnLeaderEnterTriggerVolume" ||
                (uint?)header?["_triggerSlotIdFilter"]?["constValue"] != 80002 || (int?)header?["_validate"]?["idRef"] != 6 ||
                (int?)header?["_nextID"] != 8 || (string?)stage?["$type"] != "Beyond_Gameplay_Actions_IntEqual" ||
                (int?)stage?["_valueB"]?["constValue"] != 1 || (string?)action?["$type"] != "Beyond_Gameplay_Actions_StartDialogAndTeleportAction" ||
                (string?)action?["_uid"] != "f2de9d1c" || (string?)action?["_dialogId"]?["constValue"] != "dlg_c40m1_8" ||
                (string?)action?["teleportId"]?["constValue"] != teleportId || (int?)landing?["teleportReason"] != 1002 ||
                (string?)landing?["sceneId"] != levelId || (ulong?)landing?["subDataParentId"] != moduleId)
                throw new InvalidDataException("The Old Dam encounter no longer leads to its authored dialogue landing.");

            return new JObject
            {
                ["questId"] = (string)quest["questId"]!,
                ["conditionId"] = objectiveId,
                ["scriptId"] = id,
                ["activationCenter"] = new JArray(MaymayVector(activation?["offset"], "Old Dam encounter activation")),
                ["activationRadius"] = (float)activation!["radius"]!,
                ["startSlot"] = triggerSlot,
                ["startCenter"] = new JArray(MaymayVector(trigger["position"], "Old Dam encounter polygon origin")),
                ["startHalf"] = new JArray(size.Select(value => value * 0.5f)),
                ["startPolygon"] = new JArray(points.Select(p => new JArray((float)p["x"]!, (float)p["y"]!))),
                ["wall"] = new JObject
                {
                    ["height"] = new JArray(minHeight, maxHeight),
                    ["points"] = new JArray(wallPoints.Select(p => new JArray((float)p["x"]!, (float)p["y"]!))),
                },
                ["exit"] = OldDamEncounterSphere(exit, exitSlot),
                ["dialog"] = OldDamEncounterSphere(dialog, 80002),
                ["completeDelayMs"] = (int)Math.Round((float)battle["completeDelay"]! * 1000.0),
                ["enemies"] = actors,
                ["teleportId"] = teleportId,
            };
        }

        private static JToken OldDamLeaderShape(JToken script, uint slot, int limit, int type)
        {
            var volume = ((JArray)script["triggerVolumes"]!).Single(row => (uint?)row[0] == slot)[1];
            var shape = Only(volume?["shapeList"]);
            if ((uint?)volume?["slotId"] != slot || (string?)volume?["$type"] != "Beyond_Gameplay_LevelScriptTriggerVolumeDataForLeader" ||
                (int?)volume?["triggerCountLimit"] != limit || (bool?)volume?["waitSrvRes"] != false ||
                (bool?)volume?["triggerOnPole"] != false || (int?)shape?["shapeType"] != type)
                throw new InvalidDataException($"The Old Dam encounter leader volume {slot} changed.");
            return shape!;
        }

        private static JObject OldDamEncounterSphere(JToken shape, uint slot)
        {
            if ((float?)shape["radius"] is not (> 0))
                throw new InvalidDataException($"The Old Dam encounter sphere {slot} has no radius.");
            return new JObject
            {
                ["slot"] = slot,
                ["center"] = new JArray(MaymayVector(shape["position"], "Old Dam encounter volume center")),
                ["radius"] = (float)shape["radius"]!,
            };
        }
    }
}

#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject OldDamCrowd(string jsonDir, JToken quest)
        {
            const int scene = 228;
            const string levelId = "map02_lv002";
            const ulong scriptId = 22801240000;
            const uint slot = 40001;
            const string actorTemplate = "int_narrative_empty";
            const string objectiveId = "50afc1c9";
            const string watchNews = "CE_c40m1_WatchNews";
            const string teleportId = "TpForLs_22801240000_0df04922";

            var objective = Only(quest["objectiveList"]);
            var condition = objective?["condition"];
            var tracker = Only(objective?["trackingInfoList"]);
            if (!MainCondition(condition, objectiveId, ServerPlaceholder) || (int?)condition?["_comparer"]?["constValue"] != 0 ||
                (int?)condition?["_progressToCompare"]?["constValue"] != 1 || (string?)tracker?["sceneId"] != levelId)
                throw new InvalidDataException("The Old Dam crowd no longer owns the first quest objective.");

            var layer = Data(Path.Combine(jsonDir, "LevelData", levelId, levelId + "_lv_data_sub_c40m1.json"));
            var brief = (layer["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(row =>
                row is JArray { Count: 2 } && (ulong?)row[0] == scriptId)?[1];
            var script = Data(Path.Combine(jsonDir, "LevelScriptData", levelId, $"{scriptId}.json"));
            var sphere = Only(script["activeShapeList"]);
            var actor = Only(script["interactives"]);
            var pose = actor?[1];
            if ((string?)layer["sceneId"] != levelId || (int?)layer["levelIdNum"] != scene ||
                (int?)brief?["levelScriptType"] != 1 || (int?)brief?["maxStage"] != 1 ||
                (ulong?)script["scriptId"] != scriptId || (int?)script["startType"] != 1 ||
                (int?)sphere?["type"] != 2 || (float?)sphere?["radius"] is not (> 0) ||
                (uint?)actor?[0] != slot || (string?)pose?["entityDataIdKey"] != actorTemplate ||
                (ulong?)pose?["belongLevelScriptId"] != scriptId || (int?)pose?["entityType"] != 32 ||
                (bool?)pose?["isClientOnly"] != false)
                throw new InvalidDataException("The authored Old Dam crowd scene, activation or actor changed.");

            var properties = pose!["componentProperties"] as JArray;
            JToken? Property(int component, string key)
            {
                var table = properties?.SingleOrDefault(row => row is JArray { Count: 2 } && (int?)row[0] == component)?[1];
                return Only((table as JArray)?.SingleOrDefault(row => (string?)row["key"] == key)?["value"]?["valueArray"]);
            }

            var radius = BitConverter.Int32BitsToSingle((int?)Property(0, "radius")?["valueBit64"] ?? 0);
            var graph = script["actionMap"]?["dataMap"];
            var header = Only(graph?["headerList"]);
            var actions = graph?["actionList"] as JArray;
            var node = header;
            foreach (var id in new[] { 5, 12, 13, 14, 15, 16, 6, 7, 8, 9, 10 })
            {
                if ((int?)node?["_nextID"] != id)
                    throw new InvalidDataException("The authored Old Dam crowd performance chain changed.");
                node = actions?.SingleOrDefault(row => (int?)row["_ID"] == id);
            }

            var warp = node;
            var teleportTable = Data(Path.Combine(jsonDir, "GameplayConfig", "LevelScriptTeleportValidationDataTable.json"));
            var rows = teleportTable["teleportValidationDatas"];
            var teleport = Pairs(rows, teleportId).SingleOrDefault(row => row.Key == teleportId).Value;
            if (!(radius > 0 && float.IsFinite(radius)) ||
                (long?)Property(50, "use_level_event_click")?["valueBit64"] != 1 ||
                (string?)Property(50, "level_event_id_click")?["valueString"] != watchNews ||
                (string?)header?["$type"] != "Beyond_Gameplay_Actions_LevelEvent_OnCustomEvent" ||
                (string?)header?["_eventKey"]?["constValue"] != watchNews ||
                (string?)warp?["$type"] != "Beyond_Gameplay_Actions_StartFmvAndTeleportAction" ||
                (string?)warp?["_uid"] != "0df04922" || (int?)warp?["_nextID"] != -1 ||
                (string?)warp?["_fmvId"]?["constValue"] != "cs_video_c40m1_1" ||
                (string?)warp?["teleportId"]?["constValue"] != teleportId || (int?)teleport?["teleportReason"] != 1002 ||
                (string?)teleport?["sceneId"] != levelId || (ulong?)teleport?["subDataParentId"] != scriptId)
                throw new InvalidDataException("The Old Dam crowd click no longer leads to the authored FMV teleport.");

            return new JObject
            {
                ["sceneId"] = scene,
                ["scriptId"] = scriptId,
                ["slot"] = slot,
                ["conditionId"] = objectiveId,
                ["actorTemplate"] = actorTemplate,
                ["actorPosition"] = new JArray(MaymayVector(pose!["position"], "Old Dam crowd position")),
                ["actorRotation"] = new JArray(MaymayVector(pose["rotation"], "Old Dam crowd rotation")),
                ["clickRadius"] = radius,
                ["activationCenter"] = new JArray(MaymayVector(sphere?["offset"], "Old Dam crowd activation")),
                ["activationRadius"] = (float)sphere!["radius"]!,
                ["teleportId"] = teleportId,
            };
        }
    }
}

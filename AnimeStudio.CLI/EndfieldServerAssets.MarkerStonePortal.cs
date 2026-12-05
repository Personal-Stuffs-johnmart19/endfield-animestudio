#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject MarkerStonePortal(string json)
        {
            const string source = "indie_dg008", target = "indie_dg007", templateId = "int_seamless_portal";
            const ulong actorId = 29400020001;
            const string validationId = "TpForMap_ent_29400020001";
            const int scene = 294, reason = 16;
            var level = Data(Path.Combine(json, "LevelData", source, $"{source}_lv_data_sub_01.json"));
            var actor = (level["interactives"] as JArray)?.SingleOrDefault(row => (ulong?)row["levelLogicId"] == actorId);
            if ((string?)level["sceneId"] != source || (int?)level["levelIdNum"] != scene ||
                !(level["autoSpawnedInteractives"] as JArray ?? new JArray()).Values<ulong>().Contains(actorId) ||
                (string?)actor?["entityDataIdKey"] != templateId || (int?)actor?["entityType"] != 32 ||
                (int?)actor?["createState"] != 0 || (ulong?)actor?["belongLevelScriptId"] != 0 ||
                (bool?)actor?["isClientOnly"] != true || (bool?)actor?["isLocked"] != false ||
                actor?["progressLockCondition"] is not { Type: JTokenType.Null })
                throw Invalid("unlocked client portal placement");

            var template = Data(Path.Combine(json, "Interactive", "InteractiveData", $"data_{templateId}.json"));
            var components = template["componentList"] as JArray ?? throw Invalid("portal components");
            var observer = components.SingleOrDefault(node => (string?)node["$type"] == "Beyond_Gameplay_Core_TriggerObserverComponentData")?["propertyList"];
            if (!components.Any(node => (string?)node["$type"] == "Beyond_Gameplay_SeamlessPortalComponentData") ||
                (int?)Scalar(observer, "shape", 3)?["valueBit64"] != 1 ||
                (int?)Scalar(observer, "interactive_direction_check", 1)?["valueBit64"] != 0 ||
                (int?)Scalar(observer, "player_direction_check", 1)?["valueBit64"] != 0 ||
                ReadVector(observer, "center").Any(value => value != 0))
                throw Invalid("centered trigger box");

            var rows = actor!["componentProperties"] as JArray ?? throw Invalid("portal instance overrides");
            var trigger = rows.Single(pair => pair is JArray { Count: 2 } && (int?)pair[0] == 0)[1];
            var portal = rows.Single(pair => pair is JArray { Count: 2 } && (int?)pair[0] == 175)[1];
            var half = ReadVector(trigger, "size").Select(value => value * 0.5f).ToArray();
            if (half.Any(value => !float.IsFinite(value) || value <= 0))
                throw Invalid("portal box dimensions");

            var script = Data(Path.Combine(json, "LevelScriptData", source, $"{actorId}.json"));
            var nodes = script["actionMap"]?["dataMap"];
            var preload = (nodes?["actionList"] as JArray)?.SingleOrDefault(node => (int?)node["_ID"] == 5);
            var entry = (nodes?["headerList"] as JArray)?.SingleOrDefault(node => (int?)node["_ID"] == 4);
            if ((ulong?)script["scriptId"] != actorId ||
                (string?)entry?["$type"] != "Beyond_Gameplay_Actions_ScriptEvent_OnLeaderEnterTriggerVolume" ||
                (int?)entry?["_nextID"] != 5 || (int?)entry?["_triggerSlotIdFilter"]?["constValue"] != 80001 ||
                (string?)preload?["$type"] != "Beyond_Gameplay_Actions_StartSeamlessPortal" ||
                (ulong?)preload?["entity"]?["constValue"]?["logicId"] != actorId)
                throw Invalid("native preload action");

            var validationTable = Path.Combine(json, "GameplayConfig", "MapTeleportValidationDataTable.json");
            var validation = Pairs(Data(validationTable)["teleportValidationDatas"], validationTable)
                .SingleOrDefault(row => row.Key == validationId).Value;
            var targetLevel = Data(Path.Combine(json, "LevelData", target, $"{target}_lv_data.json"));
            var targetScene = (int?)targetLevel["levelIdNum"];
            var validationPosition = Vector(validation?["position"]).Values<float>().ToArray();
            var validationRotation = Vector(validation?["rotationEuler"]).Values<float>().ToArray();
            var sourceRotation = Vector(actor["rotation"]).Values<float>().ToArray();
            if ((string?)validation?["id"] != validationId || (int?)validation?["teleportReason"] != reason ||
                (string?)validation?["sceneId"] != target || (float?)validation?["deviation"] != 0 ||
                (int?)validation?["uiTypeOut"] != 7 || (string?)Scalar(portal, "tp_level_id", 7)?["valueString"] != target ||
                (string?)targetLevel["sceneId"] != target || targetScene != 262 ||
                !validationPosition.SequenceEqual(ReadVector(portal, "tp_position")) ||
                !validationRotation.SequenceEqual(ReadVector(portal, "tp_rotation")) ||
                sourceRotation[0] != 0 || sourceRotation[2] != 0)
                throw Invalid("seamless destination validation");

            return new JObject
            {
                ["validationId"] = validationId, ["reason"] = reason, ["source"] = scene, ["target"] = targetScene,
                ["targetKey"] = target, ["actor"] = actorId, ["template"] = templateId, ["uiType"] = (int?)validation?["uiTypeOut"],
                ["center"] = Vector(actor["position"]), ["yaw"] = sourceRotation[1], ["half"] = new JArray(half),
            };

            static InvalidDataException Invalid(string evidence) => new($"Marker Stone portal has changed its {evidence}.");

            static JToken? Property(JToken? list, string key, int type)
            {
                var value = (list as JArray)?.SingleOrDefault(row => (string?)row["key"] == key)?["value"];
                return (int?)value?["type"] == type ? value?["valueArray"] : null;
            }

            static JToken? Scalar(JToken? list, string key, int type)
                => Property(list, key, type) is JArray { Count: 1 } values ? values[0] : null;

            static float[] ReadVector(JToken? list, string key)
            {
                if (Property(list, key, 11) is not JArray { Count: 3 } values) throw Invalid(key);
                var decoded = values.Select(value => BitConverter.Int32BitsToSingle((int)value["valueBit64"]!)).ToArray();
                return decoded.All(float.IsFinite) ? decoded : throw Invalid(key);
            }
        }
    }
}

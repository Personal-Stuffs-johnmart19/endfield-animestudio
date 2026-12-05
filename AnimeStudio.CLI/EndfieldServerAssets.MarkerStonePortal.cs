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
                ["entry"] = OutdoorEntry(),
                ["camps"] = InteriorCamps(),
                ["waterSwitch"] = WaterSwitch(),
            };

            JObject WaterSwitch()
            {
                const string levelId = "map02_lv004", template = "int_switch_wuling_base";
                const string mission = "e8m1", quest = "e8m1_q#2";
                const ulong actor = 23400133101, scriptId = 23400130002;
                var placementPath = Path.Combine(json, "LevelData", levelId, $"{levelId}_lv_data_sub_02.json");
                var placement = Data(placementPath);
                var row = (placement["interactives"] as JArray)?.SingleOrDefault(node => (ulong?)node["levelLogicId"] == actor);
                var gate = row?["progressLockCondition"];
                if ((string?)placement["sceneId"] != levelId || (int?)placement["levelIdNum"] != 234 ||
                    (string?)row?["entityDataIdKey"] != template || (int?)row?["entityType"] != 32 ||
                    (int?)row?["createState"] != 0 || (ulong?)row?["belongLevelScriptId"] != 0 ||
                    (bool?)row?["isLocked"] != false || (bool?)row?["isClientOnly"] != false ||
                    (string?)gate?["$type"] != "Beyond_Gameplay_SimpleConditionCheckQuestState" ||
                    (string?)gate?["questId"] != quest || (int?)gate?["compareOperator"] != 0 || (int?)gate?["compareTarget"] != 3)
                    throw Invalid("water switch placement and quest gate");

                var switchPath = Path.Combine(json, "Interactive", "InteractiveData", "data_int_switch_wuling.json");
                var definition = Data(switchPath);
                var propertyId = Pairs(definition["propertyKeyToIdMap"], switchPath)
                    .SingleOrDefault(pair => pair.Key == "state").Value;
                if (!(definition["templateVariant"] as JArray ?? new JArray()).Any(pair => (string?)pair[0] == template) ||
                    (int?)propertyId != 2 ||
                    (int?)Scalar(definition["saveProperties"], "state", 3)?["valueBit64"] != 0)
                    throw Invalid("water switch save property");

                var waterScript = Data(Path.Combine(json, "LevelScriptData", levelId, $"{scriptId}.json"));
                var headers = waterScript["actionMap"]?["dataMap"]?["headerList"] as JArray;
                if ((ulong?)waterScript["scriptId"] != scriptId ||
                    headers?.Count(node => (string?)node["$type"] == "Beyond_Gameplay_Actions_EntityEvent_OnSavePropertyChanged" &&
                        (ulong?)node["_targetEntity"]?["constValue"]?["logicId"] == actor &&
                        (string?)node["_propertyKey"]?["constValue"] == "state") != 1)
                    throw Invalid("water switch script observer");

                return new JObject
                {
                    ["scene"] = 234, ["actor"] = actor, ["template"] = template, ["propertyId"] = (int)propertyId!,
                    ["mission"] = mission, ["quest"] = quest,
                };
            }

            JObject InteriorCamps()
            {
                const string missionId = "e8m3", questId = "e8m3_q#1d5";
                ulong[] expected = { 26200000061, 26200000062, 26200000130, 26200000193, 26200000204 };
                var placements = (targetLevel["interactives"] as JArray ?? throw Invalid("interior camps"))
                    .Where(row => (string?)row["entityDataIdKey"] is "int_campfire_v2" or "int_campfire_v2_smaller")
                    .Where(row => (string?)row["progressLockCondition"]?["questId"] == questId)
                    .ToArray();
                var actors = placements.Select(row => (ulong)row["levelLogicId"]!).OrderBy(id => id).ToArray();
                if (!actors.SequenceEqual(expected)) throw Invalid("the five interior camp placements");

                var mission = Data(Path.Combine(json, "MissionRuntimeAsset", missionId + ".json"));
                var objectives = mission["questDic"]?[questId]?["objectiveList"] as JArray;
                var objective = objectives is JArray { Count: 1 } ? objectives[0]?["condition"] : null;
                if (!(mission["mainPathQuests"] as JArray ?? new JArray()).Values<string>().Contains(questId) ||
                    (string?)objective?["$type"] != "Beyond.Gameplay.GameConditionServerPlaceHolder, Gameplay.Beyond" ||
                    (string?)objective?["uniqueId"] != "683a7d83")
                    throw Invalid("interior camp quest definition");

                var markSource = Data(Path.Combine(json, "GameplayConfig", "LevelMapMark.json")) as JContainer
                    ?? throw Invalid("interior camp map marks");
                var marks = markSource.Descendants().OfType<JObject>().Where(row => row.ContainsKey("teleportValidationId")).ToArray();
                var validations = Pairs(Data(validationTable)["teleportValidationDatas"], validationTable)
                    .ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
                foreach (var camp in placements)
                {
                    var actor = (ulong)camp["levelLogicId"]!;
                    var key = $"TpForMap_ent_{actor}";
                    var gate = camp["progressLockCondition"];
                    if ((string?)gate?["$type"] != "Beyond_Gameplay_SimpleConditionCheckQuestState" ||
                        (int?)gate?["compareOperator"] != 0 || (int?)gate?["compareTarget"] != 3 ||
                        (int?)camp["entityType"] != 32 || (bool?)camp["isLocked"] != false ||
                        !validations.TryGetValue(key, out var point) || (string?)point["id"] != key ||
                        (string?)point["sceneId"] != target || (int?)point["teleportReason"] != 2 ||
                        marks.Count(mark => (string?)mark["teleportValidationId"] == key && (ulong?)mark["logicIdGlobal"] == actor) != 1)
                        throw Invalid($"quest-locked map camp {actor}");
                }

                return new JObject { ["mission"] = missionId, ["quest"] = questId, ["actors"] = new JArray(actors) };
            }

            JObject OutdoorEntry()
            {
                const string outdoor = "map02_lv004", exteriorTemplate = "int_loading_portal";
                const ulong exteriorActor = 23400000006;
                const string entryId = "TpForMap_ent_23400000006", mission = "e8m1", quest = "e8m1_q#2";
                var outdoorLevel = Data(Path.Combine(json, "LevelData", outdoor, $"{outdoor}_lv_data.json"));
                var interiorLevel = Data(Path.Combine(json, "LevelData", source, $"{source}_lv_data.json"));
                var entrance = (outdoorLevel["interactives"] as JArray)?.SingleOrDefault(row => (ulong?)row["levelLogicId"] == exteriorActor);
                var condition = entrance?["progressLockCondition"];
                if ((string?)outdoorLevel["sceneId"] != outdoor || (int?)outdoorLevel["levelIdNum"] != 234 ||
                    (string?)interiorLevel["sceneId"] != source || (int?)interiorLevel["levelIdNum"] != scene ||
                    (string?)entrance?["entityDataIdKey"] != exteriorTemplate || (bool?)entrance?["isLocked"] != false ||
                    (int?)entrance?["entityType"] != 32 || (int?)entrance?["createState"] != 0 ||
                    (ulong?)entrance?["belongLevelScriptId"] != 0 || (bool?)entrance?["isClientOnly"] != false ||
                    (string?)condition?["$type"] != "Beyond_Gameplay_SimpleConditionCheckQuestState" ||
                    (string?)condition?["questId"] != quest || (int?)condition?["compareOperator"] != 0 ||
                    (int?)condition?["compareTarget"] != 3)
                    throw Invalid("outdoor quest-locked portal");

                var story = Data(Path.Combine(json, "MissionRuntimeAsset", mission + ".json"));
                var objectives = story["questDic"]?[quest]?["objectiveList"] as JArray;
                var objective = objectives is JArray { Count: 1 } ? objectives[0]?["condition"] : null;
                if (!(story["mainPathQuests"] as JArray ?? new JArray()).Values<string>().Contains(quest) ||
                    (string?)objective?["$type"] != "Beyond.Gameplay.CheckTalkOptionFinish, Gameplay.Beyond" ||
                    (string?)objective?["uniqueId"] != "5448017e" ||
                    (string?)objective?["_dialogId"]?["constValue"] != "dlg_e8m1_4" ||
                    (int?)objective?["_finishId"]?["constValue"] != -1)
                    throw Invalid("outdoor admission dialogue objective");

                var exterior = Data(Path.Combine(json, "Interactive", "InteractiveData", $"data_{exteriorTemplate}.json"));
                var exteriorComponents = exterior["componentList"] as JArray ?? throw Invalid("outdoor portal components");
                var exteriorObserver = exteriorComponents.SingleOrDefault(node =>
                    (string?)node["$type"] == "Beyond_Gameplay_Core_TriggerObserverComponentData")?["propertyList"];
                var loading = exteriorComponents.SingleOrDefault(node =>
                    (string?)node["$type"] == "Beyond_Gameplay_LoadingPortalComponentData")?["propertyList"];
                var entranceOverrides = entrance!["componentProperties"] as JArray ?? throw Invalid("outdoor placement overrides");
                var entranceObserver = entranceOverrides.Single(pair => pair is JArray { Count: 2 } && (int?)pair[0] == 0)[1];
                var click = entranceOverrides.Single(pair => pair is JArray { Count: 2 } && (int?)pair[0] == 50)[1];
                var entrancePortal = entranceOverrides.Single(pair => pair is JArray { Count: 2 } && (int?)pair[0] == 174)[1];
                var radiusBits = (int?)Scalar(entranceObserver, "radius", 5)?["valueBit64"] ?? throw Invalid("outdoor trigger radius");
                var radius = BitConverter.Int32BitsToSingle(radiusBits);
                if (loading == null || !(radius > 0) || !float.IsFinite(radius) ||
                    (int?)Scalar(entranceObserver, "shape", 3)?["valueBit64"] != 2 ||
                    (int?)Scalar(exteriorObserver, "interactive_direction_check", 1)?["valueBit64"] != 0 ||
                    (int?)Scalar(exteriorObserver, "player_direction_check", 1)?["valueBit64"] != 0 ||
                    ReadVector(exteriorObserver, "center").Any(value => value != 0) ||
                    (int?)Scalar(click, "use_level_event_click", 2)?["valueBit64"] != 1 ||
                    (string?)Scalar(click, "level_event_id_click", 8)?["valueString"] != "start_teleport")
                    throw Invalid("outdoor interaction sphere");

                var entryValidation = Pairs(Data(validationTable)["teleportValidationDatas"], validationTable)
                    .SingleOrDefault(row => row.Key == entryId).Value;
                if ((string?)entryValidation?["id"] != entryId || (string?)entryValidation?["sceneId"] != source ||
                    (int?)entryValidation?["teleportReason"] != reason || (float?)entryValidation?["deviation"] != 0 ||
                    (int?)entryValidation?["uiTypeOut"] != 7 ||
                    (string?)Scalar(entrancePortal, "tp_level_id", 7)?["valueString"] != source ||
                    !Vector(entryValidation?["position"]).Values<float>().SequenceEqual(ReadVector(entrancePortal, "tp_position")) ||
                    !Vector(entryValidation?["rotationEuler"]).Values<float>().SequenceEqual(ReadVector(loading, "tp_rotation")))
                    throw Invalid("outdoor seamless landing");

                return new JObject
                {
                    ["validationId"] = entryId, ["source"] = 234, ["target"] = scene, ["targetKey"] = source, ["actor"] = exteriorActor,
                    ["template"] = exteriorTemplate, ["center"] = Vector(entrance["position"]), ["radius"] = radius,
                    ["mission"] = mission, ["quest"] = quest,
                };
            }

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

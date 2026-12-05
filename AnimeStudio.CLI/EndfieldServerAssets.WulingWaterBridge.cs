#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject WulingWaterBridge(string jsonDir)
        {
            const string level = "map02_lv003";
            const string map = "map02";
            const string gate = "e7m1";
            const int sceneId = 233;
            const ulong sourceId = 23300000208;
            const ulong bridgeId = 23300000207;
            const string sourceTemplate = "int_switch_waterstate";
            const string bridgeTemplate = "int_bridge_wuling";

            var scene = Data(Path.Combine(jsonDir, "LevelData", level, level + "_lv_data.json"));
            var settings = Data(Path.Combine(jsonDir, "LevelConfig", level + ".json"));
            if ((int?)scene["levelIdNum"] != sceneId || (string?)scene["sceneId"] != level ||
                (int?)settings["m_idNum"] != sceneId || (string?)settings["m_mapIdStr"] != map)
                throw new InvalidDataException("The Wuling water bridge's placement and map configuration no longer agree.");

            var source = Actor(sourceId, sourceTemplate);
            var bridge = Actor(bridgeId, bridgeTemplate);
            var switchOverrides = (source["componentProperties"] as JArray)?.SingleOrDefault(row => (int?)row[0] == 80)?[1];
            var targets = Property(switchOverrides, "target_list", 14)["valueArray"] as JArray;
            if (targets is not { Count: 1 } || (ulong?)targets[0]?["valueBit64"] != bridgeId)
                throw new InvalidDataException("The Wuling water switch no longer targets this bridge.");

            var sourceData = Template(sourceTemplate);
            var bridgeData = Template(bridgeTemplate);
            var switchProperty = StateProperty(sourceData, "saveProperties", sourceTemplate);
            var bridgeProperty = StateProperty(bridgeData, "allMapSaveProperties", bridgeTemplate);
            var auto = Data(Path.Combine(jsonDir, "GameplayConfig", "AutoNameMapVarTable.json"));
            var owners = (auto["mapVarBelongEntityList"]?[map] as JArray) ?? throw new InvalidDataException("Missing Wuling map variable owners.");
            var index = Enumerable.Range(0, owners.Count).Single(i => (ulong?)owners[i] == bridgeId &&
                (string?)auto["mapVarToEntityPropList"]?[map]?[i] == "state");
            var mapKey = (int?)auto["mapVarIntKeyList"]?[map]?[index] ?? 0;
            if (mapKey <= 0 || (int?)auto["mapVarDefaultValueList"]?[map]?[index] != 0 ||
                (string?)auto["mapVarAutoNameList"]?[map]?[index] != FormattableString.Invariant($"__mapVar_interactive_{bridgeId}_state") ||
                !JToken.DeepEquals(bridge["mapIntKeyList"], new JArray(bridgeProperty, mapKey)))
                throw new InvalidDataException("The Wuling bridge's state no longer matches its authored map variable.");

            return new JObject
            {
                ["sceneId"] = sceneId, ["mapName"] = map, ["missionId"] = gate, ["switchActor"] = sourceId,
                ["switchPropertyId"] = switchProperty, ["bridgeActor"] = bridgeId, ["mapVarKey"] = mapKey,
                ["manual"] = ManualBridge(jsonDir),
            };

            JToken Actor(ulong id, string template)
            {
                var actor = (scene["interactives"] as JArray)?.SingleOrDefault(row => (ulong?)row["levelLogicId"] == id);
                var condition = actor?["progressLockCondition"];
                if (actor == null || (string?)actor["entityDataIdKey"] != template || (int?)actor["entityType"] != 32 ||
                    (bool?)actor["isClientOnly"] != false || (bool?)actor["isLocked"] != false ||
                    (ulong?)actor["belongLevelScriptId"] != 0 || (ulong?)actor["dependencyGroupId"] != bridgeId ||
                    (int?)actor["createState"] != 0 || (string?)condition?["$type"] != "Beyond_Gameplay_SimpleConditionCheckMissionState" ||
                    (int?)condition?["compareOperator"] != 0 || (int?)condition?["compareTarget"] != 3 ||
                    (string?)condition?["missionId"] != gate)
                    throw new InvalidDataException($"Wuling water bridge actor {id} no longer matches its exact placement and mission gate.");
                return actor;
            }

            JToken Template(string template) =>
                Data(Path.Combine(jsonDir, "Interactive", "InteractiveData", $"data_{template}.json"));
        }

        private static JObject ManualBridge(string jsonDir)
        {
            const string level = "map02_lv010";
            const string map = "map02";
            const int sceneId = 379;
            const ulong sourceId = 37900090120;
            const ulong bridgeId = 37900090119;
            const ulong modelOwner = 37900090071;
            const string sourceTemplate = "int_switch_wuling";
            const string bridgeTemplate = "int_bridge_wuling_12m";
            var scene = Data(Path.Combine(jsonDir, "LevelData", level, level + "_lv_data_sub_3.json"));
            var settings = Data(Path.Combine(jsonDir, "LevelConfig", level + ".json"));
            if ((int?)scene["levelIdNum"] != sceneId || (string?)scene["sceneId"] != level ||
                (int?)settings["m_idNum"] != sceneId || (string?)settings["m_mapIdStr"] != map)
                throw new InvalidDataException("The manual Wuling bridge's placement and map configuration no longer agree.");

            var source = Actor(sourceId, sourceTemplate);
            var bridge = Actor(bridgeId, bridgeTemplate);
            var targetList = Property(Overrides(source, 84), "target_list", 14)["valueArray"] as JArray;
            var modelLink = Property(Overrides(bridge, 53), "dynamic_entity_id", 26)["valueArray"];
            var clicks = Property(Overrides(source, 50), "use_level_event_click", 2)["valueArray"] as JArray;
            if (targetList is not { Count: 1 } || (ulong?)targetList[0]["valueBit64"] != bridgeId ||
                (ulong?)Only(modelLink)?["valueBit64"] != modelOwner || clicks is not { Count: 2 } ||
                clicks.Any(entry => (int?)entry["valueBit64"] != 0))
                throw new InvalidDataException("The manual Wuling bridge no longer uses the authored direct switch and model.");

            var sourceData = Data(Path.Combine(jsonDir, "Interactive", "InteractiveData", $"data_{sourceTemplate}.json"));
            var bridgeData = Data(Path.Combine(jsonDir, "Interactive", "InteractiveData", "data_int_bridge_wuling.json"));
            var observer = (sourceData["componentList"] as JArray)?.SingleOrDefault(row =>
                (string?)row["$type"] == "Beyond_Gameplay_Core_TriggerObserverComponentData")?["propertyList"];
            if ((int?)Only(Property(observer, "shape", 3)["valueArray"])?["valueBit64"] != 2 ||
                (int?)Only(Property(observer, "interactive_direction_check", 1)["valueArray"])?["valueBit64"] != 0 ||
                (int?)Only(Property(observer, "player_direction_check", 1)["valueArray"])?["valueBit64"] != 0 ||
                ((JArray?)Overrides(source, 0))?.Any(row => (string?)row["key"] is "shape" or "radius" or "center") == true)
                throw new InvalidDataException("The manual Wuling switch no longer uses its authored spherical trigger.");
            var offset = Property(observer, "center", 11)["valueArray"] as JArray;
            var radius = Number(Only(Property(observer, "radius", 5)["valueArray"]));
            if (offset is not { Count: 3 } || Number(offset[0]) != 0 || Number(offset[2]) != 0 ||
                !float.IsFinite(radius) || radius <= 0 ||
                (float?)source["rotation"]?["x"] != 0 || (float?)source["rotation"]?["z"] != 0 ||
                MaymayVector(source["scale"], "manual bridge switch scale").Any(value => value != 1))
                throw new InvalidDataException("The manual Wuling switch trigger needs a changed coordinate transform.");
            var position = MaymayVector(source["position"], "manual bridge switch position");
            position[1] += Number(offset[1]);

            var switchProperty = StateProperty(sourceData, "saveProperties", sourceTemplate);
            var bridgeProperty = StateProperty(bridgeData, "allMapSaveProperties", "int_bridge_wuling");
            var variant = Pairs(bridgeData["templateVariant"], bridgeTemplate).Single(pair => pair.Key == bridgeTemplate).Value;
            if (variant["mapVarDiff"] is not JArray { Count: 0 })
                throw new InvalidDataException("The manual bridge variant changes its inherited map state.");
            var auto = Data(Path.Combine(jsonDir, "GameplayConfig", "AutoNameMapVarTable.json"));
            var owners = (auto["mapVarBelongEntityList"]?[map] as JArray) ?? throw new InvalidDataException("Missing Wuling map variable owners.");
            var index = Enumerable.Range(0, owners.Count).Single(i => (ulong?)owners[i] == bridgeId &&
                (string?)auto["mapVarToEntityPropList"]?[map]?[i] == "state");
            var mapKey = (int?)auto["mapVarIntKeyList"]?[map]?[index] ?? 0;
            if (mapKey <= 0 || (int?)auto["mapVarDefaultValueList"]?[map]?[index] != 0 ||
                (string?)auto["mapVarAutoNameList"]?[map]?[index] != FormattableString.Invariant($"__mapVar_interactive_{bridgeId}_state") ||
                !JToken.DeepEquals(bridge["mapIntKeyList"], new JArray(bridgeProperty, mapKey)))
                throw new InvalidDataException("The manual Wuling bridge no longer matches its authored map variable.");

            return new JObject
            {
                ["sceneId"] = sceneId, ["mapName"] = map, ["switchActor"] = sourceId,
                ["switchPropertyId"] = switchProperty, ["bridgeActor"] = bridgeId, ["mapVarKey"] = mapKey,
                ["center"] = new JArray(position), ["radius"] = radius,
            };

            JToken Actor(ulong id, string template)
            {
                var actor = (scene["interactives"] as JArray)?.SingleOrDefault(row => (ulong?)row["levelLogicId"] == id);
                if (actor == null || (string?)actor["entityDataIdKey"] != template || (int?)actor["entityType"] != 32 ||
                    (bool?)actor["isClientOnly"] != false || (bool?)actor["isLocked"] != false ||
                    (ulong?)actor["belongLevelScriptId"] != 0 || (ulong?)actor["dependencyGroupId"] != bridgeId ||
                    (int?)actor["createState"] != 0 || actor["progressLockCondition"]?.Type != JTokenType.Null)
                    throw new InvalidDataException($"Manual Wuling bridge actor {id} no longer matches its placed owner.");
                return actor;
            }

            static JToken? Overrides(JToken actor, int component) =>
                (actor["componentProperties"] as JArray)?.SingleOrDefault(row => (int?)row[0] == component)?[1];

            static float Number(JToken? token) => BitConverter.Int32BitsToSingle((int?)token?["valueBit64"] ??
                throw new InvalidDataException("Missing float bits in the manual Wuling bridge trigger."));
        }

        private static int StateProperty(JToken template, string list, string id)
        {
            var value = Property(template[list], "state", 3);
            if ((int?)Only(value["valueArray"])?["valueBit64"] != 0)
                throw new InvalidDataException($"Wuling bridge template {id} no longer starts at state zero.");
            return (int)Pairs(template["propertyKeyToIdMap"], id).Single(pair => pair.Key == "state").Value;
        }

        private static JToken Property(JToken? list, string key, int type)
        {
            var value = (list as JArray)?.SingleOrDefault(row => (string?)row["key"] == key)?["value"];
            if (value == null || (int?)value["type"] != type)
                throw new InvalidDataException($"Wuling bridge property {key} no longer has the authored type.");
            return value;
        }
    }
}

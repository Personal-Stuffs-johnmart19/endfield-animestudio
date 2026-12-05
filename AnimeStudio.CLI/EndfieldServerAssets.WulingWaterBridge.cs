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

            static int StateProperty(JToken template, string list, string id)
            {
                var value = Property(template[list], "state", 3);
                if ((int?)Only(value["valueArray"])?["valueBit64"] != 0)
                    throw new InvalidDataException($"Wuling bridge template {id} no longer starts at state zero.");
                return (int)Pairs(template["propertyKeyToIdMap"], id).Single(pair => pair.Key == "state").Value;
            }

            static JToken Property(JToken? list, string key, int type)
            {
                var value = (list as JArray)?.SingleOrDefault(row => (string?)row["key"] == key)?["value"];
                if (value == null || (int?)value["type"] != type)
                    throw new InvalidDataException($"Wuling bridge property {key} no longer has the authored type.");
                return value;
            }
        }
    }
}

#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject ValleyPressurePlate(string jsonDir)
        {
            const int sceneId = 21;
            const ulong plateId = 2100010060;
            const ulong platformId = 2100010042;
            const string level = "map01_lv001";
            const string mission = "e2m5";
            const string plateTemplate = "int_switch_for_box_game";
            const string platformTemplate = "int_telescopic";
            var data = Data(Path.Combine(jsonDir, "LevelData", level, level + "_lv_data_sub_01.json"));
            if ((int?)data["levelIdNum"] != sceneId || (string?)data["sceneId"] != level)
                throw new InvalidDataException("The Valley pressure plate no longer belongs to the authored scene.");
            var plate = Actor(plateId, plateTemplate);
            var platform = Actor(platformId, platformTemplate);
            Actor(2100010057, "int_box_for_box_game");
            var component = (plate["componentProperties"] as JArray)?.SingleOrDefault(row => (int?)row[0] == 26)?[1];
            var targets = Value(component, "target_list", 14) as JArray;
            if (targets is not { Count: 1 } || (ulong?)targets[0]["valueBit64"] != platformId ||
                (int?)Only(Value(plate["properties"], "is_locked", 1))?["valueBit64"] != 0 ||
                (int?)Only(Value(platform["properties"], "pieces", 3))?["valueBit64"] != 3)
                throw new InvalidDataException("The Valley plate or its telescopic platform no longer matches the authored link.");
            ValidateState(plate, plateTemplate);
            ValidateState(platform, platformTemplate);
            return new JObject
            {
                ["sceneId"] = sceneId, ["missionId"] = mission, ["plateActor"] = plateId, ["platformActor"] = platformId,
                ["manual"] = ValleyManualPlatform(jsonDir)
            };

            JToken Actor(ulong id, string template)
            {
                var actor = (data["interactives"] as JArray)?.SingleOrDefault(row => (ulong?)row["levelLogicId"] == id);
                var condition = actor?["progressLockCondition"];
                if (actor == null || (string?)actor["entityDataIdKey"] != template || (int?)actor["entityType"] != 32 ||
                    (bool?)actor["isClientOnly"] != false || (bool?)actor["isLocked"] != false ||
                    (ulong?)actor["belongLevelScriptId"] != 0 || (int?)actor["createState"] != 0 ||
                    actor["mapIntKeyList"]?.Type != JTokenType.Null ||
                    (string?)condition?["$type"] != "Beyond_Gameplay_SimpleConditionCheckMissionState" ||
                    (int?)condition?["compareOperator"] != 0 || (int?)condition?["compareTarget"] != 3 ||
                    (string?)condition?["missionId"] != mission)
                    throw new InvalidDataException($"Valley pressure plate actor {id} no longer matches its placement or progress gate.");
                return actor;
            }

            void ValidateState(JToken actor, string template)
            {
                var definition = Data(Path.Combine(jsonDir, "Interactive", "InteractiveData", $"data_{template}.json"));
                if ((int?)Only(Value(actor["properties"], "state", 3))?["valueBit64"] != 0 ||
                    (int?)Only(Value(definition["saveProperties"], "state", 3))?["valueBit64"] != 0 ||
                    (int)Pairs(definition["propertyKeyToIdMap"], template).Single(pair => pair.Key == "state").Value != 1)
                    throw new InvalidDataException($"Valley plate actor template {template} no longer uses saved state key 1.");
            }

            static JToken? Value(JToken? list, string key, int type)
            {
                var value = (list as JArray)?.SingleOrDefault(row => (string?)row["key"] == key)?["value"];
                return value != null && (int?)value["type"] == type ? value["valueArray"] : null;
            }
        }

        private static JObject ValleyManualPlatform(string jsonDir)
        {
            const int sceneId = 2;
            const ulong switchId = 200001268;
            const ulong platformId = 200001267;
            const string level = "map01_lv002";
            const string mission = "e1m4";
            const string switchTemplate = "int_switch_common";
            const string platformTemplate = "int_telescopic";
            var data = Data(Path.Combine(jsonDir, "LevelData", level, level + "_lv_data.json"));
            if ((int?)data["levelIdNum"] != sceneId || (string?)data["sceneId"] != level)
                throw new InvalidDataException("The Valley manual platform no longer belongs to the authored scene.");
            var source = Actor(switchId, switchTemplate, 2);
            Actor(platformId, platformTemplate, 1);
            var definition = Data(Path.Combine(jsonDir, "Interactive", "InteractiveData", $"data_{switchTemplate}.json"));
            var component = Component(source, 156);
            var target = Only(Values(component, "target_list", 14));
            var levelEvents = Values(Component(source, 50), "use_level_event_click", 2);
            var switchSettings = DefinitionComponent("Beyond_Gameplay_Core_InteractiveSwitchCommonNoElectricComponentData");
            if ((ulong?)target?["valueBit64"] != platformId ||
                (int?)Only(Values(source["properties"], "is_locked", 1))?["valueBit64"] != 0 ||
                (int?)Only(Values(definition["configProperties"], "use_electric", 1))?["valueBit64"] != 0 ||
                (int)Pairs(definition["propertyKeyToIdMap"], switchTemplate).Single(pair => pair.Key == "is_locked").Value != 3 ||
                (int?)Only(Values(switchSettings, "is_do_once", 1))?["valueBit64"] != 0 ||
                (string?)Only(Values(switchSettings, "submit_id", 7))?["valueString"] != "" ||
                levelEvents is not { Count: 3 } || levelEvents.Any(row => (int?)row["valueBit64"] != 0))
                throw new InvalidDataException("The Valley manual switch no longer drives only its authored telescopic platform.");

            var trigger = DefinitionComponent("Beyond_Gameplay_Core_TriggerObserverComponentData");
            var centerOffset = Values(trigger, "center", 11);
            if ((int?)Only(Values(trigger, "shape", 3))?["valueBit64"] != 2 ||
                (int?)Only(Values(trigger, "interactive_direction_check", 1))?["valueBit64"] != 0 ||
                (int?)Only(Values(trigger, "player_direction_check", 1))?["valueBit64"] != 0 ||
                centerOffset is not { Count: 3 } || (int?)centerOffset[0]["valueBit64"] != 0 ||
                (int?)centerOffset[2]["valueBit64"] != 0 || (float?)source["rotation"]?["x"] != 0 ||
                (float?)source["rotation"]?["z"] != 0 || new[] { "x", "y", "z" }.Any(axis => (float?)source["scale"]?[axis] != 1))
                throw new InvalidDataException("The Valley manual switch no longer has an undirected sphere at a vertical offset.");
            var radius = FloatValue(Only(Values(trigger, "radius", 5)));
            var position = source["position"] ?? throw new InvalidDataException("Missing Valley manual switch position.");
            var center = new[] { (float)position["x"]!, (float)position["y"]! + FloatValue(centerOffset[1]), (float)position["z"]! };
            if (radius <= 0 || center.Any(value => !float.IsFinite(value)))
                throw new InvalidDataException("Invalid Valley manual switch sphere.");
            return new JObject
            {
                ["sceneId"] = sceneId, ["missionId"] = mission, ["switchActor"] = switchId,
                ["platformActor"] = platformId, ["center"] = new JArray(center), ["radius"] = radius
            };

            JToken Actor(ulong id, string template, int stateKey)
            {
                var actor = (data["interactives"] as JArray)?.SingleOrDefault(row => (ulong?)row["levelLogicId"] == id);
                var condition = actor?["progressLockCondition"];
                if (actor == null || (string?)actor["entityDataIdKey"] != template || (int?)actor["entityType"] != 32 ||
                    (bool?)actor["isClientOnly"] != false || (bool?)actor["isLocked"] != false ||
                    (ulong?)actor["belongLevelScriptId"] != 0 || (int?)actor["createState"] != 0 ||
                    (ulong?)actor["dependencyGroupId"] != platformId || actor["mapIntKeyList"]?.Type != JTokenType.Null ||
                    (string?)condition?["$type"] != "Beyond_Gameplay_SimpleConditionCheckMissionState" ||
                    (int?)condition?["compareOperator"] != 0 || (int?)condition?["compareTarget"] != 3 ||
                    (string?)condition?["missionId"] != mission ||
                    (int?)Only(Values(actor["properties"], "state", 3))?["valueBit64"] != 0)
                    throw new InvalidDataException($"Valley manual platform actor {id} no longer matches its authored placement.");
                var saved = Data(Path.Combine(jsonDir, "Interactive", "InteractiveData", $"data_{template}.json"));
                if ((int?)Only(Values(saved["saveProperties"], "state", 3))?["valueBit64"] != 0 ||
                    (int)Pairs(saved["propertyKeyToIdMap"], template).Single(pair => pair.Key == "state").Value != stateKey)
                    throw new InvalidDataException($"Valley manual platform actor {id} changed saved state keys.");
                return actor;
            }

            JToken? DefinitionComponent(string type) =>
                (definition["componentList"] as JArray)?.SingleOrDefault(row => (string?)row["$type"] == type)?["propertyList"];

            static JToken? Component(JToken actor, int id) =>
                (actor["componentProperties"] as JArray)?.SingleOrDefault(row => (int?)row[0] == id)?[1];

            static JArray? Values(JToken? list, string key, int type)
            {
                var value = (list as JArray)?.SingleOrDefault(row => (string?)row["key"] == key)?["value"];
                return value != null && (int?)value["type"] == type ? value["valueArray"] as JArray : null;
            }

            static float FloatValue(JToken? row)
            {
                var bits = (int?)row?["valueBit64"] ?? throw new InvalidDataException("Missing Valley manual switch sphere value.");
                var value = BitConverter.Int32BitsToSingle(bits);
                return float.IsFinite(value) ? value : throw new InvalidDataException("Non-finite Valley manual switch sphere value.");
            }
        }
    }
}

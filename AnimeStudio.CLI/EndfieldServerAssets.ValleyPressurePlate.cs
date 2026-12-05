#nullable enable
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
            return new JObject { ["sceneId"] = sceneId, ["missionId"] = mission, ["plateActor"] = plateId, ["platformActor"] = platformId };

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
    }
}

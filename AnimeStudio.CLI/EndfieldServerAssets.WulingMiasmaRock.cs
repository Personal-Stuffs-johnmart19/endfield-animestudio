#nullable enable
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject WulingMiasmaRock(string jsonDir)
        {
            const int sceneId = 231;
            const string level = "map02_lv008";
            const string mission = "e11m1";
            const ulong actorId = 23100240080;
            const ulong groupId = 23100240044;
            const string template = "int_destructible_physics_miasma_rock";
            var data = Data(Path.Combine(jsonDir, "LevelData", level, level + "_lv_data_sub_lv_data04.json"));
            var actors = data["interactives"] as JArray;
            var actor = actors?.SingleOrDefault(row => (ulong?)row["levelLogicId"] == actorId);
            var group = actors?.SingleOrDefault(row => (ulong?)row["levelLogicId"] == groupId);
            var condition = actor?["progressLockCondition"];
            if ((int?)data["levelIdNum"] != sceneId || (string?)data["sceneId"] != level ||
                actor == null || (string?)actor["entityDataIdKey"] != template || (int?)actor["entityType"] != 32 ||
                (bool?)actor["isClientOnly"] != false || (bool?)actor["isLocked"] != false ||
                (ulong?)actor["belongLevelScriptId"] != 0 || (int?)actor["createState"] != 0 ||
                (ulong?)actor["dependencyGroupId"] != groupId || (string?)group?["entityDataIdKey"] != "int_aether_energy_lock" ||
                (string?)condition?["$type"] != "Beyond_Gameplay_SimpleConditionCheckMissionState" ||
                (int?)condition?["compareOperator"] != 0 || (int?)condition?["compareTarget"] != 3 ||
                (string?)condition?["missionId"] != mission)
                throw new InvalidDataException("The North Wuling Miasma rock changed placement, ownership or progress gate.");

            var definition = Data(Path.Combine(jsonDir, "Interactive", "InteractiveData", $"data_{template}.json"));
            var component = (definition["componentList"] as JArray)?.SingleOrDefault(row =>
                (string?)row["$type"] == "Beyond_Gameplay_Core_InteractCommonTwoStateComponentData")?["propertyList"];
            if (Number(definition["saveProperties"], "state", 3) != 0 ||
                (int)Pairs(definition["propertyKeyToIdMap"], template).Single(pair => pair.Key == "state").Value != 1 ||
                Number(definition["configProperties"], "allow_bomb", 1) != 1 ||
                Number(definition["configProperties"], "allow_physical", 1) != 0 ||
                Number(component, "destroy_self", 1) != 1)
                throw new InvalidDataException("The Wuling rock no longer uses a bomb-only, destructive binary state.");

            var throwSkill = Data(Path.Combine(jsonDir, "SkillData", "common_character_throw.json"));
            var reach = Blackboard("select_radius") + Blackboard("radius");
            var position = actor["position"] ?? throw new InvalidDataException("Missing Wuling rock position.");
            var point = new[] { (float)position["x"]!, (float)position["y"]!, (float)position["z"]! };
            if (point.Any(value => !float.IsFinite(value)) || !double.IsFinite(reach) || reach <= 0)
                throw new InvalidDataException("Invalid Wuling rock or throw bounds.");
            return new JObject
            {
                ["sceneId"] = sceneId, ["actorId"] = actorId, ["missionId"] = mission, ["position"] = new JArray(point), ["reach"] = reach
            };

            double Blackboard(string key)
            {
                var row = (throwSkill["blackboard"] as JArray)?.SingleOrDefault(item => (string?)item["key"] == key);
                double? value = (double?)row?["valueDouble"];
                if ((bool?)row?["isDynamic"] != false || value is not > 0 || !double.IsFinite(value.Value))
                    throw new InvalidDataException($"The common throw no longer has a fixed {key}.");
                return value.Value;
            }

            static int? Number(JToken? list, string key, int type)
            {
                var value = (list as JArray)?.SingleOrDefault(row => (string?)row["key"] == key)?["value"];
                return (int?)value?["type"] == type ? (int?)Only(value?["valueArray"])?["valueBit64"] : null;
            }
        }
    }
}

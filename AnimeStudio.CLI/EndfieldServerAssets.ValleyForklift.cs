#nullable enable
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject ValleyForklift(string jsonDir)
        {
            const string level = "map01_lv001";
            const int sceneId = 21;
            const ulong actorId = 2100010233;
            const string template = "int_forklift";
            const string mission = "e1m1";
            const string quest = "e1m1_q#46";
            var data = Data(Path.Combine(jsonDir, "LevelData", level, level + "_lv_data_sub_01.json"));
            var actor = (data["interactives"] as JArray)?.SingleOrDefault(row => (ulong?)row["levelLogicId"] == actorId);
            var condition = actor?["progressLockCondition"];
            if ((int?)data["levelIdNum"] != sceneId || (string?)data["sceneId"] != level ||
                actor == null || (string?)actor["entityDataIdKey"] != template || (int?)actor["entityType"] != 32 ||
                (bool?)actor["isClientOnly"] != false || (bool?)actor["isLocked"] != false ||
                (ulong?)actor["belongLevelScriptId"] != 0 || (int?)actor["createState"] != 0 ||
                actor["mapIntKeyList"]?.Type != JTokenType.Null ||
                (string?)condition?["$type"] != "Beyond_Gameplay_SimpleConditionCheckQuestState" ||
                (int?)condition?["compareOperator"] != 0 || (int?)condition?["compareTarget"] != 3 ||
                (string?)condition?["questId"] != quest)
                throw new InvalidDataException("The Valley forklift no longer matches its authored placement and quest condition.");

            var definition = Data(Path.Combine(jsonDir, "Interactive", "InteractiveData", $"data_{template}.json"));
            var start = Values(actor["properties"], "start_pos", 11);
            var end = Values(actor["properties"], "end_pos", 11);
            if ((int?)Only(Values(actor["properties"], "state", 3))?["valueBit64"] != 0 ||
                (int?)Only(Values(definition["saveProperties"], "state", 3))?["valueBit64"] != 0 ||
                (int)Pairs(definition["propertyKeyToIdMap"], template).Single(pair => pair.Key == "state").Value != 9 ||
                start is not { Count: 3 } || end is not { Count: 3 } || JToken.DeepEquals(start, end))
                throw new InvalidDataException("The Valley forklift no longer uses saved endpoint key 9 and distinct authored positions.");

            return new JObject { ["sceneId"] = sceneId, ["actorId"] = actorId, ["missionId"] = mission, ["questId"] = quest };

            static JArray? Values(JToken? list, string key, int type)
            {
                var value = (list as JArray)?.SingleOrDefault(row => (string?)row["key"] == key)?["value"];
                return value != null && (int?)value["type"] == type ? value["valueArray"] as JArray : null;
            }
        }
    }
}

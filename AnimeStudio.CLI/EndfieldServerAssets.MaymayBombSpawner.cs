#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject MaymayBombSpawner(string jsonDir, string levelId)
        {
            const ulong scriptId = 2100130025;
            const int slot = 40001;
            const string templateId = "int_interact_bomb_spawner";
            var script = Data(Path.Combine(jsonDir, "LevelScriptData", levelId, FormattableString.Invariant($"{scriptId}.json")));
            var actor = (script["interactives"] as JArray)?.SingleOrDefault(row => (int?)row[0] == slot)?[1];
            var click = (actor?["componentProperties"] as JArray)?.SingleOrDefault(row => (int?)row[0] == 50)?[1];
            if ((ulong?)script["scriptId"] != scriptId || (ulong?)actor?["belongLevelScriptId"] != scriptId ||
                (ulong?)actor["levelLogicId"] != 0 || (string?)actor["entityDataIdKey"] != templateId ||
                (int?)actor["entityType"] != 32 || (int?)actor["createState"] != 0 || (bool?)actor["forceLoad"] != true ||
                (bool?)actor["isClientOnly"] != false || (bool?)actor["isLocked"] != false ||
                actor["progressLockCondition"]?.Type != JTokenType.Null || !BitProperty(click, "use_level_event_click", 2, 0))
                throw new InvalidDataException("Maymay's bomb supply no longer matches the authored script-owned barrel and direct interaction.");

            var template = Data(Path.Combine(jsonDir, "Interactive", "InteractiveData", "data_" + templateId + ".json"));
            var properties = (template["componentList"] as JArray)?.SingleOrDefault(row =>
                (string?)row["$type"] == "Beyond_Gameplay_BombSpawnerComponentData")?["propertyList"];
            var range = Property(properties, "maxDistance", 5);
            var templateRange = Property(template["configProperties"], "radius", 5);
            if ((string?)template["id"] != templateId || (int?)range?["valueBit64"] is not int rawRange ||
                (int?)templateRange?["valueBit64"] != rawRange ||
                (string?)Property(properties, "bombTemplateId", 7)?["valueString"] != "abilityentity_interact_bomb" ||
                (string?)Property(properties, "bombSkillId", 7)?["valueString"] != "int_interact_bomb_spawn_abilityentity")
                throw new InvalidDataException("Maymay's bomb supply no longer carries the barrel's native distance and ability binding.");

            var carryRange = BitConverter.Int32BitsToSingle(rawRange);
            if (!float.IsFinite(carryRange) || carryRange <= 0)
                throw new InvalidDataException("Maymay's bomb supply has an invalid carry distance.");

            return new JObject
            {
                ["scriptId"] = scriptId, ["slot"] = slot, ["templateId"] = templateId,
                ["position"] = new JArray(MaymayVector(actor["position"], "bomb barrel position")),
                ["rotation"] = new JArray(MaymayVector(actor["rotation"], "bomb barrel rotation")),
                ["carryRange"] = carryRange,
            };

            static JToken? Property(JToken? rows, string key, int type)
            {
                var value = (rows as JArray)?.SingleOrDefault(row => (string?)row["key"] == key)?["value"];
                return (int?)value?["type"] == type ? Only(value["valueArray"]) : null;
            }
        }
    }
}

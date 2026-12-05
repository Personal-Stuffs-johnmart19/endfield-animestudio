#nullable enable
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject MiasmaCheckpoints(string jsonDir)
        {
            const int sceneId = 231;
            const string level = "map02_lv008";
            const string templateId = "int_blight_miasma_safe_zone";
            const string missionId = "e11m1";
            var template = Data(Path.Combine(jsonDir, "Interactive", "InteractiveData", $"data_{templateId}.json"));
            var defaults = (template["componentList"] as JArray)?.SingleOrDefault(component =>
                (string?)component["$type"] == "Beyond_Gameplay_Core_BlightMiasmaSafeZoneData")?["propertyList"];
            if ((string?)template["id"] != templateId ||
                (int?)Property(defaults, "is_circle", 1, 1)[0]?["valueBit64"] != 1 ||
                (int?)Property(defaults, "is_factory", 1, 1)[0]?["valueBit64"] != 0)
                throw new InvalidDataException("North Wuling's Miasma shelter no longer uses the standalone spherical template.");

            var radius = Float(Property(defaults, "radius", 5, 1)[0]);
            if (radius <= 0)
                throw new InvalidDataException("North Wuling's Miasma shelter has an invalid radius.");

            var registry = Data(Path.Combine(jsonDir, "GameplayConfig", "WorldEntityRegistry.json"))["worldEntityBriefInfos"];
            var checkpoints = new JObject();
            foreach (var path in Directory.EnumerateFiles(Path.Combine(jsonDir, "LevelData", level), "*.json").Order(StringComparer.Ordinal))
            {
                var data = Data(path);
                foreach (var actor in (data["interactives"] as JArray ?? new JArray())
                         .Where(actor => (string?)actor["entityDataIdKey"] == templateId))
                {
                    var id = (ulong?)actor["levelLogicId"] ?? 0;
                    var key = id.ToString(CultureInfo.InvariantCulture);
                    var entry = registry?[key];
                    var gate = actor["progressLockCondition"];
                    if ((int?)data["levelIdNum"] != sceneId || (string?)data["sceneId"] != level || id / 100_000_000 != sceneId)
                        throw new InvalidDataException($"Miasma shelter {id} no longer belongs to {level}.");
                    if ((int?)actor["entityType"] != 32 ||
                        (bool?)actor["isClientOnly"] != false || (bool?)actor["isLocked"] != false ||
                        (ulong?)actor["belongLevelScriptId"] != 0 || (int?)actor["createState"] != 0 ||
                        (int?)entry?["entityType"] != 32 || (string?)entry?["detailId"] != templateId)
                        throw new InvalidDataException($"Miasma shelter {id} no longer matches a standalone interactive in the world registry.");
                    if ((string?)gate?["$type"] != "Beyond_Gameplay_SimpleConditionCheckMissionState" ||
                        (string?)gate?["missionId"] != missionId || (int?)gate?["compareOperator"] != 0 ||
                        (int?)gate?["compareTarget"] != 3)
                        throw new InvalidDataException($"Miasma shelter {id} no longer requires completion of {missionId}.");

                    var placed = (actor["componentProperties"] as JArray)?.SingleOrDefault(row => (int?)row[0] == 192)?[1];
                    if ((ulong?)Property(placed, "checkpoint_unique_id", 26, 1)[0]?["valueBit64"] != id ||
                        ((JArray)placed!).Any(property => (string?)property["key"] is "radius" or "size" or "is_circle" or "is_factory"))
                        throw new InvalidDataException($"Miasma shelter {id} no longer has its own checkpoint and the template geometry.");

                    checkpoints.Add(key, new JObject
                    {
                        ["center"] = new JArray(MaymayVector(actor["position"], "Miasma shelter center")),
                        ["position"] = new JArray(Property(placed, "checkpoint_pos", 11, 3).Select(Float)),
                        ["rotation"] = new JArray(Property(placed, "checkpoint_rot", 11, 3).Select(Float)),
                    });
                }
            }

            if (checkpoints.Count == 0)
                throw new InvalidDataException("No authored North Wuling Miasma shelters were found.");
            return new JObject { ["sceneId"] = sceneId, ["missionId"] = missionId, ["radius"] = radius, ["checkpoints"] = checkpoints };

            static JArray Property(JToken? props, string key, int kind, int count)
            {
                var prop = (props as JArray)?.SingleOrDefault(prop => (string?)prop["key"] == key)?["value"];
                if (prop == null || (int?)prop["type"] != kind || prop["valueArray"] is not JArray values || values.Count != count)
                    throw new InvalidDataException($"Miasma shelter property {key} no longer has its authored type and arity.");
                return values;
            }

            static float Float(JToken value)
            {
                var number = BitConverter.Int32BitsToSingle((int?)value["valueBit64"] ??
                    throw new InvalidDataException("Missing Miasma shelter coordinate bits."));
                if (!float.IsFinite(number))
                    throw new InvalidDataException("Non-finite Miasma shelter value.");
                return number;
            }
        }
    }
}

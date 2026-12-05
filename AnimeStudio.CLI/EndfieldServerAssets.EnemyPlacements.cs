#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject EnemyPlacements(string jsonDir)
        {
            var registryFile = Path.Combine(jsonDir, "GameplayConfig", "WorldEntityRegistry.json");
            var registry = Pairs(Data(registryFile)["worldEntityBriefInfos"], registryFile)
                .Where(row => (int?)row.Value["entityType"] == 16)
                .ToDictionary(row => row.Key, row => (string?)row.Value["detailId"], StringComparer.Ordinal);
            var placements = new SortedDictionary<ulong, JObject>();
            var levelDir = Path.Combine(jsonDir, "LevelData");
            foreach (var file in Directory.EnumerateFiles(levelDir, "*.json", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.Ordinal))
            {
                var levelData = Data(file);
                if (levelData["enemies"] is not JArray enemies || enemies.Count == 0)
                    continue;
                var scene = (uint?)levelData["levelIdNum"] ?? throw new InvalidDataException($"{file}: missing levelIdNum for enemy placements.");
                foreach (var enemy in enemies)
                {
                    var id = (ulong?)enemy["levelLogicId"] ?? throw new InvalidDataException($"{file}: enemy has no levelLogicId.");
                    var key = id.ToString(CultureInfo.InvariantCulture);
                    var template = (string?)enemy["entityDataIdKey"];
                    var level = (int?)enemy["level"];
                    var createState = (int?)enemy["createState"];
                    if (id / 100_000_000 != scene || string.IsNullOrEmpty(template) ||
                        !registry.TryGetValue(key, out var registered) || template != registered)
                        throw new InvalidDataException($"{file}: enemy {id} does not match its world registry entry.");
                    if (level is not > 0 || createState is not (-1 or 0 or 1 or 2 or 3))
                        throw new InvalidDataException($"{file}: enemy {id} has an invalid level or createState.");
                    var row = new JObject { ["level"] = level.Value, ["createState"] = createState.Value };
                    if (!placements.TryAdd(id, row))
                        throw new InvalidDataException($"{file}: enemy {id} is placed twice.");
                }
            }
            if (placements.Count != registry.Count)
                throw new InvalidDataException($"World enemy registry has {registry.Count} entries, with {placements.Count} authored placements.");
            return new JObject
            {
                ["enemies"] = new JObject(placements.Select(row => new JProperty(row.Key.ToString(CultureInfo.InvariantCulture), row.Value))),
            };
        }
    }
}

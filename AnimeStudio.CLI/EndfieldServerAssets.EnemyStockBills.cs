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
        private static JObject WulingEnemyStockBills(string tableDir, string jsonDir) =>
            EnemyStockBills(tableDir, jsonDir, "map02_lv001", 101, "map02", "_sub_01", "item_domain_jinlong_coupon",
                new[] { ("eny_0087_wgslime", 15, 11), ("eny_0094_hsfly", 15, 7) });

        private static JObject ValleyEnemyStockBills(string tableDir, string jsonDir) =>
            EnemyStockBills(tableDir, jsonDir, "map01_lv006", 35, "map01", "_sub03", "item_domain_tundra_coupon",
                new[] { ("eny_0072_slimeml", 35, 2), ("eny_0073_slimerg", 35, 1), ("eny_0076_agfly", 35, 2) });

        private static JObject EnemyStockBills(string tableDir, string jsonDir, string levelId, int expectedScene,
            string expectedMap, string placementLayer, string coupon, (string EnemyId, int AuthoredLevel, int Count)[] cohort)
        {
            JToken Table(string name) => Read(Path.Combine(tableDir, name + ".json"));
            JToken Source(string name) => Data(Path.Combine(jsonDir, name));
            var level = Source($"LevelConfig/{levelId}.json");
            var layers = Path.Combine(jsonDir, "LevelData", levelId);
            var layer = Data(Path.Combine(layers, $"{levelId}_lv_data{placementLayer}.json"));
            // An ordinary direct placement can still be enabled or defeated by a different layer's mission script.
            var scriptActors = Directory.EnumerateFiles(layers, "*.json").Select(Data)
                .SelectMany(data => data.SelectTokens("$..refWorldEntityIdList[*]")).Select(id => (ulong)id).ToHashSet();
            var region = (string?)level["m_mapIdStr"];
            var scene = (int?)level["m_idNum"];
            if (scene != expectedScene || region != expectedMap || (int?)level["m_scope"] != 1 || (bool?)level["m_isSeamless"] != true ||
                (bool?)level["m_isDimensionLevel"] != false ||
                !Table("DomainDataTable").Children<JProperty>().Any(domain => domain.Value["levelGroup"]!.Any(id => (string?)id == levelId)))
                throw new InvalidDataException($"Stock Bill enemies in {levelId} lost their outdoor domain binding.");

            var enemies = Table("EnemyTable");
            var drops = Table("WikiEnemyDropTable");
            var attributes = Table("EnemyAttributeTemplateTable");
            var authoredRewards = Table("RewardTable");
            var worldLevels = Table("AdventureWorldLevelTable").Children<JProperty>().Select(row => (int)row.Value["monsterBaseLv"]!).ToArray();
            var profiles = new JArray();
            foreach (var (enemyId, authoredLevel, expectedCount) in cohort)
            {
                var definition = enemies[enemyId]!;
                var template = (string)definition["templateId"]!;
                var drop = (string?)Only(drops[template]?["dropItemIds"]);
                var attr = (string?)definition["attrTemplateId"];
                if ((bool?)definition["serverDeathCheck"] != false || definition["attrModifiers"] is not JArray { Count: 0 } ||
                    drop == null || !drop.StartsWith("item_drop_", StringComparison.Ordinal) || attr == null ||
                    attributes[attr]?["levelDependentAttributes"] is not JArray levels)
                    throw new InvalidDataException($"Unsupported Stock Bill enemy {enemyId}.");

                var actors = ((JArray)layer["enemies"]!).Where(actor =>
                    (string?)actor["entityDataIdKey"] == enemyId && (int?)actor["level"] == authoredLevel &&
                    (int?)actor["createState"] == 0 && (ulong?)actor["belongLevelScriptId"] == 0 &&
                    (ulong?)actor["enemyGroupId"] == 0 &&
                    (bool?)actor["respawnable"] == false && (bool?)actor["sendDieEvent"] == false &&
                    (bool?)actor["overrideSendDieEvent"] == false && (bool?)actor["isDangerousEnemy"] == false &&
                    (bool?)actor["isClientOnly"] != true)
                    .Select(actor => (ulong)actor["levelLogicId"]!).Where(actor => !scriptActors.Contains(actor)).OrderBy(actor => actor).ToArray();
                if (actors.Length != expectedCount || actors.Any(actor => actor / 100000000 != (ulong)scene.Value))
                    throw new InvalidDataException($"The audited one-time actors changed for {enemyId}.");

                var prefix = $"reward_mon_{drop["item_drop_".Length..]}_{region}_";
                var routes = new JArray();
                foreach (var projected in worldLevels.Select(floor => Math.Max(floor, authoredLevel)).Distinct().OrderBy(x => x))
                {
                    var source = authoredRewards.Children<JProperty>().Where(row => row.Name.StartsWith(prefix, StringComparison.Ordinal))
                        .Where(row => InBracket(row.Name[prefix.Length..], projected)).Single();
                    var fixedItem = Only(source.Value["itemBundles"]);
                    if ((string?)fixedItem?["id"] != coupon || (int?)fixedItem["count"] is not > 0 || projected > levels.Count ||
                        (string?)source.Value["rewardId"] != source.Name)
                        throw new InvalidDataException($"Stock Bill reward changed: {source.Name}.");
                    routes.Add(new JObject { ["level"] = projected, ["rewardId"] = source.Name });
                }
                profiles.Add(new JObject
                {
                    ["enemyId"] = enemyId,
                    ["actors"] = new JArray(actors),
                    ["rewards"] = routes,
                });
            }
            return new JObject { ["sceneId"] = scene, ["mapId"] = region, ["profiles"] = profiles };
        }

        private static bool InBracket(string suffix, int level)
        {
            var parts = suffix.Split('_');
            return parts.Length == 3 && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var low) &&
                int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var high) && low <= level && level <= high;
        }
    }
}

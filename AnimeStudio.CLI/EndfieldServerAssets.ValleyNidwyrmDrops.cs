#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject ValleyNidwyrmDrops(string tableDir, string jsonDir)
        {
            const string level = "map01_lv001";
            const int scene = 21;
            const string map = "map01";
            const string enemy = "eny_0007_mimicw";
            const string coupon = "item_domain_tundra_coupon";
            const string itemId = "item_drop_mimicw_1";

            JToken Table(string name) => Read(Path.Combine(tableDir, name + ".json"));
            var levelConfig = Data(Path.Combine(jsonDir, "LevelConfig", level + ".json"));
            var levelDir = Path.Combine(jsonDir, "LevelData", level);
            if ((int?)levelConfig["m_idNum"] != scene || (string?)levelConfig["m_mapIdStr"] != map ||
                (int?)levelConfig["m_scope"] != 1 || (bool?)levelConfig["m_isSeamless"] != true ||
                (bool?)levelConfig["m_isDimensionLevel"] != false ||
                !Table("DomainDataTable").Children<JProperty>().Any(row => row.Value["levelGroup"]!.Any(id => (string?)id == level)))
                throw new InvalidDataException("The Nidwyrm material drop must belong to the authored Valley IV outdoor scene.");

            var layouts = Directory.EnumerateFiles(levelDir, "*.json").Select(Data).ToArray();
            var scriptActors = layouts
                .SelectMany(data => data.SelectTokens("$..refWorldEntityIdList[*]")).Select(id => (ulong)id).ToHashSet();
            var actors = layouts.SelectMany(data => data["enemies"] as JArray ?? new JArray()).Where(actor =>
                (string?)actor["entityDataIdKey"] == enemy &&
                (int?)actor["createState"] == 0 && (ulong?)actor["belongLevelScriptId"] == 0 && (ulong?)actor["dependencyGroupId"] == 0 &&
                (ulong?)actor["enemyGroupId"] == 0 && (ulong?)actor["enemyPatrolId"] == 0 &&
                (bool?)actor["respawnable"] == false && (bool?)actor["sendDieEvent"] == false &&
                (bool?)actor["overrideSendDieEvent"] == false && (bool?)actor["isDangerousEnemy"] == false &&
                (bool?)actor["isClientOnly"] != true)
                .Select(actor => (Id: (ulong)actor["levelLogicId"]!, Level: (int)actor["level"]!))
                .Where(actor => !scriptActors.Contains(actor.Id)).OrderBy(actor => actor.Id).ToArray();
            if (!actors.SequenceEqual(new[] { (2100010291UL, 20), (2100010292UL, 20), (2100430142UL, 25) }))
                throw new InvalidDataException("The audited direct Nidwyrm cohort changed.");

            var definition = Table("EnemyTable")[enemy]!;
            var drop = (string?)Only(Table("WikiEnemyDropTable")[(string)definition["templateId"]!]?["dropItemIds"]);
            var attributeId = (string)definition["attrTemplateId"]!;
            if (drop != itemId || (bool?)definition["serverDeathCheck"] != false ||
                definition["attrModifiers"] is not JArray { Count: 0 } ||
                Table("EnemyAttributeTemplateTable")[attributeId]?["levelDependentAttributes"] is not JArray levels)
                throw new InvalidDataException("The authored Nidwyrm defeat or material definition changed.");

            var items = Table("ItemTable");
            var types = Table("ItemTypeTable");
            var material = items[itemId]!;
            if ((int?)types[(string)material["type"]!]?["storageSpace"] != 3 ||
                (int?)types[(string)items[coupon]!["type"]!]?["storageSpace"] != 1)
                throw new InvalidDataException("Whiskers must be physical and Valley Stock Bills must be in the wallet.");

            var variant = (string)material["modelKey"]!;
            var interactiveDir = Path.Combine(jsonDir, "Interactive");
            var interactiveTable = Data(Path.Combine(interactiveDir, "InteractiveTable.json"));
            var variantRow = interactiveTable["interactiveDataDict"]!.OfType<JArray>().Single(row => (string?)row[0] == variant);
            var parent = (string)variantRow[1]["templateId"]!;
            var parentRow = interactiveTable["coreTemplatePathDict"]!.OfType<JArray>().Single(row => (string?)row[0] == parent);
            var relative = (string)parentRow[1]!;
            if (!relative.StartsWith("Data/Json/Interactive/InteractiveData/", StringComparison.Ordinal))
                throw new InvalidDataException("The Nidwyrm material's interactive template moved outside the interactive data.");
            var template = Data(Path.Combine(interactiveDir, "InteractiveData", Path.GetFileName(relative)));
            if (!template["componentList"]!.Any(component => (string?)component["$type"] == "Beyond_Gameplay_Core_DropItemBehaviourComponentData"))
                throw new InvalidDataException("The Nidwyrm material template has no native pickup component.");

            JObject Property(string key, int expectedType)
            {
                var property = template["saveProperties"]!.Single(row => (string?)row["key"] == key);
                var id = template["propertyKeyToIdMap"]!.OfType<JArray>().Single(row => (string?)row[0] == key)[1];
                if ((int?)property["value"]?["type"] != expectedType || (int)id <= 0)
                    throw new InvalidDataException($"The Nidwyrm material's {key} property changed.");
                return new JObject { ["id"] = id, ["type"] = expectedType };
            }

            var rewardTable = Table("RewardTable");
            var previewTable = Table("RewardDropTable");
            var rewardIds = new JArray();
            var prefix = "reward_mon_mimicw_1_map01_";
            var worldLevels = Table("AdventureWorldLevelTable").Children<JProperty>()
                .Select(row => (int)row.Value["monsterBaseLv"]!).ToArray();
            foreach (var projected in actors.SelectMany(actor => worldLevels.Select(floor => Math.Max(actor.Level, floor)))
                .Distinct().OrderBy(value => value))
            {
                var reward = rewardTable.Children<JProperty>().Where(row => row.Name.StartsWith(prefix, StringComparison.Ordinal))
                    .Single(row => InBracket(row.Name[prefix.Length..], projected));
                var fixedItems = (JArray)reward.Value["itemBundles"]!;
                if (projected > levels.Count || fixedItems.Count != 2 ||
                    !fixedItems.Any(item => (string?)item["id"] == itemId && (int?)item["count"] == 1) ||
                    !fixedItems.Any(item => (string?)item["id"] == coupon && (int?)item["count"] is > 0) ||
                    !previewTable[reward.Name]!["itemIds"]!.Any(id => (string?)id == itemId))
                    throw new InvalidDataException($"The pinned physical reward changed: {reward.Name}.");
                rewardIds.Add(new JObject { ["level"] = projected, ["rewardId"] = reward.Name });
            }

            return new JObject
            {
                ["sceneId"] = scene,
                ["mapId"] = map,
                ["enemyId"] = enemy,
                ["actors"] = new JArray(actors.Select(actor => actor.Id)),
                ["itemId"] = itemId,
                ["couponId"] = coupon,
                ["dropTemplate"] = variant,
                ["itemProperty"] = Property("item_id", 7),
                ["countProperty"] = Property("count", 3),
                ["rewards"] = rewardIds,
            };
        }
    }
}

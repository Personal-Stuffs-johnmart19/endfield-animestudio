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
        private static JObject AuthorityLevelRewards(string tableDir)
        {
            const string id = "activity_level_rewards";
            const int type = 3;
            JToken Table(string name) => Read(Path.Combine(tableDir, name + ".json"));

            var activity = Table("ActivityTable")[id];
            if ((string?)activity?["id"] != id || (int?)activity["type"] != type ||
                (string?)activity["panelId"] != "ActivityLevelRewards" || activity["conditions"] is not JArray { Count: 0 } ||
                (string?)activity["introMissionQuestId"] != "" || (string?)activity["endMissionQuestId"] != "" ||
                (bool?)activity["keepAfterPermanentActivityComplete"] != false ||
                (string?)activity["timeId"] is not { Length: > 0 } timeId)
                throw new InvalidDataException("Authority Level Rewards changed its activity admission.");

            var schedule = Table("TimeRangeTable")[timeId]?["timeRangeList"];
            if (schedule is not JArray { Count: 3 } ranges || (string?)ranges[0]["openTime"] is not { Length: > 0 } openTime ||
                ranges.Any(row => (string?)row["openTime"] != openTime || (string?)row["closeTime"] != "") ||
                !DateTimeOffset.TryParseExact(openTime, "yyyy/M/d H:mm:ss", CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var opens))
                throw new InvalidDataException("Authority Level Rewards changed its permanent calendar.");

            int[] levels = { 8, 15, 20, 30, 45 };
            var authoredStages = Table("ActivityLevelRewardsTable")[id]?["stageList"] as JArray;
            if (authoredStages?.Count != levels.Length)
                throw new InvalidDataException("Authority Level Rewards changed its stage count.");
            var rewards = Table("RewardTable");
            var stages = new JArray();
            for (var i = 0; i < levels.Length; i++)
            {
                var row = authoredStages[i];
                var stageId = i + 1;
                var condition = Only(row["conditions"]);
                if ((string?)row["activityId"] != id || (int?)row["stageId"] != stageId ||
                    (string?)row["stageStrId"] != $"stage{stageId}" ||
                    (int?)condition?["conditionType"] != 5023 || (int?)condition["compareOperator"] != 3 ||
                    (string?)condition["conditionId"] != $"con_{stageId}" || (int?)condition["progressToCompare"] != levels[i] ||
                    condition["parameters"] is not JArray { Count: 0 } ||
                    (string?)row["rewardId"] is not { Length: > 0 } rewardId ||
                    rewards[rewardId]?["itemBundles"] is not JArray { Count: > 0 } items ||
                    rewards[rewardId]?["probItemBundles"] is not JArray { Count: 0 } ||
                    items.Any(bundle => (int?)bundle["count"] is not > 0))
                    throw new InvalidDataException($"Authority Level Rewards changed stage {stageId}.");

                stages.Add(new JObject { ["stageId"] = stageId, ["minimumLevel"] = levels[i], ["rewardId"] = rewardId });
            }

            return new JObject { ["activityId"] = id, ["activityType"] = type, ["opensAt"] = opens.ToUnixTimeSeconds(), ["stages"] = stages };
        }
    }
}

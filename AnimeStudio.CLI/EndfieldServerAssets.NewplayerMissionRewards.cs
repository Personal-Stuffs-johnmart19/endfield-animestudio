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
        private static JObject NewplayerMissionRewards(string tableDir, string jsonDir)
        {
            const string id = "activity_newplayer_mission_reward";
            const int type = 19;
            const string permit = "item_ticketgacha_special_single";
            JToken Table(string name) => Read(Path.Combine(tableDir, name + ".json"));

            var activity = Table("ActivityTable")[id];
            if ((string?)activity?["id"] != id || (int?)activity["type"] != type ||
                (string?)activity["panelId"] != "ActivityMissionReward" || activity["conditions"] is not JArray { Count: 0 } ||
                (string?)activity["introMissionQuestId"] != "" || (string?)activity["endMissionQuestId"] != "" ||
                (bool?)activity["keepAfterPermanentActivityComplete"] != false ||
                (string?)activity["timeId"] is not { Length: > 0 } timeId)
                throw new InvalidDataException("Early story rewards changed activity admission.");

            var schedule = Table("TimeRangeTable")[timeId]?["timeRangeList"];
            if (schedule is not JArray { Count: 3 } ranges || ranges.Any(row => (string?)row["closeTime"] != "") ||
                (string?)ranges[0]["openTime"] is not { Length: > 0 } openTime ||
                (string?)ranges[1]["openTime"] != openTime ||
                !DateTimeOffset.TryParseExact(openTime, "yyyy/M/d H:mm:ss", CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var opens))
                throw new InvalidDataException("Early story rewards changed the first two regional permanent schedules.");

            var missions = MissionDefinitions(Path.Combine(jsonDir, "MissionRuntimeAsset"))["missions"]!;
            var rows = Table("ActivityLevelRewardsTable")[id]?["stageList"];
            if (rows is not JArray { Count: 5 } authoredStages)
                throw new InvalidDataException("Early story rewards changed stage count.");
            var rewards = Table("RewardTable");
            var stages = new JArray();
            for (var i = 0; i < authoredStages.Count; i++)
            {
                var row = authoredStages[i];
                var stage = i + 1;
                var condition = Only(row["conditions"]);
                var condType = (int?)condition?["conditionType"];
                var parameters = condition?["parameters"] as JArray;
                if ((string?)row["activityId"] != id || (int?)row["stageId"] != stage ||
                    (string?)row["stageStrId"] != $"{id}_stage{stage}" ||
                    (string?)condition?["conditionId"] != $"{id}_con_{stage}" ||
                    condType != (stage < 5 ? 18 : 19) || (int?)condition?["compareOperator"] != 3 ||
                    (int?)condition?["progressToCompare"] != 1 || parameters is not { Count: 3 } ||
                    (string?)Only(parameters[0]["valueStringList"]) is not { Length: > 0 } target ||
                    (int?)Only(parameters[1]["valueIntList"]) != 0 ||
                    (int?)Only(parameters[2]["valueIntList"]) != 3 ||
                    (string?)row["rewardId"] is not { Length: > 0 } rewardId ||
                    rewards[rewardId]?["probItemBundles"] is not JArray { Count: 0 } ||
                    Only(rewards[rewardId]?["itemBundles"]) is not JObject bundle ||
                    (string?)bundle["id"] != permit || (int?)bundle["count"] != 2)
                    throw new InvalidDataException($"Early story rewards changed stage {stage}.");

                string mission = target;
                if (condType == 18)
                {
                    var separator = target.LastIndexOf("_q#", StringComparison.Ordinal);
                    mission = separator > 0 ? target[..separator] : "";
                }
                var definition = missions[mission];
                if (definition is null || (condType == 18 &&
                    !(definition["mainPathQuests"] as JArray ?? new JArray()).Any(q => (string?)q == target)))
                    throw new InvalidDataException($"Early story rewards target {target} is outside the exported story path.");

                stages.Add(new JObject
                {
                    ["stageId"] = stage,
                    ["missionId"] = mission,
                    ["questId"] = condType == 18 ? target : "",
                    ["rewardId"] = rewardId,
                });
            }

            return new JObject { ["activityId"] = id, ["activityType"] = type, ["opensAt"] = opens.ToUnixTimeSeconds(), ["stages"] = stages };
        }
    }
}

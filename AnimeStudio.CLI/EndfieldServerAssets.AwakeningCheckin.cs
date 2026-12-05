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
        private static JObject AwakeningCheckin(string tableDir)
        {
            const string id = "activity_checkin_1";
            const string character = "chr_0025_ardelia";
            const string weapon = "wpn_funnel_0013";
            JToken Table(string name) => Read(Path.Combine(tableDir, name + ".json"));

            var activity = Table("ActivityTable")[id];
            var details = Table("CheckInInfoTable")[id];
            if ((string?)activity?["id"] != id || (int?)activity["type"] != 2 ||
                (string?)activity["panelId"] != "ActivityRewardRegistration" ||
                activity["conditions"] is not JArray { Count: 0 } ||
                (string?)activity["introMissionQuestId"] != "" || (string?)activity["endMissionQuestId"] != "" ||
                (bool?)activity["keepAfterPermanentActivityComplete"] != false ||
                (string?)activity["timeId"] is not { Length: > 0 } timeId ||
                details?["autoClaimActivityIds"] is not JArray { Count: 0 } ||
                (int?)details["maxRewardCnt"] != 0)
                throw new InvalidDataException("Awakening Sign-In changed permanent manual admission.");

            var schedule = Table("TimeRangeTable")[timeId]?["timeRangeList"];
            if (schedule is not JArray { Count: 3 } regions ||
                (string?)regions[0]["openTime"] is not { Length: > 0 } civilTime ||
                regions.Any(row => (string?)row["openTime"] != civilTime || (string?)row["closeTime"] != "") ||
                !DateTimeOffset.TryParseExact(civilTime, "yyyy/M/d H:mm:ss", CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var civil))
                throw new InvalidDataException("Awakening Sign-In changed the permanent calendar.");

            var rows = Table("CheckInRewardTable")[id]?["stageList"];
            if (rows is not JArray { Count: 14 } days)
                throw new InvalidDataException("Awakening Sign-In changed the authored day count.");

            var definition = Table("CharacterTable")[character];
            var defaultWeapon = (string?)definition?["defaultWeaponId"];
            var weapons = Table("WeaponBasicTable");
            if (string.IsNullOrEmpty(defaultWeapon) || weapons[defaultWeapon] is null || weapons[weapon] is null ||
                (int?)definition?["weaponType"] != (int?)weapons[defaultWeapon]?["weaponType"])
                throw new InvalidDataException("Awakening Sign-In changed the character's default weapon.");

            var rewards = Table("RewardTable");
            var items = Table("ItemTable");
            var types = Table("ItemTypeTable");
            var stages = new JArray();
            for (var i = 0; i < days.Count; i++)
            {
                var day = i + 1;
                var row = days[i];
                if ((string?)row["activityId"] != id || (int?)row["day"] != day ||
                    (string?)row["charId"] != (day == 3 ? character : "") ||
                    (string?)row["weaponId"] != (day == 10 ? weapon : "") ||
                    (string?)row["rewardId"] is not { Length: > 0 } rewardId ||
                    rewards[rewardId]?["itemBundles"] is not JArray { Count: > 0 } bundles ||
                    rewards[rewardId]?["probItemBundles"] is not JArray { Count: 0 })
                    throw new InvalidDataException($"Awakening Sign-In changed day {day}.");

                var characterRewards = 0;
                var weaponRewards = 0;
                foreach (var bundle in bundles)
                {
                    var itemId = (string?)bundle["id"] ?? "";
                    var count = (int?)bundle["count"];
                    var type = (int?)items[itemId]?["type"];
                    if (count is not > 0 || type is null)
                        throw new InvalidDataException($"Awakening Sign-In has an unknown output on day {day}.");
                    if (type == 4 && day == 3 && itemId == character && count == 1)
                    {
                        characterRewards++;
                    }
                    else if (type == 5 && day == 10 && itemId == weapon && count == 1)
                    {
                        weaponRewards++;
                    }
                    else if (type is 4 or 5 ||
                        (int?)types[type.Value.ToString(CultureInfo.InvariantCulture)]?["storageSpace"] is not (1 or 2))
                    {
                        throw new InvalidDataException($"Awakening Sign-In has an unsupported output on day {day}.");
                    }
                }
                if (characterRewards != (day == 3 ? 1 : 0) || weaponRewards != (day == 10 ? 1 : 0))
                    throw new InvalidDataException($"Awakening Sign-In changed the key reward on day {day}.");

                stages.Add(new JObject { ["day"] = day, ["rewardId"] = rewardId });
            }
            return new JObject
            {
                ["activityId"] = id,
                ["activityType"] = 2,
                ["opensAtCivil"] = civil.ToUnixTimeSeconds(),
                ["characterId"] = character,
                ["characterDefaultWeaponId"] = defaultWeapon,
                ["dayTenWeaponId"] = weapon,
                ["days"] = stages,
            };
        }
    }
}

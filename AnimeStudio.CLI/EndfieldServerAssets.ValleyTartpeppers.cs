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
        private static void AddValleyTartpeppers(
            string json, JObject clusters, JToken core, IReadOnlyDictionary<string, JToken> variants,
            JToken doodads, JToken rewards, IReadOnlyDictionary<string, JToken> registry)
        {
            const string alias = "int_doodad_corp_2";
            const string doodadId = "picks_corp_2";
            const string rewardId = "reward_doodad_corp_2";
            const string scene = "map01_lv005";
            const string gateQuest = "e2m1_q#3";
            var file = Path.Combine(json, "LevelData", scene, scene + "_lv_data_sub_f1m10.json");
            if (!File.Exists(file)) return;
            var layer = Data(file);
            var doodad = doodads[doodadId];
            var reward = rewards[rewardId];
            var props = variants.GetValueOrDefault(alias)?["diffProperties"] as JArray;
            var trigger = ((JArray)core["componentList"]!).Single(row =>
                (string?)row["$type"] == "Beyond_Gameplay_Core_TriggerObserverComponentData")["propertyList"] as JArray;
            if ((int?)layer["levelIdNum"] != 34 || (string?)layer["sceneId"] != scene ||
                props is not { Count: 1 } || (string?)props[0]["key"] != "doodad_id" ||
                (string?)props[0]["value"]?["valueArray"]?[0]?["valueString"] != doodadId ||
                (bool?)doodad?["isPickable"] != true || (bool?)doodad["isBreakable"] != false ||
                doodad["pickableRewardId"] is not JArray { Count: 1 } drops || (string?)drops[0] != rewardId ||
                reward?["itemBundles"] is not JArray { Count: 1 } items ||
                (string?)items[0]["id"] != "item_plant_sp_2" || (int?)items[0]["count"] != 2 ||
                reward["probItemBundles"] is not JArray { Count: 0 } || trigger == null)
                throw new InvalidDataException("The Valley farm no longer has the authored Tartpepper pickup.");

            var radius = BitConverter.Int32BitsToSingle((int)Property("radius")[0]["valueBit64"]!);
            if (!float.IsFinite(radius) || radius <= 0 || (int?)Property("shape")[0]["valueBit64"] != 2 ||
                Property("center").Count != 3 || Property("center").Any(row => (int?)row["valueBit64"] != 0))
                throw new InvalidDataException("Tartpepper no longer uses the spherical interaction area.");

            int count = 0;
            foreach (var actor in ((JArray)layer["interactives"]!).Where(actor =>
                         (string?)actor["entityDataIdKey"] == alias && (int?)actor["createState"] == 0))
            {
                var id = (ulong)actor["levelLogicId"]!;
                var text = id.ToString(CultureInfo.InvariantCulture);
                var record = registry.GetValueOrDefault(text);
                var gate = actor["progressLockCondition"];
                if ((int?)actor["entityType"] != 32 || (int?)actor["belongLevelScriptId"] != 0 ||
                    (bool?)actor["isLocked"] != false || (bool?)actor["isClientOnly"] != false ||
                    (string?)gate?["$type"] != "Beyond_Gameplay_SimpleConditionCheckQuestState" ||
                    (int?)gate["compareOperator"] != 0 || (int?)gate["compareTarget"] != 3 ||
                    (string?)gate["questId"] != gateQuest || (string?)record?["detailId"] != alias ||
                    !CommVectorMatches(CommVector(actor["position"]), CommVector(record["position"])))
                    throw new InvalidDataException($"The visible Tartpepper {id} has changed ownership.");
                clusters.Add(text, new JObject
                {
                    ["templateId"] = alias,
                    ["rewardId"] = rewardId,
                    ["missionId"] = "e2m1",
                    ["questId"] = gateQuest,
                    ["pickRadius"] = radius,
                });
                count++;
            }
            if (count != 3)
                throw new InvalidDataException("The Valley farm no longer has its three visible Tartpepper plants.");

            JArray Property(string key) =>
                (JArray)trigger.Single(row => (string?)row["key"] == key)["value"]!["valueArray"]!;
        }
    }
}

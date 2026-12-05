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
        private sealed record StoryPlant(
            string LevelId, int SceneId, string Layer, string Template, string Doodad, string Reward,
            string Item, int Quantity, string Mission, string Quest, int ActorCount);

        private static void AddStoryPlant(
            string json, JObject clusters, JToken core, IReadOnlyDictionary<string, JToken> variants,
            JToken doodads, JToken rewards, IReadOnlyDictionary<string, JToken> registry, StoryPlant plant)
        {
            var file = Path.Combine(json, "LevelData", plant.LevelId, plant.LevelId + "_lv_data_sub_" + plant.Layer + ".json");
            if (!File.Exists(file)) return;
            var layer = Data(file);
            var doodad = doodads[plant.Doodad];
            var reward = rewards[plant.Reward];
            var props = variants.GetValueOrDefault(plant.Template)?["diffProperties"] as JArray;
            var trigger = ((JArray)core["componentList"]!).Single(row =>
                (string?)row["$type"] == "Beyond_Gameplay_Core_TriggerObserverComponentData")["propertyList"] as JArray;
            if ((int?)layer["levelIdNum"] != plant.SceneId || (string?)layer["sceneId"] != plant.LevelId ||
                props is not { Count: 1 } || (string?)props[0]["key"] != "doodad_id" ||
                (string?)props[0]["value"]?["valueArray"]?[0]?["valueString"] != plant.Doodad ||
                (bool?)doodad?["isPickable"] != true || (bool?)doodad["isBreakable"] != false ||
                doodad["pickableRewardId"] is not JArray { Count: 1 } drops || (string?)drops[0] != plant.Reward ||
                reward?["itemBundles"] is not JArray { Count: 1 } items ||
                (string?)items[0]["id"] != plant.Item || (int?)items[0]["count"] != plant.Quantity ||
                reward["probItemBundles"] is not JArray { Count: 0 } || trigger == null)
                throw new InvalidDataException($"The authored plant pickup {plant.Template} changed.");

            var radius = BitConverter.Int32BitsToSingle((int)Property("radius")[0]["valueBit64"]!);
            if (!float.IsFinite(radius) || radius <= 0 || (int?)Property("shape")[0]["valueBit64"] != 2 ||
                Property("center").Count != 3 || Property("center").Any(row => (int?)row["valueBit64"] != 0))
                throw new InvalidDataException($"{plant.Template} no longer uses the spherical interaction area.");

            int count = 0;
            foreach (var actor in ((JArray)layer["interactives"]!).Where(actor =>
                         (string?)actor["entityDataIdKey"] == plant.Template && (int?)actor["createState"] == 0))
            {
                var id = (ulong)actor["levelLogicId"]!;
                var text = id.ToString(CultureInfo.InvariantCulture);
                var record = registry.GetValueOrDefault(text);
                var gate = actor["progressLockCondition"];
                if ((int?)actor["entityType"] != 32 || (int?)actor["belongLevelScriptId"] != 0 ||
                    (bool?)actor["isLocked"] != false || (bool?)actor["isClientOnly"] != false ||
                    (string?)gate?["$type"] != "Beyond_Gameplay_SimpleConditionCheckQuestState" ||
                    (int?)gate["compareOperator"] != 0 || (int?)gate["compareTarget"] != 3 ||
                    (string?)gate["questId"] != plant.Quest || (string?)record?["detailId"] != plant.Template ||
                    !CommVectorMatches(CommVector(actor["position"]), CommVector(record["position"])))
                    throw new InvalidDataException($"The visible plant {id} has changed ownership.");
                clusters.Add(text, new JObject
                {
                    ["templateId"] = plant.Template,
                    ["rewardId"] = plant.Reward,
                    ["missionId"] = plant.Mission,
                    ["questId"] = plant.Quest,
                    ["pickRadius"] = radius,
                });
                count++;
            }
            if (count != plant.ActorCount)
                throw new InvalidDataException($"{plant.LevelId} no longer has the expected visible {plant.Template} actors.");

            JArray Property(string key) =>
                (JArray)trigger.Single(row => (string?)row["key"] == key)["value"]!["valueArray"]!;
        }
    }
}

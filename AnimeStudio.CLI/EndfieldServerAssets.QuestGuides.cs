#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private const string EquipmentEnhancementGuide = "guide_group_equip_enhance";

        internal static JObject QuestGuideRoutes(string missions, string guideAssets)
        {
            var missionFile = Path.Combine(missions, "f1m20.json");
            if (!File.Exists(missionFile))
                return new JObject { ["routes"] = new JObject() };

            var mission = Data(missionFile);
            var quest = mission["questDic"]?["f1m20_q#3"];
            var predecessors = quest?["prevQuestIdList"] as JArray;
            if (quest?["objectiveList"] is not JArray { Count: 1 } objectives ||
                (int?)quest["objectiveConditionNum"] != 1 || (string?)quest["rewardId"] != "" ||
                predecessors is not { Count: 1 } || mission["questDic"]?[(string)predecessors[0]!] == null)
                throw new InvalidDataException("The Equipment Enhancement guide needs one authored predecessor and one unrewarded objective.");
            var condition = objectives[0]["condition"];
            if ((string?)condition?["$type"] != "Beyond.Gameplay.CheckGuideGroupComplete, Gameplay.Beyond" ||
                (string?)condition?["_guideGroupId"]?["constValue"] != EquipmentEnhancementGuide ||
                (int?)condition?["_completeType"]?["constValue"] != 0 ||
                (string?)condition?["uniqueId"] is not { Length: > 0 } conditionId ||
                (string?)mission["missionId"] != "f1m20" || (string?)mission["levelId"] is not { Length: > 0 } levelId ||
                (bool?)quest["overrideLevelId"] == true)
                throw new InvalidDataException("The Equipment Enhancement guide no longer matches its quest completion contract.");

            if (!Directory.Exists(guideAssets))
                throw new DirectoryNotFoundException($"QuestGuideRoutes needs the converted guide assets in {guideAssets}. Use --guide-assets to select that folder.");
            var variants = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            foreach (var file in Directory.EnumerateFiles(guideAssets, EquipmentEnhancementGuide + "*.json", SearchOption.AllDirectories))
            {
                var asset = Read(file);
                var name = (string?)asset["m_Name"];
                if (name is not (EquipmentEnhancementGuide or EquipmentEnhancementGuide + "_ct" or EquipmentEnhancementGuide + "_mb"))
                    continue;
                var group = asset["groupInfo"];
                if (!variants.Add(name) || (string?)group?["id"] != EquipmentEnhancementGuide ||
                    (int?)asset["guideScope"] != 1 || (int?)group?["clientOnly"] != 0 || (int?)group?["type"] != 1 ||
                    (int?)group?["autoAcceptWhenComplete"] != 0 ||
                    (long?)group?["closeCondition"]?["rid"] != -2 || (long?)group?["autoCloseCondition"]?["rid"] != -2 ||
                    asset["stepInfos"]?["_valueData"] is not JArray { Count: > 0 } steps ||
                    steps.Any(step => (int?)step["isKeyStep"] != 0))
                    throw new InvalidDataException($"Guide asset {file} no longer has the supported server-owned completion path.");
                var startId = (int?)group!["startStepNodeId"];
                var start = steps.SingleOrDefault(step => (int?)step["id"] == startId);
                var startRid = (long?)group["startCondition"]?["rid"];
                var references = asset["references"]?["RefIds"] as JArray;
                var rule = references?.SingleOrDefault(row => (long?)row["rid"] == startRid);
                if ((string?)start?["waitPanelOpenName"] != "EquipTech" ||
                    (string?)rule?["type"]?["class"] != "OnUIPanelOpen" || (string?)rule?["type"]?["ns"] != "Beyond.Gameplay.Conditions" ||
                    (string?)rule?["type"]?["asm"] != "Gameplay.Beyond" ||
                    (bool?)rule?["data"]?["exactTypeTreeDecoded"] != true ||
                    (int?)rule?["data"]?["_panelId"]?["paramSource"] != 0 ||
                    (string?)rule?["data"]?["_panelId"]?["constValue"] != "EquipTech")
                    throw new InvalidDataException($"Guide asset {file} no longer starts in the Equipment Technology panel.");
            }
            if (!variants.Contains(EquipmentEnhancementGuide) || !variants.Contains(EquipmentEnhancementGuide + "_ct"))
                throw new InvalidDataException($"The base and controller {EquipmentEnhancementGuide} exports are needed in {guideAssets}.");

            return new JObject
            {
                ["routes"] = new JObject
                {
                    [EquipmentEnhancementGuide] = new JObject
                    {
                        ["missionId"] = "f1m20",
                        ["questId"] = "f1m20_q#3",
                        ["conditionId"] = conditionId,
                        ["levelId"] = levelId,
                        ["predecessor"] = (string)predecessors[0]!,
                    },
                },
            };
        }
    }
}

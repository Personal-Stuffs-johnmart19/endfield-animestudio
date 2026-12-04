#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private const string GrinderPowderFormula = "grinder_originium_powder_1";

        internal static JObject? GrinderProduction(JToken mission, Func<string, JToken> table)
        {
            const string missionId = "e1m3";
            const string questId = "e1m3_q#25";
            const string buildingId = "grinder_1";
            const string modeName = "normal";
            const string groupId = "group_grinder_normal";
            const string ore = "item_originium_ore";
            const string powder = "item_originium_powder";
            var quests = Pairs(mission["questDic"], missionId).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            if (!quests.TryGetValue(questId, out var quest))
                return null;

            if ((string?)mission["missionId"] != missionId || (string?)mission["levelId"] != "map01_lv001" || (int?)mission["scope"] != 0 ||
                (string?)quest["questId"] != questId || (bool?)quest["overrideLevelId"] != false ||
                (string?)quest["rewardId"] != "" || (int?)quest["objectiveConditionNum"] != 1 ||
                quest["prevQuestIdList"] is not JArray { Count: 1 } predecessors || (string?)predecessors[0] != OpenGrinderQuest ||
                !quests.ContainsKey(OpenGrinderQuest) || quest["objectiveList"] is not JArray { Count: 1 } objectives ||
                objectives[0]["condition"] is not JObject condition || (string?)condition["uniqueId"] != "099e55d8" ||
                (string?)condition["$type"] != "Beyond.Gameplay.PlayerHasItem, Gameplay.Beyond" ||
                (int?)condition["scopeMask"] != 1 || (bool?)condition["useGraphScope"] != true || (bool?)condition["useCurrentScope"] != false ||
                (string?)condition["_itemId"]?["constValue"] != powder || (int?)condition["_comparer"]?["constValue"] != 3 ||
                (int?)condition["_progressToCompare"]?["constValue"] is not int targetCount || targetCount <= 0)
                throw new InvalidDataException("The Shredding Unit quest no longer checks owned MAIN Originium Powder after the grinder guide.");

            var crafter = table("FactoryMachineCrafterTable")[buildingId];
            if ((bool?)crafter?["modeUnlockDefaultMap"]?[modeName] != true || crafter["modeMap"] is not JArray { Count: 1 } modes ||
                (string?)modes[0]["modeName"] != modeName || (string?)modes[0]["groupName"] != groupId || (bool?)modes[0]["isEnvMode"] != false)
                throw new InvalidDataException("The Shredding Unit's default normal formula group changed.");

            var building = table("FactoryBuildingTable")[buildingId];
            var group = table("FactoryMachineCraftGroupTable")[groupId];
            if ((string?)group?["formulaGroupIdGroup"] != groupId || group["craftList"] is not JArray members ||
                members.Values<string>().Count(id => id == GrinderPowderFormula) != 1 ||
                (int?)group["msPerRound"] is not int msPerRound || msPerRound <= 0 ||
                !SolidBinding(group["ingredientBufferBinding"], building?["inputPorts"]) ||
                !SolidBinding(group["outcomeBufferBinding"], building?["outputPorts"]) ||
                group["pipeIngredientBufferBinding"] is not JArray { Count: 0 } || group["pipeOutcomeBufferBinding"] is not JArray { Count: 0 })
                throw new InvalidDataException("The Shredding Unit's powder formula is not in its normal single-solid-cache recipe group.");

            var formula = table("FactoryMachineCraftTable")[GrinderPowderFormula];
            var items = table("FactoryItemTable");
            if ((string?)formula?["id"] != GrinderPowderFormula || (string?)formula["machineId"] != buildingId ||
                (string?)formula["formulaGroupId"] != groupId || table("LimitedFormulaCraftIdReverseTable")[GrinderPowderFormula] != null ||
                SingleItem(formula["ingredients"]) is not { Id: ore, Count: 1 } input ||
                SingleItem(formula["outcomes"]) is not { Id: powder, Count: 1 } output ||
                (int?)formula["gasEnv"] != 0 || (int?)formula["signal"] != 0 ||
                (string?)formula["byproduct"]?["id"] != "" || (int?)formula["byproduct"]?["count"] != 0 || (double?)formula["byproduct"]?["prob"] != 0 ||
                formula["buffers"] is not JObject { Count: 2 } buffers || (int?)buffers[ore] != 0 || (int?)buffers[powder] != 0 ||
                (int?)formula["progressRound"] is not int rounds || rounds <= 0 || (long)rounds * msPerRound > int.MaxValue ||
                (int?)formula["totalProgress"] is not int progress || progress <= 0 ||
                (int?)items[powder]?["buildingBufferStackLimit"] is not int limit || limit <= 0 || !Solid(ore, limit) || !Solid(powder, limit))
                throw new InvalidDataException("The Shredding Unit's authored Originium Powder recipe no longer fits the solid production contract.");

            return new JObject
            {
                ["recipe"] = ProductionRecipe(GrinderPowderFormula, input, output, rounds * msPerRound, progress),
                ["stackLimit"] = limit,
                ["ownedGoal"] = new JObject
                {
                    ["missionId"] = missionId, ["questId"] = questId, ["conditionId"] = (string)condition["uniqueId"]!,
                    ["predecessor"] = OpenGrinderQuest, ["itemId"] = powder, ["count"] = targetCount,
                },
            };

            bool Solid(string id, int limit) => (string?)items[id]?["id"] == id && (int?)items[id]?["phaseType"] == 1 &&
                (int?)items[id]?["buildingBufferStackLimit"] == limit;
        }
    }
}

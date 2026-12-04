#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject RefiningProduction(string tableDir, string jsonDir, Action<string>? reportOmission = null)
        {
            const string buildingId = "furnance_1";
            const string modeName = "normal";
            const string groupId = "group_furnance_normal";
            const string shellId = "item_crystal_shell";
            const string missionId = "e1m3";
            const string questId = "e1m3_q#9";
            var missionFile = Path.Combine(jsonDir, "MissionRuntimeAsset", missionId + ".json");
            if (!File.Exists(missionFile))
                return new JObject { ["production"] = JValue.CreateNull() };

            var mission = Data(missionFile);
            var quest = Pairs(mission["questDic"], missionFile).SingleOrDefault(row => row.Key == questId).Value;
            if ((string?)mission["missionId"] != missionId || (string?)mission["levelId"] != "map01_lv001" ||
                (string?)quest?["questId"] != questId || (bool?)quest["overrideLevelId"] != false ||
                (string?)quest["rewardId"] != "" || (int?)quest["objectiveConditionNum"] != 1 ||
                quest["prevQuestIdList"] is not JArray { Count: 1 } predecessors || (string?)predecessors[0] != "e1m3_q#8" ||
                quest["objectiveList"] is not JArray { Count: 1 } objectives ||
                objectives[0]["condition"] is not JObject condition || (string?)condition["uniqueId"] is not { Length: > 0 } conditionId ||
                (string?)condition["$type"] != "Beyond.Gameplay.PlayerHasItemInItemBag, Gameplay.Beyond" ||
                (int?)condition["scopeMask"] != 1 || (bool?)condition["useGraphScope"] != true ||
                (bool?)condition["useCurrentScope"] != false || (int?)condition["_compareOperator"]?["constValue"] != 3 ||
                (string?)condition["_itemId"]?["constValue"] != shellId ||
                (int?)condition["_targetItemCount"]?["constValue"] is not int targetCount || targetCount <= 0)
                throw new InvalidDataException("The Refining Unit quest no longer checks MAIN backpack Origocrust.");

            var crafter = Table("FactoryMachineCrafterTable")[buildingId];
            var domain = Table("DomainDataTable")["domain_1"];
            if (crafter?["modeMap"] is not JArray modes || (bool?)crafter["modeUnlockDefaultMap"]?[modeName] != true ||
                (bool?)crafter["modeUnlockDefaultMap"]?["liquid"] != false ||
                domain?["machineModeTypeGroup"] is not JArray { Count: 1 } domainModes || (string?)domainModes[0] != modeName)
                throw new InvalidDataException("Valley does not default to the Refining Unit's normal mode.");
            var normal = modes.Where(row => (string?)row["modeName"] == modeName).Take(2).ToArray();
            if (normal.Length != 1 || (bool?)normal[0]["isEnvMode"] != false || (string?)normal[0]["groupName"] != groupId)
                throw new InvalidDataException("The Refining Unit's normal formula group changed.");

            var building = Table("FactoryBuildingTable")[buildingId];
            var group = Table("FactoryMachineCraftGroupTable")[groupId];
            if ((string?)group?["formulaGroupIdGroup"] != groupId || group["craftList"] is not JArray { Count: > 0 } membership ||
                (int?)group["msPerRound"] is not int msPerRound || msPerRound <= 0 ||
                !SolidBinding(group["ingredientBufferBinding"], building?["inputPorts"]) ||
                !SolidBinding(group["outcomeBufferBinding"], building?["outputPorts"]) ||
                group["pipeIngredientBufferBinding"] is not JArray { Count: 0 } ||
                group["pipeOutcomeBufferBinding"] is not JArray { Count: 0 })
                throw new InvalidDataException("The Refining Unit's normal recipe group does not use one solid cache in each direction.");

            var formulas = Table("FactoryMachineCraftTable");
            var items = Table("FactoryItemTable");
            var limited = Table("LimitedFormulaCraftIdReverseTable");
            var activities = Table("ActivityLimitedFormulaTable");
            if ((string?)items[shellId]?["id"] != shellId || (int?)items[shellId]?["phaseType"] != 1 ||
                (int?)items[shellId]?["buildingBufferStackLimit"] is not int stackLimit || stackLimit <= 0)
                throw new InvalidDataException("Origocrust does not have an authored positive solid cache capacity.");

            var recipes = new JArray();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var usedInputs = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in membership)
            {
                if (entry.Type != JTokenType.String || (string?)entry is not { Length: > 0 } id || !seen.Add(id) ||
                    formulas[id] is not JObject formula || (string?)formula["id"] != id ||
                    (string?)formula["machineId"] != buildingId || (string?)formula["formulaGroupId"] != groupId)
                    throw new InvalidDataException($"The Refining Unit's normal group has an invalid formula member '{entry}'.");

                if (limited[id] is JToken activity)
                {
                    if ((string?)activity is not { Length: > 0 } activityId ||
                        activities[activityId]?["timeLimitFormula"] is not JArray restricted ||
                        !restricted.Values<string>().Contains(id))
                        throw new InvalidDataException($"The limited formula tables disagree on '{id}'.");
                    Omit(id, $"requires activity {activityId}");
                    continue;
                }
                if ((int?)formula["gasEnv"] != 0 || (int?)formula["signal"] != 0 ||
                    (string?)formula["byproduct"]?["id"] != "" || (int?)formula["byproduct"]?["count"] != 0 ||
                    (double?)formula["byproduct"]?["prob"] != 0)
                {
                    Omit(id, "requires a gas environment, signal, or byproduct handler");
                    continue;
                }
                if (SingleItem(formula["ingredients"]) is not { } input || SingleItem(formula["outcomes"]) is not { } output ||
                    !SolidItem(input.Id, input.Count) || !SolidItem(output.Id, output.Count))
                {
                    Omit(id, "needs a different input, output, or solid cache capacity");
                    continue;
                }
                if (input.Id == output.Id || formula["buffers"] is not JObject { Count: 2 } buffers ||
                    (int?)buffers[input.Id] != 0 || (int?)buffers[output.Id] != 0)
                {
                    Omit(id, "needs a different cache assignment");
                    continue;
                }
                if ((int?)formula["progressRound"] is not int rounds || rounds <= 0 || (long)rounds * msPerRound > int.MaxValue ||
                    (int?)formula["totalProgress"] is not int totalProgress || totalProgress <= 0)
                    throw new InvalidDataException($"The Refining Unit formula '{id}' has no valid production timing.");
                if (!usedInputs.Add(input.Id))
                    throw new InvalidDataException($"Multiple ungated Refining Unit formulas select input '{input.Id}'.");
                recipes.Add(ProductionRecipe(id, input, output, rounds * msPerRound, totalProgress));
            }

            RequireShell("furnance_crystal_shell_1", "item_originium_ore");
            RequireShell("furnance_crystal_shell_2", "item_crystal_powder");
            var result = new JObject
            {
                ["production"] = new JObject
                {
                    ["recipes"] = recipes, ["stackLimit"] = stackLimit,
                    ["backpackGoal"] = new JObject
                    {
                        ["missionId"] = missionId, ["questId"] = questId, ["conditionId"] = conditionId,
                        ["itemId"] = shellId, ["count"] = targetCount,
                    },
                },
            };
            if (GrinderProduction(mission, Table) is { } grinder)
                result["grinder"] = grinder;
            return result;

            JToken Table(string name) => Read(Path.Combine(tableDir, name + ".json"));
            void Omit(string id, string reason) => reportOmission?.Invoke($"RefiningProduction: omitted {id}: {reason}.");

            bool SolidItem(string id, int count) => (string?)items[id]?["id"] == id && (int?)items[id]?["phaseType"] == 1 &&
                (int?)items[id]?["buildingBufferStackLimit"] == stackLimit && count <= stackLimit;

            void RequireShell(string id, string input)
            {
                if (!recipes.Any(recipe => (string?)recipe["formulaId"] == id && (string?)recipe["inputItemId"] == input &&
                    (int?)recipe["inputCount"] == 1 && (string?)recipe["outputItemId"] == shellId && (int?)recipe["outputCount"] == 1))
                    throw new InvalidDataException($"Missing supported authored Origocrust formula '{id}'.");
            }
        }

        private static JObject ProductionRecipe(string id, (string Id, int Count) input, (string Id, int Count) output, int durationMs, int progress) => new()
        {
            ["formulaId"] = id, ["inputItemId"] = input.Id, ["inputCount"] = input.Count,
            ["outputItemId"] = output.Id, ["outputCount"] = output.Count, ["durationMs"] = durationMs,
            ["totalProgress"] = progress,
        };

        private static (string Id, int Count)? SingleItem(JToken? product)
        {
            if (product is JArray { Count: 1 } groups && groups[0]["group"] is JArray { Count: 1 } items &&
                (string?)items[0]["id"] is { Length: > 0 } id && (int?)items[0]["count"] is int count && count > 0)
                return (id, count);
            return null;
        }

        private static bool SolidBinding(JToken? binding, JToken? ports) =>
            binding is JArray { Count: 1 } entries && entries[0]["pipePortPhaseType"] is JArray { Count: 0 } &&
            entries[0]["bindingPortIndices"] is JArray indices && indices.Values<int>().SequenceEqual(new[] { 0, 1, 2 }) &&
            ports is JArray portList && portList.Where(port => (bool?)port["isPipe"] == false)
                .Select(port => (int?)port["index"] ?? -1).SequenceEqual(new[] { 0, 1, 2 });
    }
}

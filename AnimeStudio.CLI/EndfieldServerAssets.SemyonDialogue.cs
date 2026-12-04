#nullable enable
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private const string SemyonInfoOption = "option_dlg_map01_lv001_env_10_1_001";
        private const string SemyonTradeOption = "option_dlg_map01_lv001_env_10_1_002";
        private const string SemyonExitOption = "option_dlg_map01_lv001_env_10_1_003";

        internal static (int[] Options, int Finish) SemyonStoryDialogue(JObject graph, JToken numbers)
        {
            string[] types = ["TreeTrunkNode", "TreeTrunkNode", "TreeExActorNode", "TransitionNode", "TreeOptionNode", "TransitionNode",
                "TreeTrunkNode", "TreeTrunkNode", "TransitionNode", "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode",
                "TreeExActorNode", "TreeExActorNode", "TreeTrunkNode", "TreeOptionNode", "TreeOpenUINode", "TreeFinishNode", "TreeFinishNode",
                "TreeExActorNode", "TreeExActorNode", "TreeExActorNode", "TreeExActorNode", "TreeExActorNode", "TreeExActorNode",
                "TreeExActorNode", "TreeExSummaryNode"];
            (string?, string?)[] edges = [("0", "1"), ("0", "26"), ("0", "27"), ("1", "2"), ("1", "3"), ("3", "4"),
                ("4", "5"), ("5", "6"), ("6", "7"), ("7", "8"), ("7", "23"), ("7", "24"), ("7", "25"), ("8", "9"),
                ("9", "10"), ("10", "11"), ("11", "12"), ("12", "13"), ("12", "14"), ("12", "15"), ("15", "16"),
                ("15", "20"), ("15", "21"), ("15", "22"), ("16", "17"), ("17", "18"), ("17", "19")];
            const string rescue = "option_dlg_e1m3_10_1_001";
            var nodes = RootedDialogueNodes(graph, 2, types, edges, "Semyon's story dialogue");
            if (!AuthoredDialogueOptions(nodes[4], numbers, (rescue, 949, 84)) || (bool?)nodes[16]["_canSkip"] != false ||
                !AuthoredDialogueOptions(nodes[16], numbers, (SemyonTradeOption, 20, 4284)) || !SemyonOpenShop(nodes[17]) ||
                !RefiningFinish(nodes[18], 0) || !RefiningFinish(nodes[19], 0))
                throw new InvalidDataException("Semyon's story dialogue must reach the authored rescue option and shop, with the same finish on either shop exit.");
            return ([(int)numbers[rescue]!, (int)numbers[SemyonTradeOption]!], 0);
        }

        internal static JObject SemyonEnvironmentDialogue(JObject graph, JToken numbers)
        {
            string[] types = ["TreeTrunkNode", "TreeOptionNode", "TreeTrunkNode", "TreeTrunkNode", "TreeTrunkNode", "TransitionNode",
                "TreeOpenUINode", "TreeFinishNode", "TreeFinishNode"];
            (string?, string?)[] edges = [("0", "1"), ("1", "2"), ("1", "5"), ("1", "8"), ("2", "3"), ("3", "4"),
                ("4", "1"), ("5", "6"), ("6", "7")];
            var nodes = RootedDialogueNodes(graph, 1, types, edges, "Semyon's environmental dialogue");
            if ((bool?)nodes[1]["_canSkip"] != false || !AuthoredDialogueOptions(nodes[1], numbers,
                (SemyonInfoOption, 58, 4283), (SemyonTradeOption, 59, 4284), (SemyonExitOption, 60, 4285)) ||
                (string?)nodes[1]["_normalOptions"]?[1]?["overrideOptionIconType"] != "trade" ||
                (string?)nodes[1]["_normalOptions"]?[2]?["overrideOptionIconType"] != "exit" ||
                !SemyonOpenShop(nodes[6]) || !RefiningFinish(nodes[7], 1) || !RefiningFinish(nodes[8], 0))
                throw new InvalidDataException("Semyon's environmental dialogue must retain the repeatable information, trade, and exit branches.");

            return new JObject
            {
                ["infoOption"] = (int)numbers[SemyonInfoOption]!, ["tradeOption"] = (int)numbers[SemyonTradeOption]!,
                ["tradeFinishId"] = (int)nodes[7]["finishId"]!, ["exitOption"] = (int)numbers[SemyonExitOption]!, ["exitFinishId"] = 0,
            };
        }

        private static JArray RootedDialogueNodes(JObject graph, int type, string[] types, (string?, string?)[] edges, string owner)
        {
            const string prefix = "Beyond.Gameplay.Dialog";
            if ((int?)graph["derivedData"]?["_dialogType"] != type || graph["nodes"] is not JArray nodes || nodes.Count != types.Length ||
                nodes.Select((node, index) => (string?)node["$id"] == index.ToString(CultureInfo.InvariantCulture) &&
                    (string?)node["$type"] == prefix + types[index]).Any(valid => !valid) ||
                graph["connections"] is not JArray links || !links.Select(edge =>
                    ((string?)edge["_sourceNode"]?["$ref"], (string?)edge["_targetNode"]?["$ref"])).SequenceEqual(edges))
                throw new InvalidDataException($"{owner} does not match its authored rooted graph.");
            return nodes;
        }

        private static bool AuthoredDialogueOptions(JToken node, JToken numbers, params (string Id, int Logic, int Wire)[] expected) =>
            (bool?)node["_hasExOption"] != true && node["_normalOptions"] is JArray options && options.Count == expected.Length &&
            options.Select((row, index) => (string?)row["_optionId"] == expected[index].Id && (int?)row["logicId"] == expected[index].Logic &&
                ((int?)row["index"] ?? 0) == index && (int?)numbers[expected[index].Id] == expected[index].Wire).All(valid => valid);

        private static bool SemyonOpenShop(JToken node)
        {
            var action = node["_actionData"];
            if ((string?)action?["$type"] != "Beyond.Gameplay.DialogOpenUIAction" || (int?)action["actionEnum"] != 57 ||
                (int?)action["panelType"] != 6 || (bool?)action["continueAfterOpen"] == true ||
                (string?)action["param"] is not { Length: > 0 } parameters)
                return false;
            var config = JObject.Parse(parameters);
            return config.Count == 1 && (string?)config["shopGroupId"] == SemyonShopGroup;
        }
    }
}

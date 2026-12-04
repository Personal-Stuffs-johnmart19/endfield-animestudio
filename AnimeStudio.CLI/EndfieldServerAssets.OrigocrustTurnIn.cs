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
        private const string OrigocrustDialogueQuest = "e1m3_q#49";
        private const string OrigocrustSubmitQuest = "e1m3_q#61";
        private const string OrigocrustDialogue = "dlg_e1m3_7";
        private const string OrigocrustSubmitId = "submit_e1m3_crystalshell2";
        private const string OrigocrustItem = "item_crystal_shell";
        private const string OrigocrustFirstOption = "option_dlg_e1m3_7_1_001";
        private const string OrigocrustAlternateOption = "option_dlg_e1m3_7_1_002";
        private const string OrigocrustSecondOption = "option_dlg_e1m3_7_2_001";

        internal static int OrigocrustDialogueFinish(JObject graph, JToken numbers)
        {
            const string prefix = "Beyond.Gameplay.Dialog";
            string[] types =
            [
                "TreeIfNode", "TreeOpenUINode", "TreeTrunkNode", "TreeOptionNode", "TransitionNode", "TreeTrunkNode",
                "TreeTrunkNode", "TreeTrunkNode", "TreeOptionNode", "TransitionNode", "TreeTrunkNode", "TreeTrunkNode", "TreeFinishNode",
                "TreeExActorNode", "TreeExActorNode", "TreeExActorNode", "TreeExActorNode", "TreeExActorNode",
                "TreeExActorNode", "TreeExActorNode", "TreeExActorNode", "TreeFinishNode",
            ];
            // The paid and already-completed branches converge at node 2. Both
            // options at node 3 continue to node 4 as distinct authored edges.
            (string?, string?)[] edges =
            [
                ("0", "1"), ("0", "2"), ("1", "2"), ("1", "21"), ("2", "3"), ("2", "18"), ("2", "19"), ("2", "20"),
                ("3", "4"), ("3", "4"), ("4", "5"), ("5", "6"), ("6", "7"), ("6", "15"), ("6", "16"), ("6", "17"),
                ("7", "8"), ("8", "9"), ("9", "10"), ("10", "11"), ("11", "12"), ("11", "13"), ("11", "14"),
            ];
            if (graph["nodes"] is not JArray nodes || nodes.Count != types.Length ||
                nodes.Select((node, index) => (string?)node["$id"] == index.ToString(CultureInfo.InvariantCulture) &&
                    (string?)node["$type"] == prefix + types[index]).Any(valid => !valid) ||
                graph["connections"] is not JArray connections || !connections.Select(edge =>
                    ((string?)edge["_sourceNode"]?["$ref"], (string?)edge["_targetNode"]?["$ref"])).SequenceEqual(edges))
                throw new InvalidDataException("Andre's Origocrust dialogue no longer has its authored payment and choice branches.");
            VerifyDeferredRefiningSubmission(nodes[0], nodes[1], OrigocrustSubmitQuest, OrigocrustSubmitId);
            if (!RefiningFinish(nodes[12], 0) || !RefiningFinish(nodes[21], 1) ||
                !Options(nodes[3], (OrigocrustFirstOption, 41, 2372), (OrigocrustAlternateOption, 42, 2373)) ||
                !Options(nodes[8], (OrigocrustSecondOption, 43, 2374)))
                throw new InvalidDataException("Andre's Origocrust dialogue no longer has its authored choices and separate finishes.");
            return 0;

            bool Options(JToken node, params (string Id, int Logic, int Number)[] expected) =>
                (bool?)node["_canSkip"] != true && (bool?)node["_hasExOption"] != true &&
                node["_normalOptions"] is JArray options && options.Count == expected.Length &&
                options.Select((row, index) => (string?)row["_optionId"] == expected[index].Id &&
                    (int?)row["logicId"] == expected[index].Logic && ((int?)row["index"] ?? 0) == index &&
                    (int?)numbers[expected[index].Id] == expected[index].Number).All(valid => valid);
        }

        private static int OrigocrustSubmitCount(string tableDir)
        {
            var submit = Data(Path.Combine(tableDir, "SubmitItem.json"))[OrigocrustSubmitId];
            var item = Data(Path.Combine(tableDir, "ItemTable.json"))[OrigocrustItem];
            var itemType = Data(Path.Combine(tableDir, "ItemTypeTable.json"))["8"];
            if ((string?)submit?["submitId"] != OrigocrustSubmitId || submit["paramData"] is not JArray { Count: 1 } terms ||
                (int?)terms[0]["type"] != 1 || terms[0]["paramList"] is not JArray { Count: 2 } parameters ||
                parameters[0]["valueStringList"] is not JArray { Count: 1 } items || (string?)items[0] != OrigocrustItem ||
                parameters[1]["valueIntList"] is not JArray { Count: 1 } counts || (int?)counts[0] is not int count || count != 30 ||
                parameters.Any(row => (int?)row["valueType"] != 0 || (int?)row["realType"] != 0) ||
                (string?)item?["id"] != OrigocrustItem || (int?)item["type"] != 8 ||
                (int?)itemType?["itemType"] != 8 || (int?)itemType["storageSpace"] != 3)
                throw new InvalidDataException("Andre's Origocrust hand-in no longer consumes 30 items of the authored material.");
            return count;
        }
    }
}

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
        private const string RefiningReturnQuest = "e1m3_q#17";
        private const string RefiningSubmitQuest = "e1m3_q#43";
        private const string RefiningReturnDialogue = "dlg_e1m3_6";
        private const string RefiningReturnSubmitId = "submit_e1m3_fixtool";
        private const string RefiningReturnSummary = "summary_e1m3_5_001";
        private const int RefiningReturnCancelFinish = 1;

        internal static int RefiningReturnDialogueFinish(JObject graph)
        {
            const string prefix = "Beyond.Gameplay.DialogTree";
            string[] nodeTypes =
            [
                "IfNode", "TrunkNode", "ExSummaryNode", "OpenUINode", "TrunkNode",
                "TrunkNode", "TrunkNode", "TrunkNode", "FinishNode", "FinishNode",
            ];
            // The native If node selects output one when true. SubmitItemCtrl uses
            // output zero on success and output one when the player cancels.
            (string?, string?)[] edges =
            [
                ("0", "1"), ("0", "4"), ("1", "2"), ("1", "3"), ("3", "4"),
                ("3", "9"), ("4", "5"), ("5", "6"), ("6", "7"), ("7", "8"),
            ];
            if (graph["nodes"] is not JArray nodes || nodes.Count != nodeTypes.Length ||
                nodes.Select((node, index) => (string?)node["$id"] == index.ToString(CultureInfo.InvariantCulture) &&
                    (string?)node["$type"] == prefix + nodeTypes[index]).Any(valid => !valid) ||
                graph["connections"] is not JArray connections || !connections.Select(edge =>
                    ((string?)edge["_sourceNode"]?["$ref"], (string?)edge["_targetNode"]?["$ref"])).SequenceEqual(edges))
                throw new InvalidDataException("The return to Andre dialogue no longer has its authored branches.");

            VerifyDeferredRefiningSubmission(nodes[0], nodes[3], RefiningSubmitQuest, RefiningReturnSubmitId);
            if (!RefiningFinish(nodes[8], 0) || !RefiningFinish(nodes[9], RefiningReturnCancelFinish))
                throw new InvalidDataException("The return to Andre dialogue no longer has separate success and cancel finishes.");
            return 0;
        }

        private static void VerifyDeferredRefiningSubmission(JToken entry, JToken panel, string questId, string submitId)
        {
            var completed = entry["_dialogIfData"]?["condition"];
            var submit = panel["_actionData"];
            if ((string?)completed?["$type"] != "Beyond.Gameplay.CheckQuestState" ||
                (string?)completed["_questId"]?["constValue"] != questId ||
                completed["_comparer"] is not JObject comparer ||
                (comparer.Count != 0 && (comparer.Count != 1 || (int?)comparer["constValue"] != 0)) ||
                (int?)completed["_targetQuestState"]?["constValue"] != 3 ||
                (string?)submit?["$type"] != "Beyond.Gameplay.DialogOpenUIAction" || (int?)submit["actionEnum"] != 57 ||
                ((int?)submit["panelType"] ?? 0) != 0 || (bool?)submit["_canSkip"] == true ||
                (bool?)submit["continueAfterOpen"] == true || (bool?)submit["syncSubmitToServerImmediately"] == true ||
                (string?)submit["param"] is not { Length: > 0 } parameters)
                throw new InvalidDataException($"Andre's dialogue no longer checks the {questId} hand-in and defers the submission until dialogue finish.");

            var submission = JObject.Parse(parameters);
            if (submission.Count != 2 || (string?)submission["submitId"] != submitId || (string?)submission["questId"] != questId)
                throw new InvalidDataException($"Andre's dialogue no longer links {submitId} to the {questId} mission hand-in.");
        }

        private static bool RefiningFinish(JToken node, int finish) => ((int?)node["finishId"] ?? 0) == finish &&
            ((int?)node["dialogFinishType"] ?? 0) == 0 && node["finishNum"] == null;

        internal static (string Item, int Count) RefiningReturnParts(string tableDir, JObject crewGraph)
        {
            const string itemId = "item_quest_e1m3_fixtool";
            var submit = Data(Path.Combine(tableDir, "SubmitItem.json"))[RefiningReturnSubmitId];
            var item = Data(Path.Combine(tableDir, "ItemTable.json"))[itemId];
            if ((string?)submit?["submitId"] != RefiningReturnSubmitId || submit["paramData"] is not JArray { Count: 1 } terms ||
                (int?)terms[0]["type"] != 1 || terms[0]["paramList"] is not JArray { Count: 2 } parameters ||
                parameters[0]["valueStringList"] is not JArray { Count: 1 } items || (string?)items[0] != itemId ||
                parameters[1]["valueIntList"] is not JArray { Count: 1 } quantity || (int?)quantity[0] is not int count || count != 1 ||
                parameters.Any(parameter => (int?)parameter["valueType"] != 0 || (int?)parameter["realType"] != 0) ||
                (string?)item?["id"] != itemId || (int?)item["type"] != 13 || (int?)item["maxStackCount"] != 1)
                throw new InvalidDataException("The Prototype Parts hand-in no longer consumes one authored quest item.");

            var summary = Data(Path.Combine(tableDir, "DialogSummaryTable.json"))[RefiningReturnSummary];
            var english = Data(Path.Combine(tableDir, "I18nTextTable_EN.json"));
            if (crewGraph["nodes"] is not JArray { Count: > 0 } nodes ||
                nodes.SingleOrDefault(node => (string?)node["$type"] == "Beyond.Gameplay.DialogTreeExSummaryNode" &&
                    (string?)node["_actionData"]?["summaryId"] == RefiningReturnSummary) is not JObject summaryNode ||
                crewGraph["connections"] is not JArray connections || !connections.Any(edge =>
                    (string?)edge["_sourceNode"]?["$ref"] == (string?)nodes[0]["$id"] &&
                    (string?)edge["_targetNode"]?["$ref"] == (string?)summaryNode["$id"]) ||
                (long?)summary?["id"] is not long textId || (string?)english[textId.ToString(CultureInfo.InvariantCulture)] is not { } story ||
                (long?)item["name"]?["id"] is not long itemNameId || (string?)english[itemNameId.ToString(CultureInfo.InvariantCulture)] is not { Length: > 0 } itemName ||
                !story.Contains(itemName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The rescued crew dialogue no longer identifies the Prototype Parts handoff.");

            // The summary identifies the story handoff. SubmitItem alone supplies the quantity.
            return (itemId, count);
        }
    }
}

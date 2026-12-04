#nullable enable
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private const string OpenGrinderGuide = "guide_group_open_grinder";
        private const string OpenGrinderQuest = "e1m3_q#24";
        private const string OpenGrinderCondition = "807c2315";

        internal static bool HasOpenGrinderGuidePath(JToken asset, string name, JArray steps, JArray references, int? start, JToken? rule)
        {
            const string gameplay = "Beyond.Gameplay";
            const string conditions = gameplay + ".Conditions";
            const string ore = "item_originium_ore";
            const string panel = "FacMachineCrafter";
            const string inventoryPath = "FacMachineCrafterPanel/InventoryArea/Content/ContentAnimation/";
            const string bagPath = inventoryPath + "ItemBagNode/ItemBag/FullBg/ItemBagContent/ItemList";
            const string depotPath = inventoryPath + "DepotNode/Depot/Content/DepotContent/ItemList";
            var controller = name == OpenGrinderGuide + "_ct";
            var origin = asset["$animestudio"];
            int[] opening = controller ? [26, 15, 16, 17] : [20, 21, 22, 23];
            var depotOre = controller ? 10 : 9;
            var noOre = controller ? 9 : 12;
            var expectedSteps = opening.Concat(new[] { 2, 6, 7, depotOre, noOre }).ToArray();
            if (name != OpenGrinderGuide && !controller || start != opening[0] ||
                (long?)origin?["pathId"] != (controller ? 2864489573653721090L : 6938542573701261615L) ||
                (int?)origin["classId"] != 114 || (string?)origin["name"] != name ||
                (bool?)origin["managedReferencesRegistryFullyDecoded"] != true ||
                !MainGuideRule(rule, "CombineCondition", gameplay) ||
                (string?)rule?["data"]?["conditionEvalString"] != "{0} and {1}" ||
                rule?["data"]?["subConditions"] is not JArray { Count: 2 } gate ||
                asset["stepInfos"]?["_keyData"] is not JArray keys || !keys.Values<int>().SequenceEqual(expectedSteps) ||
                !steps.Select(step => (int?)step["id"]).SequenceEqual(expectedSteps.Select(id => (int?)id)) ||
                asset["branchInfos"]?["_keyData"] is not JArray branchKeys || !branchKeys.Values<int>().SequenceEqual(new[] { 1, 8 }) ||
                asset["branchInfos"]?["_valueData"] is not JArray { Count: 2 } branches)
                return false;

            var inFactory = Ref(gate[0]);
            var buildingPanel = Ref(gate[1]);
            var bag = Branch(branches[0], 1, 2, 6);
            var owned = Branch(branches[1], 8, depotOre, noOre);
            if (!MainGuideRule(inFactory, "CheckIsInFacMainRegion", conditions) || (int?)Constant(inFactory, "_isInFacMainRegion") != 1 ||
                !MainGuideRule(buildingPanel, "OnBuildingPanelOpen", conditions) || (string?)Constant(buildingPanel, "_buildingId") != "grinder_1" ||
                (int?)Constant(buildingPanel, "_needWaitAnimation") != 0 ||
                !MainGuideRule(bag, "PlayerHasItemInItemBag", gameplay) || (string?)Constant(bag, "_itemId") != ore ||
                (int?)Constant(bag, "_compareOperator") != 3 || (int?)Constant(bag, "_targetItemCount") != 1 ||
                !MainGuideRule(owned, "PlayerHasItem", gameplay) || (string?)Constant(owned, "_itemId") != ore ||
                (int?)Constant(owned, "_comparer") != 3 || (int?)Constant(owned, "_progressToCompare") != 1)
                return false;

            var byId = steps.ToDictionary(step => (int)step["id"]!);
            if (!Path([.. opening, 1]) || !Path([6, 7, 8]) || !Path([2, -1]) || !Path([depotOre, -1]) || !Path([noOre, -1]) ||
                !Highlight(opening[2], $"FormulaPanel/Main/Content/ScrollList/Container/ModeGroupCell1/ModeCellsNode/{GrinderPowderFormula}/FormulaCell"))
                return false;

            foreach (var (id, step) in byId)
            {
                var waitPanel = id == opening[0] ? panel : id == opening[2] ? "Formula" : "";
                if ((string?)step["waitPanelOpenName"] != waitPanel || (long?)step["startCondition"]?["rid"] != -2)
                    return false;
                if (id == 2 || id == depotOre)
                {
                    var cache = Ref(step["finishCondition"]);
                    if (!MainGuideRule(cache, "OnFacCurMachineCacheAddItem", conditions) || (string?)Constant(cache, "_itemId") != ore ||
                        (int?)Constant(cache, "_num") != 1 || (int?)Constant(cache, "_isIn") != 1)
                        return false;
                    continue;
                }

                var action = controller ? id switch
                {
                    15 => "fac_machine_show_formula",
                    17 => "common_back",
                    6 => "fac_inventory_area_switch",
                    _ => null,
                } : null;
                var finish = Ref(step["finishCondition"]);
                if (action == null ? (long?)step["finishCondition"]?["rid"] != -2 :
                    !MainGuideRule(finish, "OnPlayerActionTriggerOnly", conditions) || (string?)Constant(finish, "_actionId") != action)
                    return false;
            }

            var endAction = controller ? 24 : 18;
            if ((int?)asset["groupInfo"]?["clientEndActionId"] != endAction || asset["dataMap"]?["actionList"] is not JArray handles)
                return false;
            var actions = handles.Select(Ref).ToArray();
            return RestoresScroll(actions.SingleOrDefault(row => (int?)row?["data"]?["_ID"] == endAction), bagPath, endAction + 1) &&
                RestoresScroll(actions.SingleOrDefault(row => (int?)row?["data"]?["_ID"] == endAction + 1), depotPath, -1);

            JToken? Ref(JToken? handle) => references.SingleOrDefault(row => (long?)row["rid"] == (long?)handle?["rid"]);
            JToken? Branch(JToken row, int id, int yes, int no) => (int?)row["id"] == id &&
                (int?)row["nextStepIfTrueId"] == yes && (int?)row["nextStepIfFalseId"] == no ? Ref(row["branchCondition"]) : null;
            bool Path(int[] path) => path.Zip(path.Skip(1)).All(pair => (int?)byId[pair.First]["nextStepId"] == pair.Second);
            bool Highlight(int id, string path) => byId[id]["uiHighlightInfos"] is JArray highlights &&
                highlights.Any(highlight => (string?)highlight["path"] == path);
            static bool RestoresScroll(JToken? action, string path, int next) => MainGuideRule(action, "ToggleScrollRect", "Beyond.Gameplay.Actions") &&
                (string?)Constant(action, "_scrollRectPath") == path && (int?)Constant(action, "_scrollEnabled") == 1 &&
                (int?)action?["data"]?["_nextID"] == next;
        }
    }
}

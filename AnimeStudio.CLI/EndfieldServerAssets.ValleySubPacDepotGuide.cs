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
        private const string SubPacDepotGuide = "guide_group_depot_unloader_e1m6";

        private static JObject ExportSubPacDepotGuide(string guideAssets, string taskId, string taskCondition)
        {
            if (!Directory.Exists(guideAssets))
                throw new DirectoryNotFoundException("ValleySubPac needs the converted Depot Unloader guides. Use --guide-assets to select their folder.");

            var variants = new HashSet<string>(StringComparer.Ordinal);
            foreach (var file in Directory.EnumerateFiles(guideAssets, SubPacDepotGuide + "*.json", SearchOption.AllDirectories))
            {
                var asset = Read(file);
                var name = (string?)asset["m_Name"];
                var pathId = name switch
                {
                    SubPacDepotGuide => -5728263560747046140L,
                    SubPacDepotGuide + "_mb" => -4546103201433249679L,
                    SubPacDepotGuide + "_ct" => -1697901749367575405L,
                    _ => 0L,
                };
                if (pathId == 0) continue;
                if (!variants.Add(name!) || !DepotGuidePath(asset, pathId, name == SubPacDepotGuide + "_ct"))
                    throw new InvalidDataException($"Guide asset {file} no longer matches the authored Depot Unloader task.");
            }
            if (variants.Count != 3)
                throw new InvalidDataException($"PC, mobile and controller Depot Unloader guides are required in {guideAssets}.");
            return new JObject
            {
                ["groupId"] = SubPacDepotGuide, ["activeQuestId"] = SubPacLoaderQuest,
                ["taskId"] = taskId, ["conditionId"] = taskCondition,
            };
        }

        private static bool DepotGuidePath(JToken asset, long pathId, bool controller)
        {
            const string game = "Beyond.Gameplay";
            const string conditions = game + ".Conditions";
            const string hud = "MainHudPanel/Main/TopNode/TopRightBtns/NormalNode/";
            const string close = "InventoryPanel/Content/CloseButton";
            const string ore = "InventoryPanel/Content/DepotNode/Depot/Content/DepotContent/ItemList/Container/Item_item_originium_ore";

            var origin = asset["$animestudio"];
            var group = asset["groupInfo"];
            if ((long?)origin?["pathId"] != pathId || (int?)origin?["classId"] != 114 ||
                (bool?)origin?["managedReferencesRegistryFullyDecoded"] != true || (int?)asset["guideScope"] != 1 ||
                (string?)group?["id"] != SubPacDepotGuide || (int?)group["startStepNodeId"] != 3 ||
                (int?)group["clientOnly"] != 0 || (int?)group["type"] != 1 || (int?)group["autoAcceptWhenComplete"] != 0 ||
                (int?)group["clientEndActionId"] != -1 || (long?)group["closeCondition"]?["rid"] != -2 ||
                (long?)group["autoCloseCondition"]?["rid"] != -2 ||
                asset["branchInfos"]?["_valueData"] is not JArray { Count: 0 } ||
                asset["stepInfos"]?["_valueData"] is not JArray steps ||
                asset["references"]?["RefIds"] is not JArray refs)
                return false;

            JToken? Ref(JToken? handle) => refs.SingleOrDefault(row => (long?)row["rid"] == (long?)handle?["rid"]);
            var start = Ref(group["startCondition"]);
            if (!MainGuideRule(start, "CombineCondition", game) || (string?)start?["data"]?["conditionEvalString"] != "{0} and {1}" ||
                start?["data"]?["subConditions"] is not JArray { Count: 2 } rules)
                return false;
            var quest = Ref(rules[0]);
            if (!MainGuideRule(quest, "CheckQuestState", game) ||
                (string?)Constant(quest, "_questId") != SubPacLoaderQuest || (int?)Constant(quest, "_comparer") != 0 ||
                (int?)Constant(quest, "_targetQuestState") != 2 || !MainGuideRule(Ref(rules[1]), "InMainHud", game))
                return false;

            int[] ids = controller ? [3, 4, 8, 9] : [3, 4, 5];
            string[] paths = controller
                ? [hud + "ControllerBtnList/KeyHint", "QuickMenuPanel/Main/CenterNode/MainCycle/QuickMenuContent/QuickMenuCenterCell_inventory/inventory/IconNode", ore, close]
                : [hud + "InventoryBtn", ore, close];
            string[] actions = controller ? ["common_open_quick_menu_start", "navigation_target_click", "", "common_cancel"] : ["", "", ""];
            if (steps.Count != ids.Length) return false;
            for (var i = 0; i < ids.Length; ++i)
            {
                var step = steps[i];
                if ((int?)step["id"] != ids[i] || (int?)step["nextStepId"] != (i + 1 < ids.Length ? ids[i + 1] : -1) ||
                    (int?)step["isKeyStep"] != 0 || (long?)step["startCondition"]?["rid"] != -2 ||
                    (string?)step["enableActionId"] != actions[i] || (string?)Only(step["uiHighlightInfos"])?["path"] != paths[i] ||
                    (string?)step["waitPanelOpenName"] != (paths[i] == ore ? "Inventory" : ""))
                    return false;
                var finish = Ref(step["finishCondition"]);
                if (controller && i == 1)
                {
                    if (!MainGuideRule(finish, "OnQuickMenuSystemHover", conditions) ||
                        (string?)Constant(finish, "_systemId") != "inventory") return false;
                }
                else if (actions[i].Length > 0)
                {
                    if (!MainGuideRule(finish, "OnPlayerActionTriggerOnly", conditions) ||
                        (string?)Constant(finish, "_actionId") != actions[i]) return false;
                }
                else if ((long?)step["finishCondition"]?["rid"] != -2) return false;
            }
            return true;
        }
    }
}

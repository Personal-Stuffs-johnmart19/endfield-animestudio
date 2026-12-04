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
        private const string CommProductionGuide = "guide_group_produce_equip_2";
        private const string CommEquipmentGuide = "guide_group_char_equip";
        private const string CommArmorItem = "item_equip_t0_parts_tundra01_body_01";
        private const string CommGuideCloseMission = "e1m4";

        internal static (JObject? Production, JObject? Equipment) CommFinaleGuides(string folder)
        {
            if (!Directory.Exists(folder)) return (null, null);
            var production = Guide(CommProductionGuide, keyed: false);
            var equipment = Guide(CommEquipmentGuide, keyed: true);
            if ((production == null) != (equipment == null))
                throw new InvalidDataException("The communications finale needs both equipment guides in the selected guide corpus.");
            if (production != null) production["armorItemId"] = CommArmorItem;
            if (equipment != null) equipment["prerequisiteGuideId"] = CommProductionGuide;
            return (production, equipment);

            JObject? Guide(string id, bool keyed)
            {
                var variants = new HashSet<string>(StringComparer.Ordinal);
                foreach (var file in Directory.EnumerateFiles(folder, id + "*.json", SearchOption.AllDirectories))
                {
                    var asset = Read(file);
                    var name = (string?)asset["m_Name"];
                    if (name != id && name != id + "_ct" && name != id + "_mb") continue;
                    if (!variants.Add(name!) || !CommFinaleGuideVariant(asset, name!, keyed))
                        throw new InvalidDataException($"Guide asset {file} no longer follows the authored communications finale paths.");
                }
                if (variants.Count == 0) return null;
                if (variants.Count != 3) throw new InvalidDataException($"The PC, controller and mobile assets for {id} are required to validate it.");
                return new JObject
                {
                    ["groupId"] = id, ["keyStep"] = keyed,
                    // EquipTech is gated by UnlockSystemType.EquipProduce. CharInfo has no phase-level unlock gate.
                    ["requiredSystems"] = keyed ? new JArray() : new JArray(67), ["closeMissionId"] = CommGuideCloseMission,
                };
            }
        }

        internal static bool CommFinaleGuideVariant(JToken asset, string name, bool equipment)
        {
            const string gameplay = "Beyond.Gameplay";
            const string conditions = gameplay + ".Conditions";
            var id = equipment ? CommEquipmentGuide : CommProductionGuide;
            var pathId = name switch
            {
                CommEquipmentGuide => -3654871017237620282L,
                CommEquipmentGuide + "_ct" => -5847606801153596876L,
                CommEquipmentGuide + "_mb" => -5509549521236833735L,
                CommProductionGuide => 4153894535429886885L,
                CommProductionGuide + "_ct" => 1297931992128075864L,
                CommProductionGuide + "_mb" => -9219561506793137288L,
                _ => 0L,
            };
            var origin = asset["$animestudio"];
            var group = asset["groupInfo"];
            var controller = name == id + "_ct";
            if (pathId == 0 || (string?)asset["m_Name"] != name || (long?)origin?["pathId"] != pathId ||
                (int?)origin["classId"] != 114 || (string?)origin["name"] != name || (bool?)origin["managedReferencesRegistryFullyDecoded"] != true ||
                (int?)asset["guideScope"] != 1 || (string?)group?["id"] != id || (int?)group["type"] != 1 ||
                (int?)group["clientOnly"] != 0 || (int?)group["autoAcceptWhenComplete"] != 0 || (int?)group["clientEndActionId"] != -1 ||
                (int?)group["needFlushSync"] != (equipment ? 1 : 0) || (long?)group["autoCloseCondition"]?["rid"] != -2 ||
                (int?)group["startStepNodeId"] != (equipment ? 4 : controller ? 3 : 2) ||
                asset["references"]?["RefIds"] is not JArray references || asset["stepInfos"]?["_keyData"] is not JArray keys ||
                asset["stepInfos"]?["_valueData"] is not JArray steps || steps.Any(row => (int?)row["isKeyStep"] is not (0 or 1)) ||
                asset["branchInfos"]?["_keyData"] is not JArray branchIds || asset["branchInfos"]?["_valueData"] is not JArray branches)
                return false;

            var close = Ref(group["closeCondition"]);
            var start = Ref(group["startCondition"]);
            if (!MainGuideRule(close, "CheckMissionState", gameplay) || (string?)Constant(close, "_missionId") != CommGuideCloseMission ||
                (int?)Constant(close, "_comparer") != 0 || (int?)Constant(close, "_targetMissionState") != 3)
                return false;
            var ids = keys.Values<int>().ToArray();
            if (!steps.Select(row => (int?)row["id"]).SequenceEqual(ids.Select(stepId => (int?)stepId)) || ids.Distinct().Count() != ids.Length)
                return false;
            var byId = steps.ToDictionary(row => (int)row["id"]!);
            return equipment ? Equipment() : Production();

            bool Equipment()
            {
                const string items = "CharInfoEquipPanel/Main/LeftNode/Con/CommonItemList/Main/ItemList";
                if (!MainGuideRule(start, "CombineCondition", gameplay) || (string?)start?["data"]?["conditionEvalString"] != "{0} and {1}" ||
                    start["data"]?["subConditions"] is not JArray { Count: 2 } gate || !MainGuideRule(Ref(gate[0]), "InMainHud", gameplay) ||
                    !MainGuideRule(Ref(gate[1]), "CheckGuideGroupComplete", gameplay) ||
                    (string?)Constant(Ref(gate[1]), "_guideGroupId") != CommProductionGuide || (int?)Constant(Ref(gate[1]), "_completeType") != 0 ||
                    branches.Count != 0 || branchIds.Count != 0)
                    return false;
                int[] ordered = controller ? [4, 5, .. Enumerable.Range(9, 11)] : [.. Enumerable.Range(4, 13)];
                var key = controller ? 15 : 12;
                if (!ids.SequenceEqual(ordered) || !Links([.. ordered, -1]) || !Highlight(key, "/BtnEquip")) return false;
                foreach (var (number, step) in byId)
                {
                    if ((int?)step["isKeyStep"] != (number == key ? 1 : 0) ||
                        (string?)step["waitPanelOpenName"] != (number == (controller ? 10 : 6) ? "CharInfoEquipSlot" : ""))
                        return false;
                    if (number == (controller ? 9 : 5) && !StartRule(number, "OnCharInfoModelInitFinish", null, null)) return false;
                    if (number == (controller ? 13 : 9) && !StartRule(number, "OnUIScrollListGraduallyShowFinished", "_listPath", items)) return false;
                    if (number != (controller ? 9 : 5) && number != (controller ? 13 : 9) && (long?)step["startCondition"]?["rid"] != -2) return false;
                    if (!controller && (long?)step["finishCondition"]?["rid"] != -2) return false;
                }
                return !controller || Input(4, "common_open_quick_menu_start") && Input(9, "navigation_target_click") &&
                    Input(12, "navigation_target_click") && Input(key, "char_info_equip_put_on") && Input(16, "common_back");
            }

            bool Production()
            {
                int[] approach = controller ? [3, 6, 7, 8, 9] : [2, 3, 4, 5];
                int[] high = controller ? [10, 11, 13, 14, 15, 16, 17] : [6, 7, 9, 10, 11, 12, 13];
                int[] low = controller ? [22, 24, 25, 26, 27, 28] : [17, 19, 20, 21, 22, 23];
                int[] highMake = controller ? [18, 19, -1] : [14, -1];
                int[] lowMake = controller ? [29, 30, -1] : [24, -1];
                int[] highShort = [controller ? 21 : 16, -1];
                int[] lowShort = [controller ? 32 : 26, -1];
                int[][] paths = [approach, high, highMake, highShort, low, lowMake, lowShort];
                if (!MainGuideRule(start, "InMainHud", gameplay) || branches.Count != 3 ||
                    !branchIds.Values<int>().SequenceEqual(new[] { approach[^1], high[^1], low[^1] }) ||
                    !ids.SequenceEqual(paths.SelectMany(path => path[..^1])) || !paths.All(Links) ||
                    byId.Values.Any(step => (int?)step["isKeyStep"] != 0)) return false;

                var world = Branch(branches[0], approach[^1], high[0], low[0]);
                var modeStep = approach[^3];
                var mode = Ref(byId[modeStep]["startCondition"]);
                var panel = Ref(byId[modeStep]["finishCondition"]);
                if (!MainGuideRule(world, "CheckWorldLevel", gameplay) || (int?)Constant(world, "_compareOperator") != 3 ||
                    (int?)Constant(world, "_progressToCompare") != 4 || !MainGuideRule(mode, "CheckIsInFactoryMode", conditions) ||
                    (int?)Constant(mode, "_isInFactoryMode") != 1 || !MainGuideRule(panel, "OnUIPanelOpen", conditions) ||
                    (string?)Constant(panel, "_panelId") != "EquipTech" || (int?)Constant(panel, "_needWaitAnimation") != 0 ||
                    (string?)byId[approach[^2]]["waitPanelOpenName"] != "EquipTech" || (string?)byId[high[^2]]["waitPanelOpenName"] != "ItemTips" ||
                    (string?)byId[low[^2]]["waitPanelOpenName"] != "ItemTips" ||
                    !Materials(Branch(branches[1], high[^1], highMake[0], highShort[0])) ||
                    !Materials(Branch(branches[2], low[^1], lowMake[0], lowShort[0])) ||
                    !Highlight(highMake[^2], "/BtnMake") || !Highlight(lowMake[^2], "/BtnMake") ||
                    !Highlight(highShort[0], "/LevelTip/Content") || !Highlight(lowShort[0], "/LevelTip/Content") ||
                    (long?)byId[highShort[0]]["finishCondition"]?["rid"] != -2 || (long?)byId[lowShort[0]]["finishCondition"]?["rid"] != -2)
                    return false;

                if (asset["dataMap"]?["actionList"] is not JArray handles) return false;
                var scroll = handles.Select(Ref).Where(action => (string?)action?["type"]?["class"] == "EquipProduceScrollToItem").ToArray();
                return scroll.Length == 2 && scroll.All(action => MainGuideRule(action, "EquipProduceScrollToItem", "Beyond.Gameplay.Actions") &&
                    (string?)Constant(action, "_itemId") == CommArmorItem) &&
                    (!controller || Input(highMake[^2], "equip_tech_produce_make") && Input(lowMake[^2], "equip_tech_produce_make"));
            }

            bool Materials(JToken? rule) => MainGuideRule(rule, "CombineCondition", gameplay) &&
                (string?)rule?["data"]?["conditionEvalString"] == "{0} and {1}" &&
                rule["data"]?["subConditions"] is JArray { Count: 2 } sub &&
                Owns(Ref(sub[0]), "item_plant_tundra_wood", 2) && Owns(Ref(sub[1]), "item_crystal_shell", 10);
            static bool Owns(JToken? rule, string item, int count) => MainGuideRule(rule, "PlayerHasItem", gameplay) &&
                (string?)Constant(rule, "_itemId") == item && (int?)Constant(rule, "_comparer") == 3 && (int?)Constant(rule, "_progressToCompare") == count;
            bool StartRule(int number, string type, string? field, string? value)
            {
                var rule = Ref(byId[number]["startCondition"]);
                return MainGuideRule(rule, type, conditions) && (field == null || (string?)Constant(rule, field) == value);
            }
            bool Input(int number, string action)
            {
                var rule = Ref(byId[number]["finishCondition"]);
                return MainGuideRule(rule, "OnPlayerActionTriggerOnly", conditions) && (string?)Constant(rule, "_actionId") == action;
            }
            bool Highlight(int number, string suffix) => byId[number]["uiHighlightInfos"] is JArray highlights &&
                highlights.Any(row => ((string?)row["path"])?.EndsWith(suffix, StringComparison.Ordinal) == true);
            bool Links(int[] route) => route.Zip(route.Skip(1)).All(pair => (int?)byId[pair.First]["nextStepId"] == pair.Second);
            JToken? Ref(JToken? handle) => references.SingleOrDefault(row => (long?)row["rid"] == (long?)handle?["rid"]);
            JToken? Branch(JToken row, int branch, int yes, int no) => (int?)row["id"] == branch &&
                (int?)row["nextStepIfTrueId"] == yes && (int?)row["nextStepIfFalseId"] == no ? Ref(row["branchCondition"]) : null;
        }
    }
}

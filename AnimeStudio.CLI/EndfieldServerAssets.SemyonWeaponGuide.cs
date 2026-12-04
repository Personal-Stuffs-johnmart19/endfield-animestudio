#nullable enable
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private const string SemyonWeaponGuide = "guide_group_weapon";
        private const string SemyonWeaponQuest = "e1m3_q#79";

        internal static bool HasSemyonWeaponGuidePath(JToken asset, string name, JArray steps, JArray references, int? start)
        {
            const string gameplay = "Beyond.Gameplay";
            const string conditions = gameplay + ".Conditions";
            const string actions = gameplay + ".Actions";
            const string endmin = "chr_9000_endmin";
            const string weaponPanel = "CharInfoWeapon";
            const string upgradePanel = "WeaponExhibitUpgrade";
            var controller = name == SemyonWeaponGuide + "_ct";
            var pathId = name switch
            {
                SemyonWeaponGuide => 8002535009442836219L,
                SemyonWeaponGuide + "_ct" => -8787838673275606709L,
                SemyonWeaponGuide + "_mb" => -4433491581001051018L,
                _ => 0L,
            };
            int[] approach = controller ? [5, 6, 7, 8, 9] : [5, 6, 7, 8];
            int[] equip = controller ? [22, 23, 24, 25, 26, 27, 28, 29, 30] : [20, 21, 22, 23, 24, 25, 26, 27];
            int[] owned = controller ? [10, 11, 12, 13, 14, 15, 16] : [9, 10, 11, 12, 13, 14];
            int[] equipUpgrade = controller ? [31, 32, 33, -1] : [28, 29, 30, -1];
            int[] equipBreak = controller ? [34, 35, -1] : [31, 32, -1];
            int[] ownedUpgrade = controller ? [17, 18, 19, -1] : [15, 16, 17, -1];
            int[] ownedBreak = controller ? [20, 21, -1] : [18, 19, -1];
            int[][] paths = [approach, equip, equipUpgrade, equipBreak, owned, ownedUpgrade, ownedBreak];
            var expectedIds = paths.SelectMany(path => path[..^1]).ToArray();
            var origin = asset["$animestudio"];
            if (pathId == 0 || (long?)origin?["pathId"] != pathId || (int?)origin["classId"] != 114 || (string?)origin["name"] != name ||
                (bool?)origin["managedReferencesRegistryFullyDecoded"] != true || start != approach[0] ||
                asset["stepInfos"]?["_keyData"] is not JArray keys || !keys.Values<int>().SequenceEqual(expectedIds) ||
                !steps.Select(step => (int?)step["id"]).SequenceEqual(expectedIds.Select(id => (int?)id)) ||
                asset["branchInfos"]?["_keyData"] is not JArray branchIds || !branchIds.Values<int>().SequenceEqual(new[] { approach[^1], equip[^1], owned[^1] }) ||
                asset["branchInfos"]?["_valueData"] is not JArray { Count: 3 } branches)
                return false;

            var byId = steps.ToDictionary(step => (int)step["id"]!);
            var route = Branch(branches[0], approach[^1], equip[0], owned[0]);
            if (!paths.All(Linear) || !MainGuideRule(route, "CheckIsWeaponEquipped", conditions) ||
                (string?)Constant(route, "_charId") != endmin || (string?)Constant(route, "_weaponId") != "wpn_sword_0003" ||
                !MainGuideRule(Branch(branches[1], equip[^1], equipUpgrade[0], equipBreak[0]), "CheckInWeaponUpgradePanel", gameplay) ||
                !MainGuideRule(Branch(branches[2], owned[^1], ownedUpgrade[0], ownedBreak[0]), "CheckInWeaponUpgradePanel", gameplay))
                return false;

            foreach (var (id, step) in byId)
            {
                var keyed = id == equip[^2] || id == owned[^2];
                var panel = keyed ? upgradePanel : id == approach[^2] ? weaponPanel : "";
                if ((int?)step["isKeyStep"] != (keyed ? 1 : 0) || (string?)step["waitPanelOpenName"] != panel)
                    return false;
                var init = controller ? 7 : 6;
                if (id == init ? !MainGuideRule(Ref(step["startCondition"]), "OnCharInfoModelInitFinish", conditions) :
                    (long?)step["startCondition"]?["rid"] != -2)
                    return false;

                var finish = controller ? id switch
                {
                    5 => ("OnPlayerActionTriggerOnly", "_actionId", "common_open_quick_menu_start"),
                    6 => ("OnQuickMenuSystemHover", "_systemId", "character"),
                    7 or 14 or 28 => ("OnPlayerActionTriggerOnly", "_actionId", "navigation_target_click"),
                    8 => ("OnPlayerActionTriggerOnly", "_actionId", "char_info_weapon_change"),
                    23 => ("OnPlayerActionTriggerOnly", "_actionId", "char_info_weapon_put_on"),
                    10 or 24 => ("OnPlayerActionTriggerOnly", "_actionId", "char_info_weapon_focus_mastery"),
                    _ => default,
                } : default;
                var finishRule = Ref(step["finishCondition"]);
                if (finish.Item1 == null ? (long?)step["finishCondition"]?["rid"] != -2 :
                    !MainGuideRule(finishRule, finish.Item1, conditions) || (string?)Constant(finishRule, finish.Item2) != finish.Item3)
                    return false;
            }

            if ((int?)asset["groupInfo"]?["clientEndActionId"] != 2 || asset["dataMap"]?["actionList"] is not JArray handles)
                return false;
            var indexedActions = handles.Select(Ref).Where(row => row?["data"]?["_ID"]?.Type == JTokenType.Integer)
                .ToDictionary(row => (int)row!["data"]!["_ID"]!);
            var selectEndmin = (int?)byId[controller ? 7 : 6]["endActionId"];
            var scrollSword = (int?)byId[equip[0]]["startActionId"];
            return Action(selectEndmin, "CharInfoSwitchChar", "_charId", endmin) &&
                Action(scrollSword, "CharInfoWeaponScrollToTop", "_itemId", "wpn_sword_0008") &&
                Action(2, "SetFacMode", "_toFacMode", 0) &&
                Highlight(equip[0], "/wpn_sword_0008") && Highlight(equip[1], "/buttonEquip") &&
                Highlight(equip[^3], "/BtnUpgrade") && Highlight(owned[^3], "/BtnUpgrade");

            JToken? Ref(JToken? handle) => references.SingleOrDefault(row => (long?)row["rid"] == (long?)handle?["rid"]);
            JToken? Branch(JToken row, int id, int yes, int no) => (int?)row["id"] == id &&
                (int?)row["nextStepIfTrueId"] == yes && (int?)row["nextStepIfFalseId"] == no ? Ref(row["branchCondition"]) : null;
            bool Linear(int[] path) => path.Zip(path.Skip(1)).All(pair => (int?)byId[pair.First]["nextStepId"] == pair.Second);
            bool Highlight(int id, string suffix) => byId[id]["uiHighlightInfos"] is JArray highlights &&
                highlights.Any(row => ((string?)row["path"])?.EndsWith(suffix, System.StringComparison.Ordinal) == true);
            bool Action(int? id, string type, string field, JToken expected) => id is int number &&
                indexedActions.TryGetValue(number, out var action) && MainGuideRule(action, type, actions) &&
                (int?)action?["data"]?["_nextID"] == -1 && JToken.DeepEquals(Constant(action, field), expected);
        }
    }
}

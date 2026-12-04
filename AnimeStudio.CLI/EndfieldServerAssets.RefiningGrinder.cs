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
        private const string GrinderGuideQuest = "e1m3_q#34";
        private const string GrinderPlaceQuest = "e1m3_q#47";
        private const string GrinderGuideGroup = "guide_group_make_grinder";
        private const string GrinderKit = "item_port_grinder_1";
        private const string GrinderGuideRoot = "8c698054";
        private const string GrinderGuideLeaf = "822c165f";
        private const string GrinderKitLeaf = "c3e2c631";
        private const string GrinderPlaceRoot = "d7334ed3";

        internal static JObject RefiningGrinder(JToken mission, IReadOnlyDictionary<string, JToken> quests, JToken? areas, JObject building)
        {
            const string level = "map01_lv001";
            const string areaId = "e1m3_013";
            var path = (mission["mainPathQuests"] as JArray)?.Values<string>().ToArray() ?? Array.Empty<string>();
            var index = Array.IndexOf(path, DirectorMessageQuest);
            if ((string?)mission["missionId"] != "e1m3" || (string?)mission["levelId"] != level || (int?)mission["scope"] != 0 ||
                index < 0 || !path.Skip(index).Take(4).SequenceEqual(new[] { DirectorMessageQuest, GrinderGuideQuest, GrinderPlaceQuest, "e1m3_q#24" }))
                throw new InvalidDataException("The Valley grinder objectives no longer follow Director Qin's message and lead into the grinder controls.");

            var guide = GrinderGuideObjective(Condition(GrinderGuideQuest, DirectorMessageQuest));
            var place = Condition(GrinderPlaceQuest, GrinderGuideQuest);
            if (!GrinderCondition(place, "CombineCondition", GrinderPlaceRoot) || (string?)place["conditionEvalString"] != "{0} or {1}" ||
                place["subConditions"] is not JArray { Count: 2 } states || !State(states[0], "1efaf36c", 1) || !State(states[1], "05df0312", 0))
                throw new InvalidDataException("The Valley grinder placement no longer requires one Idle or Normal grinder in the authored area.");

            var area = areas?[areaId];
            var shape = area?["shape"];
            var center = new[] { "x", "y", "z" }.Select(axis => (float?)shape?["position"]?[axis] ?? float.NaN).ToArray();
            if ((string?)area?["missionAreaId"] != areaId || (ulong?)area["subDataParentId"] != 2100130000 ||
                (bool?)area["activeOnTravelLine"] != false || (int?)shape?["type"] != 2 || (float?)shape["radius"] is not float radius ||
                !(radius > 0 && float.IsFinite(radius)) || !center.All(float.IsFinite))
                throw new InvalidDataException("The Valley grinder area's authored sphere is unavailable.");
            if ((string?)building["templateId"] != "grinder_1" || (string?)building["itemId"] != GrinderKit ||
                building["size"] is not JArray size || !size.Values<int>().SequenceEqual(new[] { 3, 4, 3 }) ||
                (int?)building["powerCost"] != 5 || (int?)building["bandwidth"] != 2 ||
                building["inputPorts"] is not JArray { Count: 3 } || building["outputPorts"] is not JArray { Count: 3 })
                throw new InvalidDataException("The Valley grinder's grid, power cost, bandwidth, or ports changed.");

            return new JObject
            {
                ["guide"] = new JObject
                {
                    ["questId"] = GrinderGuideQuest, ["conditionId"] = GrinderGuideRoot, ["predecessor"] = DirectorMessageQuest,
                    ["guideConditionId"] = (string)guide["uniqueId"]!, ["groupId"] = GrinderGuideGroup,
                    ["kitConditionId"] = GrinderKitLeaf, ["kitCount"] = 1,
                },
                ["place"] = new JObject
                {
                    ["questId"] = GrinderPlaceQuest, ["conditionId"] = GrinderPlaceRoot, ["predecessor"] = GrinderGuideQuest,
                    ["states"] = new JArray(states.Select(state => new JObject
                    {
                        ["conditionId"] = (string)state["uniqueId"]!, ["state"] = (int)state["_facStateType"]!["constValue"]!,
                    })),
                },
                ["area"] = new JObject { ["center"] = new JArray(center), ["bounds"] = new JObject { ["sphere"] = radius } },
                ["building"] = building,
            };

            JToken Condition(string id, string predecessor)
            {
                var quest = quests.GetValueOrDefault(id);
                if ((string?)quest?["questId"] != id || (bool?)quest["overrideLevelId"] != false || (string?)quest["rewardId"] != "" ||
                    (int?)quest["objectiveConditionNum"] != 1 || quest["prevQuestIdList"] is not JArray { Count: 1 } previous || (string?)previous[0] != predecessor ||
                    quest["objectiveList"] is not JArray { Count: 1 } objectives || objectives[0]["condition"] is not JObject condition)
                    throw new InvalidDataException($"The Valley grinder quest {id} changed its objective or predecessor.");
                return condition;
            }

            static bool State(JToken leaf, string id, int state) => GrinderCondition(leaf, "CheckBuildingStateInArea", id) &&
                (string?)leaf["_facBuildingId"]?["constValue"] == "grinder_1" && (int?)leaf["_facStateType"]?["constValue"] == state &&
                (int?)leaf["_targetCount"]?["constValue"] == 1 && (string?)leaf["_targetAreaId"]?["constValue"] == areaId &&
                (string?)leaf["_targetMapId"]?["constValue"] == level;
        }

        private static JToken GrinderGuideObjective(JToken? root)
        {
            if (!GrinderCondition(root, "CombineCondition", GrinderGuideRoot) || (string?)root!["conditionEvalString"] != "{0} and {1}" ||
                root["subConditions"] is not JArray { Count: 2 } conditions ||
                !GrinderCondition(conditions[0], "CheckGuideGroupComplete", GrinderGuideLeaf) ||
                (string?)conditions[0]["_guideGroupId"]?["constValue"] != GrinderGuideGroup || (int?)conditions[0]["_completeType"]?["constValue"] != 0 ||
                !GrinderCondition(conditions[1], "HasItemCount", GrinderKitLeaf) ||
                (string?)conditions[1]["_itemId"]?["constValue"] != GrinderKit || (int?)conditions[1]["_compareOperator"]?["constValue"] != 3 ||
                (int?)conditions[1]["_progressToCompare"]?["constValue"] != 1)
                throw new InvalidDataException("The Valley grinder guide no longer requires both guide completion and one owned grinder kit.");
            return conditions[0];
        }

        private static bool GrinderCondition(JToken? node, string type, string id) =>
            (string?)node?["$type"] == "Beyond.Gameplay." + type + ", Gameplay.Beyond" && (string?)node["uniqueId"] == id &&
            (int?)node["scopeMask"] == 1 && (bool?)node["useGraphScope"] == true && (bool?)node["useCurrentScope"] == false;

        internal static bool HasGrinderGuidePath(JToken asset, string name, JArray steps, JArray references, int? start)
        {
            const string gameplay = "Beyond.Gameplay";
            const string actions = gameplay + ".Actions";
            var controller = name == GrinderGuideGroup + "_ct";
            var mobile = name == GrinderGuideGroup + "_mb";
            var pathId = controller ? -7986295759210115533L : mobile ? 8849854494336606539L : -192534561854227284L;
            int[] approach = controller ? [43, 38, 39, 1, 2] : mobile ? [31, 33, 34, 1, 2, 3] : [30, 31, 1, 2, 3];
            int[] skipCraft = controller ? [15, 16, 17, 18, 19, -1] : [4, 5, 6, 7, 8, -1];
            int[] craft = controller ? [3, 4, 5, 6, 7, 8, 9, -1] : [13, 14, 15, 16, 17, 18, 19, -1];
            var ordered = approach[..^1].Concat(skipCraft[..^1]).Concat(craft[..^1]);
            var origin = asset["$animestudio"];
            if (start != approach[0] || (long?)origin?["pathId"] != pathId || (string?)origin["name"] != name ||
                (int?)origin["classId"] != 114 || (bool?)origin["managedReferencesRegistryFullyDecoded"] != true ||
                asset["stepInfos"]?["_keyData"] is not JArray keys || !keys.Values<int>().SequenceEqual(ordered) ||
                !steps.Select(step => (int?)step["id"]).SequenceEqual(ordered.Select(id => (int?)id)) ||
                asset["branchInfos"]?["_keyData"] is not JArray { Count: 1 } branchKeys || (int?)branchKeys[0] != approach[^1] ||
                asset["branchInfos"]?["_valueData"] is not JArray { Count: 1 } branches || asset["dataMap"]?["actionList"] is not JArray actionHandles)
                return false;
            var branch = branches[0];
            var branchRule = Ref(branch["branchCondition"]);
            if ((int?)branch["id"] != approach[^1] || (int?)branch["nextStepIfTrueId"] != skipCraft[0] || (int?)branch["nextStepIfFalseId"] != craft[0] ||
                !MainGuideRule(branchRule, "CombineCondition", gameplay) || (string?)branchRule?["data"]?["conditionEvalString"] != "{0} or {1}" ||
                branchRule["data"]?["subConditions"] is not JArray { Count: 2 } pair || !Item(Ref(pair[0]), GrinderKit, 3, 1) ||
                !Item(Ref(pair[1]), "item_crystal_shell", 4, 5) || !Path(approach) || !Path(skipCraft) || !Path(craft))
                return false;

            var craftButton = Step(craft[2]);
            var reward = Step(craft[3]);
            return (controller ? Scroll(skipCraft[0]) && Scroll(craft[0]) : Scroll(approach[^2])) &&
                Highlight(craftButton, "/craftNode/BuildBtn") && (string?)reward?["waitPanelOpenName"] == "RewardsPopUpForCraft" &&
                PlacementMode(skipCraft) && PlacementMode(craft);

            JToken? Ref(JToken? handle) => references.SingleOrDefault(row => (long?)row["rid"] == (long?)handle?["rid"]);
            JToken? Step(int id) => steps.SingleOrDefault(row => (int?)row["id"] == id);
            bool Path(int[] ids) => ids.Take(ids.Length - 1).Select((id, index) =>
                (int?)Step(id)?["nextStepId"] == ids[index + 1] && (int?)Step(id)?["isKeyStep"] == 0).All(valid => valid);
            JToken? Action(int? id) => actionHandles.Select(Ref).SingleOrDefault(row => (int?)row?["data"]?["_ID"] == id);
            bool Scroll(int id)
            {
                var action = Action((int?)Step(id)?["startActionId"]);
                return MainGuideRule(action, "ScrollToBuildListTargetItem", actions) && (string?)Constant(action, "_buildingId") == "grinder_1";
            }
            bool PlacementMode(int[] ids)
            {
                var confirm = Step(ids[^3]);
                var finish = Step(ids[^2]);
                var camera = Action((int?)finish?["endActionId"]);
                return Highlight(confirm, "/placeNode/ConfirmBtn") && Lock(Action((int?)confirm?["endActionId"]), 1) &&
                    Highlight(finish, "MainHudPanel/ExtraBg") && MainGuideRule(camera, "BlendOutFromCamera", actions) &&
                    Lock(Action((int?)camera?["data"]?["_nextID"]), 0);
            }

            static bool Highlight(JToken? step, string path) => step?["uiHighlightInfos"] is JArray nodes &&
                nodes.Any(node => ((string?)node["path"])?.EndsWith(path, StringComparison.Ordinal) == true);
            static bool Lock(JToken? action, int expected) => MainGuideRule(action, "FacLockBuildPos", actions) &&
                (int?)Constant(action, "_lockBuildPos") == expected;
            static bool Item(JToken? rule, string id, int comparer, int count) => MainGuideRule(rule, "PlayerHasItem", gameplay) &&
                (string?)Constant(rule, "_itemId") == id && (int?)Constant(rule, "_comparer") == comparer &&
                (int?)Constant(rule, "_progressToCompare") == count;
        }
    }
}

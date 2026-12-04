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
        private const string MaymayApproachQuest = "e1m3_q#26";
        private const string MaymayRockQuest = "e1m3_q#28";
        private const string MaymaySubmissionQuest = "e1m3_q#52";
        private const string MaymayDialogueQuest = "e1m3_q#53";
        private const string MaymaySubmitId = "submit_e1m3_powder";

        internal static JObject ValleyMaymay(string tableDir, string jsonDir, string storyDir)
        {
            const string missionId = "e1m3";
            const string levelId = "map01_lv001";
            const string proxyId = "meimei_map01_e1m3Explosion";
            const string dialogueName = "dlg_e1m3_9";
            const string powder = "item_originium_powder";
            const string rockTemplate = "int_shards_obstaclerock+2_001_01";
            const string baseTemplate = "int_destructible_physics_bombable";
            var result = new JObject { ["route"] = JValue.CreateNull() };
            var missionPath = Path.Combine(jsonDir, "MissionRuntimeAsset", missionId + ".json");
            if (!File.Exists(missionPath)) return result;

            var mission = Data(missionPath);
            var quests = Pairs(mission["questDic"], missionPath).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            string[] mainSequence = ["e1m3_q#75", MaymayApproachQuest, MaymayDialogueQuest, MaymayRockQuest, "e1m3_q#29"];
            var path = (mission["mainPathQuests"] as JArray)?.Values<string>().ToArray() ?? Array.Empty<string>();
            string[] routeQuests = [MaymayApproachQuest, MaymaySubmissionQuest, MaymayDialogueQuest, MaymayRockQuest];
            if (!routeQuests.Any(id => quests.ContainsKey(id) || path.Contains(id))) return result;

            var start = Array.IndexOf(path, MaymayApproachQuest) - 1;
            if ((string?)mission["missionId"] != missionId || (string?)mission["levelId"] != levelId || (int?)mission["scope"] != 0 ||
                start < 0 || !path.Skip(start).Take(mainSequence.Length).SequenceEqual(mainSequence) || path.Contains(MaymaySubmissionQuest))
                throw new InvalidDataException("Maymay's Valley main quest sequence or its separate payment quest changed.");

            var config = Path.Combine(jsonDir, "GameplayConfig");
            var level = Data(Path.Combine(jsonDir, "LevelConfig", levelId + ".json"));
            var placed = Data(Path.Combine(jsonDir, "LevelData", levelId, levelId + "_lv_data_sub_e1m3.json"));
            if ((string?)level["m_id"] != levelId || (int?)level["m_scope"] != 1 || (bool?)level["m_isDimensionLevel"] != false ||
                (int?)level["m_idNum"] is not 21 || (int?)placed["levelIdNum"] != 21 || (string?)placed["sceneId"] != levelId)
                throw new InvalidDataException("Maymay's mission layer no longer belongs to Valley MAIN scene 21.");
            var sceneId = (int)level["m_idNum"]!;
            var approach = Objective(MaymayApproachQuest, "e1m3_q#75", "375884fa", "Beyond.Gameplay.ReachDestination, Gameplay.Beyond");
            var talk = Objective(MaymayDialogueQuest, MaymayApproachQuest, "d3451dae", "Beyond.Gameplay.CheckTalkOptionFinish, Gameplay.Beyond");
            var pay = Objective(MaymaySubmissionQuest, MaymayApproachQuest, "28e6819b", ServerPlaceholder);
            var destroy = Objective(MaymayRockQuest, MaymayDialogueQuest, "faffcc0f", "Beyond.Gameplay.CombineCondition, Gameplay.Beyond")["condition"]!;
            if (!TracksProxy(approach) || !TracksProxy(talk) || (string?)talk["condition"]?["_dialogId"]?["constValue"] != dialogueName ||
                (int?)pay["condition"]?["_comparer"]?["constValue"] != 0 || (int?)pay["condition"]?["_progressToCompare"]?["constValue"] != 1)
                throw new InvalidDataException("Maymay's approach, dialogue, or payment objective no longer uses its authored condition.");

            var proxy = NpcProxyDefinitions(config)["proxies"]?[proxyId];
            if ((int?)proxy?["proxyNumId"] != 790 || (string?)proxy["npcId"] != "meimei_map01" || (string?)proxy["mapId"] != "map01" ||
                (int?)proxy["npcProxyType"] != 0 || (string?)proxy["placement"]?["levelId"] != levelId ||
                (int?)proxy["placement"]?["createState"] != 0 || (bool?)proxy["placement"]?["controlByLevelScript"] != false ||
                proxy["dialogueVariants"] is not JArray { Count: 2 } variants ||
                !variants.Select(row => (string?)row["dialogId"]).SequenceEqual(new[] { dialogueName, "dlg_map01_lv001_env_9" }) ||
                variants.Any(row => (string?)row["missionId"] != "" || (bool?)row["addDialogExOption"] != false))
                throw new InvalidDataException("Maymay's story and environmental NPC dialogue slots changed.");

            var idTable = Path.Combine(config, "DialogIdTable.json");
            var brief = Pairs(Data(idTable)["dialogBriefInfo"], idTable).SingleOrDefault(row => row.Key == dialogueName).Value;
            var dialogueId = (int?)DialogIds(idTable)["dialogs"]?[dialogueName];
            var graphSource = File.ReadLines(Path.Combine(storyDir, EndfieldStoryGraphs.IndexFile))
                .Where(line => line.Contains(dialogueName, StringComparison.Ordinal)).Select(JObject.Parse)
                .SingleOrDefault(row => (string?)row["asset_name"] == dialogueName);
            if (dialogueId != 90 || (int?)brief?["dialogType"] != 2 || graphSource == null)
                throw new InvalidDataException("Maymay's story dialogue identity is missing from the client tables or AnimeStudio manifest.");
            var (finish, cancelFinish) = MaymayDialogueFinishes(ReadDialogueGraph(storyDir, graphSource));
            if ((int?)talk["condition"]?["_finishId"]?["constValue"] != finish)
                throw new InvalidDataException("Maymay's quest must follow the successful dialogue finish.");

            var bill = Table("SubmitItem")[MaymaySubmitId];
            var material = Table("ItemTable")[powder];
            var itemTypes = Table("ItemTypeTable");
            if ((string?)bill?["submitId"] != MaymaySubmitId || Only(bill["paramData"]) is not { } term || (int?)term["type"] != 1 ||
                term["paramList"] is not JArray { Count: 2 } parameters || (string?)Only(parameters[0]["valueStringList"]) != powder ||
                (int?)Only(parameters[1]["valueIntList"]) != 10 || parameters.Any(row => (int?)row["valueType"] != 0 || (int?)row["realType"] != 0) ||
                (string?)material?["id"] != powder || (int?)material["type"] != 8 ||
                (int?)itemTypes["8"]?["itemType"] != 8 || (int?)itemTypes["8"]?["storageSpace"] != 3)
                throw new InvalidDataException("Maymay's authored bill no longer consumes ten backpack Originium Powder.");

            var template = Data(Path.Combine(jsonDir, "Interactive", "InteractiveData", "data_" + baseTemplate + ".json"));
            var variant = Pairs(template["templateVariant"], baseTemplate).SingleOrDefault(row => row.Key == rockTemplate).Value;
            if ((string?)template["id"] != baseTemplate || variant == null ||
                !BitProperty(template["configProperties"], "allow_bomb", 1, 1) || !BitProperty(template["configProperties"], "allow_physical", 1, 0) ||
                !BitProperty(template["saveProperties"], "state", 3, 0) ||
                (variant["diffProperties"] as JArray)?.Any(row => (string?)row["key"] is "allow_bomb" or "allow_physical" or "state") != false ||
                (bool?)variant["relatedGuideTimestampGameVar"]?["enabled"] != true ||
                (string?)Only(variant["relatedGuideTimestampGameVar"]?["value"]) != "guide_group_bomb_wall")
                throw new InvalidDataException("Maymay's placed rocks no longer use the bomb-only template and its client tutorial.");

            if ((string?)destroy["conditionEvalString"] != "{0} and {1}" || destroy["subConditions"] is not JArray { Count: 2 } leaves)
                throw new InvalidDataException("Maymay's rock quest must require both authored destructibles.");
            var registry = Data(Path.Combine(config, "WorldEntityRegistry.json"))["worldEntityBriefInfos"];
            var rocks = new JArray(Rock(leaves[0], "5888cb5f", 2100130064), Rock(leaves[1], "88f56603", 2100130068));
            result["route"] = new JObject
            {
                ["missionId"] = missionId, ["sceneId"] = sceneId, ["approachQuestId"] = MaymayApproachQuest,
                ["dialogue"] = new JObject { ["questId"] = MaymayDialogueQuest, ["conditionId"] = talk["condition"]!["uniqueId"]!.DeepClone(),
                    ["proxyId"] = proxyId, ["proxyNumId"] = (int)proxy["proxyNumId"]!, ["slot"] = 1, ["environmentSlot"] = 2,
                    ["dialogId"] = dialogueId, ["finishId"] = finish, ["cancelFinishId"] = cancelFinish },
                ["submission"] = new JObject { ["questId"] = MaymaySubmissionQuest, ["conditionId"] = pay["condition"]!["uniqueId"]!.DeepClone(),
                    ["submitId"] = MaymaySubmitId, ["itemId"] = powder, ["count"] = (int)Only(parameters[1]["valueIntList"])! },
                ["rockQuest"] = new JObject { ["questId"] = MaymayRockQuest, ["conditionId"] = destroy["uniqueId"]!.DeepClone(),
                    ["predecessor"] = MaymayDialogueQuest, ["templateId"] = rockTemplate, ["rocks"] = rocks },
                ["bomb"] = MaymayBomb(Table, itemTypes, MaymayBombSpawner(jsonDir, levelId)),
            };
            return result;

            JToken Table(string name) => Data(Path.Combine(tableDir, name + ".json"));
            JToken Objective(string id, string predecessor, string conditionId, string type)
            {
                quests.TryGetValue(id, out var quest);
                var objective = Only(quest?["objectiveList"]);
                if ((string?)quest?["questId"] != id || (bool?)quest["overrideLevelId"] != false || (string?)quest["rewardId"] != "" ||
                    (int?)quest["objectiveConditionNum"] != 1 || (string?)Only(quest["prevQuestIdList"]) != predecessor ||
                    objective is not { } present || !MainCondition(present["condition"], conditionId, type))
                    throw new InvalidDataException($"Maymay's {id} quest no longer has its authored MAIN objective and predecessor.");
                return present;
            }

            bool TracksProxy(JToken objective) => Only(objective["trackingInfoList"]) is { } tracker &&
                (string?)tracker["$type"] == "Beyond.Gameplay.NpcProxyTrackingInfo, Gameplay.Beyond" &&
                (bool?)tracker["useFilterCondition"] == false && (string?)tracker["sceneId"] == levelId && (string?)tracker["npcProxyId"] == proxyId;

            JObject Rock(JToken leaf, string conditionId, ulong id)
            {
                var entity = leaf["_entity"]?["constValue"];
                var row = (placed["interactives"] as JArray)?.SingleOrDefault(value => (ulong?)value["levelLogicId"] == id);
                var locked = row?["progressLockCondition"];
                var world = registry?[id.ToString(CultureInfo.InvariantCulture)];
                var attack = (row?["componentProperties"] as JArray)?.SingleOrDefault(value => (int?)value[0] == 52)?[1];
                if (!MainCondition(leaf, conditionId, "Beyond.Gameplay.CheckInteractiveDestroyed, Gameplay.Beyond") ||
                    (bool?)entity?["useSlotId"] != false || (ulong?)entity["logicId"] != id || (int?)entity["slotId"] != 0 ||
                    (string?)leaf["_mapId"]?["constValue"] != levelId || (string?)row?["entityDataIdKey"] != rockTemplate ||
                    (int?)row["entityType"] != 32 || (int?)row["createState"] != 0 || (bool?)row["isClientOnly"] != false ||
                    !BitProperty(attack, "use_level_event_attack", 2, 0) ||
                    (string?)locked?["$type"] != "Beyond_Gameplay_SimpleConditionCheckQuestState" || (string?)locked["questId"] != MaymayDialogueQuest ||
                    (int?)locked["compareOperator"] != 0 || (int?)locked["compareTarget"] != 3 ||
                    (string?)world?["detailId"] != rockTemplate || (int?)world["entityType"] != 32)
                    throw new InvalidDataException($"Maymay's rock {id} no longer matches its placement, destruction objective, or quest gate.");
                var position = MaymayVector(row["position"], "rock position");
                if (position.Zip(MaymayVector(world["position"], "world rock position")).Any(pair => MathF.Abs(pair.First - pair.Second) > 0.001f))
                    throw new InvalidDataException($"Maymay's rock {id} has inconsistent world and level positions.");
                return new JObject { ["conditionId"] = conditionId, ["objectId"] = id, ["position"] = new JArray(position) };
            }
        }

        internal static (int Finish, int Cancel) MaymayDialogueFinishes(JObject graph)
        {
            const string prefix = "Beyond.Gameplay.Dialog";
            string[] types = ["TreeIfNode", "TreeTrunkNode", "TreeTrunkNode", "TreeOpenUINode", "TransitionNode", "TreeTrunkNode",
                "TreeTrunkNode", "TreeTrunkNode", "TransitionNode", "TreeFinishNode", "TreeExActorNode", "TreeExActorNode",
                "TreeExActorNode", "TreeFinishNode", "TreeExSummaryNode"];
            (string?, string?)[] edges = [("0", "1"), ("0", "5"), ("1", "2"), ("1", "14"), ("2", "3"), ("3", "4"), ("3", "13"),
                ("4", "5"), ("5", "6"), ("5", "12"), ("6", "7"), ("7", "8"), ("7", "10"), ("7", "11"), ("8", "9")];
            if ((int?)graph["derivedData"]?["_dialogType"] != 2 || graph["nodes"] is not JArray nodes || nodes.Count != types.Length ||
                nodes.Select((node, index) => (string?)node["$id"] == index.ToString(CultureInfo.InvariantCulture) &&
                    (string?)node["$type"] == prefix + types[index]).Any(valid => !valid) ||
                graph["connections"] is not JArray links || !links.Select(edge =>
                    ((string?)edge["_sourceNode"]?["$ref"], (string?)edge["_targetNode"]?["$ref"])).SequenceEqual(edges) ||
                !RefiningFinish(nodes[9], 1) || !RefiningFinish(nodes[13], 2))
                throw new InvalidDataException("Maymay's dialogue no longer has its rooted, choice-free payment, already-paid and cancel paths.");
            VerifyDeferredRefiningSubmission(nodes[0], nodes[3], MaymaySubmissionQuest, MaymaySubmitId);
            return ((int)nodes[9]["finishId"]!, (int)nodes[13]["finishId"]!);
        }

        private static JObject MaymayBomb(Func<string, JToken> table, JToken itemTypes, JObject spawner)
        {
            const string itemId = "item_proc_bomb_1";
            const string formulaId = "tools_proc_bomb_1_1";
            var item = table("ItemTable")[itemId];
            var profile = table("UseItemTable")[itemId];
            var action = Only(profile?["useActions"]);
            var ability = table("GeneralAbilityTable")["1"];
            var formula = table("FactoryMachineCraftTable")[formulaId];
            var output = Only(Only(formula?["outcomes"])?["group"]);
            if ((string?)item?["id"] != itemId || (int?)item["type"] != 52 || (int?)itemTypes["52"]?["storageSpace"] != 3 ||
                (string?)profile?["itemId"] != itemId || (int?)action?["useType"] != 1 ||
                (string?)action["skillBBData"]?["skillPath"] is not "common_character_bomb_create" ||
                (int?)ability?["generalAbilityType"] != 1 || (string?)ability["useItem"] != itemId || (int?)ability["unlockSystemType"] != 62 ||
                (string?)formula?["id"] != formulaId || (string?)formula["formulaGroupId"] != "group_tools_normal" ||
                (string?)formula["machineId"] != "tools_assebling_mc_1" || (string?)output?["id"] != itemId || (int?)output["count"] != 1)
                throw new InvalidDataException("Maymay's obstacle route no longer uses the authored AIC-crafted Bomb ability.");
            return new JObject { ["itemId"] = itemId, ["abilityId"] = (int)ability["generalAbilityType"]!,
                ["useScript"] = (string)action["skillBBData"]!["skillPath"]!, ["formulaId"] = formulaId, ["spawner"] = spawner };
        }

        private static JToken? Only(JToken? value) => value is JArray { Count: 1 } array ? array[0] : null;

        private static float[] MaymayVector(JToken? value, string description)
        {
            var coordinates = new[] { "x", "y", "z" }.Select(axis => (float?)value?[axis] ?? float.NaN).ToArray();
            return coordinates.All(float.IsFinite) ? coordinates : throw new InvalidDataException($"Maymay's route has an invalid {description}.");
        }

        private static bool MainCondition(JToken? condition, string id, string type) => (string?)condition?["$type"] == type &&
            (string?)condition["uniqueId"] == id && (int?)condition["scopeMask"] == 1 &&
            (bool?)condition["useCurrentScope"] == false && (bool?)condition["useGraphScope"] == true;

        private static bool BitProperty(JToken? rows, string key, int type, long expected)
        {
            var value = (rows as JArray)?.SingleOrDefault(row => (string?)row["key"] == key)?["value"];
            return (int?)value?["type"] == type && value["valueArray"] is JArray { Count: > 0 } bits && (long?)bits[0]["valueBit64"] == expected;
        }
    }
}

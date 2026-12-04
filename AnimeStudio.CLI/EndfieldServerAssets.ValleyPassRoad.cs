#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private const string ValleyPassRoadPredecessor = "e1m5_q#4d5";
        private const string ValleyPassRoadQuest = "e1m5_q#5";
        private const string ValleyPassFightQuest = "e1m5_q#6";
        private const string ValleyPassAftermathQuest = "e1m5_q#6d5";
        private const string ValleyPassRoadExitQuest = "e1m5_q#7";
        private const string ValleyPassRoadCondition = "026a1624";
        private const string ValleyPassFightCondition = "f9195a66";
        private const string ValleyPassAftermathCondition = "8bbe3f05";
        private const string ValleyPassRoadExitCondition = "9324df35";
        private const string ValleyPassRoadDialogue = "dlg_e1m5_0d7";
        private const string ValleyPassAftermathDialogue = "dlg_e1m5_1";
        private const string ValleyPassRoadAction = "d8ac1951";
        private const string ValleyPassRoadValidation = "TpForLs_200010013_" + ValleyPassRoadAction;
        private const int ValleyPassRoadReason = 1002;
        private static readonly (ulong LogicId, string Template, int Level)[] ValleyPassRoadEnemies =
        [
            (200001258, "eny_0033_lbhunt", 12),
            (200001627, "eny_0029_lbmob", 12),
            (200001554, "eny_0050_hound", 12),
            (200001557, "eny_0029_lbmob", 13),
        ];

        internal static JObject ValleyPassRoad(string tableDir, string jsonDir, string storyDir)
        {
            var result = new JObject { ["route"] = JValue.CreateNull() };
            var quests = ValleyPassQuests(jsonDir);
            if (quests == null || !HasValleyPassRoadQuests(quests)) return result;

            var layer = ValleyPassLayer(jsonDir, ValleyPassDestination, ValleyPassDestinationScene, ValleyPassMission);
            var approach = DialogueTrigger(ValleyPassRoadQuest, ValleyPassRoadPredecessor, ValleyPassRoadCondition, 200010013,
                2373493584115713250L, "dff1ef70", ValleyPassRoadAction, ValleyPassRoadDialogue, "#4032b11d", 275,
                expectedShape: 1, validationId: ValleyPassRoadValidation);
            var aftermath = DialogueTrigger(ValleyPassAftermathQuest, ValleyPassFightQuest, ValleyPassAftermathCondition, 200010014,
                -1092303551598269290L, "70964c5a", "46fd041a", ValleyPassAftermathDialogue,
                "#712e6dd5", 200, expectedShape: 2);

            var route = new JObject
            {
                ["missionId"] = ValleyPassMission, ["levelId"] = ValleyPassDestination, ["sceneId"] = ValleyPassDestinationScene,
                ["approach"] = approach, ["aftermath"] = aftermath,
                ["encounter"] = Encounter(ValleyPassFightQuest, ValleyPassRoadQuest, ValleyPassFightCondition, ValleyPassRoadEnemies, false),
            };
            if (HasValleyPassSecondQuests(quests))
            {
                ValidateValleyPassSecondWall(jsonDir);
                route["second"] = new JObject
                {
                    ["approach"] = DialogueTrigger(ValleyPassSecondApproachQuest, ValleyPassRoadExitQuest, ValleyPassSecondApproachCondition, 200010015,
                        3652889954713052733L, "1b37f635", ValleyPassSecondRoadAction, ValleyPassSecondRoadDialogue,
                        "#8e94c0ce", 87, expectedShape: 2, validationId: ValleyPassSecondRoadValidation, allowSphereYaw: true),
                    ["encounter"] = Encounter(ValleyPassSecondFightQuest, ValleyPassSecondApproachQuest, ValleyPassSecondFightCondition,
                        ValleyPassSecondEnemies, true),
                    ["aftermath"] = DialogueTrigger(ValleyPassSecondAftermathQuest, ValleyPassSecondFightQuest, ValleyPassSecondAftermathCondition, 200010016,
                        5990051876670338849L, "a7120e91", "d82ddd5f", ValleyPassSecondAftermathDialogue, "#e4322bb6", 182,
                        expectedShape: 2, activationRadius: 80f),
                };
            }
            if (HasValleyPassShelterQuests(quests))
            {
                var shelter = DialogueTrigger(ValleyPassShelterApproachQuest, ValleyPassSecondExitQuest, ValleyPassShelterApproachCondition, 200010017,
                    -8707690162206522072L, "d6c3ff77", ValleyPassShelterAction, ValleyPassShelterApproachDialogue, "#c7a50011", 56,
                    expectedShape: 1, validationId: ValleyPassShelterValidation, trackingProxyId: "kajia_map01_e1m5lead");
                route["shelter"] = ValleyPassShelter(tableDir, jsonDir, storyDir, quests, shelter);
            }
            if (ValleyCampOutpost(jsonDir, storyDir) is { } outpost) route["outpost"] = outpost;
            if (ExportSubPacTutorial(jsonDir, storyDir) is { } tutorial) route["subPacTutorial"] = tutorial;
            if (ExportSettlementDeparture(jsonDir, storyDir) is { } departure) route["settlementDeparture"] = departure;
            result["route"] = route;
            return result;

            JObject DialogueTrigger(string questId, string predecessor, string conditionId, ulong scriptId, long hash, string headerUid,
                string actionUid, string dialogue, string callback, int dialogNumber, int expectedShape, float activationRadius = 125f,
                string? validationId = null, bool allowSphereYaw = false, string? trackingProxyId = null) =>
                ValleyPassDialogueTrigger(jsonDir, storyDir, layer, quests[questId], predecessor, conditionId, scriptId, hash, headerUid,
                    actionUid, dialogue, callback, dialogNumber, expectedShape, activationRadius, validationId, allowSphereYaw, trackingProxyId);

            JObject Encounter(string id, string predecessor, string conditionId, (ulong, string, int)[] actors, bool respawnable)
            {
                var fight = Only(quests[id]["objectiveList"])!["condition"]!;
                var target = ValleyPassFightTarget(fight, id);
                return new JObject
                {
                    ["questId"] = id, ["predecessor"] = predecessor, ["conditionId"] = conditionId,
                    ["comparator"] = (int)fight["_comparer"]!["constValue"]!, ["target"] = target,
                    ["enemies"] = ExportValleyPassBaseEnemies(tableDir, jsonDir, actors, respawnable),
                };
            }
        }

        private static JObject ValleyPassDialogueTrigger(string jsonDir, string storyDir, JToken layer, JToken quest,
            string predecessor, string conditionId, ulong scriptId, long hash, string headerUid, string actionUid, string dialogue,
            string callback, int dialogNumber, int expectedShape, float activationRadius = 125f, string? validationId = null,
            bool allowSphereYaw = false, string? trackingProxyId = null, ulong validationParent = 200010000)
        {
            var questId = (string)quest["questId"]!;
            var objective = Only(quest["objectiveList"]);
            var condition = objective?["condition"];
            var tracker = Only(objective?["trackingInfoList"]);
            if (!MainCondition(condition, conditionId, ServerPlaceholder) || (int?)condition?["_comparer"]?["constValue"] != 0 ||
                (int?)condition?["_progressToCompare"]?["constValue"] != 1 || (string?)tracker?["sceneId"] != ValleyPassDestination)
                throw new InvalidDataException($"{questId} has a different Valley Pass placeholder or tracker.");
            var script = ValleyPassRoadScript(jsonDir, layer, scriptId, hash);
            var actionType = validationId == null ? "StartDialogAction" : "StartDialogAndTeleportAction";
            var action = ValleyPassLeaderAction(script, headerUid, actionType, actionUid, dialogue, callback);
            var (center, yaw, bounds) = BppcLeaderGeometry(script, ValleyPassSlot, expectedShape, allowSphereYaw);
            var (activeCenter, activeRadius) = BridgeInspectionSphere(script["activeShapeList"], activationRadius);
            var trackingMatches = trackingProxyId == null ? CommVectorMatches(center, CommVector(tracker["trackingPos"])) :
                ValleyPassShelterTracker(tracker, trackingProxyId);
            if (!CommVectorMatches(center, activeCenter) || !trackingMatches)
                throw new InvalidDataException($"{questId} has different centers for its leader volume, activation sphere, or tracker.");
            var (paths, finishes) = ValleyPassRoadDialogueContract(jsonDir, storyDir, dialogue, dialogNumber);
            var route = new JObject
            {
                ["questId"] = questId, ["predecessor"] = predecessor, ["conditionId"] = conditionId, ["scriptId"] = scriptId,
                ["volumeSlot"] = ValleyPassSlot, ["volumeCenter"] = new JArray(center),
                ["bounds"] = expectedShape == 1 ? new JObject
                {
                    ["orientedBox"] = new JObject { ["half"] = bounds["box"]!.DeepClone(), ["yaw"] = yaw },
                } : bounds,
                ["activationCenter"] = new JArray(activeCenter), ["activationRadius"] = activeRadius, ["callbackEvent"] = callback,
                ["dialogId"] = dialogNumber, ["dialogFinishIds"] = finishes, ["dialogOptionPaths"] = paths,
            };
            if (validationId != null)
                route.Add("teleport", ValleyPassRoadLanding(jsonDir, action, validationId, actionUid, validationParent));
            else if ((bool?)BppcScriptConstant(action, "_shouldWaitForFinish") != true)
                throw new InvalidDataException("The Valley Pass aftermath script must await its dialogue and choice.");
            return route;
        }

        private static bool HasValleyPassRoadQuests(IReadOnlyDictionary<string, JToken> quests)
        {
            if (!quests.ContainsKey(ValleyPassRoadQuest) && !quests.ContainsKey(ValleyPassFightQuest) &&
                !quests.ContainsKey(ValleyPassAftermathQuest) && !quests.ContainsKey(ValleyPassRoadExitQuest)) return false;
            if (!BridgeChainQuest(quests.GetValueOrDefault(ValleyPassRoadQuest), ValleyPassRoadQuest, ValleyPassRoadPredecessor, 1) ||
                !BridgeChainQuest(quests.GetValueOrDefault(ValleyPassFightQuest), ValleyPassFightQuest, ValleyPassRoadQuest, 1) ||
                !BridgeChainQuest(quests.GetValueOrDefault(ValleyPassAftermathQuest), ValleyPassAftermathQuest, ValleyPassFightQuest, 1) ||
                !BridgeChainQuest(quests.GetValueOrDefault(ValleyPassRoadExitQuest), ValleyPassRoadExitQuest, ValleyPassAftermathQuest, 1))
                throw new InvalidDataException("The Valley Pass road no longer follows the authored q5, q6, q6d5, and q7 quest chain.");
            return true;
        }

        private static int ValleyPassFightTarget(JToken fight, string questId)
        {
            var isFirst = questId == ValleyPassFightQuest;
            var conditionId = isFirst ? ValleyPassFightCondition : ValleyPassSecondFightCondition;
            var actors = isFirst ? ValleyPassRoadEnemies : ValleyPassSecondEnemies;
            return ValleyPassFixedFightTarget(fight, questId, conditionId, actors, killAll: false);
        }

        private static int ValleyPassFixedFightTarget(JToken fight, string questId, string conditionId,
            (ulong LogicId, string Template, int Level)[] actors, bool killAll)
        {
            var enemies = fight["_enemyIds"]?["constValue"] as JArray;
            if (!MainCondition(fight, conditionId, "Beyond.Gameplay.CheckMonsterKilled, Gameplay.Beyond") ||
                (string?)fight["_sceneId"]?["constValue"] != ValleyPassDestination || (bool?)fight["needKillAll"] != killAll ||
                (int?)fight["_comparer"]?["constValue"] != 3 || (int?)fight["_targetValue"]?["constValue"] != actors.Length ||
                enemies?.Count != actors.Length || !actors.Select((enemy, i) =>
                    (bool?)enemies[i]["useSlotId"] == false && (ulong?)enemies[i]["slotId"] == 0 &&
                    (ulong?)enemies[i]["logicId"] == enemy.LogicId).All(match => match))
                throw new InvalidDataException($"{questId} no longer counts the {actors.Length} authored Valley Pass base-scene enemies.");
            return (int)fight["_targetValue"]!["constValue"]!;
        }

        private static JToken ValleyPassRoadScript(string jsonDir, JToken layer, ulong scriptId, long hash)
        {
            var brief = (layer["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(pair =>
                pair is JArray { Count: 2 } && (ulong?)pair[0] == scriptId)?[1];
            var script = Data(Path.Combine(jsonDir, "LevelScriptData", ValleyPassDestination, FormattableString.Invariant($"{scriptId}.json")));
            if ((ulong?)brief?["scriptId"] != scriptId || (int?)brief["levelScriptType"] != 1 || (int?)brief["maxStage"] != 1 ||
                (long?)brief["dataPath"]?["hash"] != hash || (ulong?)brief["parentLevelScriptId"] != 0 ||
                (ulong?)script["scriptId"] != scriptId || (ulong?)script["parentLevelScriptId"] != 0 ||
                (int?)script["startType"] != 1 || (int?)script["endType"] != 1 || (int?)script["maxStage"] != 0 ||
                script["startShapeList"] is not (null or { Type: JTokenType.Null } or JArray { Count: 0 }))
                throw new InvalidDataException($"Valley Pass road script {scriptId} no longer matches the manual destination mission layer.");
            return script;
        }

        private static JObject ValleyPassRoadLanding(string jsonDir, JToken action, string validationId, string actionId, ulong validationParent)
        {
            var validation = Data(Path.Combine(jsonDir, "GameplayConfig", "LevelScriptTeleportValidationDataTable.json"))
                ["teleportValidationDatas"]?[validationId];
            if ((int?)action["levelIdStr"]?["paramSource"] != 1000 ||
                (string?)BppcScriptConstant(action, "teleportId") != validationId ||
                ((validationId is ValleyPassSecondRoadValidation or ValleyCampOutpostValidation) && (int?)BppcScriptConstant(action, "teleportUIType") != 0) ||
                (string?)validation?["id"] != validationId || (ulong?)validation["subDataParentId"] != validationParent ||
                (string?)validation["sceneId"] != ValleyPassDestination || (int?)validation["teleportReason"] != ValleyPassRoadReason ||
                (int?)validation["uiTypeOut"] != 0 || (float?)validation["deviation"] != 0f ||
                (bool?)validation["keepAnim"] != false || (bool?)validation["keepCam"] != false)
                throw new InvalidDataException("The Valley Pass road dialogue no longer uses the authored same-scene teleport validator.");
            var position = CommVector(validation["position"]);
            var rotation = CommVector(validation["rotationEuler"]);
            if (!CommVectorMatches(position, CommVector(BppcScriptConstant(action, "position"))) ||
                !CommVectorMatches(rotation, CommVector(BppcScriptConstant(action, "rotationEuler"))))
                throw new InvalidDataException("The Valley Pass road teleport action and validator disagree on landing.");
            return new JObject
            {
                ["validationId"] = validationId, ["actionId"] = actionId, ["reason"] = ValleyPassRoadReason,
                ["position"] = new JArray(position), ["rotation"] = new JArray(rotation),
            };
        }

        private static JArray ExportValleyPassBaseEnemies(string tableDir, string jsonDir, (ulong, string, int)[] actors, bool respawnable)
        {
            var baseLayer = Data(Path.Combine(jsonDir, "LevelData", ValleyPassDestination, ValleyPassDestination + "_lv_data.json"));
            var world = Data(Path.Combine(jsonDir, "GameplayConfig", "WorldEntityRegistry.json"))["worldEntityBriefInfos"];
            var enemies = Read(Path.Combine(tableDir, "EnemyTable.json"));
            var templates = Read(Path.Combine(tableDir, "EnemyTemplateTable.json"));
            var attributes = Read(Path.Combine(tableDir, "EnemyAttributeTemplateTable.json"));
            if ((string?)baseLayer["sceneId"] != ValleyPassDestination || (int?)baseLayer["levelIdNum"] != ValleyPassDestinationScene ||
                baseLayer["enemies"] is not JArray placements)
                throw new InvalidDataException("The Valley Pass enemies are no longer placed in the authored base scene.");
            var result = new JArray();
            foreach (var (logicId, template, level) in actors)
            {
                var placement = placements.SingleOrDefault(row => (ulong?)row["levelLogicId"] == logicId);
                var brief = world?[logicId.ToString(CultureInfo.InvariantCulture)];
                if ((ulong?)placement?["belongLevelScriptId"] != 0 || (int?)placement["enemyGroupId"] != 0 ||
                    (int?)placement["entityType"] != 16 || (int?)placement["createState"] != 1 || (bool?)placement["respawnable"] != respawnable ||
                    (int?)placement["level"] != level || (string?)placement["entityDataIdKey"] != template ||
                    (int?)brief?["entityType"] != 16 || (string?)brief["detailId"] != template ||
                    (string?)enemies[template]?["enemyId"] != template || (string?)enemies[template]?["templateId"] != template ||
                    (string?)enemies[template]?["attrTemplateId"] != template || (string?)templates[template]?["templateId"] != template ||
                    attributes[template]?["levelDependentAttributes"] is not JArray rows || rows.Count < level)
                    throw new InvalidDataException($"Valley Pass enemy {logicId} no longer matches its disabled placement and template.");
                var position = CommVector(placement["position"]);
                var rotation = CommVector(placement["rotation"]);
                if (!CommVectorMatches(position, CommVector(brief["position"])) || !CommVectorMatches(rotation, CommVector(brief["rotation"])))
                    throw new InvalidDataException($"Valley Pass enemy {logicId} has different transforms in the level and world registry.");
                result.Add(new JObject { ["logicId"] = logicId, ["templateId"] = template, ["level"] = level,
                    ["position"] = new JArray(position), ["rotation"] = new JArray(rotation) });
            }
            return result;
        }

        private static (JArray Options, JArray Finishes) ValleyPassRoadDialogueContract(string jsonDir, string storyDir, string dialogue, int number)
        {
            var graph = ReadValleyPassScriptedDialogue(jsonDir, storyDir, dialogue, number, out var options);
            if (dialogue is ValleyPassSecondRoadDialogue or ValleyPassSecondAftermathDialogue)
                return ValleyPassSecondDialogueContract(graph, options, dialogue);
            if (dialogue is ValleyPassShelterApproachDialogue or ValleyPassShelterAjiDialogue or ValleyPassShelterSothDialogue)
                return ValleyPassShelterDialogueContract(graph, options, dialogue);
            if (dialogue == ValleyCampOutpostDialogue)
                return ValleyCampOutpostDialogueContract(graph, options);
            if (dialogue == ValleyPassRoadDialogue)
            {
                var nodes = RootedDialogueNodes(graph, 2, ["TransitionNode", "TreeCinematicNode", "TreeFinishNode"],
                    [("0", "1"), ("1", "2")], "The Valley Pass road cinematic");
                var action = nodes[1]["_actionData"];
                if ((string?)action?["$type"] != "Beyond.Gameplay.DialogCinematicActData" ||
                    (string?)action["name"] != "dlgtl_e1m5_0d7_sub_1" || (int?)action["cinematicType"] != 2 || !RefiningFinish(nodes[2], 0))
                    throw new InvalidDataException("The Valley Pass road dialogue no longer ends after its option-free cinematic.");
                return (new JArray { new JArray() }, new JArray(0));
            }

            var aftermath = RootedDialogueNodes(graph, 2,
                ["TransitionNode", "TreeTrunkNode", "TreeExActorNode", "TreeExActorNode", "TreeExActorNode", "TreeExActorNode", "TreeExActorNode",
                    "TransitionNode", "TreeOptionNode", "TransitionNode", "TreeTrunkNode", "TreeExCameraNode", "TreeExActorNode", "TreeExActorNode",
                    "TreeExActorNode", "TreeExActorNode", "TreeTrunkNode", "TreeFinishNode"],
                [("0", "1"), ("1", "2"), ("1", "3"), ("1", "4"), ("1", "5"), ("1", "6"), ("1", "7"), ("7", "8"),
                    ("8", "9"), ("9", "10"), ("10", "11"), ("10", "12"), ("10", "13"), ("10", "14"), ("10", "15"), ("10", "16"), ("16", "17")],
                "The Valley Pass road aftermath");
            const string option = "option_dlg_e1m5_1_1_001";
            if (!AuthoredDialogueOptions(aftermath[8], options, (option, 18, 1156)) || !RefiningFinish(aftermath[17], 0))
                throw new InvalidDataException("The Valley Pass aftermath no longer binds its authored choice to the sole finish.");
            return (new JArray { new JArray((int)options[option]!) }, new JArray(0));
        }

        private static JObject ReadValleyPassScriptedDialogue(string jsonDir, string storyDir, string dialogue, int number, out JToken options)
        {
            var registryPath = Path.Combine(jsonDir, "GameplayConfig", "DialogIdTable.json");
            var table = Data(registryPath);
            var registry = DialogIds(registryPath);
            var brief = Pairs(table["dialogBriefInfo"], registryPath).SingleOrDefault(row => row.Key == dialogue).Value;
            var index = File.ReadLines(Path.Combine(storyDir, EndfieldStoryGraphs.IndexFile)).Where(line => line.Contains(dialogue, StringComparison.Ordinal))
                .Select(JObject.Parse).SingleOrDefault(row => (string?)row["asset_name"] == dialogue);
            if (index == null || (int?)registry["dialogs"]?[dialogue] != number || (string?)brief?["dialogId"] != dialogue ||
                (int?)brief["dialogType"] != 2 || brief["npcProxyIds"] is not (null or { Type: JTokenType.Null } or JArray { Count: 0 }) ||
                (table["dialogNumToStr"] as JArray)?.Count(row => row is JArray { Count: 2 } && (int?)row[0] == number && (string?)row[1] == dialogue) != 1)
                throw new InvalidDataException($"{dialogue} no longer matches the scripted Valley Pass dialogue registry.");

            options = registry["options"]!;
            return ReadDialogueGraph(storyDir, index);
        }

        private static void AddValleyPassRoadArrival(string jsonDir, IReadOnlyDictionary<string, JToken> quests, JObject routes)
        {
            if (!HasValleyPassRoadQuests(quests)) return;
            const string areaId = "ma_e1m5_6";
            var objective = Only(quests[ValleyPassRoadExitQuest]["objectiveList"]);
            var condition = objective?["condition"];
            var tracker = Only(objective?["trackingInfoList"]);
            var area = Data(Path.Combine(jsonDir, "GameplayConfig", "MissionAreaTable.json"))
                ["m_areas"]?[ValleyPassDestinationScene.ToString(CultureInfo.InvariantCulture)]?[areaId];
            var shape = area?["shape"];
            if (!MainCondition(condition, ValleyPassRoadExitCondition, "Beyond.Gameplay.ReachDestination, Gameplay.Beyond") ||
                (string?)condition?["_mapId"]?["constValue"] != ValleyPassDestination || (string?)condition?["_areaId"]?["constValue"] != areaId ||
                (string?)tracker?["$type"] != "Beyond.Gameplay.MissionAreaTrackingInfo, Gameplay.Beyond" ||
                (string?)tracker["sceneId"] != ValleyPassDestination || (string?)tracker["missionAreaId"] != areaId ||
                (string?)area?["missionAreaId"] != areaId || (ulong?)area["subDataParentId"] != 200010000 || (bool?)area["activeOnTravelLine"] != false ||
                (int?)shape?["type"] != 2 || (float?)shape["radius"] != 12f)
                throw new InvalidDataException("The Valley Pass aftermath is no longer followed by the authored q7 arrival sphere.");
            routes.Add(ValleyPassRoadExitQuest, new JObject
            {
                ["missionId"] = ValleyPassMission, ["conditionId"] = ValleyPassRoadExitCondition, ["sceneId"] = ValleyPassDestinationScene,
                ["center"] = new JArray(CommVector(shape["position"])), ["bounds"] = new JObject { ["sphere"] = (float)shape["radius"]! },
            });
            if (HasValleyPassSecondQuests(quests))
                routes.Add(ValleyPassSecondExitQuest, ValleyPassArrival(quests[ValleyPassSecondExitQuest], jsonDir, ValleyPassDestination,
                    ValleyPassDestinationScene, 200010000, "ma_e1m5_7", ValleyPassSecondExitCondition));
        }
    }
}

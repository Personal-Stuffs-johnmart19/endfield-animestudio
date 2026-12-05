#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject ExplorationTrial(string tableDir, string jsonDir, int tier)
        {
            var (id, series, mission, entranceId, entranceState, encounter, clearQuest, leaveQuest, clearId, leaveId, leaveChild, monsterLevel) = tier switch
            {
                4 => ("indie_levelcheck001", "indie_group_levelcheck01", "m0m2", 2100780001UL, 0, 27000010000UL,
                    "m0m2_q#1", "m0m2_q#2", "2bc1d464", "2e32ca2b", "7f12ccc6", 40),
                5 => ("indie_levelcheck002", "indie_group_levelcheck02", "m0m3", 2100780002UL, 1, 27000010001UL,
                    "m0m3_q#2", "m0m3_q#3", "252e7dc7", "181ab84c", "84826e89", 50),
                6 => ("indie_levelcheck003", "indie_group_levelcheck03", "m0m4", 10100030162UL, 0, 27000010002UL,
                    "m0m4_q#3", "m0m4_q#4", "d23757a0", "06f2e103", "285d56cd", 55),
                _ => throw new ArgumentOutOfRangeException(nameof(tier)),
            };
            var origin = tier == 6 ? "map02_lv001" : "map01_lv001";
            var originLayer = tier == 6 ? "_sub_02" : "_sub_levelcheck_v1d4";
            var expectedWave = tier == 6 ? 19 : 1;
            var startRadioId = $"radio_{mission}_{(tier == 4 ? 2 : 1)}";
            var finishRadioId = $"radio_{mission}_{(tier == 4 ? 3 : 2)}";
            const string arena = "indie_check001";
            const ulong exitId = 27000010000;
            const ulong intro = 27000000001;
            const string templatePath = "LevelScriptTemplateData/LST_Check_Battle_Graph.json";
            const string task = "86662e83";
            const string condition = "3de45afa";
            const string approach = "#818ae5bf";
            const string introDone = "#c9d17177";
            const string openRadio = "#2cb0849f";
            const string finishRadio = "#00c700c4";
            const string finishCallback = "#651b4974";
            const string entranceTemplate = "int_system_dungeon_entry_red03";
            const string exitTemplate = "int_dungeon_exit_bossrush";

            JToken Source(string path) => Data(Path.Combine(jsonDir, path));
            JToken Table(string name) => Read(Path.Combine(tableDir, name + ".json"));
            JToken Layer(string key, string suffix) => Source($"LevelData/{key}/{key}_lv_data{suffix}.json");
            JToken Script(string key, ulong number) => Source(FormattableString.Invariant($"LevelScriptData/{key}/{number}.json"));
            void Check(bool valid, string part)
            {
                if (!valid) throw new InvalidDataException($"Exploration trial {id} changed its {part}.");
            }

            var dungeon = Table("DungeonTable")[id]!;
            var unlock = Table("GameMechanicConditionTable")[id + "_condition_1"]!;
            var dungeonSeries = Table("DungeonSeriesTable")[series]!;
            Check((string?)dungeon["levelId"] == origin && (string?)dungeon["sceneId"] == arena &&
                (string?)dungeon["dungeonCategory"] == "dungeon_worldlevel" && (string?)dungeon["dungeonSeriesId"] == series &&
                (int?)dungeon["costStamina"] == 0 && (string?)dungeon["rewardId"] == "" && (string?)dungeon["firstPassRewardId"] == "" &&
                (string?)dungeonSeries["id"] == series && (string?)Only(dungeonSeries["includeDungeonIds"]) == id &&
                (int?)unlock["conditionType"] == 19 && (int?)unlock["compareOperator"] == 3 && (string?)unlock["gameMechanicsId"] == id &&
                (string?)unlock["parameter"]?[0]?["valueStringList"]?[0] == mission && (int?)unlock["progressToCompare"] == 1 &&
                (string?)Table("AdventureWorldLevelTable")[tier.ToString(System.Globalization.CultureInfo.InvariantCulture)]?["missionId"] == mission, "dungeon or progression binding");

            var raw = Source($"MissionRuntimeAsset/{mission}.json");
            var metadata = Source($"MissionRuntimeAsset/{mission}_meta.json");
            Check((int?)raw["missionType"] == 7 && (int?)metadata["acceptMode"]?["mode"] == 2 &&
                (string?)metadata["acceptMode"]?["levelId"] == origin && (string?)raw["rewardId"] == "reward_mission_" + mission &&
                raw["mainPathQuests"] is JArray { Count: 2 } path &&
                (string?)path[0] == clearQuest && (string?)path[1] == leaveQuest, "mission metadata");
            var quests = Pairs(raw["questDic"], mission).ToDictionary(pair => pair.Key, pair => pair.Value);
            var clear = quests[clearQuest];
            var leave = quests[leaveQuest];
            var clearCondition = Only(clear["objectiveList"])?["condition"];
            var leaveCondition = Only(leave["objectiveList"])?["condition"];
            Check((string?)clearCondition?["$type"] == ServerPlaceholder && (string?)clearCondition["uniqueId"] == clearId &&
                (int?)clearCondition["_progressToCompare"]?["constValue"] == 1 && (string?)clear["rewardId"] == "" &&
                (string?)Only(leave["prevQuestIdList"]) == clearQuest && (string?)leave["rewardId"] == "" &&
                (string?)leaveCondition?["uniqueId"] == leaveId && (string?)leaveCondition["conditionEvalString"] == "not {0}" &&
                (string?)Only(leaveCondition["subConditions"])?["uniqueId"] == leaveChild &&
                (string?)Only(leaveCondition["subConditions"])?["$type"] == "Beyond.Gameplay.CheckPlayerInMap, Gameplay.Beyond" &&
                (string?)Only(leaveCondition["subConditions"])?["_mapId"]?["constValue"] == arena, "quest objective chain");

            var entry = ResourceActor(Layer(origin, originLayer), entranceId, entranceTemplate, entranceState);
            var exit = ResourceActor(Layer(arena, "_sub_battle"), exitId, exitTemplate, 1);
            string? EntrySeries(JToken actor)
            {
                var components = (JArray)actor["componentProperties"]!;
                return (string?)ResourceAtom(components.Single(row => (int?)row[0] == 243)[1], "system_inst_key")["valueString"];
            }
            var entryLock = entry["progressLockCondition"]!;
            Check(EntrySeries(entry) == series && (string?)entryLock["$type"] == "Beyond_Gameplay_SimpleConditionCheckMissionState" &&
                (string?)entryLock["missionId"] == mission && (int?)entryLock["compareOperator"] == 0 && (int?)entryLock["compareTarget"] == 2,
                "entrance series and processing gate");
            var laterEntrances = new JArray();
            foreach (var (map, layerSuffix, actorId, state, ordinal) in new[]
            {
                ("map01_lv001", "_sub_levelcheck_v1d4", 2100780002UL, 1, 2),
                ("map02_lv001", "_sub_02", 10100030162UL, 0, 3),
                ("map02_lv002", "_sub_02", 22800020014UL, 1, 4),
            })
            {
                var actor = ResourceActor(Layer(map, layerSuffix), actorId, entranceTemplate, state);
                Check(EntrySeries(actor) == $"indie_group_levelcheck0{ordinal}", "later trial entrance series");
                if (actorId != entranceId) laterEntrances.Add(actorId);
            }
            var entryDefinition = Source("Interactive/InteractiveData/data_int_system_dungeon_entry.json");
            var exitDefinition = Source("Interactive/InteractiveData/data_int_dungeon_exit.json");
            Check(Pairs(entryDefinition["templateVariant"], entranceTemplate).Any(pair => pair.Key == entranceTemplate) &&
                Pairs(exitDefinition["templateVariant"], exitTemplate).Any(pair => pair.Key == exitTemplate), "actor template variants");

            var layer = Layer(arena, "_sub_battle");
            var brief = ((JArray)layer["levelScriptBriefDataDict"]!).Single(row => (ulong?)row[0] == encounter)[1]!;
            var subgame = Pairs(Source("GameplayConfig/SubGameInstanceDataTable.json")["dataTable"], id).Single(row => row.Key == id).Value;
            var script = Script(arena, encounter);
            var module = Only(script["modules"])?[1];
            var locator = ((JArray)layer["spawners"]!).Single(row => (ulong?)row["spawnerId"] == encounter);
            Check((string?)ResourceAtom(brief["properties"], "StartSubGame")["valueString"] == id &&
                (ulong?)ResourceAtom(brief["properties"], "Encounter")["valueBit64"] == encounter &&
                (ulong?)ResourceAtom(brief["properties"], "exitEntity")["valueBit64"] == exitId &&
                (ulong?)ResourceAtom(brief["properties"], "cam_Script")["valueBit64"] == intro &&
                (ulong?)subgame["bindScriptId"] == encounter && (string?)subgame["modeId"] == "dungeon_default" &&
                (bool?)subgame["allowReadProgressOnReenter"] == false && (string?)Only(subgame["mainTasks"])?["taskId"] == task &&
                (string?)script["lstTemplatePath"] == "Data/Json/" + templatePath && (int?)script["startType"] == 1 &&
                (ulong?)module?["id"] == encounter && (ulong?)module["spawnerId"] == encounter &&
                (int?)module["activateMode"] == 2 && (int?)module["battlePart"]?["completeMode"] == 0 &&
                (ulong?)locator["belongLevelScriptId"] == encounter &&
                (string?)ResourceAtom(brief["properties"], "startRadio")["valueString"] == startRadioId &&
                (string?)ResourceAtom(brief["properties"], "finishRadio")["valueString"] == finishRadioId, "arena and encounter bindings");

            var graph = Source(templatePath);
            var conditionData = ResourceTask(graph, task, condition, "CheckLsmEncounterCompleted");
            Check((string?)conditionData["_lsm"]?["path"] == "Encounter", "clear task binding");
            var introData = Script(arena, intro);
            var introVolume = Only(introData["triggerVolumes"])?[1];
            var introShape = Only(introVolume?["shapeList"]);
            Check((int?)introVolume?["slotId"] == 80001 && (int?)introVolume["triggerCountLimit"] == 1 &&
                (int?)introShape?["shapeType"] == 2 && (float?)introShape["radius"] == 25, "intro leader volume");
            void Callback(JToken graphSource, string name)
            {
                var action = ((JArray)graphSource["actionMap"]!["dataMap"]!["actionList"]!).Single(row => (string?)row["_eventName"]?["constValue"] == name);
                Check((string?)action["$type"] == "Beyond_Gameplay_Actions_CallServer" &&
                    (bool?)action["_waitForCallback"] == true && (bool?)action["_withEventArgs"] == false, $"callback {name}");
            }
            Callback(introData, approach);
            Callback(introData, introDone);
            Callback(graph, finishCallback);
            var headers = (JArray)graph["actionMap"]!["dataMap"]!["headerList"]!;
            Check(new[] { openRadio, finishRadio }.All(name => headers.Any(row => (string?)row["_eventKey"]?["constValue"] == name)), "radio event roots");

            var propertyNames = (JArray)brief["propertyIdToKeyMap"]!;
            int Property(string name) => (int)propertyNames.Single(row => (string?)row[1] == name)[0]!;
            var waves = ResourceDungeonWaves(Source($"SpawnerConfig/{arena}/{locator["configId"]}.json"), Table("EnemyTable"), Table("EnemyAttributeTemplateTable"));
            var wave = Only(waves)!;
            Check((int?)wave["id"] == expectedWave && (int?)wave["mode"] == 0 && (bool?)wave["hidden"] == false &&
                wave["groups"] is JArray { Count: 4 } groups &&
                groups.Select(row => ((JArray)row["enemies"]!).Count).SequenceEqual(new[] { 3, 3, 2, 2 }) &&
                groups.SelectMany(row => (JArray)row["enemies"]!).All(enemy => (int?)enemy["level"] == monsterLevel),
                "combat wave and its four groups");
            var waveGroups = (JArray)wave["groups"]!;
            Check(waveGroups.Select(row => (int)row["mode"]!).SequenceEqual(new[] { 1, 2, 2, 2 }) &&
                waveGroups.Select(row => (int)row["priorKills"]!).SequenceEqual(new[] { 0, 2, 2, 1 }) &&
                waveGroups.Skip(1).Select(row => (string?)row["targetKey"])
                    .SequenceEqual(waveGroups.Take(3).Select(row => (string?)row["key"])), "spawn group kill gates");

            var originLevel = Source($"LevelConfig/{origin}.json");
            var arenaLevel = Source($"LevelConfig/{arena}.json");
            static JObject Actor(JToken row, float radius) => new()
            {
                ["id"] = (ulong)row["levelLogicId"]!,
                ["position"] = new JArray(CombatVector(row, "position")),
                ["radius"] = radius,
            };
            return new JObject
            {
                ["id"] = id, ["series"] = series, ["mission"] = mission, ["tier"] = tier,
                ["originScene"] = (int)originLevel["m_idNum"]!, ["arenaScene"] = (int)arenaLevel["m_idNum"]!, ["arenaKey"] = arena,
                ["spawnPosition"] = new JArray(CommVector(arenaLevel["m_playerInitPos"])),
                ["spawnRotation"] = new JArray(CommVector(arenaLevel["m_playerInitRot"])),
                ["entrance"] = Actor(entry, InteractionSphere(entry, entryDefinition)),
                ["laterEntrances"] = laterEntrances,
                ["exit"] = Actor(exit, InteractionSphere(exit, exitDefinition)),
                ["introScript"] = intro, ["introSlot"] = (int)introVolume!["slotId"]!,
                ["introPosition"] = new JArray(CombatVector(introShape!, "position")), ["introRadius"] = (float)introShape!["radius"]!,
                ["approach"] = approach, ["introDone"] = introDone, ["openRadio"] = openRadio, ["finishRadio"] = finishRadio, ["finishCallback"] = finishCallback,
                ["script"] = encounter, ["spawner"] = encounter,
                ["activationProperty"] = Property($"@{encounter}_is_activated"), ["completionProperty"] = Property($"@{encounter}_is_completed"),
                ["task"] = task, ["condition"] = condition, ["wave"] = wave,
            };
        }
    }
}

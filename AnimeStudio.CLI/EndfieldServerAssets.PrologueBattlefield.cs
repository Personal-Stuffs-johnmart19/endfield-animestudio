#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject PrologueBattlefield(string tables, string json)
        {
            const string scene = "indie_dg002", mission = "e0m0", quest = "e0m0_q#7", condition = "416a9e84";
            const ulong scriptId = 8700040000;
            var row = Data(Path.Combine(json, "MissionRuntimeAsset", mission + ".json"))["questDic"]?[quest];
            var goal = Only(row?["objectiveList"])?["condition"];
            if ((string?)Only(row?["prevQuestIdList"]) != "e0m0_q#6" || (string?)row?["rewardId"] != "" ||
                (string?)goal?["uniqueId"] != condition ||
                (string?)goal["$type"] != "Beyond.Gameplay.CheckLevelScriptPropertyBool, Gameplay.Beyond" ||
                (string?)goal["_mapId"]?["constValue"] != scene ||
                (ulong?)goal["_scriptId"]?["constValue"]?["scriptId"] != scriptId ||
                (string?)goal["_key"]?["constValue"] != "battle_field_clear" || (bool?)goal["_value"]?["constValue"] != true ||
                (int?)goal["_comparer"]?["constValue"] != 0)
                throw new InvalidDataException("Cold Start battlefield changed its authored clear condition.");

            var level = Data(Path.Combine(json, "LevelData", scene, scene + "_lv_data_sub_02.json"));
            var brief = (level["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(entry => (ulong?)entry[0] == scriptId)?[1];
            var propertyIds = (brief?["propertyIdToKeyMap"] as JArray)!.ToDictionary(pair => (string)pair[1]!, pair => (int)pair[0]!);
            var properties = (brief?["properties"] as JArray)!.ToDictionary(entry => (string)entry["key"]!, entry => entry["value"]!);
            var script = Data(Path.Combine(json, "LevelScriptData", scene, scriptId + ".json"));
            if ((int?)level["levelIdNum"] != 87 || (ulong?)brief?["scriptId"] != scriptId ||
                (ulong?)script["scriptId"] != scriptId || (int?)script["startType"] != 1)
                throw new InvalidDataException("Cold Start battlefield changed its native scene owner.");
            CheckBool("battle_field_clear", 21);
            CheckBool("GettingOffPole", 36);

            const string landing = "#9b951c45", early = "#8034892b", afterSummon = "#b1b335bb";
            const string second = "#85bb27bc", alreadyClear = "#d11c7697", entryDone = "#2e062006";
            const string cannon = "#f5c434f1", first = "#057b4e8e", last = "#730b4c86";
            var exit = Node(script, "headerList", 0);
            var open = Node(script, "headerList", 158);
            var cross = Node(script, "headerList", 167);
            var check = Node(script, "actionList", Next(cross));
            var intro = Node(script, "actionList", 177);
            var ending = Node(script, "actionList", 151);
            var cue = Node(script, "headerList", 137);
            if (!Action(exit, "LevelEvent_OnTravelPoleExit") || !EnterVolume(open, 80001) || !EnterVolume(cross, 80002) ||
                !Action(check, "IfElseAction") || (string?)check["_condition"]?["path"] != "battle_field_clear" ||
                !Action(intro, "PlayCutsceneAction") || (string?)BppcScriptConstant(intro, "_cutsceneId") != "cutscene_e0m0_New14" ||
                !Action(cue, "ScriptEvent_OnCustomEvent") || (string?)BppcScriptConstant(cue, "_eventKey") != cannon ||
                !Action(ending, "PlayCutsceneAction") || (string?)BppcScriptConstant(ending, "_cutsceneId") != "cutscene_e0m0_13")
                throw new InvalidDataException("Cold Start battlefield changed its authored cannon sequence.");
            RequireCallback(script, Next(exit), 1, landing);
            RequireCallback(script, Next(open), 160, early);
            RequireCallback(script, Next(open), 165, afterSummon);
            RequireCallback(script, (int)check["_onFalseID"]!, 170, second);
            RequireCallback(script, 177, 181, entryDone);
            RequireCallback(script, (int)check["_onTrueID"]!, 189, alreadyClear);
            RequireCallback(script, Next(cue), 140, first);
            RequireCallback(script, Next(cue), 143, last);

            const string monster = "eny_0021_agmelee_prolog_xl", libraryKey = "29795E9A";
            var enemy = Data(Path.Combine(tables, "EnemyTable.json"))[monster];
            var attributes = (string?)enemy?["attrTemplateId"];
            if (attributes == null || Data(Path.Combine(tables, "EnemyAttributeTemplateTable.json"))[attributes]?["levelDependentAttributes"] is not JArray { Count: >= 50 } ||
                enemy?["attrModifiers"] is not JArray { Count: 2 } modifiers)
                throw new InvalidDataException("Cold Start battlefield enemy attributes are missing.");
            return new JObject
            {
                ["sceneId"] = 87, ["scriptId"] = scriptId, ["missionId"] = mission, ["questId"] = quest, ["conditionId"] = condition,
                ["clearProperty"] = 21, ["arrivalProperty"] = 36,
                ["firstEntry"] = Entry(80001, early, afterSummon), ["secondEntry"] = Entry(80002, second, entryDone),
                ["landingEvent"] = landing, ["alreadyClearEvent"] = alreadyClear, ["cannonEvent"] = cannon,
                ["cannonReplies"] = new JArray(first, last),
                ["enemy"] = new JObject { ["templateId"] = monster, ["libraryKey"] = libraryKey,
                    ["attributeTemplateId"] = attributes, ["level"] = 50,
                    ["attributeScale"] = new JObject { ["hpFinalMultiplier"] = Modifier(modifiers, 1, 4),
                        ["attackMultiplier"] = Modifier(modifiers, 2, 1) } },
                ["spawners"] = new JArray(Spawner(8700040000, new[] { 1, 26, 20 }), Spawner(8700040001, new[] { 1, 19 })),
            };

            void CheckBool(string key, int id)
            {
                if (!propertyIds.TryGetValue(key, out var actual) || actual != id ||
                    !properties.TryGetValue(key, out var value) || (int?)value["type"] != 1 ||
                    (int?)Only(value["valueArray"])?["valueBit64"] != 0)
                    throw new InvalidDataException($"Cold Start battlefield changed its {key} property.");
            }

            static bool EnterVolume(JToken header, int slot) =>
                Action(header, "ScriptEvent_OnLeaderEnterTriggerVolume") && (int?)BppcScriptConstant(header, "_triggerSlotIdFilter") == slot;

            JObject Entry(int slot, string start, string presented)
            {
                var (center, yaw, bounds) = BppcLeaderGeometry(script, slot, expectedShape: 1);
                return new JObject { ["slot"] = slot, ["center"] = new JArray(center), ["yaw"] = yaw,
                    ["half"] = bounds["box"]!.DeepClone(), ["startEvent"] = start, ["presentEvent"] = presented };
            }

            JObject Spawner(ulong id, int[] nativeIds)
            {
                var anchor = (level["spawners"] as JArray)?.SingleOrDefault(item => (ulong?)item["spawnerId"] == id);
                var name = $"sc_{scene}_{id}";
                if ((ulong?)anchor?["belongLevelScriptId"] != scriptId || (string?)anchor["configId"] != name ||
                    (bool?)anchor["enableWaveDieEvent"] != false)
                    throw new InvalidDataException($"Cold Start battlefield spawner {id} changed its scene owner.");
                var origin = Vector(anchor["position"]);
                var euler = Vector(anchor["rotation"]);
                if ((float)euler[0] != 0 || (float)euler[2] != 0)
                    throw new InvalidDataException("Cold Start battlefield spawner changed its rotation axis.");
                var radians = (double)euler[1] * Math.PI / 180;
                var cos = Math.Cos(radians);
                var sin = Math.Sin(radians);
                var config = Data(Path.Combine(json, "SpawnerConfig", scene, name + ".json"));
                var settings = config["settings"];
                var library = Only(config["enemyLibrary"]);
                if ((string?)config["configId"] != name || (bool?)settings?["autoComplete"] != false ||
                    (bool?)settings["enemyLevelUseLevelGrade"] != false || (bool?)settings["forbidDrop"] != true ||
                    (string?)library?["key"] != libraryKey || (string?)library["enemyId"] != monster ||
                    (int?)library["enemyLevel"] != 50 || library["bornBuffList"] is not JArray { Count: 2 } ||
                    config["waveMap"] is not JArray waves || waves.Count != nativeIds.Length)
                    throw new InvalidDataException($"Cold Start battlefield spawner {id} changed its authored settings.");
                var exportedWaves = new JArray();
                string? previous = null;
                foreach (var (nativeId, index) in nativeIds.Select((id, index) => (id, index)))
                {
                    var wave = waves.Single(pair => (int?)pair[0] == index + 1)[1]!;
                    bool repeats = index == nativeIds.Length - 1;
                    if ((int?)wave["waveId"] != nativeId || (int?)wave["waveMode"] != (index == 0 ? 0 : 1) ||
                        (string?)wave["waveModeTargetKey"] != previous || (bool?)wave["repeatable"] != repeats ||
                        (bool?)wave["isHidden"] != false || (bool?)wave["defaultDisable"] != false ||
                        (bool?)wave["hasDeadlineBegin"] != false || wave["groupMap"] is not JArray groups)
                        throw new InvalidDataException($"Cold Start battlefield spawner {id} changed its wave {nativeId} prerequisites.");
                    previous = (string?)wave["waveKey"];
                    var exportedGroups = new JArray();
                    foreach (var group in groups.Select(pair => pair[1]!))
                    {
                        if ((int?)group["groupMode"] != 0 || (bool?)group["defaultDisable"] != false ||
                            (bool?)group["hasDeadlineBegin"] != false || (bool?)group["limitGroupMaxCount"] != repeats ||
                            group["actionMap"] is not JArray actions)
                            throw new InvalidDataException($"Cold Start battlefield wave {nativeId} changed its group rules.");
                        var exportedActions = new JArray();
                        foreach (var action in actions.Select(pair => pair[1]!))
                        {
                            if ((string?)action["$type"] != "Beyond_Gameplay_SpawnerActions_SpawnMonsterFromTemplateV2" ||
                                (string?)action["libraryKey"] != libraryKey || (int?)action["actionId"] is not int actionId ||
                                (int?)action["spawnCount"] is not int count || count < 1 || count > 32 ||
                                (bool?)action["startPointInvalid"] != false || (bool?)action["defaultDisable"] != false)
                                throw new InvalidDataException($"Cold Start battlefield wave {nativeId} changed a spawn action.");
                            var p = Vector(action["position"]);
                            var q = Vector(action["rotation"]);
                            exportedActions.Add(new JObject { ["id"] = actionId, ["count"] = count,
                                ["position"] = new JArray((float)((double)origin[0] + cos * (double)p[0] + sin * (double)p[2]),
                                    (float)origin[1] + (float)p[1], (float)((double)origin[2] - sin * (double)p[0] + cos * (double)p[2])),
                                ["rotation"] = new JArray((float)q[0], (float)q[1] + (float)euler[1], (float)q[2]) });
                        }
                        exportedGroups.Add(new JObject { ["id"] = (int)group["groupId"]!, ["actions"] = exportedActions });
                    }
                    exportedWaves.Add(new JObject { ["id"] = nativeId, ["repeatable"] = repeats, ["groups"] = exportedGroups });
                }
                return new JObject { ["id"] = id, ["waves"] = exportedWaves };
            }
        }
    }
}

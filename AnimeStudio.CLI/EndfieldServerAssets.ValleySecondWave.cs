#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject ValleySecondWave(string json)
        {
            const string level = "map01_lv001", mission = "e1m1", areaId = "e1m1_002";
            const string previous = "e1m1_q#56", quest = "e1m1_q#53", conditionId = "8398caee";
            const string configId = "sc_map01_lv001_2100020003", libraryKey = "2489D49F", template = "eny_0021_agmelee";
            const ulong scriptId = 2100020060, spawnerId = 2100020003;
            const int scene = 21, waveId = 1, groupId = 2;
            var story = Data(Path.Combine(json, "MissionRuntimeAsset", mission + ".json"));
            var quests = story["questDic"];
            var row = quests?[quest];
            var objective = Only(row?["objectiveList"]);
            var condition = objective?["condition"];
            var track = Only(objective?["trackingInfoList"]);
            if ((string?)story["levelId"] != level || (int?)story["scope"] != 0 ||
                !Step(previous, "e1m1_q#01", 0) || !Step(quest, previous, 1) ||
                !Step("e1m1_q#57", quest, 0) || !Step("e1m1_q#02", "e1m1_q#57", 1) ||
                !MainCondition(condition, conditionId, ServerPlaceholder) || (int?)condition?["_comparer"]?["constValue"] != 3 ||
                (int?)condition?["_progressToCompare"]?["constValue"] != 1 ||
                (string?)track?["$type"] != "Beyond.Gameplay.MissionAreaTrackingInfo, Gameplay.Beyond" ||
                (string?)track?["sceneId"] != level || (string?)track?["missionAreaId"] != areaId)
                throw Changed("quest prerequisites, objective or tracking area");

            var area = Data(Path.Combine(json, "GameplayConfig", "MissionAreaTable.json"))["m_areas"]?[scene.ToString()]?[areaId];
            var shape = area?["shape"];
            if ((string?)area?["missionAreaId"] != areaId || (ulong?)area?["subDataParentId"] != 2100050000 ||
                (bool?)area?["activeOnTravelLine"] != false || (int?)shape?["type"] != 1)
                throw Changed("ordinary-walk box");
            var size = CommVector(shape?["size"]);
            var angles = CommVector(shape?["eulerAngles"]);
            if (size.Any(n => n <= 0) || angles[0] != 0 || angles[2] != 0) throw Changed("walk box extents or rotation");

            var layer = Data(Path.Combine(json, "LevelData", level, level + "_lv_data_sub_02.json"));
            var brief = (layer["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(pair => (ulong?)pair[0] == scriptId)?[1];
            var placement = (layer["spawners"] as JArray)?.SingleOrDefault(item => (ulong?)item["spawnerId"] == spawnerId);
            if ((int?)layer["levelIdNum"] != scene || (int?)brief?["maxStage"] != 3 || (int?)brief?["levelScriptType"] != 1 ||
                (ulong?)placement?["belongLevelScriptId"] != scriptId || (string?)placement?["configId"] != configId ||
                (bool?)placement?["enableWaveDieEvent"] != false)
                throw Changed("stage-three spawner ownership");

            foreach (var (id, target, kind) in new[] { (2100021147UL, 2100021148UL, "int_rope_port_bottom"), (2100021148UL, 2100021147UL, "int_rope_port_top_right") })
            {
                var rope = (layer["interactives"] as JArray)?.SingleOrDefault(item => (ulong?)item["levelLogicId"] == id);
                var gate = rope?["progressLockCondition"];
                var link = (rope?["properties"] as JArray)?.SingleOrDefault(property => (string?)property["key"] == "target");
                if ((string?)rope?["entityDataIdKey"] != kind || (ulong?)Only(link?["value"]?["valueArray"])?["valueBit64"] != target ||
                    (string?)gate?["$type"] != "Beyond_Gameplay_SimpleConditionCheckQuestState" ||
                    (string?)gate?["questId"] != quest || (int?)gate?["compareOperator"] != 0 || (int?)gate?["compareTarget"] != 3)
                    throw Changed($"rope progression lock {id}");
            }

            var config = Data(Path.Combine(json, "SpawnerConfig", level, configId + ".json"));
            var settings = config["settings"];
            var library = Only(config["enemyLibrary"]);
            var buffs = (library?["bornBuffList"] as JArray)?.Select(x => (string?)x["buffId"]);
            var wavePair = Only(config["waveMap"]);
            var wave = wavePair?[1];
            var groupPair = Only(wave?["groupMap"]);
            var group = groupPair?[1];
            if ((string?)config["configId"] != configId || (bool?)settings?["autoComplete"] != true ||
                (bool?)settings?["enemyLevelUseLevelGrade"] != false || (bool?)settings?["forbidDrop"] != false ||
                (string?)library?["key"] != libraryKey || (string?)library?["enemyId"] != template ||
                (int?)library?["enemyLevel"] != 1 || (bool?)library?["forceToBattle"] != true ||
                !(buffs?.SequenceEqual(new[] { "buff_prolog_enemy_high_dmg_reduction", "buff_common_born" }) ?? false) ||
                (int?)wavePair?[0] != waveId || (int?)wave?["waveId"] != waveId || (bool?)wave?["repeatable"] != false ||
                (int?)wave?["waveMode"] != 0 || (bool?)wave?["defaultDisable"] != false ||
                (int?)groupPair?[0] != 1 || (int?)group?["groupId"] != groupId || (int?)group?["groupMode"] != 1 ||
                (bool?)group?["defaultDisable"] != false || group?["actionMap"] is not JArray { Count: 2 } actions ||
                config["routeMap"] is not JArray { Count: 2 } routes)
                throw Changed("wave, group or enemy library");

            var position = CombatVector(placement!, "position");
            var rotation = CombatVector(placement!, "rotation");
            var enemies = new JArray();
            for (var index = 0; index < actions.Count; index++)
            {
                var actionId = index + 3;
                var pair = actions[index];
                var action = pair[1];
                var route = routes.SingleOrDefault(item => (int?)item[0] == actionId)?[1];
                if ((int?)pair[0] != index + 1 || (int?)action?["actionId"] != actionId ||
                    (string?)action?["$type"] != "Beyond_Gameplay_SpawnerActions_SpawnMonsterFromTemplateV2" ||
                    (string?)action?["libraryKey"] != libraryKey || (int?)action?["spawnCount"] != 1 ||
                    (bool?)action?["defaultDisable"] != false || (bool?)action?["startPointInvalid"] != false ||
                    (float?)action?["timestamp"] != index + 1 || (int?)action?["routeId"] != actionId ||
                    (int?)route?["routeId"] != actionId || (int?)Only(route?["patrolData"]?["actions"])?["actionType"] != 1)
                    throw Changed($"spawn and patrol action {actionId}");

                // The client config owns local transforms, timing and birth effects. Packets use the spawner anchor.
                enemies.Add(new JObject
                {
                    ["actionId"] = actionId, ["spawnIndex"] = 0, ["libraryKey"] = libraryKey, ["templateId"] = template,
                    ["level"] = 1, ["position"] = new JArray(position), ["rotation"] = new JArray(rotation),
                });
            }

            return new JObject
            {
                ["sceneId"] = scene, ["scriptId"] = scriptId, ["predecessor"] = previous, ["questId"] = quest,
                ["conditionId"] = conditionId, ["center"] = new JArray(CommVector(shape?["position"])),
                ["half"] = new JArray(size.Select(value => value * 0.5f)), ["yaw"] = angles[1],
                ["spawnerId"] = spawnerId, ["waveId"] = waveId, ["groupId"] = groupId, ["enemies"] = enemies,
            };

            bool Step(string id, string predecessor, int objectives)
            {
                var step = quests?[id];
                return (string?)step?["questId"] == id && (string?)step?["rewardId"] == "" &&
                    (int?)step?["objectiveConditionNum"] == objectives && ((JArray?)step?["objectiveList"])?.Count == objectives &&
                    (string?)Only(step?["prevQuestIdList"]) == predecessor;
            }
            static InvalidDataException Changed(string element) => new($"The authored second Valley IV wave {element} changed.");
        }
    }
}

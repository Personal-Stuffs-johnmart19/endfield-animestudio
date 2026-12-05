#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject PrologueEreignisApproach(string json)
        {
            const string scene = "indie_dg002", mission = "e0m0";
            var m = Data(Path.Combine(json, "MissionRuntimeAsset", mission + ".json"));
            var areas = Data(Path.Combine(json, "GameplayConfig", "MissionAreaTable.json"))["m_areas"]?["87"];
            var endpoint = Quest(11, "726a71fe", "e0m1_007");
            var endArea = Area("e0m1_007");
            if ((int?)endArea["type"] != 2 || (float?)endArea["radius"] != 3f ||
                (string?)Only(m["questDic"]?["e0m0_q#12"]?["prevQuestIdList"]) != "e0m0_q#11")
                throw new InvalidDataException("Cold Start final walk changed its authored Ereignis prerequisite.");
            return new JObject
            {
                ["sceneId"] = 87, ["missionId"] = mission,
                ["steps"] = new JArray(
                    Step(8, "d4209642", "e0m1_008", 8700020026, 80002, 3, 6, "#8c641013", 4, "StopLevelSequenceAction", "levelseq_e0m0_giganticmonsterinthebackground", 1),
                    Step(9, "8a61420c", "e0m1_005", 8700020016, 80003, 3, 5, "#bc37f978", 4, "PreloadCutsceneAction", "cutscene_e0m0_tombstonecollapseCam", 1),
                    Step(10, "d822625f", "e0m1_006", 8700020017, 80002, 4, 15, "#0536b41f", 9, "PlayCutsceneAction", "cutscene_e0m0_tombstonecollapseCam", 2, 1, 1)),
                ["endpoint"] = new JObject { ["objective"] = endpoint, ["center"] = Vector(endArea["position"]), ["radius"] = (float)endArea["radius"]! },
            };

            JObject Quest(int number, string conditionId, string areaId)
            {
                var id = $"e0m0_q#{number}";
                var row = m["questDic"]?[id];
                var objective = Only(row?["objectiveList"]);
                var condition = objective?["condition"];
                if ((string?)m["levelId"] != scene || (string?)Only(row?["prevQuestIdList"]) != $"e0m0_q#{number - 1}" ||
                    (string?)row?["rewardId"] != "" || (int?)row["objectiveConditionNum"] != 1 ||
                    (string?)condition?["uniqueId"] != conditionId || (int?)condition["_progressToCompare"]?["constValue"] != 1 ||
                    (int?)condition["_comparer"]?["constValue"] != 0 ||
                    (string?)condition["$type"] != "Beyond.Gameplay.GameConditionServerPlaceHolder, Gameplay.Beyond" ||
                    (string?)Only(objective?["trackingInfoList"])?["missionAreaId"] != areaId)
                    throw new InvalidDataException($"Cold Start q{number} changed its authored mission owner.");
                return new JObject { ["questId"] = id, ["conditionId"] = conditionId };
            }

            JToken Area(string areaId)
            {
                var area = areas?[areaId];
                if ((string?)area?["missionAreaId"] != areaId || (ulong?)area["subDataParentId"] != 8700020000 ||
                    (bool?)area["activeOnTravelLine"] != false || area["shape"] is not JObject shape)
                    throw new InvalidDataException($"Cold Start changed authored walking area {areaId}.");
                return shape;
            }

            JObject Step(int number, string conditionId, string areaId, ulong scriptId, int slot, int header, int node, string callback,
                int presentation, string kind, string sequence, params int[] types)
            {
                var objective = Quest(number, conditionId, areaId);
                var center = Vector(Area(areaId)["position"]);
                var script = Data(Path.Combine(json, "LevelScriptData", scene, scriptId + ".json"));
                var entry = Node(script, "headerList", header);
                var action = Node(script, "actionList", presentation);
                var key = kind == "StopLevelSequenceAction" ? "_levelSeqId" : "_cutsceneId";
                if ((ulong?)script["scriptId"] != scriptId || (int?)script["startType"] != 0 ||
                    !Action(entry, "ScriptEvent_OnLeaderEnterTriggerVolume") ||
                    (int?)BppcScriptConstant(entry, "_triggerSlotIdFilter") != slot ||
                    !Action(action, kind) || (string?)BppcScriptConstant(action, key) != sequence)
                    throw new InvalidDataException($"Cold Start q{number} changed its authored presentation.");
                RequireCallback(script, Next(entry), node, callback);
                var volume = (script["triggerVolumes"] as JArray)?.SingleOrDefault(pair => (int?)pair[0] == slot)?[1];
                if ((int?)volume?["slotId"] != slot || (int?)volume["triggerCountLimit"] != 1 ||
                    (bool?)volume["triggerOnPole"] != false || (bool?)volume["waitSrvRes"] != false ||
                    volume["shapeList"] is not JArray shapes || shapes.Count != types.Length ||
                    Vector(shapes[0]["position"]).Zip(center, (a, b) => Math.Abs((float)a - (float)b)).Any(delta => delta > 6))
                    throw new InvalidDataException($"Cold Start q{number} changed its overlap with the mission area.");
                var geometry = new JArray();
                foreach (var (shape, type) in shapes.Zip(types))
                {
                    if ((int?)shape["shapeType"] != type)
                        throw new InvalidDataException($"Cold Start q{number} changed its authored volume shape.");
                    var bounds = type == 2
                        ? new JObject { ["sphere"] = (float)shape["radius"]! }
                        : new JObject { ["box"] = new JArray(Vector(shape["size"]).Select(v => (float)v / 2f)) };
                    geometry.Add(new JObject { ["center"] = Vector(shape["position"]), ["rotation"] = Vector(shape["rotation"]), ["bounds"] = bounds });
                }
                return new JObject { ["scriptId"] = scriptId, ["slot"] = slot, ["callback"] = callback, ["objective"] = objective, ["geometry"] = geometry };
            }
        }
    }
}

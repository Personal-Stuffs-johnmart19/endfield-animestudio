#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject PrologueBattlefieldApproach(string json)
        {
            const string levelName = "indie_dg002", missionId = "e0m0", questId = "e0m0_q#6", conditionId = "d77780ec";
            const ulong arrivalId = 8700020010, leaId = 8700040004, poleId = 8700040002;
            var mission = Data(Path.Combine(json, "MissionRuntimeAsset", "e0m0.json"));
            var quest = mission["questDic"]?[questId];
            var objective = Only(quest?["objectiveList"]);
            var condition = objective?["condition"];
            var next = mission["questDic"]?["e0m0_q#7"];
            var nextCondition = Only(next?["objectiveList"])?["condition"];
            if ((string?)mission["levelId"] != levelName || (string?)Only(quest?["prevQuestIdList"]) != "e0m0_q#5" ||
                (int?)quest?["objectiveConditionNum"] != 1 || (string?)quest["rewardId"] != "" ||
                (string?)condition?["uniqueId"] != conditionId || (int?)condition["_progressToCompare"]?["constValue"] != 1 ||
                (string?)condition["$type"] != "Beyond.Gameplay.GameConditionServerPlaceHolder, Gameplay.Beyond" ||
                (string?)Only(objective?["trackingInfoList"])?["missionAreaId"] != "e0m1_004" ||
                (string?)Only(next?["prevQuestIdList"]) != questId || (string?)nextCondition?["_key"]?["constValue"] != "battle_field_clear" ||
                (ulong?)nextCondition["_scriptId"]?["constValue"]?["scriptId"] != 8700040000)
                throw new InvalidDataException("Cold Start battlefield approach changed its authored mission sequence.");

            var arrival = Script(arrivalId, 0);
            var arrivalEntry = Node(arrival, "headerList", 4);
            var stop = Node(arrival, "actionList", 11);
            var area = Data(Path.Combine(json, "GameplayConfig", "MissionAreaTable.json"))["m_areas"]?["87"]?["e0m1_004"];
            var arrivalVolume = (arrival["triggerVolumes"] as JArray)?.SingleOrDefault(row => (int?)row[0] == 80001)?[1];
            var volumeCenter = Vector(Only(arrivalVolume?["shapeList"])?["position"]);
            var areaCenter = Vector(area?["shape"]?["position"]);
            if ((string?)area?["missionAreaId"] != "e0m1_004" || (int?)area["shape"]?["type"] != 1 ||
                (ulong?)area["subDataParentId"] != 8700020000 || (bool?)area["activeOnTravelLine"] != false ||
                volumeCenter.Zip(areaCenter, (a, b) => Math.Abs((float)a - (float)b)).Any(delta => delta > 2) ||
                !Action(arrivalEntry, "ScriptEvent_OnLeaderEnterTriggerVolume") || (int?)BppcScriptConstant(arrivalEntry, "_triggerSlotIdFilter") != 80001 ||
                !Action(stop, "StopLevelSequenceAction") || Next(stop) != 12 ||
                (string?)BppcScriptConstant(stop, "_levelSeqId") != "levelseq_e0m0_005")
                throw new InvalidDataException("Cold Start tower arrival changed its mission area or sequence.");
            const string arrivalCallback = "#5baff329";
            RequireCallback(arrival, Next(arrivalEntry), 12, arrivalCallback);

            var lea = Script(leaId);
            var flowerEntry = Node(lea, "headerList", 26);
            var sequence = Node(lea, "actionList", 28);
            if (!Action(flowerEntry, "ScriptEvent_OnLeaderEnterTriggerVolume") ||
                (int?)BppcScriptConstant(flowerEntry, "_triggerSlotIdFilter") != 80001 ||
                !Action(sequence, "PlayLevelSequenceAction") ||
                (string?)BppcScriptConstant(sequence, "_levelSeqId") != "levelseq_indie_dg002_01")
                throw new InvalidDataException("Cold Start lea changed its scripted anchor approach.");
            const string leaCallback = "#bf069022";
            RequireCallback(lea, Next(flowerEntry), 34, leaCallback);

            var pole = Script(poleId);
            var poleEntry = Node(pole, "headerList", 29);
            var poleExit = Node(pole, "headerList", 1);
            var branch = Node(pole, "actionList", Next(poleExit));
            var target = BppcScriptConstant(Node(pole, "getterList", 12), "_valueB");
            if (!Action(poleEntry, "ScriptEvent_OnLeaderEnterTriggerVolume") ||
                (int?)BppcScriptConstant(poleEntry, "_triggerSlotIdFilter") != 80001 ||
                !Action(poleExit, "LevelEvent_OnTravelPoleExit") || !Action(branch, "IfElseAction") ||
                (int?)branch["_condition"]?["idRef"] != 12 ||
                (bool?)target?["useSlotId"] != true || (int?)target["slotId"] != 40005 ||
                !Visibility(Node(pole, "actionList", 4), 40004, false) ||
                !Visibility(Node(pole, "actionList", 5), 40005, false))
                throw new InvalidDataException("Cold Start battlefield pole changed its terminal actor.");
            const string poleCallback = "#4b6c3455";
            RequireCallback(pole, (int)branch["_onTrueID"]!, 8, poleCallback);

            return new JObject
            {
                ["sceneId"] = 87, ["missionId"] = missionId, ["questId"] = questId, ["conditionId"] = conditionId,
                ["battlefieldQuestId"] = "e0m0_q#7",
                ["arrival"] = Route(arrival, arrivalId, 80001, arrivalCallback, 1),
                ["lea"] = Route(lea, leaId, 80001, leaCallback, 2, 1),
                ["pole"] = Route(pole, poleId, 80001, poleCallback, 2, 2),
                ["poles"] = new JArray(Pole(pole, poleId, 40004, 40005), Pole(pole, poleId, 40005, null)),
                ["markers"] = new JArray(Actor(pole, poleId, 40001, "int_empty"), Actor(pole, poleId, 40002, "int_empty")),
            };

            JToken Script(ulong id, int start = 1)
            {
                var script = Data(Path.Combine(json, "LevelScriptData", levelName, id + ".json"));
                if ((ulong?)script["scriptId"] != id || (int?)script["startType"] != start)
                    throw new InvalidDataException($"Cold Start battlefield script {id} changed its owner.");
                return script;
            }

            static JObject Route(JToken script, ulong id, int slot, string callback, params int[] shapes)
            {
                var volume = (script["triggerVolumes"] as JArray)?.SingleOrDefault(row => (int?)row[0] == slot)?[1];
                if ((int?)volume?["slotId"] != slot || (int?)volume["triggerCountLimit"] != 1 ||
                    (bool?)volume["triggerOnPole"] != false || (bool?)volume["waitSrvRes"] != false ||
                    (bool?)volume["enterCheckOnGround"] != false ||
                    volume["shapeList"] is not JArray geometry || geometry.Count != shapes.Length)
                    throw new InvalidDataException($"Cold Start battlefield volume {id}/{slot} changed its leader trigger.");
                var exported = new JArray();
                foreach (var (shape, index) in geometry.Select((value, index) => (value, index)))
                {
                    var angles = Vector(shape["rotation"]);
                    if ((int?)shape["shapeType"] != shapes[index] || (float)angles[0] != 0 || (float)angles[2] != 0)
                        throw new InvalidDataException($"Cold Start battlefield volume {id}/{slot} changed shape.");
                    var radius = (float?)shape["radius"];
                    var bounds = shapes[index] == 2 && radius is float r && float.IsFinite(r) && r > 0
                        ? new JObject { ["sphere"] = r }
                        : shapes[index] == 1
                            ? new JObject { ["box"] = new JArray(Vector(shape["size"]).Select(axis => (float)axis / 2)) }
                            : throw new InvalidDataException("Cold Start battlefield sphere radius is invalid.");
                    exported.Add(new JObject { ["center"] = Vector(shape["position"]), ["yaw"] = (float)angles[1], ["bounds"] = bounds });
                }
                return new JObject { ["scriptId"] = id, ["slot"] = slot, ["callback"] = callback, ["geometry"] = exported };
            }
        }
    }
}

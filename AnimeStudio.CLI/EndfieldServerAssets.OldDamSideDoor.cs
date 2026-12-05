#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject OldDamSideDoor(string jsonDir, string levelId, int scene, JToken mission, JToken quest)
        {
            const string questId = "c40m1_q#9";
            const string conditionId = "672d91b5";
            const string areaId = "c40m1_006";
            const string trace = "c40m1_q#9_trace";
            const string powerFlag = "PieInteractive_1_3";
            const ulong mushroomId = 42200021101;
            const ulong doorId = 42200021053;
            const ulong powerScript = 42200020001;
            const ulong questScript = 42200090007;

            var objective = Only(quest["objectiveList"])?["condition"];
            if ((string?)quest["questId"] != questId || (string?)Only(quest["prevQuestIdList"]) != "c40m1_q#10" ||
                (string?)mission["mainPathQuests"]?.Last != questId || (string?)mission["rewardId"] != "reward_mission_c40m1" ||
                (int?)mission["propertyKeyToIdMap"]?[trace] != 2 || !BitProperty(mission["properties"], trace, 3, 0) ||
                !string.IsNullOrEmpty((string?)quest["rewardId"]) || !MainCondition(objective, conditionId, ServerPlaceholder) ||
                !Constant(objective, "_comparer", 0) || !Constant(objective, "_progressToCompare", 1))
                throw new InvalidDataException("The authored Old Dam side-door objective, HUD trace, or mission reward changed.");

            var suffix = Path.Combine(jsonDir, "LevelData", levelId, levelId);
            var layer = Data(suffix + "_lv_data_sub_01.json");
            var storyLayer = Data(suffix + "_lv_data_sub_c40m1.json");
            var mushroom = Actor(mushroomId, "int_switch_mushroom");
            Actor(doorId, "int_door_common03");
            var link = Pair(mushroom["componentProperties"], 215);
            if ((ulong?)Only(Value(link, "target_list", 14)?["valueArray"])?["valueBit64"] != doorId ||
                (int?)Only(Value(link, "delay", 5)?["valueArray"])?["valueBit64"] != BitConverter.SingleToInt32Bits(2.0f) ||
                (int?)Only(Value(link, "spline_id", 3)?["valueArray"])?["valueBit64"] != 21001 ||
                mushroom["mapIntKeyList"] is not JArray { Count: 2 } keys ||
                (int?)keys[0] != 1 || (int?)keys[1] != 557 || !BitProperty(mushroom["mapProperties"], "state", 3, 0))
                throw new InvalidDataException("The Old Dam mushroom's map state or powered door connection changed.");
            var mushroomTemplate = Interactive("int_switch_mushroom");
            var doorTemplate = Interactive("int_door_wuling");
            var doorVariant = (doorTemplate["templateVariant"] as JArray)?.SingleOrDefault(row => (string?)row[0] == "int_door_common03")?[1];
            if (!HasComponent(mushroomTemplate, "SwitchMushroomComponentData") || !HasComponent(mushroomTemplate, "HittableBySweetPieComponentData") ||
                !HasComponent(doorTemplate, "InteractCommonTwoStateComponentData") ||
                !BitProperty(mushroomTemplate["allMapSaveProperties"], "state", 3, 0) ||
                !BitProperty(doorTemplate["saveProperties"], "state", 3, 0) ||
                (string?)Pair(mushroomTemplate["propertyIdToKeyMap"], 1) != "state" ||
                (string?)Pair(doorTemplate["propertyIdToKeyMap"], 1) != "state" ||
                (string?)doorVariant?["modelId"]?["value"] != "int_door_v3_common03_postmodel")
                throw new InvalidDataException("The side-door actors' native component or saved state changed.");

            var powerBrief = Pair(layer["levelScriptBriefDataDict"], powerScript);
            var questBrief = Pair(storyLayer["levelScriptBriefDataDict"], questScript);
            var power = LoadScript(powerScript);
            var arrival = LoadScript(questScript);
            var powerShape = Only(power["activeShapeList"]);
            var arrivalShape = Only(arrival["activeShapeList"]);
            if ((int?)powerBrief?["levelScriptType"] != 0 || (int?)powerBrief?["maxStage"] != 1 ||
                (ulong?)Only(powerBrief?["interactiveActiveRiskEntityIdList"]) != mushroomId ||
                (int?)questBrief?["levelScriptType"] != 1 || (int?)questBrief?["maxStage"] != 2 ||
                (string?)Pair(powerBrief?["propertyIdToKeyMap"], 4) != powerFlag ||
                !BitProperty(powerBrief?["properties"], powerFlag, 1, 0) ||
                (string?)Pair(powerBrief?["propertyIdToKeyMap"], 5) != "done" ||
                (int?)powerShape?["type"] != 2 || (int?)arrivalShape?["type"] != 2)
                throw new InvalidDataException("The authored Old Dam power and arrival script registrations changed.");

            var powered = TaskCondition(power, "39df1163", "fc9b2bbd", "InteractiveCheckInt");
            var beforeDoor = TaskCondition(arrival, "8272e4dd", "1ec2ad75", "CheckLevelScriptPropertyBool");
            var inside = TaskCondition(arrival, "2924dd56", "cb06c1e0", "TaskReachDestination");
            if ((ulong?)powered?["_entityId"]?["constValue"]?["logicId"] != mushroomId ||
                (ulong?)beforeDoor?["_scriptId"]?["constValue"]?["scriptId"] != powerScript ||
                !Constant(powered, "_key", "state") || !Constant(powered, "_compareValue", 1) || !Constant(powered, "_comparer", 0) ||
                !Constant(beforeDoor, "_key", powerFlag) || !Constant(beforeDoor, "_value", true) || !Constant(beforeDoor, "_comparer", 0) ||
                !Constant(inside, "_areaId", areaId))
                throw new InvalidDataException("The Old Dam powered flag or inside destination changed.");

            var header = Node(power, "headerList", 6, "ScriptEvent_OnCustomEvent");
            var performance = Node(power, "actionList", 7, "SweetPieLevelScriptReqPerform");
            var radio = Node(power, "actionList", 14, "PlayRadio");
            var terminal = Node(power, "actionList", 15, "CallServer");
            var leader = Node(arrival, "headerList", 20, "ScriptEvent_OnLeaderEnterTriggerVolume");
            var localRadio = Node(arrival, "actionList", 21, "PlayRadio");
            var volume = Pair(arrival["triggerVolumes"], 80001);
            var radioShape = Only(volume?["shapeList"]);
            var areas = Data(Path.Combine(jsonDir, "GameplayConfig", "MissionAreaTable.json"));
            var area = areas["m_areas"]?[scene.ToString(System.Globalization.CultureInfo.InvariantCulture)]?[areaId]?["shape"];
            if (!Constant(header, "_eventKey", "#aae0ba72") || (int?)header?["_nextID"] != 7 ||
                (int?)performance?["_nextID"] != 8 || !Constant(radio, "_radioId", "radio_c40m1_5") || (int?)radio?["_nextID"] != 15 ||
                !Constant(terminal, "_eventName", "#86824787") || (bool?)terminal?["_withEventArgs"] != false ||
                (bool?)terminal?["_waitForCallback"] != true || !Constant(leader, "_triggerSlotIdFilter", 80001) ||
                (int?)leader?["_nextID"] != 21 || !Constant(localRadio, "_radioId", "radio_c40m1_6") ||
                (bool?)volume?["waitSrvRes"] != false || (int?)volume?["triggerCountLimit"] != 1 ||
                (int?)radioShape?["shapeType"] != 2 || (int?)area?["type"] != 2)
                throw new InvalidDataException("The Old Dam power performance, arrival volume, or terminal callback changed.");

            return new JObject
            {
                ["questId"] = questId, ["conditionId"] = conditionId, ["traceProperty"] = 2,
                ["mushroomId"] = mushroomId, ["mushroomStateProperty"] = 1, ["mushroomMapKey"] = 557,
                ["doorId"] = doorId, ["doorStateProperty"] = 1,
                ["powerScript"] = powerScript, ["powerFlagProperty"] = 4,
                ["powerCenter"] = Vector(powerShape, "offset"), ["powerRadius"] = (float)powerShape!["radius"]!,
                ["perform"] = "#aae0ba72", ["callback"] = "#86824787",
                ["powerTask"] = "39df1163", ["powerCondition"] = "fc9b2bbd",
                ["questScript"] = questScript,
                ["questCenter"] = Vector(arrivalShape, "offset"), ["questRadius"] = (float)arrivalShape!["radius"]!,
                ["radio"] = new JObject { ["slot"] = 80001, ["center"] = Vector(radioShape, "position"), ["radius"] = (float)radioShape!["radius"]! },
                ["doorTask"] = "8272e4dd", ["doorCondition"] = "1ec2ad75",
                ["insideTask"] = "2924dd56", ["insideCondition"] = "cb06c1e0",
                ["insideCenter"] = Vector(area, "position"), ["insideRadius"] = (float)area!["radius"]!,
            };

            JToken Actor(ulong id, string template)
            {
                var row = (layer["interactives"] as JArray)?.SingleOrDefault(value => (ulong?)value["levelLogicId"] == id);
                var placement = (layer["interactiveLockData"] as JArray)?.SingleOrDefault(value => (ulong?)value["logicIdGlobal"] == id);
                var gate = Only(placement?["locks"]);
                if ((int?)layer["levelIdNum"] != scene || (string?)row?["entityDataIdKey"] != template ||
                    (bool?)row?["isClientOnly"] != false || (ulong?)row?["dependencyGroupId"] != doorId ||
                    (int?)gate?["unlockType"] != 4 || (string?)gate?["questId"] != "c40m1_q#10")
                    throw new InvalidDataException($"Old Dam side-door actor {id} changed its placement or quest lock.");
                return row!;
            }

            JToken Interactive(string name) => Data(Path.Combine(jsonDir, "Interactive", "InteractiveData", $"data_{name}.json"));
            JToken LoadScript(ulong id)
            {
                var script = Data(Path.Combine(jsonDir, "LevelScriptData", levelId, $"{id}.json"));
                if ((ulong?)script["scriptId"] != id || (int?)script["startType"] != 1 || (int?)script["endType"] != 1)
                    throw new InvalidDataException($"Old Dam side-door script {id} changed ownership.");
                return script;
            }

            static JToken? Pair(JToken? rows, ulong key) => (rows as JArray)?.SingleOrDefault(row => (ulong?)row[0] == key)?[1];
            static JToken? Value(JToken? rows, string key, int type)
            {
                var value = (rows as JArray)?.SingleOrDefault(row => (string?)row["key"] == key)?["value"];
                return (int?)value?["type"] == type ? value : null;
            }

            static bool HasComponent(JToken template, string type) =>
                template["componentList"]!.Any(row => (string?)row["$type"] == "Beyond_Gameplay_Core_" + type);
            static bool Constant(JToken? row, string name, object value) =>
                ((int?)row?[name]?["idRef"] is null or -1) && JToken.DeepEquals(row?[name]?["constValue"], JToken.FromObject(value));
            static JToken? Node(JToken script, string list, int id, string type)
            {
                var node = (script["actionMap"]?["dataMap"]?[list] as JArray)?.SingleOrDefault(row => (int?)row["_ID"] == id);
                return (string?)node?["$type"] == "Beyond_Gameplay_Actions_" + type ? node : null;
            }

            static JToken? TaskCondition(JToken script, string taskId, string conditionId, string type)
            {
                var task = (script["taskMap"] as JArray)?.SingleOrDefault(row => (string?)row[0] == taskId);
                var rule = Only(task?[1]?["conditionDict"]);
                var condition = rule?[1]?["condition"];
                return (string?)rule?[0] == conditionId && (bool?)rule?[1]?["isMainObjective"] == true &&
                    (string?)condition?["$type"] == "Beyond_Gameplay_" + type ? condition : null;
            }

            static JArray Vector(JToken? shape, string field) => new(MaymayVector(shape?[field], "Old Dam side-door " + field));
        }
    }
}

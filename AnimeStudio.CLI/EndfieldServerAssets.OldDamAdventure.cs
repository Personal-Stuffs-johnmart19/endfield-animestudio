#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject OldDamAdventure(string jsonDir, string levelId, int scene)
        {
            const string missionId = "c40m2";
            const string questId = "c40m2_q#1";
            const string trace = "c40m2_q#1_trace";
            const string flag = "PieInteractive_1_4";
            const ulong powerScript = 42200020002, questScript = 42200090008;
            const ulong mushroomId = 42200021109, doorId = 42200020007;
            var missionPath = Path.Combine(jsonDir, "MissionRuntimeAsset", missionId);
            var mission = Data(missionPath + ".json");
            var accept = Data(missionPath + "_meta.json")["acceptMode"];
            var quest = Pairs(mission["questDic"], missionPath).Single(row => row.Key == questId).Value;
            var objective = Only(quest["objectiveList"]);
            var rules = objective?["trackingInfoList"] as JArray;
            const string missionError = "The Old Dam Adventure admission or three authored tracking stages changed.";
            if ((string?)mission["missionId"] != missionId || (string?)mission["levelId"] != levelId)
                throw new InvalidDataException(missionError);
            if ((int?)accept?["mode"] != 2 || (string?)mission["mainPathQuests"]?.First != questId)
                throw new InvalidDataException(missionError);
            if (quest["prevQuestIdList"] is not JArray { Count: 0 } || !string.IsNullOrEmpty((string?)quest["rewardId"]) ||
                !MainCondition(objective?["condition"], "8aa6f79f", ServerPlaceholder))
                throw new InvalidDataException(missionError);
            if ((int?)mission["propertyKeyToIdMap"]?[trace] != 5 || !BitProperty(mission["properties"], trace, 3, 0))
                throw new InvalidDataException(missionError);
            if (rules is not { Count: 3 })
                throw new InvalidDataException(missionError);
            if (!rules.Select((rule, index) =>
                    (string?)rule["sceneId"] == levelId && (string?)rule["filterCondition"]?["missionId"] == missionId &&
                    (string?)rule["filterCondition"]?["missionVarName"] == trace && (int?)rule["filterCondition"]?["compareOperator"] == 0 &&
                    (int?)rule["filterCondition"]?["compareTarget"] == index).All(value => value))
                throw new InvalidDataException(missionError);

            var prefix = Path.Combine(jsonDir, "LevelData", levelId, levelId);
            var layer = Data(prefix + "_lv_data_sub_01.json");
            var missionLayer = Data(prefix + "_lv_data_sub_c40m1.json");
            var mushroom = Actor(mushroomId, "int_switch_mushroom");
            Actor(doorId, "int_door_wuling");
            var link = Pair(mushroom["componentProperties"], 215);
            var mapKeys = mushroom["mapIntKeyList"] as JArray;
            const string mushroomError = "The Adventure mushroom no longer powers the same door and map property.";
            if ((ulong?)Only(Value(link, "target_list", 14)?["valueArray"])?["valueBit64"] != doorId ||
                (int?)Only(Value(link, "delay", 5)?["valueArray"])?["valueBit64"] != BitConverter.SingleToInt32Bits(2))
                throw new InvalidDataException(mushroomError);
            if (mapKeys is not { Count: 2 } || (int?)mapKeys[0] != 1 || (int?)mapKeys[1] != 554 ||
                !BitProperty(mushroom["mapProperties"], "state", 3, 0))
                throw new InvalidDataException(mushroomError);

            CheckTemplate("int_switch_mushroom", "SwitchMushroomComponentData", "allMapSaveProperties");
            CheckTemplate("int_door_wuling", "InteractCommonTwoStateComponentData", "saveProperties");
            var powerBrief = Pair(layer["levelScriptBriefDataDict"], powerScript);
            var questBrief = Pair(missionLayer["levelScriptBriefDataDict"], questScript);
            const string ownershipError = "Old Dam Adventure script ownership changed.";
            if ((int?)powerBrief?["levelScriptType"] != 0 || (ulong?)Only(powerBrief?["interactiveActiveRiskEntityIdList"]) != mushroomId)
                throw new InvalidDataException(ownershipError);
            if ((string?)Pair(powerBrief?["propertyIdToKeyMap"], 6) != flag || !BitProperty(powerBrief?["properties"], flag, 1, 0))
                throw new InvalidDataException(ownershipError);
            if ((int?)questBrief?["levelScriptType"] != 1 ||
                questBrief?["refWorldEntityIdList"] is not JArray actorRefs ||
                !actorRefs.Values<ulong>().SequenceEqual(new[] {doorId, mushroomId}))
                throw new InvalidDataException(ownershipError);

            var power = Script(powerScript);
            var opening = Script(questScript);
            var powerArea = Only(power["activeShapeList"]);
            var openingArea = Only(opening["activeShapeList"]);
            var volume = Pair(opening["triggerVolumes"], 80001);
            var triggerArea = Only(volume?["shapeList"]);
            var leader = Node(opening, "headerList", 8, "ScriptEvent_OnLeaderEnterTriggerVolume");
            var split = Node(opening, "actionList", 9, "Split");
            var branch = Node(opening, "actionList", 10, "IfElseAction");
            var doorCheck = Node(opening, "getterList", 24, "InteractiveCheckState");
            var intro = Node(opening, "actionList", 11, "CallServer");
            var radio = Node(opening, "actionList", 13, "PlayRadio");
            var performance = Node(power, "headerList", 5, "ScriptEvent_OnCustomEvent");
            var pie = Node(power, "actionList", 6, "SweetPieLevelScriptReqPerform");
            var complete = Node(power, "actionList", 15, "CallServer");
            var mushroomTask = Condition(power, "03a00a4d", "2b1f45f2", "InteractiveCheckInt");
            var poweredTask = Condition(opening, "c232ab68", "c21931c6", "CheckLevelScriptPropertyBool");
            const string graphError = "The Old Dam Adventure native opening or powered-performance graph changed.";
            if ((int?)powerArea?["type"] != 2 || (int?)openingArea?["type"] != 2 || (int?)triggerArea?["shapeType"] != 1)
                throw new InvalidDataException(graphError);
            if ((bool?)volume?["waitSrvRes"] != false || (int?)volume?["triggerCountLimit"] != 1)
                throw new InvalidDataException(graphError);
            if ((int?)leader?["_triggerSlotIdFilter"]?["constValue"] != 80001 || (int?)leader?["_nextID"] != 9)
                throw new InvalidDataException(graphError);
            if ((int?)Only(split?["_idList"]) != 10 || (int?)branch?["_condition"]?["idRef"] != 24)
                throw new InvalidDataException(graphError);
            if ((int?)branch?["_onTrueID"] != 11 || (int?)branch?["_onFalseID"] != 13)
                throw new InvalidDataException(graphError);
            if ((ulong?)doorCheck?["_target"]?["constValue"]?["logicId"] != doorId || (int?)doorCheck?["_value"]?["constValue"] != 1)
                throw new InvalidDataException(graphError);
            if ((string?)radio?["_radioId"]?["constValue"] != "radio_c40m2_47" || (int?)radio?["_nextID"] != 11)
                throw new InvalidDataException(graphError);
            if (!Waiting(intro, "#c63abd91") || (string?)performance?["_eventKey"]?["constValue"] != "#158a9ccf")
                throw new InvalidDataException(graphError);
            if ((int?)performance?["_nextID"] != 6 || (int?)pie?["_nextID"] != 7 || !Waiting(complete, "#8aa9713c"))
                throw new InvalidDataException(graphError);
            if ((ulong?)mushroomTask?["_entityId"]?["constValue"]?["logicId"] != mushroomId)
                throw new InvalidDataException(graphError);
            if ((string?)mushroomTask?["_key"]?["constValue"] != "state" || (int?)mushroomTask?["_compareValue"]?["constValue"] != 1)
                throw new InvalidDataException(graphError);
            if ((ulong?)poweredTask?["_scriptId"]?["constValue"]?["scriptId"] != powerScript)
                throw new InvalidDataException(graphError);
            if ((string?)poweredTask?["_key"]?["constValue"] != flag || (bool?)poweredTask?["_value"]?["constValue"] != true)
                throw new InvalidDataException(graphError);

            return new JObject
            {
                ["missionId"] = missionId, ["questId"] = questId, ["traceProperty"] = 5,
                ["questScript"] = questScript, ["openingEvent"] = "#c63abd91", ["openingSlot"] = 80001,
                ["openingCenter"] = Vector(triggerArea, "position"), ["openingRotation"] = Vector(triggerArea, "rotation"),
                ["openingHalf"] = new JArray(MaymayVector(triggerArea?["size"], "Old Dam Adventure opening size").Select(value => value * 0.5f)),
                ["questCenter"] = Vector(openingArea, "offset"), ["questRadius"] = (float)openingArea!["radius"]!,
                ["mushroomId"] = mushroomId, ["doorId"] = doorId, ["mushroomStateProperty"] = 1, ["mushroomMapKey"] = 554,
                ["doorStateProperty"] = 1, ["powerFlagProperty"] = 6,
                ["powerScript"] = powerScript, ["powerCenter"] = Vector(powerArea, "offset"), ["powerRadius"] = (float)powerArea!["radius"]!,
                ["perform"] = "#158a9ccf", ["callback"] = "#8aa9713c",
                ["powerTask"] = "03a00a4d", ["powerCondition"] = "2b1f45f2",
                ["questTask"] = "c232ab68", ["questCondition"] = "c21931c6",
            };

            JToken Actor(ulong id, string template)
            {
                var actor = (layer["interactives"] as JArray)?.SingleOrDefault(row => (ulong?)row["levelLogicId"] == id);
                var lockRow = (layer["interactiveLockData"] as JArray)?.SingleOrDefault(row => (ulong?)row["logicIdGlobal"] == id);
                var gate = Only(lockRow?["locks"]);
                if ((int?)layer["levelIdNum"] != scene || (string?)actor?["entityDataIdKey"] != template ||
                    (ulong?)actor?["dependencyGroupId"] != doorId || (bool?)actor?["isClientOnly"] != false ||
                    (int?)gate?["unlockType"] != 4 || (string?)gate?["questId"] != "c40m1_q#9")
                    throw new InvalidDataException($"Old Dam Adventure actor {id} changed its ownership or lock.");
                return actor!;
            }

            void CheckTemplate(string name, string component, string properties)
            {
                var template = Data(Path.Combine(jsonDir, "Interactive", "InteractiveData", $"data_{name}.json"));
                if (!template["componentList"]!.Any(row => (string?)row["$type"] == "Beyond_Gameplay_Core_" + component) ||
                    !BitProperty(template[properties], "state", 3, 0) ||
                    (string?)Pair(template["propertyIdToKeyMap"], 1) != "state")
                    throw new InvalidDataException($"Old Dam Adventure template {name} changed native component or state.");
            }

            JToken Script(ulong id)
            {
                var script = Data(Path.Combine(jsonDir, "LevelScriptData", levelId, $"{id}.json"));
                if ((ulong?)script["scriptId"] != id || (int?)script["startType"] != 1 || (int?)script["endType"] != 1)
                    throw new InvalidDataException($"Old Dam Adventure script {id} changed activation.");
                return script;
            }

            static bool Waiting(JToken? node, string id) =>
                (string?)node?["_eventName"]?["constValue"] == id &&
                (bool?)node?["_waitForCallback"] == true && (bool?)node?["_withEventArgs"] == false;
            static JToken? Pair(JToken? rows, ulong key) =>
                (rows as JArray)?.SingleOrDefault(row => (ulong?)row[0] == key)?[1];
            static JToken? Value(JToken? rows, string key, int type)
            {
                var value = (rows as JArray)?.SingleOrDefault(row => (string?)row["key"] == key)?["value"];
                return (int?)value?["type"] == type ? value : null;
            }
            static JToken? Node(JToken script, string list, int id, string type)
            {
                var data = script["actionMap"]?["dataMap"];
                var node = (data?[list] as JArray)?.SingleOrDefault(row => (int?)row["_ID"] == id);
                return (string?)node?["$type"] == "Beyond_Gameplay_Actions_" + type ? node : null;
            }
            static JToken? Condition(JToken script, string taskId, string id, string type)
            {
                var task = (script["taskMap"] as JArray)?.SingleOrDefault(row => (string?)row[0] == taskId);
                var pair = Only(task?[1]?["conditionDict"]);
                var condition = pair?[1]?["condition"];
                return (string?)pair?[0] == id && (string?)condition?["$type"] == "Beyond_Gameplay_" + type ? condition : null;
            }
            static JArray Vector(JToken? shape, string field) => new(MaymayVector(shape?[field], "Old Dam Adventure " + field));
        }
    }
}

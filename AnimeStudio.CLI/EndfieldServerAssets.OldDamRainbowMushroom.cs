#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject OldDamRainbowMushroom(string jsonDir, string levelId, int scene, JToken quest, JToken nextQuest)
        {
            const ulong actor = 42200021108;
            const ulong scriptId = 42200021005;
            const int stateProperty = 1;
            const int raisedState = 1;
            const string questId = "c40m1_q#13";
            const string conditionId = "0e5148cb";
            const string template = "int_rainbow_mushroom";
            const string perform = "#1ed449a5";
            const string callback = "#8643820e";
            var condition = Only(quest["objectiveList"])?["condition"];
            if ((string?)quest["questId"] != questId || (string?)Only(quest["prevQuestIdList"]) != "c40m1_q#12" ||
                (string?)nextQuest["questId"] != "c40m1_q#10" || (string?)Only(nextQuest["prevQuestIdList"]) != questId ||
                !string.IsNullOrEmpty((string?)quest["rewardId"]) || !MainCondition(condition, conditionId, ServerPlaceholder) ||
                (int?)condition?["_comparer"]?["constValue"] != 0 || (int?)condition?["_progressToCompare"]?["constValue"] != 1)
                throw new InvalidDataException("The authored Rainbow Mushroom objective or dam crossing edge changed.");

            var layer = Data(Path.Combine(jsonDir, "LevelData", levelId, levelId + "_lv_data_sub_01.json"));
            var entity = (layer["interactives"] as JArray)?.SingleOrDefault(row => (ulong?)row["levelLogicId"] == actor);
            var placement = (layer["interactiveLockData"] as JArray)?.SingleOrDefault(row => (ulong?)row["logicIdGlobal"] == actor);
            var gate = Only(placement?["locks"]);
            if ((string?)layer["sceneId"] != levelId || (int?)layer["levelIdNum"] != scene ||
                (string?)entity?["entityDataIdKey"] != template || (bool?)entity?["isClientOnly"] != false ||
                (string?)gate?["questId"] != "c40m1_q#12" || (int?)gate?["unlockType"] != 4)
                throw new InvalidDataException("The authored Rainbow Mushroom placement or q12 lock changed.");
            var attack = (entity?["componentProperties"] as JArray)?.SingleOrDefault(row => (int?)row[0] == 52)?[1] as JArray;
            var attackEvent = attack?.SingleOrDefault(row => (string?)row["key"] == "level_event_id_attack");
            if ((string?)Only(attackEvent?["value"]?["valueArray"])?["valueString"] != "Rainbow_1")
                throw new InvalidDataException("The placed Rainbow Mushroom no longer publishes its authored strike event.");

            var data = Data(Path.Combine(jsonDir, "Interactive", "InteractiveData", "data_int_rainbow_mushroom.json"));
            var property = Only(data["saveProperties"]);
            var propertyId = Only(data["propertyIdToKeyMap"]);
            var components = data["componentList"] as JArray;
            if ((string?)data["id"] != template || (string?)property?["key"] != "state" ||
                (int?)property?["value"]?["type"] != 3 || (int?)Only(property?["value"]?["valueArray"])?["valueBit64"] != 0 ||
                (int?)propertyId?[0] != stateProperty || (string?)propertyId?[1] != "state" ||
                components == null || !components.Any(row => (string?)row["$type"] == "Beyond_Gameplay_Core_HittableBySweetPieComponentData") ||
                !components.Any(row => (string?)row["$type"] == "Beyond_Gameplay_Core_RainbowMushroomComponentData"))
                throw new InvalidDataException("The Rainbow Mushroom no longer has its authored persisted Waffle-interactive state.");

            var brief = (layer["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(row => (ulong?)row[0] == scriptId)?[1];
            var script = Data(Path.Combine(jsonDir, "LevelScriptData", levelId, $"{scriptId}.json"));
            var activation = Only(script["activeShapeList"]);
            if ((int?)brief?["levelScriptType"] != 0 || (int?)brief?["maxStage"] != 1 ||
                (ulong?)Only(brief?["interactiveActiveRiskEntityIdList"]) != actor ||
                (ulong?)script["scriptId"] != scriptId || (int?)script["startType"] != 1 || (int?)script["endType"] != 1 ||
                (int?)activation?["type"] != 2 || (float?)activation?["radius"] is not (> 0))
                throw new InvalidDataException("The authored Rainbow Mushroom level script changed its sole actor or activation sphere.");

            var task = Only(script["taskMap"]);
            var rule = Only(task?[1]?["conditionDict"]);
            var check = rule?[1]?["condition"];
            if ((string?)task?[0] != "15ad52c6" || (string?)rule?[0] != "d73a12d5" || (bool?)rule?[1]?["isMainObjective"] != true ||
                (string?)check?["$type"] != "Beyond_Gameplay_InteractiveCheckInt" || (int?)check?["_comparer"]?["constValue"] != 0 ||
                (ulong?)check?["_entityId"]?["constValue"]?["logicId"] != actor || (string?)check?["_key"]?["constValue"] != "state" ||
                (int?)check?["_compareValue"]?["constValue"] != raisedState)
                throw new InvalidDataException("The authored Rainbow Mushroom script no longer checks this actor's raised state.");

            var graph = script["actionMap"]?["dataMap"];
            var header = Only(graph?["headerList"]);
            var actions = graph?["actionList"] as JArray;
            var start = actions?.SingleOrDefault(row => (int?)row["_ID"] == 8);
            var radio = actions?.SingleOrDefault(row => (int?)row["_ID"] == 15);
            var call = actions?.SingleOrDefault(row => (int?)row["_ID"] == 16);
            if ((string?)header?["$type"] != "Beyond_Gameplay_Actions_ScriptEvent_OnCustomEvent" || (int?)header?["_nextID"] != 8 ||
                (string?)header?["_eventKey"]?["constValue"] != perform ||
                (string?)start?["$type"] != "Beyond_Gameplay_Actions_SweetPieLevelScriptReqPerform" ||
                (string?)radio?["$type"] != "Beyond_Gameplay_Actions_PlayRadio" || (int?)radio?["_nextID"] != 16 ||
                (string?)radio?["_radioId"]?["constValue"] != "radio_c40m1_33" ||
                (string?)call?["$type"] != "Beyond_Gameplay_Actions_CallServer" ||
                (string?)call?["_eventName"]?["constValue"] != callback || (int?)call?["_nextID"] != -1 ||
                (bool?)call?["_waitForCallback"] != true || (bool?)call?["_withEventArgs"] != false)
                throw new InvalidDataException("The authored Rainbow Mushroom performance or terminal callback changed.");

            return new JObject
            {
                ["scriptId"] = scriptId,
                ["questId"] = questId,
                ["conditionId"] = conditionId,
                ["actorId"] = actor,
                ["stateProperty"] = stateProperty,
                ["raisedState"] = raisedState,
                ["activationCenter"] = new JArray(MaymayVector(activation?["offset"], "Rainbow Mushroom script activation")),
                ["activationRadius"] = (float)activation!["radius"]!,
                ["perform"] = perform,
                ["callback"] = callback,
            };
        }
    }
}

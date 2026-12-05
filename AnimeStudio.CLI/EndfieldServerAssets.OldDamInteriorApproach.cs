#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject OldDamInteriorApproach(string jsonDir, string storyDir, string levelId, int scene, JToken quest, JToken nextQuest)
        {
            const ulong scriptId = 42200090025;
            const ulong liftId = 42200021097;
            const ulong doorId = 42200021053;
            const ulong powerMushroomId = 42200021101;
            const string questId = "c40m1_q#10";
            const string nextQuestId = "c40m1_q#9";
            const string conditionId = "09025915";
            const string areaId = "c40m1_005";
            const string dialogue = "dlg_c40m1_14";
            const int dialogId = 4271;

            var objective = Only(quest["objectiveList"]);
            var condition = objective?["condition"];
            var tracking = Only(objective?["trackingInfoList"]);
            var areas = Data(Path.Combine(jsonDir, "GameplayConfig", "MissionAreaTable.json"));
            var area = areas["m_areas"]?[scene.ToString(System.Globalization.CultureInfo.InvariantCulture)]?[areaId];
            if ((string?)quest["questId"] != questId || (string?)Only(quest["prevQuestIdList"]) != "c40m1_q#13" ||
                (string?)nextQuest["questId"] != nextQuestId || (string?)Only(nextQuest["prevQuestIdList"]) != questId ||
                !MainCondition(condition, conditionId, ServerPlaceholder) || (int?)condition?["_comparer"]?["constValue"] != 0 ||
                (int?)condition?["_progressToCompare"]?["constValue"] != 1 || !string.IsNullOrEmpty((string?)quest["rewardId"]) ||
                (string?)tracking?["missionAreaId"] != areaId || (string?)tracking?["sceneId"] != levelId ||
                (ulong?)area?["subDataParentId"] != 42200090000 || (int?)area?["shape"]?["type"] != 2)
                throw new InvalidDataException("The authored Old Dam entry objective or waypoint changed.");

            var suffix = Path.Combine(jsonDir, "LevelData", levelId, levelId);
            var storyLayer = Data(suffix + "_lv_data_sub_c40m1.json");
            var brief = (storyLayer["levelScriptBriefDataDict"] as JArray)?.SingleOrDefault(row => (ulong?)row[0] == scriptId)?[1];
            var script = Data(Path.Combine(jsonDir, "LevelScriptData", levelId, $"{scriptId}.json"));
            var activation = Only(script["activeShapeList"]);
            if ((int?)storyLayer["levelIdNum"] != scene || (int?)brief?["levelScriptType"] != 1 || (int?)brief?["maxStage"] != 3 ||
                (ulong?)script["scriptId"] != scriptId || (int?)script["startType"] != 1 || (int?)script["endType"] != 1 ||
                (int?)activation?["type"] != 2 || (float?)activation?["radius"] is not (> 0))
                throw new InvalidDataException("The authored Old Dam entry level script registration changed.");

            var graph = script["actionMap"]?["dataMap"];
            if (!Leader(6, 80001, 7) || !Radio(7, "radio_c40m1_23") ||
                !Leader(8, 80002, 9) || !Radio(9, "radio_c40m1_24") ||
                !Leader(10, 80003, 11) || !Action(11, "StartDialogAction") ||
                (string?)Node("actionList", 11)?["_dialogId"]?["constValue"] != dialogue ||
                (bool?)Node("actionList", 11)?["_shouldWaitForFinish"]?["constValue"] != false)
                throw new InvalidDataException("The authored Old Dam entry trigger and independent route radios changed.");

            JObject? source = null;
            foreach (var line in File.ReadLines(Path.Combine(storyDir, EndfieldStoryGraphs.IndexFile)))
            {
                if (!line.Contains(dialogue, StringComparison.Ordinal)) continue;
                var row = JObject.Parse(line);
                if ((string?)row["asset_name"] == dialogue) source = row;
            }
            if (source == null) throw new InvalidDataException("The dam entrance dialogue is missing from the AnimeStudio story index.");
            var tree = ReadDialogueGraph(storyDir, source);
            var ids = DialogIds(Path.Combine(jsonDir, "GameplayConfig", "DialogIdTable.json"));
            if ((int?)ids["dialogs"]?[dialogue] != dialogId || (int?)tree["derivedData"]?["_dialogType"] != 2 ||
                tree["nodes"] is not JArray { Count: 2 } nodes ||
                (string?)nodes[0]["_actionData"]?["name"] != "dlgtl_c40m1_14_sub_1" ||
                (string?)nodes[1]["$type"] != "Beyond.Gameplay.DialogTreeFinishNode" ||
                ((int?)nodes[1]["finishId"] ?? 0) != 0 || ((int?)nodes[1]["dialogFinishType"] ?? 0) != 0)
                throw new InvalidDataException("The authored dam entrance dialogue terminal changed.");

            var sceneLayer = Data(suffix + "_lv_data_sub_01.json");
            var lift = Entity(liftId);
            var door = Entity(doorId);
            var mushroom = Entity(powerMushroomId);
            if ((string?)sceneLayer["sceneId"] != levelId || (int?)sceneLayer["levelIdNum"] != scene ||
                (string?)lift?["entityDataIdKey"] != "int_lifter_map02_wulingtech_02" ||
                (string?)door?["entityDataIdKey"] != "int_door_common03" ||
                (string?)mushroom?["entityDataIdKey"] != "int_switch_mushroom" ||
                !LockedUntil(liftId, "c40m1_q#12") || !LockedUntil(doorId, questId) || !LockedUntil(powerMushroomId, questId))
                throw new InvalidDataException("The Old Dam lift, entrance door or power mushroom changed its quest lock.");

            var targets = (mushroom?["componentProperties"] as JArray)?.SingleOrDefault(row => (int?)row[0] == 215)?[1] as JArray;
            var link = targets?.SingleOrDefault(row => (string?)row["key"] == "target_list");
            if ((ulong?)Only(link?["value"]?["valueArray"])?["valueBit64"] != doorId)
                throw new InvalidDataException("The Old Dam power mushroom no longer targets the door beyond the entry dialogue.");

            var placed = lift?["properties"] as JArray;
            var state = placed?.SingleOrDefault(row => (string?)row["key"] == "state");
            var available = placed?.SingleOrDefault(row => (string?)row["key"] == "available_list");
            var floorPos = placed?.SingleOrDefault(row => (string?)row["key"] == "position_list");
            var floorValues = floorPos?["value"]?["valueArray"] as JArray;
            var template = Data(Path.Combine(jsonDir, "Interactive", "InteractiveData", "data_int_lifter_v2.json"));
            var key = (template["propertyIdToKeyMap"] as JArray)?.SingleOrDefault(row => (string?)row[1] == "state");
            if ((int?)key?[0] != 4 || (int?)state?["value"]?["type"] != 3 ||
                (int?)Only(state?["value"]?["valueArray"])?["valueBit64"] != 1 ||
                available?["value"]?["valueArray"] is not JArray { Count: 2 } floors ||
                floors.Any(row => (int?)row["valueBit64"] != 1) || floorValues is not { Count: 6 })
                throw new InvalidDataException("The Old Dam lift no longer starts at the upper one of two selectable floors.");
            var coordinates = floorValues.Select(row => BitConverter.Int32BitsToSingle((int)row["valueBit64"]!)).ToArray();
            if (coordinates.Any(value => !float.IsFinite(value)) || coordinates[1] >= coordinates[4])
                throw new InvalidDataException("The Old Dam lift no longer descends to its authored lower endpoint.");

            return new JObject
            {
                ["scriptId"] = scriptId, ["questId"] = questId, ["conditionId"] = conditionId,
                ["activationCenter"] = new JArray(MaymayVector(activation?["offset"], "Old Dam entry script activation")),
                ["activationRadius"] = (float)activation!["radius"]!,
                ["bridgeRadio"] = OldDamEncounterSphere(OldDamLeaderShape(script, 80001, 1, 2), 80001),
                ["interiorRadio"] = Box(80002), ["doorDialogue"] = Box(80003),
                ["dialogId"] = dialogId, ["finishId"] = 0,
                ["liftActor"] = liftId, ["liftStateProperty"] = 4, ["liftInitialFloor"] = 1,
                ["liftFloors"] = new JArray(new JArray(coordinates.Take(3)), new JArray(coordinates.Skip(3))),
                ["doorActor"] = doorId, ["powerMushroomActor"] = powerMushroomId,
            };

            JToken? Node(string list, int id) => (graph?[list] as JArray)?.SingleOrDefault(row => (int?)row["_ID"] == id);
            bool Action(int id, string name) => (string?)Node("actionList", id)?["$type"] == "Beyond_Gameplay_Actions_" + name &&
                (int?)Node("actionList", id)?["_nextID"] == -1;
            bool Radio(int id, string name) => Action(id, "PlayRadio") && (string?)Node("actionList", id)?["_radioId"]?["constValue"] == name;
            bool Leader(int id, uint slot, int next)
            {
                var node = Node("headerList", id);
                return (string?)node?["$type"] == "Beyond_Gameplay_Actions_ScriptEvent_OnLeaderEnterTriggerVolume" &&
                    (uint?)node?["_triggerSlotIdFilter"]?["constValue"] == slot && (int?)node?["_nextID"] == next &&
                    (int?)node?["_validate"]?["idRef"] == -1 && (bool?)node?["_validate"]?["constValue"] == true;
            }
            JToken? Entity(ulong id) => (sceneLayer["interactives"] as JArray)?.SingleOrDefault(row => (ulong?)row["levelLogicId"] == id);
            bool LockedUntil(ulong id, string questKey)
            {
                var locks = (sceneLayer["interactiveLockData"] as JArray)?.SingleOrDefault(row => (ulong?)row["logicIdGlobal"] == id);
                var gate = Only(locks?["locks"]);
                return (int?)gate?["unlockType"] == 4 && (string?)gate?["questId"] == questKey;
            }
            JObject Box(uint slot)
            {
                var shape = OldDamLeaderShape(script, slot, 1, 1);
                if (MaymayVector(shape["rotation"], "Old Dam entry box rotation").Any(value => value != 0))
                    throw new InvalidDataException("The Old Dam entry leader box is no longer axis-aligned.");
                return new JObject
                {
                    ["slot"] = slot, ["center"] = new JArray(MaymayVector(shape["position"], "Old Dam entry box")),
                    ["half"] = new JArray(MaymayVector(shape["size"], "Old Dam entry box size").Select(value => value * 0.5f)),
                };
            }
        }
    }
}

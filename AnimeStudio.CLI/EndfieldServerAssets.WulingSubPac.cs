#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject WulingSubPacPlacement(string tables, string json)
        {
            const string levelId = "map02_lv001";
            const string chapterId = "domain_2";
            const string missionId = "e6m5";
            const string questId = "e6m5_q#4";
            const string predecessor = "e6m5_q#6";
            const string instance = "map02_lv001_sp_sub_hub_1_1";
            const string buildingId = "sp_sub_hub_1";
            const string actorTemplate = "int_mission_beacon_high";
            const string eventName = "INTERACT_EVENT";
            const string interactText = "lang_int_factory_hub_activate_option";
            const string callback = "#3e81b790";
            const ulong scriptId = 10100100002;
            const uint slot = 40004;
            var levelPath = Path.Combine(json, "LevelData", levelId);
            var missionPath = Path.Combine(json, "MissionRuntimeAsset", missionId + ".json");
            var scriptPath = Path.Combine(json, "LevelScriptData", levelId, scriptId + ".json");
            var factoryPath = Path.Combine(levelPath, levelId + "_lv_data_sub_factory.json");
            var questLayerPath = Path.Combine(levelPath, levelId + "_lv_data_sub_" + missionId + ".json");
            if (!File.Exists(missionPath) || !File.Exists(scriptPath) || !File.Exists(factoryPath) || !File.Exists(questLayerPath))
                return new JObject { ["placement"] = null };

            var quest = Data(missionPath)["questDic"]?[questId];
            var objective = Only(quest?["objectiveList"]);
            var tracker = Only(objective?["trackingInfoList"]);
            Need((string?)quest?["questId"] == questId && (string?)Only(quest?["prevQuestIdList"]) == predecessor &&
                (string?)objective?["condition"]?["uniqueId"] == "0abd2240" &&
                (string?)tracker?["sceneId"] == levelId && (bool?)tracker?["trackScriptEntity"] == true &&
                (ulong?)tracker?["scriptId"] == scriptId % 100_000_000 && (uint?)tracker?["entitySlotId"] == slot,
                "the place Sub-PAC objective and beacon tracker");
            var layer = Data(questLayerPath);
            Need((string?)layer["sceneId"] == levelId && layer["levelScriptBriefDataDict"] is JArray briefs &&
                briefs.Any(entry => entry is JArray { Count: 2 } && (ulong?)entry[0] == scriptId &&
                    (ulong?)entry[1]?["scriptId"] == scriptId && (int?)entry[1]?["maxStage"] == 3), "the activation script's level layer");

            var script = Data(scriptPath);
            var actor = ((JArray)script["interactives"]!).Single(entry => (uint?)entry[0] == slot)[1]!;
            var actions = script["actionMap"]!["dataMap"]!;
            var handler = ((JArray)actions["headerList"]!).Single(node =>
                (string?)node["$type"] == "Beyond_Gameplay_Actions_LevelEvent_OnCustomEvent" &&
                (string?)BppcScriptConstant(node, "_eventKey") == eventName);
            var terminal = ((JArray)actions["actionList"]!).Single(node => (int?)node["_ID"] == (int?)handler["_nextID"]);
            var getters = (JArray)actions["getterList"]!;
            var gate = getters.Single(node => (int?)node["_ID"] == (int?)handler["_validate"]?["idRef"]);
            var stage = getters.Single(node => (int?)node["_ID"] == (int?)gate["_valueA"]?["idRef"]);
            var position = CommVector(actor["position"]);
            var rotation = CommVector(actor["rotation"]);
            Need((ulong?)script["scriptId"] == scriptId && (ulong?)actor["belongLevelScriptId"] == scriptId &&
                (string?)actor["entityDataIdKey"] == actorTemplate && (int?)actor["entityType"] == 32 &&
                (bool?)actor["isClientOnly"] == false && rotation.All(axis => axis == 0) &&
                BitProperty(actor["properties"], "state", 3, 0) &&
                SubPacTextProperty(actor["properties"], "eventName", 7, eventName) &&
                SubPacTextProperty(actor["properties"], "InteractText", 28, interactText) &&
                (int?)handler["_validate"]?["paramSource"] == -1 && (string?)gate["$type"] == "Beyond_Gameplay_Actions_IntEqual" &&
                (int?)gate["_valueA"]?["paramSource"] == -1 && (int?)BppcScriptConstant(gate, "_valueB") == 0 &&
                (string?)stage["$type"] == "Beyond_Gameplay_Actions_GetLevelScriptStage" && (int?)stage["_scriptPtr"]?["paramSource"] == 1002 &&
                (string?)terminal["$type"] == "Beyond_Gameplay_Actions_CallServer" &&
                (string?)BppcScriptConstant(terminal, "_eventName") == callback && (int?)terminal["_nextID"] == -1,
                "the registered native interaction and its terminal callback");
            ValidateSubPacTemplate(json);
            var variant = Data(Path.Combine(json, "Interactive", "InteractiveData", "data_int_mission_beacon.json"));
            var observer = ((JArray)variant["componentList"]!).Single(node =>
                (string?)node["$type"] == "Beyond_Gameplay_Core_TriggerObserverComponentData")["propertyList"];
            var boxCenter = VectorProperty(observer, "center");
            var boxSize = VectorProperty(observer, "size");
            Need(BitProperty(observer, "shape", 3, 1) && boxSize.All(axis => axis > 0) &&
                !((JArray)actor["componentProperties"]!).Where(entry => (int?)entry[0] == 0)
                    .SelectMany(entry => entry[1]!).Any(prop => (string?)prop["key"] is "shape" or "size" or "center"),
                "the inherited beacon collision box");
            var registry = Data(Path.Combine(json, "GameplayConfig", "WorldEntityRegistry.json"));
            var identities = (JArray)registry["m_scriptEntityIdList"]!;
            var index = Enumerable.Range(0, identities.Count).Single(i =>
                (ulong?)identities[i]["scriptIdGlobal"] == scriptId && (uint?)identities[i]["slotId"] == slot);
            var entry = registry["m_scriptEntityBriefInfo"]![index]!;
            Need((int?)entry["entityType"] == 32 && (string?)entry["detailId"] == actorTemplate &&
                CommVectorMatches(position, CommVector(entry["position"])) &&
                CommVectorMatches(rotation, CommVector(entry["rotation"])), "the world entity registry");

            var plot = ((JArray)FactoryPlots(tables, json)["plots"]!).Single(row =>
                (string?)row["levelId"] == levelId && (string?)row["kind"] == "sub" &&
                (string?)row["chapterId"] == chapterId && (string?)row["requiredHub"] == buildingId);
            var factory = Data(factoryPath);
            var pre = ((JArray)factory["predefinedParams"]!).Single(row => (string?)row["instKey"] == instance)["param"]?["common"];
            Need((int?)factory["levelIdNum"] == (int?)plot["sceneId"] && (bool?)pre?["initialDoNotPlace"] == true &&
                (bool?)pre?["initialHide"] == true && (bool?)pre?["disable"] == false, "the unplaced authored hub");
            var building = Read(Path.Combine(tables, "FactoryBuildingTable.json"))[buildingId]!;
            var hub = Read(Path.Combine(tables, "FactoryHubTable.json"))[buildingId]!;
            var footprint = new[] { (int)building["range"]!["width"]!, (int)building["range"]!["height"]!, (int)building["range"]!["depth"]! };
            Need((int?)building["type"] == 22 && (bool?)building["canDelete"] == false && (long?)building["powerConsume"] == 0 &&
                (string?)hub["buildingId"] == buildingId && (long?)hub["powerGenerate"] == 0 && (long?)hub["powerStorageCapacity"] > 0 &&
                footprint.All(axis => axis > 0), "the zero-generation Sub-PAC template");
            var clear = Only(((JArray)factory["dynamicOccludeAreas"]!).Single(area =>
                (string?)area["condition"]?["questId"] == questId &&
                (string?)area["condition"]?["$type"] == "Beyond_Gameplay_SimpleConditionCheckQuestState" &&
                (int?)area["condition"]?["compareOperator"] == 0 && (int?)area["condition"]?["compareTarget"] == 3)["gridData"])!;
            var stripes = ((JArray)clear["lineList"]!).OrderBy(row => (int)row["startPos"]!["y"]!).ToArray();
            var left = (int)stripes.First()["startPos"]!["x"]!;
            var front = (int)stripes.First()["startPos"]!["y"]!;
            var width = (int)stripes.First()["length"]!;
            Need(width >= footprint[0] && stripes.Length >= footprint[2] &&
                stripes.Select((row, z) => (int?)row["startPos"]?["x"] == left &&
                    (int?)row["startPos"]?["y"] == front + z && (int?)row["length"] == width).All(ok => ok),
                "the rectangular terrain clearance");
            // The client exports the cleared space and plot height but leaves the hub unplaced.
            var grid = new[] { left + (width - footprint[0]) / 2,
                checked((int)MathF.Round((float)plot["height"]!)), front + (stripes.Length - footprint[2]) / 2 };
            Need(plot["tiers"]![0]!.Any(box => grid.Select((n, axis) => n >= (int)box["start"]![axis]! &&
                (long)n + footprint[axis] <= (long)(int)box["start"]![axis]! + (int)box["size"]![axis]!).All(valid => valid)),
                "the restored hub fits the first tier");
            return new JObject { ["placement"] = new JObject
            {
                ["levelId"] = levelId,
                ["sceneId"] = plot["sceneId"],
                ["mapId"] = plot["mapId"],
                ["chapterId"] = chapterId,
                ["panelIndex"] = plot["index"],
                ["missionId"] = missionId,
                ["questId"] = questId,
                ["predecessor"] = predecessor,
                ["conditionId"] = (string)objective!["condition"]!["uniqueId"]!,
                ["scriptId"] = scriptId,
                ["slot"] = slot,
                ["actorTemplate"] = actorTemplate,
                ["actorPosition"] = new JArray(position),
                ["boxCenter"] = new JArray(boxCenter),
                ["boxSize"] = new JArray(boxSize),
                ["eventName"] = eventName,
                ["interactText"] = interactText,
                ["callbackEvent"] = callback,
                ["templateId"] = buildingId,
                ["instKey"] = instance,
                ["position"] = new JArray(grid),
                ["size"] = new JArray(footprint),
                ["needPower"] = (bool)building["needPower"]!,
                ["powerCost"] = 0,
                ["powerGenerate"] = 0,
                ["powerStorageCapacity"] = (long)hub["powerStorageCapacity"]!,
                ["inputPorts"] = Indices(building, "inputPorts"),
                ["outputPorts"] = Indices(building, "outputPorts"),
            } };

            static JArray Indices(JToken row, string key) => new JArray(row[key]!.Select(port => (int)port["index"]!));
            static void Need(bool condition, string what)
            {
                if (!condition)
                    throw new InvalidDataException("The Wuling Sub-PAC export could not verify " + what + ".");
            }
            static float[] VectorProperty(JToken? properties, string key)
            {
                var property = SubPacProperty(properties, key);
                Need((int?)property?["type"] == 11 && property?["valueArray"] is JArray { Count: 3 }, key);
                var vector = property!["valueArray"]!.Select(value => BitConverter.Int32BitsToSingle((int)value["valueBit64"]!)).ToArray();
                Need(vector.All(float.IsFinite), key);
                return vector;
            }
        }
    }
}

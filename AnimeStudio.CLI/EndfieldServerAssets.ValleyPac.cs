#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject ValleyPacPlacement(string tables, string json)
        {
            const string missionId = "e1m2";
            const string questId = "e1m2_q#6";
            const string predecessor = "e1m2_q#9";
            const string levelId = "map01_lv001";
            const string chapterId = "domain_1";
            const string instanceKey = "map01_lv001_sp_hub_1";
            const string buildingId = "sp_hub_1";
            const string template = "int_event_trigger";
            const ulong scriptId = 2100060003;
            const uint slot = 40003;
            var missionFile = Path.Combine(json, "MissionRuntimeAsset", missionId + ".json");
            if (!File.Exists(missionFile))
                return new JObject { ["placement"] = JValue.CreateNull() };

            var mission = Object(Data(missionFile), "mission");
            Require((string?)mission["missionId"] == missionId && (string?)mission["levelId"] == levelId, "mission identity");
            var quests = Pairs(mission["questDic"], missionFile).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            var quest = Object(quests[questId], "quest");
            var followUp = Object(quests["e1m2_q#7"], "commissioning quest");
            var condition = SinglePlaceholder(quest, predecessor);
            var followUpCondition = SinglePlaceholder(followUp, questId);

            var layers = Path.Combine(json, "LevelData", levelId);
            var storyLayer = Data(Path.Combine(layers, levelId + "_lv_data_sub_" + missionId + ".json"));
            var script = Pair(storyLayer["levelScriptBriefDataDict"], scriptId);
            Require((ulong?)script["scriptId"] == scriptId, "level script identity");
            var level = Data(Path.Combine(json, "LevelConfig", levelId + ".json"));
            var scene = (int)level["m_idNum"]!;
            Require(scene > 0 && (ulong)scene == scriptId / 100_000_000 &&
                (int?)storyLayer["levelIdNum"] == scene && (string?)level["m_id"] == levelId &&
                (int?)level["m_scope"] == 1 && (bool?)level["m_isDimensionLevel"] == false, "scene identity");
            var mapName = (string?)level["m_mapIdStr"];
            Require(mapName == "map01", "Valley map");
            var map = Data(Path.Combine(json, "MapConfig", mapName + ".json"));
            Require((string?)map["mapIdStr"] == mapName &&
                ((JArray)map["levelIds"]!).Values<int>().Contains(scene), "map scene membership");

            var graph = Data(Path.Combine(json, "LevelScriptData", levelId, scriptId + ".json"));
            var actor = Pair(graph["interactives"], slot);
            Require((ulong?)graph["scriptId"] == scriptId && (ulong?)actor["belongLevelScriptId"] == scriptId &&
                (string?)actor["entityDataIdKey"] == template && (int?)actor["entityType"] == 32 &&
                (int?)actor["createState"] == 1 && (bool?)actor["isClientOnly"] == false, "server-owned prompt");
            var marker = Property(script["properties"], "HubMarker");
            Require((int?)marker["type"] == 11 && marker["valueArray"] is JArray { Count: 3 }, "HubMarker vector");
            var center = ((JArray)marker["valueArray"]!).Select(FloatingBits).ToArray();
            var actorPosition = Vector(actor["position"], "prompt position");
            Require(center.All(float.IsFinite) && center.SequenceEqual(actorPosition) &&
                Vector(actor["rotation"], "prompt rotation").All(v => v == 0), "prompt at HubMarker");
            var registry = Data(Path.Combine(json, "GameplayConfig", "WorldEntityRegistry.json"));
            var identities = (JArray)registry["m_scriptEntityIdList"]!;
            var entries = (JArray)registry["m_scriptEntityBriefInfo"]!;
            Require(identities.Count == entries.Count, "script entity registry");
            var actorIndex = Enumerable.Range(0, identities.Count).Single(i =>
                (ulong?)identities[i]["scriptIdGlobal"] == scriptId && (uint?)identities[i]["slotId"] == slot);
            var registered = entries[actorIndex];
            Require((int?)registered["entityType"] == 32 && (string?)registered["detailId"] == template &&
                Vector(registered["position"], "registry prompt position").Zip(actorPosition, (a, b) => Math.Abs(a - b) < 0.001f).All(v => v),
                "registered script prompt");
            var click = Property(Pair(actor["componentProperties"], 50), "click_option_name_list");
            var observer = Pair(actor["componentProperties"], 0);
            var radius = FloatingBits(Property(observer, "radius")["valueArray"]!.Single());
            Require((string?)click["valueArray"]!.Single()["valueString"] == "lang_int_factory_mainhub_activate_option" &&
                (int?)Property(observer, "shape")["valueArray"]!.Single()["valueBit64"] == 2 &&
                float.IsFinite(radius) && radius > 0, "Place PAC click prompt and sphere");
            var actions = graph["actionMap"]?["dataMap"];
            var trigger = ((JArray)actions!["headerList"]!).Single(h =>
                (string?)h["$type"] == "Beyond_Gameplay_Actions_EntityEvent_OnInteractiveStateChanged" &&
                (uint?)h["_targetEntity"]?["constValue"]?["slotId"] == slot &&
                (bool?)h["_targetEntity"]?["constValue"]?["useSlotId"] == true);
            Require((int?)trigger["_nextID"] >= 0, "native interaction state-change hook");

            var factory = Data(Path.Combine(layers, levelId + "_lv_data_sub_factory.json"));
            var predefined = ((JArray)factory["predefinedParams"]!).Single(p => (string?)p["instKey"] == instanceKey);
            var common = predefined["param"]?["common"];
            Require((int?)factory["levelIdNum"] == scene && predefined["param"]?["hub"] is JObject &&
                (bool?)common?["initialDoNotPlace"] == true && (bool?)common?["disable"] == false &&
                (bool?)common?["initialHide"] == false, "initially unplaced PAC");
            var panel = ((JArray)factory["factoryRegions"]!).SelectMany(region => (JArray)region["areas"]!)
                .Single(area => (bool?)area["isMain"] == true);
            var firstTier = ((JArray)panel["levelData"]!).Single(p => (int?)p["level"] == 1);
            var bounds = Object(((JArray)firstTier["levelBounds"]!).Single(), "first-tier bounds");
            var building = Pairs(Read(Path.Combine(tables, "FactoryBuildingTable.json")), "FactoryBuildingTable")
                .Single(p => p.Key == buildingId).Value;
            var hub = Pairs(Read(Path.Combine(tables, "FactoryHubTable.json")), "FactoryHubTable")
                .Single(p => p.Key == buildingId).Value;
            var footprint = building["range"]!;
            var size = new[] { (int)footprint["width"]!, (int)footprint["height"]!, (int)footprint["depth"]! };
            Require((string?)building["id"] == buildingId && (string?)hub["buildingId"] == buildingId &&
                (int?)building["type"] == 1 && (bool?)building["canDelete"] == false &&
                new[] { "x", "y", "z" }.All(key => (int?)footprint[key] == 0) && size.All(n => n > 0), "main hub footprint");
            var min = Vector(bounds["start"], "panel minimum");
            var extent = Vector(bounds["size"], "panel size");
            // The retail server's transform is unavailable. Center the integer footprint on the authored marker.
            var position = center.Select((value, axis) => checked((int)MathF.Round(
                value - (axis == 1 ? 0 : size[axis] * 0.5f), MidpointRounding.AwayFromZero))).ToArray();
            Require(position.Select((value, axis) => value >= min[axis] && (long)value + size[axis] <= min[axis] + extent[axis])
                .All(inside => inside), "PAC inside first-tier bounds");

            return new JObject { ["placement"] = new JObject
            {
                ["missionId"] = missionId, ["questId"] = questId, ["predecessor"] = predecessor,
                ["conditionId"] = condition, ["followUpQuestId"] = "e1m2_q#7", ["followUpConditionId"] = followUpCondition,
                ["sceneId"] = scene, ["scriptId"] = scriptId, ["slot"] = slot,
                ["actorTemplate"] = template, ["actorPosition"] = new JArray(actorPosition), ["radius"] = radius,
                ["chapterId"] = chapterId, ["mapId"] = (int)map["mapId"]!,
                ["templateId"] = buildingId, ["instKey"] = instanceKey, ["position"] = new JArray(position),
                ["needPower"] = (bool)building["needPower"]!, ["powerCost"] = (long)building["powerConsume"]!,
                ["powerGenerate"] = (long)hub["powerGenerate"]!, ["powerStorageCapacity"] = (long)hub["powerStorageCapacity"]!,
                ["inputPorts"] = PortIndices(building["inputPorts"]), ["outputPorts"] = PortIndices(building["outputPorts"]),
            } };

            static void Require(bool valid, string source)
            {
                if (!valid)
                    throw new InvalidDataException($"Valley PAC export has a changed {source}.");
            }
            static JObject Object(JToken? item, string source) => item as JObject
                ?? throw new InvalidDataException($"Valley PAC export is missing {source}.");
            static JToken Pair(JToken? entries, ulong key) => ((JArray)entries!).Cast<JArray>().Single(e => (ulong)e[0] == key)[1];
            static JToken Property(JToken? entries, string key) => ((JArray)entries!).Single(e => (string?)e["key"] == key)["value"]!;
            static float[] Vector(JToken? item, string source)
            {
                var value = Object(item, source);
                return new[] { "x", "y", "z" }.Select(key => (float)value[key]!).ToArray();
            }
            static float FloatingBits(JToken value) => BitConverter.Int32BitsToSingle(checked((int)(long)value["valueBit64"]!));
            static JArray PortIndices(JToken? list)
            {
                var indices = ((JArray)list!).Select(p => (int)p["index"]!).ToArray();
                Require(indices.SequenceEqual(Enumerable.Range(0, indices.Length)), "factory port indices");
                return new JArray(indices);
            }
            static string SinglePlaceholder(JObject quest, string prev)
            {
                var condition = ((JArray)quest["objectiveList"]!).Single()["condition"];
                Require((int?)quest["objectiveConditionNum"] == 1 && string.IsNullOrEmpty((string?)quest["rewardId"]) &&
                    ((JArray)quest["prevQuestIdList"]!).Values<string>().SequenceEqual(new[] { prev }) &&
                    (string?)condition?["$type"] == ServerPlaceholder, "server-owned quest objective");
                return (string)condition!["uniqueId"]!;
            }
        }
    }
}

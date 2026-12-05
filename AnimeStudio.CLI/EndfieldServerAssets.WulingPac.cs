#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        internal static JObject WulingPacPlacement(string tables, string json)
        {
            const string levelId = "map02_lv002";
            const string chapterId = "domain_2";
            const ulong scriptId = 22800090005;
            const uint slot = 40002;
            const string instance = "map02_lv002_sp_hub_1";
            const string template = "sp_hub_1";
            const string mission = "e6m2";
            var levelFile = Path.Combine(json, "LevelConfig", levelId + ".json");
            var storyFile = Path.Combine(json, "LevelScriptData", levelId, scriptId + ".json");
            var factoryFile = Path.Combine(json, "LevelData", levelId, levelId + "_lv_data_sub_factory.json");
            // A release without this story or the matching map does not have the preview hub.
            if (!File.Exists(levelFile) || !File.Exists(storyFile) || !File.Exists(factoryFile))
                return new JObject { ["placement"] = null };
            var level = Data(levelFile);
            var graph = Data(storyFile);
            var factory = Data(factoryFile);
            var actor = ((JArray)graph["interactives"]!).Single(row => (uint?)row[0] == slot)[1]!;
            var props = (JArray)actor["componentProperties"]!;
            var clicks = props.Single(row => (int?)row[0] == 50)[1]!;
            var pin = actor["position"]!;
            var pose = Vector(pin);
            var actions = graph["actionMap"]?["dataMap"];
            var hook = ((JArray)actions!["headerList"]!).Single(row =>
                (string?)row["$type"] == "Beyond_Gameplay_Actions_EntityEvent_OnSavePropertyChanged" &&
                (uint?)row["_targetEntity"]?["constValue"]?["slotId"] == slot &&
                (bool?)row["_targetEntity"]?["constValue"]?["useSlotId"] == true &&
                (string?)row["_propertyKey"]?["constValue"] == "state");
            Need((int?)hook["_nextID"] >= 0 && ((JArray)actions["actionList"]!).Any(row =>
                ((string?)row["_dialogId"]?["constValue"])?.StartsWith("dlg_e6m2_", StringComparison.Ordinal) == true),
                "activation story link");
            Need((ulong?)graph["scriptId"] == scriptId && (ulong?)actor["belongLevelScriptId"] == scriptId &&
                (string?)actor["entityDataIdKey"] == "int_narrative_empty" && (int?)actor["entityType"] == 32 &&
                (bool?)actor["isClientOnly"] == false && pose.All(float.IsFinite) &&
                Vector(actor["rotation"]!).All(axis => axis == 0) && clicks.Any(row =>
                    (string?)row["key"] == "click_option_name_list" &&
                    (string?)row["value"]?["valueArray"]?.Single()?["valueString"] == "lang_int_factory_mainhub_activate_option"),
                "authored hub prompt and marker");
            var registry = Data(Path.Combine(json, "GameplayConfig", "WorldEntityRegistry.json"));
            var identities = (JArray)registry["m_scriptEntityIdList"]!;
            var entries = (JArray)registry["m_scriptEntityBriefInfo"]!;
            var index = Enumerable.Range(0, identities.Count).Single(i => (ulong?)identities[i]["scriptIdGlobal"] == scriptId &&
                (uint?)identities[i]["slotId"] == slot);
            Need((string?)entries[index]["detailId"] == "int_narrative_empty" &&
                pose.Zip(Vector(entries[index]["position"]!), (a, b) => Math.Abs(a - b) < 0.001f).All(same => same),
                "registered hub prompt");
            var mapName = (string?)level["m_mapIdStr"];
            var map = Data(Path.Combine(json, "MapConfig", mapName + ".json"));
            var scene = (int?)level["m_idNum"];
            Need(scene > 0 && (ulong)scene.Value == scriptId / 100_000_000 && (int?)factory["levelIdNum"] == scene &&
                (int?)level["m_scope"] == 1 && (string?)level["m_id"] == levelId &&
                (string?)map["mapIdStr"] == mapName && (string?)map["domainName"] == chapterId &&
                ((JArray)map["levelIds"]!).Values<int>().Contains(scene.Value), "factory scope");
            var pre = ((JArray)factory["predefinedParams"]!).Single(row => (string?)row["instKey"] == instance)["param"];
            Need((bool?)pre?["common"]?["initialDoNotPlace"] == true && (bool?)pre?["common"]?["disable"] == false,
                "authored unplaced hub");
            var plot = ((JArray)FactoryPlots(tables, json)["plots"]!).Single(row =>
                (int?)row["sceneId"] == scene && (string?)row["kind"] == "main");
            Need((string?)plot["requiredHub"] == template, "main plot hub type");
            var b = Read(Path.Combine(tables, "FactoryBuildingTable.json"))[template]!;
            var h = Read(Path.Combine(tables, "FactoryHubTable.json"))[template]!;
            var size = new[] { (int)b["range"]!["width"]!, (int)b["range"]!["height"]!, (int)b["range"]!["depth"]! };
            Need((string?)b["id"] == template && (string?)h["buildingId"] == template &&
                (int?)b["type"] == 1 && (bool?)b["canDelete"] == false && size.All(n => n > 0), "main hub footprint");
            // The authored marker is centered. Apply the existing LR-S grid convention for the preview.
            var position = pose.Select((value, axis) => checked((int)MathF.Round(
                value - (axis == 1 ? 0 : size[axis] * 0.5f), MidpointRounding.AwayFromZero))).ToArray();
            var tier = plot["tiers"]![0]!;
            Need(tier.Any(box => position.Select((n, axis) => n >= (int)box["start"]![axis]! &&
                (long)n + size[axis] <= (long)(int)box["start"]![axis]! + (int)box["size"]![axis]!).All(inBounds => inBounds)),
                "hub footprint in the first tier");
            const string pylonId = "power_diffuser_1";
            const string pylonItem = "item_port_power_diffuser_1";
            var pylon = Read(Path.Combine(tables, "FactoryBuildingTable.json"))[pylonId]!;
            var pole = Read(Path.Combine(tables, "FactoryPowerPoleTable.json"))[pylonId]!;
            var pylonRange = pylon["range"]!;
            var padding = Vector(pole["rangeExtend"]!);
            var pylonSize = new[] { (int)pylonRange["width"]!, (int)pylonRange["height"]!, (int)pylonRange["depth"]! };
            Need((string?)pylon["id"] == pylonId && (int?)pylon["type"] == 23 &&
                (bool?)pylon["onlyShowOnMain"] == false && (bool?)pylon["needPower"] == true &&
                (bool?)pylon["canDelete"] == true && (long?)pylon["powerConsume"] == 0 &&
                (string?)Read(Path.Combine(tables, "FactoryBuildingItemTable.json"))[pylonItem]?["buildingId"] == pylonId &&
                (string?)pole["id"] == pylonId && (bool?)pole["autoConnect"] == false &&
                (bool?)pole["defaultEnableDiffuser"] == true && (bool?)pole["defaultCanBeWireStart"] == false &&
                Vector(pylonRange).All(n => n == 0) && pylonSize.All(n => n > 0) &&
                padding.All(n => n > 0 && n == MathF.Truncate(n)), "exterior Pylon");
            var hubWireRange = WireLimit(template, true);
            _ = WireLimit(pylonId, false);
            const string relayId = "power_pole_2";
            const string relayItem = "item_port_power_pole_2";
            var relay = Read(Path.Combine(tables, "FactoryBuildingTable.json"))[relayId]!;
            var relayPole = Read(Path.Combine(tables, "FactoryPowerPoleTable.json"))[relayId]!;
            var relayRange = relay["range"]!;
            var relaySize = new[] { (int)relayRange["width"]!, (int)relayRange["height"]!, (int)relayRange["depth"]! };
            var relayRecipe = Read(Path.Combine(tables, "FactoryHubCraftTable.json"))[relayId]!;
            var relayKit = Only(relayRecipe["outcomes"]);
            Need((string?)relay["id"] == relayId && (int?)relay["type"] == 2 &&
                (bool?)relay["onlyShowOnMain"] == false && (bool?)relay["canDelete"] == true &&
                (bool?)relay["needPower"] == true && (long?)relay["powerConsume"] == 0 &&
                relay["placeDomains"]!.Values<string>().Contains(chapterId) && !relay["placeLevels"]!.Any() &&
                (string?)Read(Path.Combine(tables, "FactoryBuildingItemTable.json"))[relayItem]?["buildingId"] == relayId &&
                (string?)relayPole["id"] == relayId && (bool?)relayPole["autoConnect"] == false &&
                (bool?)relayPole["defaultEnableDiffuser"] == false && (bool?)relayPole["defaultCanBeWireStart"] == true &&
                (bool?)relayRecipe["defaultUnlock"] == true && (int?)relayRecipe["usableLevel"] == 1 &&
                (string?)relayKit?["id"] == relayItem && (int?)relayKit?["count"] == 1 &&
                Vector(relayRange).All(n => n == 0) && relaySize.All(n => n > 0), "exterior Relay Tower");
            var relayWireRange = WireLimit(relayId, true);

            const string xiraniteRelay = "power_pole_3";
            const string xiranitePylon = "power_diffuser_2";
            var buildings = Read(Path.Combine(tables, "FactoryBuildingTable.json"));
            var poles = Read(Path.Combine(tables, "FactoryPowerPoleTable.json"));
            JObject? automaticPower = null;
            if (poles[xiraniteRelay] != null && poles[xiranitePylon] != null)
            {
                var buildingItems = Read(Path.Combine(tables, "FactoryBuildingItemTable.json"));
                var recipes = Read(Path.Combine(tables, "FactoryHubCraftTable.json"));
                var owners = Read(Path.Combine(tables, "MachineId2MachineTechIdTable.json"));
                automaticPower = new JObject
                {
                    ["pylon"] = AutomaticPole(xiranitePylon, 23),
                    ["relay"] = AutomaticPole(xiraniteRelay, 2),
                };

                JObject AutomaticPole(string id, int type)
                {
                    var row = buildings[id]!;
                    var rule = poles[id]!;
                    var recipe = recipes[id]!;
                    var item = "item_port_" + id;
                    var range = row["range"]!;
                    var extent = Vector(rule["rangeExtend"]!);
                    var footprint = new[] { (int)range["width"]!, (int)range["height"]!, (int)range["depth"]! };
                    var wireRange = (float)rule["autoConnectLength"]!;
                    var kit = Only(recipe["outcomes"]);
                    Need((string?)row["id"] == id && (int?)row["type"] == type &&
                        (bool?)row["allowPlayerMove"] == true && (bool?)row["canDelete"] == true &&
                        (bool?)row["needPower"] == true && (long?)row["powerConsume"] == 0 &&
                        row["placeDomains"]!.Values<string>().SequenceEqual(new[] { chapterId }) &&
                        !row["placeLevels"]!.Any() && Vector(range).All(n => n == 0) && footprint.All(n => n > 0) &&
                        (string?)rule["id"] == id && (bool?)rule["autoConnect"] == true &&
                        (bool?)rule["defaultEnableDiffuser"] == true && extent.All(n => n > 0 && n == MathF.Truncate(n)) &&
                        float.IsFinite(wireRange) && wireRange > 0, $"automatic pole {id}");
                    Need((string?)buildingItems[item]?["buildingId"] == id &&
                        (string?)owners[item]?["techId"] == "tech_jinlong_1_power_pole_3_diffuser_2" &&
                        (string?)recipe["id"] == id && (bool?)recipe["defaultUnlock"] == false &&
                        (int?)recipe["usableLevel"] == 1 && (string?)kit?["id"] == item && (int?)kit?["count"] == 1,
                        $"automatic pole recipe {id}");
                    return new JObject
                    {
                        ["templateId"] = id, ["itemId"] = item,
                        ["size"] = new JArray(footprint),
                        ["padding"] = new JArray(extent.Select(n => checked((int)n))),
                        ["wireRange"] = wireRange,
                    };
                }
            }

            return new JObject { ["placement"] = new JObject
            {
                ["sceneId"] = scene,
                ["mapId"] = (int)map["mapId"]!,
                ["chapterId"] = chapterId,
                ["scriptId"] = scriptId,
                ["slot"] = slot,
                ["actorTemplate"] = "int_narrative_empty",
                ["actorPosition"] = new JArray(pose),
                ["missionId"] = mission,
                ["templateId"] = template,
                ["instKey"] = instance,
                ["position"] = new JArray(position),
                ["size"] = new JArray(size),
                ["panelIndex"] = (int)plot["index"]!,
                ["needPower"] = (bool)b["needPower"]!,
                ["powerCost"] = (long)b["powerConsume"]!,
                ["powerGenerate"] = (long)h["powerGenerate"]!,
                ["powerStorageCapacity"] = (long)h["powerStorageCapacity"]!,
                ["inputPorts"] = PortIndices(b, "inputPorts"),
                ["outputPorts"] = PortIndices(b, "outputPorts"),
                ["automaticPower"] = automaticPower,
                ["pylon"] = new JObject
                {
                    ["templateId"] = pylonId,
                    ["itemId"] = pylonItem,
                    ["size"] = new JArray(pylonSize),
                    ["padding"] = new JArray(padding.Select(n => checked((int)n))),
                    ["hubWireRange"] = hubWireRange,
                },
                ["relay"] = new JObject
                {
                    ["templateId"] = relayId,
                    ["itemId"] = relayItem,
                    ["size"] = new JArray(relaySize),
                    ["wireRange"] = relayWireRange,
                },
            } };

            float WireLimit(string building, bool output)
            {
                var wrapper = (string?)Read(Path.Combine(tables, "InteractiveFacWrapperTable.json"))[building]?["interactiveTemplateId"];
                Need(!string.IsNullOrEmpty(wrapper) && Path.GetFileName(wrapper) == wrapper, "wire wrapper");
                var data = Data(Path.Combine(json, "Interactive", "InteractiveData", "data_" + wrapper + ".json"));
                var properties = ((JArray)data["configProperties"]!).ToDictionary(p => (string)p["key"]!, p => p["value"]!);
                Need((string?)data["id"] == wrapper && Bits("allow_output", 1) == (output ? 1 : 0) &&
                    Bits("ignore_in_power_net", 1) == 1, "wire endpoint direction");
                var distance = BitConverter.Int32BitsToSingle(checked((int)Bits("max_length", 5)));
                Need(float.IsFinite(distance) && distance > 0, "wire range");
                return distance;

                long Bits(string key, int type)
                {
                    var property = properties[key];
                    Need((int?)property["type"] == type, key);
                    return (long)property["valueArray"]!.Single()["valueBit64"]!;
                }
            }

            static float[] Vector(JToken p) => new[] { (float)p["x"]!, (float)p["y"]!, (float)p["z"]! };
            static JArray PortIndices(JToken row, string key) =>
                new JArray(((JArray)row[key]!).Select(port => (int)port["index"]!));
            static void Need(bool condition, string what)
            {
                if (!condition) throw new InvalidDataException($"Wuling PAC: invalid {what}.");
            }
        }
    }
}

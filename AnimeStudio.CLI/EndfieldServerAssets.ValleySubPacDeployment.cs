#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private const string SubPacDeploymentQuest = "e1m6_q#2d5";
        private const string SubPacDeploymentCondition = "b063e0dd";
        private const string SubPacDeploymentArea = "ma_e1m6_2";
        private const string SubPacHubTemplate = "sp_sub_hub_1";
        private const string SubPacRefineryTemplate = "furnance_1";
        private const string SubPacHubInstance = "map01_lv002_sp_sub_hub_1_1";
        private const string SubPacRefineryInstance = "map01_lv002_furnance_1_1";
        private const string SubPacChapter = "domain_1";
        private const string SubPacRegion = "region_301";
        private const int SubPacMap = 2;

        private sealed record SubPacPort(int Index, int[] Position, int Face, bool IsPipe);
        private sealed record SubPacGuide(int[] Start, int Face, (int Face, int Length)[] Segments);
        private sealed record SubPacBox(int[] Start, int[] Size)
        {
            public bool Contains(int[] cell) => Enumerable.Range(0, 3).All(axis =>
                cell[axis] >= Start[axis] && cell[axis] < (long)Start[axis] + Size[axis]);

            public bool Contains(SubPacBox box) => Contains(box.Start) && Contains(SubPacAdd(box.Start, box.Size.Select(size => size - 1).ToArray()));

            public bool Overlaps(SubPacBox box) => Enumerable.Range(0, 3).All(axis =>
                Start[axis] < (long)box.Start[axis] + box.Size[axis] && box.Start[axis] < (long)Start[axis] + Size[axis]);
        }

        private static JObject ExportSubPacDeployment(string tableDir, string jsonDir, IReadOnlyDictionary<string, JToken> quests)
        {
            var quest = quests.GetValueOrDefault(SubPacDeploymentQuest);
            var condition = Only(quest?["objectiveList"])?["condition"];
            var area = Data(Path.Combine(jsonDir, "GameplayConfig", "MissionAreaTable.json"))
                ["m_areas"]?[ValleyPassDestinationScene.ToString(CultureInfo.InvariantCulture)]?[SubPacDeploymentArea];
            var shape = area?["shape"];
            if (!BridgeChainQuest(quest, SubPacDeploymentQuest, SubPacCinematicQuest, 1) ||
                !MainCondition(condition, SubPacDeploymentCondition, "Beyond.Gameplay.CheckBuildingStateInArea, Gameplay.Beyond") ||
                (string?)condition?["_facBuildingId"]?["constValue"] != SubPacHubTemplate || (int?)condition?["_facStateType"]?["constValue"] != 10 ||
                (int?)condition?["_targetCount"]?["constValue"] != 1 || (string?)condition?["_targetAreaId"]?["constValue"] != SubPacDeploymentArea ||
                (string?)condition?["_targetMapId"]?["constValue"] != ValleyPassDestination || (string?)area?["missionAreaId"] != SubPacDeploymentArea ||
                (ulong?)area["subDataParentId"] != 200020000 || (bool?)area["activeOnTravelLine"] != false || (int?)shape?["type"] != 1 ||
                CommVector(shape["eulerAngles"]).Any(value => value != 0f))
                throw new InvalidDataException("The Sub-PAC deployment no longer checks one placed hub in the authored Valley Camp objective box.");
            var objectiveCenter = CommVector(shape["position"]);
            var objectiveHalf = CommVector(shape["size"]).Select(value => value * 0.5f).ToArray();
            if (objectiveHalf.Any(value => value <= 0f))
                throw new InvalidDataException("The Sub-PAC objective box is empty.");

            var map = Data(Path.Combine(jsonDir, "MapConfig", "map01.json"));
            var domain = Table("DomainDataTable")[SubPacChapter];
            var mainRegion = Only(Table("FactoryMainRegionTable")[ValleyPassDestination]?["list"]);
            var regionId = Table("FactoryRegionTable")[SubPacRegion];
            var regionList = Table("FactoryLevelRegionTable")[ValleyPassDestination]?["list"];
            if ((string?)map["mapIdStr"] != "map01" || (int?)map["mapId"] != SubPacMap || (string?)map["domainName"] != SubPacChapter ||
                !Has(map["levelStrIds"], ValleyPassDestination) || (string?)domain?["domainId"] != SubPacChapter ||
                !Has(domain["levelGroup"], ValleyPassDestination) || (string?)mainRegion?["id"] != ValleyPassDestination ||
                (int?)mainRegion["index"] != 0 || (string?)mainRegion["requireHubBuildingId"] != SubPacHubTemplate ||
                (string?)Only(regionList) != SubPacRegion || (string?)regionId?["levelId"] != ValleyPassDestination ||
                (string?)regionId["regionId"] != SubPacRegion)
                throw new InvalidDataException("The Sub-PAC deployment has a different Valley chapter, map or required factory region.");
            var layer = ValleyPassLayer(jsonDir, ValleyPassDestination, ValleyPassDestinationScene, "factory");
            var region = Only(layer["factoryRegions"]);
            var panel = Only(region?["areas"]);
            var tier = (panel?["levelData"] as JArray)?.SingleOrDefault(row => (int?)row["level"] == 1);
            var bounds = Only(tier?["levelBounds"]);
            var predefined = (layer["predefinedParams"] as JArray)?.SingleOrDefault(row => (string?)row["instKey"] == SubPacHubInstance)?["param"]?["common"];
            if ((string?)region?["regionId"] != SubPacRegion || (bool?)region["isMainRegion"] != false ||
                region["initialBelts"] is not JArray { Count: 0 } || region["initialBuildings"] is not JArray { Count: 0 } ||
                layer["factoryPredefineData"]?["powerGates"] is not JArray { Count: 0 } ||
                (int?)panel?["index"] != 0 || (bool?)panel["isMain"] != false || bounds == null ||
                (float?)panel["coreRegionHeight"] is not float ground || !float.IsFinite(ground) ||
                (bool?)predefined?["initialDoNotPlace"] != true || (bool?)predefined["initialHide"] != true)
                throw new InvalidDataException("The Sub-PAC deployment requires the authored empty panel and hidden, unplaced hub instance.");
            var panelBox = new SubPacBox(SubPacGrid(bounds["start"]), SubPacGrid(bounds["size"]));
            if (panelBox.Size.Any(size => size <= 0)) throw new InvalidDataException("The Sub-PAC construction panel is empty.");

            var connections = new JArray(
                Connection("e1m6_q#5d2", "e1m6_q#5d1", "564558bc", SubPacHubInstance, SubPacRefineryInstance),
                Connection("e1m6_q#5d3", "e1m6_q#5d2", "7c66186f", SubPacRefineryInstance, SubPacHubInstance));
            var guideOut = ReadSubPacGuide(layer["guideHints"], "belt_hint_e1m6_1", "guide_group_belt1_e1m6", SubPacHubInstance, SubPacRefineryInstance);
            var guideBack = ReadSubPacGuide(layer["guideHints"], "belt_hint_e1m6_2", "guide_group_belt2_e1m6", SubPacRefineryInstance, SubPacHubInstance);

            var buildings = Table("FactoryBuildingTable");
            var types = Table("FactoryBuildingTypeToNodeType");
            var hub = Building(SubPacHubTemplate, SubPacHubInstance, 22, "SubHub", 0, 14, 6,
                out var hubSize, out var hubInputs, out var hubOutputs);
            var refinery = Building(SubPacRefineryTemplate, SubPacRefineryInstance, 6, "ProducerWithEnv", 5, 4, 4,
                out var refinerySize, out var refineryInputs, out var refineryOutputs);
            var hubPower = Table("FactoryHubTable")[SubPacHubTemplate];
            if ((string?)hubPower?["buildingId"] != SubPacHubTemplate || (long?)hubPower["powerGenerate"] != 0 ||
                (long?)hubPower["powerStorageCapacity"] is not long powerCapacity || powerCapacity <= 0)
                throw new InvalidDataException("The Sub-PAC authored power storage or zero-generation contract changed.");
            hub["powerGenerate"] = (long)hubPower["powerGenerate"]!;
            hub["powerStorageCapacity"] = powerCapacity;
            hub["initialHide"] = (bool)predefined["initialHide"]!;
            hub["initialDoNotPlace"] = (bool)predefined["initialDoNotPlace"]!;

            // The guides constrain connections but do not preserve both native poses. This is a local bounded tutorial layout.
            const int hubFace = 0, refineryFace = 2;
            var hubOrigin = SubPacAdd(SubPacAdd(guideOut.Start, SubPacStep(guideOut.Face), -1), hubOutputs[2].Position, -1);
            var outEnd = SubPacGuideCells(guideOut.Start, guideOut.Segments);
            var refineryOrigin = SubPacAdd(outEnd[^1], SubPacRotate(refineryInputs[1].Position, refineryFace), -1);
            var backHint = SubPacGuideCells(guideBack.Start, guideBack.Segments)[^1];
            var actualBack = guideBack.Segments.ToArray();
            // The visual hint extends one cell past the selected hub input.
            actualBack[^1].Length--;
            var backEnd = SubPacGuideCells(guideBack.Start, actualBack);
            var hubBounds = new SubPacBox(hubOrigin, hubSize);
            var refineryBounds = new SubPacBox(SubPacAdd(refineryOrigin, [1 - refinerySize[0], 0, 1 - refinerySize[2]]), refinerySize);
            var center = new[] { hubOrigin[0] + hubSize[0] / 2f, hubOrigin[1], hubOrigin[2] + hubSize[2] / 2f };
            var beltCells = outEnd.SkipLast(1).Concat(backEnd.SkipLast(1)).ToArray();
            if (hubOrigin[1] != MathF.Ceiling(ground) || refineryOrigin[1] != hubOrigin[1] ||
                !panelBox.Contains(hubBounds) || !panelBox.Contains(refineryBounds) || hubBounds.Overlaps(refineryBounds) ||
                !center.Zip(objectiveCenter).Zip(objectiveHalf).All(axis => MathF.Abs(axis.First.First - axis.First.Second) <= axis.Second) ||
                !SubPacPortMatches(hubOutputs[2], hubOrigin, hubFace, SubPacAdd(guideOut.Start, SubPacStep(guideOut.Face), -1), guideOut.Face) ||
                !SubPacPortMatches(refineryInputs[1], refineryOrigin, refineryFace, outEnd[^1], guideOut.Segments[^1].Face) ||
                !SubPacPortMatches(refineryOutputs[1], refineryOrigin, refineryFace, SubPacAdd(guideBack.Start, SubPacStep(guideBack.Face), -1), guideBack.Face) ||
                !SubPacPortMatches(hubInputs[6], hubOrigin, hubFace, backEnd[^1], actualBack[^1].Face) ||
                !SubPacAdd(backEnd[^1], SubPacStep(actualBack[^1].Face)).SequenceEqual(backHint) ||
                beltCells.Any(cell => !panelBox.Contains(cell) || hubBounds.Contains(cell) || refineryBounds.Contains(cell)) ||
                beltCells.Select(cell => (cell[0], cell[1], cell[2])).Distinct().Count() != beltCells.Length)
                throw new InvalidDataException("The local Sub-PAC tutorial layout no longer fits the panel or both solid conveyor routes.");
            hub["position"] = new JArray(hubOrigin);
            hub["face"] = hubFace;
            refinery["position"] = new JArray(refineryOrigin);
            refinery["face"] = refineryFace;
            var belt = Table("FactoryGridBeltTable")["grid_belt_01"];
            if ((string?)belt?["id"] != "grid_belt_01" || (string?)belt["beltData"]?["itemId"] != "item_log_belt_01" ||
                (int?)belt["beltData"]?["msPerRound"] is not int beltRound || beltRound <= 0)
                throw new InvalidDataException("The Sub-PAC solid belt has no valid authored round duration.");
            return new JObject
            {
                ["chapterId"] = SubPacChapter, ["mapId"] = SubPacMap,
                ["panel"] = new JObject { ["index"] = 0, ["level"] = 1, ["start"] = new JArray(panelBox.Start), ["size"] = new JArray(panelBox.Size) },
                ["objective"] = new JObject { ["questId"] = SubPacDeploymentQuest, ["conditionId"] = SubPacDeploymentCondition,
                    ["center"] = new JArray(objectiveCenter), ["half"] = new JArray(objectiveHalf) },
                ["layoutPolicy"] = "localTutorial", ["hub"] = hub, ["refinery"] = refinery, ["connections"] = connections, ["beltRoundMs"] = beltRound,
            };

            JToken Table(string table) => Read(Path.Combine(tableDir, table + ".json"));
            static bool Has(JToken? list, string id) => list is JArray items && items.Values<string>().Contains(id);

            JObject Connection(string id, string predecessor, string conditionId, string source, string target)
            {
                var objectiveQuest = quests.GetValueOrDefault(id);
                var value = Only(objectiveQuest?["objectiveList"])?["condition"];
                if (!BridgeChainQuest(objectiveQuest, id, predecessor, 1) ||
                    !MainCondition(value, conditionId, "Beyond.Gameplay.CheckBuildingConnectedSpecify, Gameplay.Beyond") ||
                    (string?)value?["levelId"]?["constValue"] != ValleyPassDestination || (int?)value?["_conveyorType"]?["constValue"] != 0 ||
                    (bool?)value?["_connected"]?["constValue"] != true || (string?)value?["_instKeyA"]?["constValue"] != source ||
                    (string?)value?["_instKeyB"]?["constValue"] != target)
                    throw new InvalidDataException($"{id} no longer identifies the authored directed solid conveyor connection.");
                return new JObject
                {
                    ["questId"] = id, ["predecessor"] = predecessor, ["conditionId"] = conditionId,
                    ["sourceInstKey"] = source, ["targetInstKey"] = target,
                };
            }

            JObject Building(string template, string instance, int type, string nodeType, long cost, int inputs, int outputs,
                out int[] size, out SubPacPort[] inputPorts, out SubPacPort[] outputPorts)
            {
                var row = buildings[template];
                var range = row?["range"];
                if ((string?)row?["id"] != template || (int?)row["type"] != type ||
                    (string?)types[type.ToString(CultureInfo.InvariantCulture)] != nodeType || (bool?)row["needPower"] != true ||
                    (long?)row["powerConsume"] != cost || (bool?)row["liquidEnabled"] != false || (int?)row["limitType"] != 0 ||
                    row["placeLevels"] is not JArray { Count: 0 } ||
                    (template == SubPacHubTemplate ? row["placeDomains"] is not JArray { Count: 0 } : !Has(row["placeDomains"], SubPacChapter)) ||
                    SubPacGrid(range).Any(value => value != 0))
                    throw new InvalidDataException($"{template} no longer has its authored origin-based Valley construction template and power cost.");
                size = GridValues(range, ["width", "height", "depth"]);
                if (size.Any(value => value <= 0)) throw new InvalidDataException($"{template} has an empty footprint.");
                var pipeIndex = template == SubPacRefineryTemplate ? 3 : -1;
                inputPorts = ReadSubPacPorts(row["inputPorts"], false, inputs, size, pipeIndex);
                outputPorts = ReadSubPacPorts(row["outputPorts"], true, outputs, size, pipeIndex);
                return new JObject
                {
                    ["templateId"] = template, ["instKey"] = instance, ["size"] = new JArray(size), ["needPower"] = true, ["powerCost"] = cost,
                    ["inputPorts"] = ExportPorts(inputPorts), ["outputPorts"] = ExportPorts(outputPorts),
                };
            }
        }

        private static JArray ExportPorts(SubPacPort[] ports) => new(ports.Select(port => new JObject
        {
            ["index"] = port.Index, ["position"] = new JArray(port.Position), ["face"] = port.Face, ["isPipe"] = port.IsPipe,
        }));

        private static SubPacPort[] ReadSubPacPorts(JToken? rows, bool output, int count, int[] size, int pipeIndex)
        {
            if (rows is not JArray ports || ports.Count != count)
                throw new InvalidDataException("The Sub-PAC tutorial building has different authored ports.");
            return ports.Select((port, index) =>
            {
                var angles = SubPacGrid(port["trans"]?["rotation"]);
                var position = SubPacGrid(port["trans"]?["position"]);
                if ((int?)port["index"] != index || (int?)port["isOutput"] != (output ? 1 : 0) || (bool?)port["isPipe"] != (index == pipeIndex) ||
                    angles[0] != 0 || angles[2] != 0 ||
                    angles[1] is < 0 or >= 360 || angles[1] % 90 != 0 || position.Zip(size).Any(axis => axis.First < 0 || axis.First >= axis.Second))
                    throw new InvalidDataException("The Sub-PAC tutorial building has different authored port geometry.");
                return new SubPacPort(index, position, angles[1] / 90, (bool)port["isPipe"]!);
            }).ToArray();
        }

        private static SubPacGuide ReadSubPacGuide(JToken? rows, string id, string group, string source, string target)
        {
            var hint = (rows as JArray)?.SingleOrDefault(row => (string?)row["hintId"] == id);
            if ((int?)hint?["type"] != 0 || (bool?)hint["defaultEnable"] != false || (string?)hint["beginGuideGroupId"] != group ||
                (string?)hint["endGuideGroupId"] != group || (string?)hint["fromInstKey"] != source || (string?)hint["toInstKey"] != target ||
                (int?)hint["startFace"] is not int face || face is < 0 or > 3 || hint["segments"] is not JArray { Count: > 0 } segments)
                throw new InvalidDataException($"{id} no longer describes the authored solid conveyor hint.");
            var steps = segments.Select(segment => ((int)segment["x"]!, (int)segment["y"]!)).ToArray();
            if (steps.Any(step => step.Item1 is < 0 or > 3 || step.Item2 is <= 0 or > 100))
                throw new InvalidDataException($"{id} has invalid conveyor hint segments.");
            return new SubPacGuide(SubPacGrid(hint["startPoint"]), face, steps);
        }

        private static List<int[]> SubPacGuideCells(int[] start, (int Face, int Length)[] segments)
        {
            var cells = new List<int[]> { start };
            foreach (var (face, length) in segments)
                for (var i = 0; i < length; i++) cells.Add(SubPacAdd(cells[^1], SubPacStep(face)));
            return cells;
        }

        private static bool SubPacPortMatches(SubPacPort port, int[] origin, int face, int[] world, int expectedFace) =>
            !port.IsPipe && (port.Face + face) % 4 == expectedFace && SubPacAdd(origin, SubPacRotate(port.Position, face)).SequenceEqual(world);

        private static int[] SubPacRotate(int[] position, int face) => face == 0 ? position : [-position[0], position[1], -position[2]];

        private static int[] SubPacStep(int face) => face switch { 0 => [0, 0, 1], 1 => [1, 0, 0], 2 => [0, 0, -1], _ => [-1, 0, 0] };

        private static int[] SubPacAdd(int[] left, int[] right, int scale = 1) => left.Zip(right, (a, b) => checked(a + b * scale)).ToArray();

        private static int[] SubPacGrid(JToken? value) => GridValues(value, ["x", "y", "z"]);

        private static int[] GridValues(JToken? row, string[] fields) => fields.Select(field => row?[field] is { Type: JTokenType.Integer } integer
            ? (int)integer : throw new InvalidDataException($"The Sub-PAC construction source is missing an integer {field}.")).ToArray();
    }
}

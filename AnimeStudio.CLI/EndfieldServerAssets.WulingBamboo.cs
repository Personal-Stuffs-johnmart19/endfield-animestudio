#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject WulingBamboo(string json, string story, JToken mission, JToken registry)
        {
            const string map = "map02_lv001", areaId = "e5m1_002";
            const string arrivalQuest = "e5m1_q#12", arrivalCondition = "204e3e93";
            const string talkQuest = "e5m1_q#44", talkCondition = "086ee98b";
            const string dialog = "dlg_e5m1_9", proxyId = "adaxier_map02_e5m1zhulin";
            const int scene = 101;

            var arrival = Condition(mission, "e5m1", 12, 9, "ReachDestination");
            var talk = Condition(mission, "e5m1", 44, 12, "CheckTalkOptionFinish");
            var talkTracking = Only(mission["questDic"]![talkQuest]!["objectiveList"]![0]!["trackingInfoList"]);
            if ((string?)arrival["uniqueId"] != arrivalCondition || (string?)Value(arrival, "_mapId") != map ||
                (string?)Value(arrival, "_areaId") != areaId || (string?)talk["uniqueId"] != talkCondition ||
                (string?)Value(talk, "_dialogId") != dialog || (int?)Value(talk, "_finishId") != -1 ||
                (string?)talkTracking?["sceneId"] != map || (string?)talkTracking["npcProxyId"] != proxyId)
                throw new InvalidDataException("The Bamboo Grove arrival and its Adaxier walkthrough have changed.");

            var gameplay = Path.Combine(json, "GameplayConfig");
            var area = Data(Path.Combine(gameplay, "MissionAreaTable.json"))["m_areas"]![scene.ToString()]![areaId]!;
            var shape = area["shape"]!;
            var position = CommVector(shape["position"]);
            var angles = CommVector(shape["eulerAngles"]);
            var half = CommVector(shape["size"]).Select(value => value / 2).ToArray();
            if ((long?)area["subDataParentId"] != 10100060000 || (bool?)area["activeOnTravelLine"] != false ||
                (int?)shape["type"] != 1 || angles[0] != 0 || angles[2] != 0 || !float.IsFinite(angles[1]) ||
                half.Any(extent => !float.IsFinite(extent) || extent <= 0))
                throw new InvalidDataException("The Bamboo Grove arrival no longer uses the mounted rotated mission area.");

            var proxy = NpcProxyDefinitions(gameplay)["proxies"]![proxyId]!;
            var rawNpc = Data(Path.Combine(gameplay, "NpcProxyTable.json"))["dataTable"]![proxyId]!;
            var placement = proxy["placement"]!;
            if ((int?)proxy["proxyNumId"] is not int proxyNumber || (int?)proxy["npcProxyType"] != 0 ||
                (string?)placement["levelId"] != map || (int?)placement["createState"] != 0 ||
                (bool?)placement["controlByLevelScript"] != false || (bool?)rawNpc["overrideInteractRange"] != false ||
                proxy["dialogueVariants"] is not JArray { Count: 2 } variants ||
                (string?)variants[0]["dialogId"] != dialog || (string?)variants[0]["missionId"] != "e5m1")
                throw new InvalidDataException("Adaxier's authored Bamboo Grove dialogue is absent from his first NPC variant.");

            var manifest = File.ReadLines(Path.Combine(story, EndfieldStoryGraphs.IndexFile)).Select(JObject.Parse)
                .Single(row => (string?)row["asset_name"] == dialog);
            var graph = ReadDialogueGraph(story, manifest);
            var actor = ((JArray)graph["derivedData"]!["actors"]!).Single(row => (string?)row["npcProxyId"] == proxyId);
            var nodes = (JArray)graph["nodes"]!;
            var choice = nodes.Single(row => (string?)row["$type"] == "Beyond.Gameplay.DialogTreeOptionNode");
            var end = nodes.Single(row => (string?)row["$type"] == "Beyond.Gameplay.DialogTreeFinishNode");
            var options = (JArray)choice["_normalOptions"]!;
            var links = (JArray)graph["connections"]!;
            var first = links.Where(edge => (string?)edge["_sourceNode"]?["$ref"] == (string?)choice["$id"]).ToArray();
            var shared = (string?)first.FirstOrDefault()?["_targetNode"]?["$ref"];
            if ((bool?)actor["useNpcProxy"] != true || options.Count != 2 || first.Length != 2 || shared == null ||
                first.Any(edge => (string?)edge["_targetNode"]?["$ref"] != shared) ||
                !links.Any(edge => (string?)edge["_sourceNode"]?["$ref"] == shared &&
                    (string?)edge["_targetNode"]?["$ref"] == (string?)end["$id"]) ||
                ((int?)end["finishId"] ?? 0) != 0 || (int?)registry["dialogs"]?[dialog] is not int wire)
                throw new InvalidDataException("Both Bamboo Grove dialogue choices must reach the same authored finish.");

            var choices = options.Select(row => (int?)registry["options"]?[(string)row["_optionId"]!] ??
                throw new InvalidDataException("A Bamboo Grove dialogue choice has no wire ID."));
            var statue = WulingStatueMarker(json, mission);
            var rotation = WulingBambooRotation(json, mission);
            return new JObject
            {
                ["approach"] = new JObject
                {
                    ["questId"] = arrivalQuest, ["conditionId"] = arrivalCondition, ["sceneId"] = scene,
                    ["center"] = new JArray(position),
                    ["bounds"] = new JObject { ["orientedBox"] = new JObject { ["half"] = new JArray(half), ["yaw"] = angles[1] } },
                },
                ["patrol"] = WulingBambooPatrol(json, mission, variants),
                ["lightMarkerIntro"] = WulingLightMarkerIntro(json, mission),
                ["lightMarkerLesson"] = WulingLightMarkerLesson(json, mission),
                ["statueMarker"] = statue,
                ["markerPuzzle"] = WulingMarkerPuzzle(json, mission, statue),
                ["bambooRotation"] = rotation,
                ["bambooDuel"] = WulingBambooDuel(json, mission, rotation),
                ["dialogue"] = new JObject
                {
                    ["questId"] = talkQuest, ["conditionId"] = talkCondition, ["dialogId"] = wire,
                    ["proxyId"] = proxyId, ["proxyNumId"] = proxyNumber, ["slot"] = 1,
                    ["position"] = new JArray(CommVector(rawNpc["position"])), ["choices"] = new JArray(choices),
                },
            };
        }
    }
}

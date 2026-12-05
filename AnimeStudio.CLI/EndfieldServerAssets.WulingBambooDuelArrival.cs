#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject WulingBambooDuelArrival(string json, JToken mission, JToken script, ulong scriptId)
        {
            const string map = "map02_lv001", proxy = "adaxier_map02_e5m1dailusecond", callback = "#5ddb2cfe";
            const int slot = 80005;
            var condition = Condition(mission, "e5m1", 52, 51, "CheckLevelScriptPropertyBool");
            var next = Condition(mission, "e5m1", 47, 52, "GameConditionServerPlaceHolder");
            var tracking = Only(mission["questDic"]!["e5m1_q#47"]!["objectiveList"]![0]!["trackingInfoList"]);
            var proxyData = Data(Path.Combine(json, "GameplayConfig", "NpcProxyTable.json"))["dataTable"]![proxy]!;
            var layer = Data(Path.Combine(json, "LevelData", map, map + "_lv_data_sub_01.json"));
            var brief = ((JArray)layer["levelScriptBriefDataDict"]!).OfType<JArray>().Single(row => (ulong?)row[0] == scriptId)[1];
            var property = ((JArray)brief["properties"]!).Single(row => (string?)row["key"] == "findnpc")["value"]!;
            var propertyId = (int)((JArray)brief["propertyIdToKeyMap"]!).OfType<JArray>()
                .Single(pair => (string?)pair[1] == "findnpc")[0]!;
            var volume = ((JArray)script["triggerVolumes"]!).OfType<JArray>().Single(pair => (int?)pair[0] == slot)[1];
            var shape = Only(volume["shapeList"])!;
            var center = CommVector(shape["position"]);
            var radius = (float)shape["radius"]!;
            var position = CommVector(proxyData["position"]);

            if ((string?)condition["uniqueId"] != "255a7536" || propertyId != 6 || (int?)property["type"] != 1 ||
                (int?)Only(property["valueArray"])?["valueBit64"] != 0 || (string?)next["uniqueId"] != "69c534f4" ||
                (int?)Value(next, "_progressToCompare") != 2 || (string?)tracking?["sceneId"] != map ||
                (string?)tracking?["npcProxyId"] != proxy || (string?)proxyData["levelId"] != map ||
                (string?)volume["$type"] != "Beyond_Gameplay_LevelScriptTriggerVolumeDataForLeader" ||
                (int?)volume["triggerCountLimit"] != 1 || (bool?)volume["waitSrvRes"] != false ||
                (int?)shape["shapeType"] != 2 || !float.IsFinite(radius) || radius <= 0 ||
                center.Zip(position, (a, b) => (a - b) * (a - b)).Sum() > radius * radius)
                throw new InvalidDataException("The Bamboo Grove arrival no longer contains the next authored NPC proxy.");

            var nodes = script["actionMap"]!["dataMap"]!;
            var start = ((JArray)nodes["headerList"]!).OfType<JObject>().Single(row => (int?)row["_ID"] == 162);
            var report = ((JArray)nodes["actionList"]!).OfType<JObject>().Single(row => (int?)row["_ID"] == 163);
            if ((string?)start["$type"] != "Beyond_Gameplay_Actions_ScriptEvent_OnLeaderEnterTriggerVolume" ||
                (int?)Value(start, "_triggerSlotIdFilter") != slot || (int?)start["_nextID"] != 163 ||
                (string?)report["$type"] != "Beyond_Gameplay_Actions_CallServer" ||
                (string?)Value(report, "_eventName") != callback || (bool?)report["_waitForCallback"] != true ||
                (bool?)report["_withEventArgs"] != false || (bool?)report["_useCustomEvent"] != false ||
                report["_callClientOutputUIDs"]?.Type != JTokenType.Null)
                throw new InvalidDataException("The Bamboo Grove arrival no longer owns the native NPC report.");

            return new JObject
            {
                ["conditionId"] = (string)condition["uniqueId"]!, ["propertyId"] = propertyId,
                ["slot"] = slot, ["center"] = new JArray(center), ["radius"] = radius, ["callback"] = callback,
            };
        }
    }
}

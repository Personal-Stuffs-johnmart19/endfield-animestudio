#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject WulingBambooDuel(string json, JToken mission, JObject rotation)
        {
            const string map = "map02_lv001", quest = "e5m1_q#52";
            const ulong scriptId = 10100020039;
            const int startSlot = 80007, enemySlot = 30002, wallSlot = 80004;
            var condition = Condition(mission, "e5m1", 52, 51, "CheckLevelScriptPropertyBool");
            if ((string?)condition["uniqueId"] != "255a7536" || (string?)Value(condition, "_mapId") != map ||
                (ulong?)Value(condition, "_scriptId")?["scriptId"] != scriptId ||
                (string?)Value(condition, "_key") != "findnpc" || (bool?)Value(condition, "_value") != true ||
                (int?)Value(condition, "_comparer") != 0)
                throw new InvalidDataException("The Bamboo Grove duel no longer precedes the authored NPC objective.");

            var script = Data(Path.Combine(json, "LevelScriptData", map, scriptId + ".json"));
            var nodes = script["actionMap"]!["dataMap"]!;
            var start = Node("headerList", 171, "ScriptEvent_OnLeaderEnterTriggerVolume");
            var end = Node("actionList", 172, "RaiseCustomScriptEvent");
            var receive = Node("headerList", 29, "ScriptEvent_OnCustomEvent");
            var first = Node("actionList", 66, "CallServer");
            var delay = Node("actionList", 46, "WaitForSeconds");
            var wall = Node("actionList", 47, "AirWallEnable");
            var second = Node("actionList", 48, "CallServer");
            var death = Node("headerList", 88, "EntityEvent_OnEntityDie");
            var release = Node("actionList", 100, "AirWallEnable");
            var seconds = (float?)Value(delay, "_seconds");
            if ((int?)Value(start, "_triggerSlotIdFilter") != startSlot || !Links(start, end) ||
                (string?)Value(end, "_eventKey") != "END" || (int?)Value(end, "_receiver")?["scriptId"] != 0 ||
                (string?)Value(receive, "_eventKey") != "END" ||
                !((JArray)Node("actionList", 33, "Split")["_idList"]!).Values<int>().SequenceEqual(new[] { 66, 34, 72 }) ||
                !((JArray)Node("actionList", 38, "Split")["_idList"]!).Values<int>().SequenceEqual(new[] { 26, 46, 39 }) ||
                !Reports(first, "#aec63b90") || !Reports(second, "#ee0ffa46") ||
                seconds != 8f || !Links(delay, wall) || !Links(wall, second) ||
                !AtSlot(Value(wall, "_airWallPtr"), wallSlot) || (bool?)Value(wall, "_enable") != true ||
                !AtSlot(Value(death, "_targetEntity"), enemySlot) ||
                !Links(death, Node("actionList", 89, "PostAudioCue")) ||
                (int?)Node("actionList", 89, "PostAudioCue")["_nextID"] != 90 ||
                !((JArray)Node("actionList", 90, "Split")["_idList"]!).Values<int>().Contains(100) ||
                !AtSlot(Value(release, "_airWallPtr"), wallSlot) || (bool?)Value(release, "_enable") != false)
                throw new InvalidDataException("The Bamboo Grove END, delayed duel and exact enemy-death chain changed.");

            var trigger = ((JArray)script["triggerVolumes"]!).OfType<JArray>().Single(pair => (int?)pair[0] == startSlot)[1];
            var resume = Only(trigger["shapeList"])!;
            var area = Only(script["activeShapeList"])!;
            var enemy = ((JArray)script["enemies"]!).OfType<JArray>().Single(pair => (int?)pair[0] == enemySlot)[1];
            if ((string?)trigger["$type"] != "Beyond_Gameplay_LevelScriptTriggerVolumeDataForLeader" ||
                (int?)trigger["slotId"] != startSlot || (int?)trigger["triggerCountLimit"] != 1 ||
                (bool?)trigger["waitSrvRes"] != false || (int?)resume["shapeType"] != 2 ||
                !JToken.DeepEquals(new JArray(CommVector(resume["position"])), rotation["center"]) ||
                (float?)resume["radius"] != (float?)rotation["radius"] || (int?)area["type"] != 2 ||
                (float?)area["radius"] is not > 0 or > 1000 ||
                (ulong?)enemy["belongLevelScriptId"] != scriptId || (int?)enemy["createState"] != 1 ||
                (int?)enemy["entityType"] != 16 || (int?)enemy["level"] != 15 ||
                (string?)enemy["entityDataIdKey"] != "eny_0093_hshog")
                throw new InvalidDataException("The Bamboo Grove duel entry or scripted Thornboar changed.");

            return new JObject
            {
                ["questId"] = quest, ["scriptId"] = scriptId, ["startSlot"] = startSlot,
                ["activeCenter"] = new JArray(CommVector(area["offset"])), ["activeRadius"] = (float)area["radius"]!,
                ["openEvent"] = (string)Value(first, "_eventName")!, ["spawnEvent"] = (string)Value(second, "_eventName")!,
                ["delayMs"] = (int)(seconds!.Value * 1000),
                ["arrival"] = WulingBambooDuelArrival(json, mission, script, scriptId),
                ["enemy"] = new JObject
                {
                    ["slotId"] = enemySlot, ["templateId"] = (string)enemy["entityDataIdKey"]!,
                    ["createState"] = (int)enemy["createState"]!, ["entityType"] = (int)enemy["entityType"]!,
                    ["level"] = (int)enemy["level"]!, ["position"] = new JArray(CommVector(enemy["position"])),
                    ["rotation"] = new JArray(CommVector(enemy["rotation"])),
                },
            };

            JObject Node(string list, int id, string type) => ((JArray)nodes[list]!).OfType<JObject>()
                .Single(row => (int?)row["_ID"] == id && (string?)row["$type"] == "Beyond_Gameplay_Actions_" + type);
            static bool Links(JToken from, JToken to) => (int?)from["_nextID"] == (int?)to["_ID"];
            static bool AtSlot(JToken? actor, int slot) => (bool?)actor?["useSlotId"] == true && (int?)actor?["slotId"] == slot;
            static bool Reports(JObject node, string name) => (string?)Value(node, "_eventName") == name &&
                (bool?)node["_waitForCallback"] == true && (bool?)node["_useCustomEvent"] == false &&
                (bool?)node["_withEventArgs"] == false && node["_callClientOutputUIDs"]?.Type == JTokenType.Null;
        }
    }
}

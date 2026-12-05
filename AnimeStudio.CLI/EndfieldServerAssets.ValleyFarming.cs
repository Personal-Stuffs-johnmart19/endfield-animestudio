#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject ValleyFarmingIntro(string json, JToken mission, JToken registry, JObject dialogue)
        {
            const string missionId = "f1m10";
            const string levelId = "map01_lv005";
            const string dialog = "dlg_f1m10_1";
            const ulong scriptId = 3400280000;
            const int sceneId = 34;
            var condition = Condition(mission, missionId, 11, 21, "GameConditionServerPlaceHolder");
            if ((string?)condition["uniqueId"] != "011dcabe" || (int?)Value(condition, "_comparer") != 0 ||
                (int?)Value(condition, "_progressToCompare") != 1 || (int?)registry[dialog] is not int wireDialog)
                throw new InvalidDataException("Farming Toils no longer has the authored Weila introduction.");
            var layer = Data(Path.Combine(json, "LevelData", levelId, levelId + "_lv_data_sub_f1m10.json"));
            var brief = ((JArray)layer["levelScriptBriefDataDict"]!).OfType<JArray>()
                .Single(row => (ulong?)row[0] == scriptId)[1];
            if ((string?)layer["sceneId"] != levelId || (int?)layer["levelIdNum"] != sceneId ||
                (int?)brief["levelScriptType"] != 1 || (int?)brief["maxStage"] != 1)
                throw new InvalidDataException("The Valley farm level no longer mounts the Weila introduction.");

            var script = Data(Path.Combine(json, "LevelScriptData", levelId, scriptId + ".json"));
            var map = script["actionMap"]?["dataMap"];
            if ((ulong?)script["scriptId"] != scriptId || (int?)script["startType"] != 1 ||
                (int?)script["endType"] != 1 || map?["headerList"] is not JArray { Count: 1 } headers ||
                map["actionList"] is not JArray { Count: 2 } actions ||
                headers[0] is not JObject enter || actions[0] is not JObject play || actions[1] is not JObject call ||
                (string?)enter["$type"] != "Beyond_Gameplay_Actions_ScriptEvent_OnLeaderEnterTriggerVolume" ||
                (int?)Value(enter, "_triggerSlotIdFilter") is not int slot ||
                (bool?)Value(enter, "_validate") != true || (int?)enter["_nextID"] != (int?)play["_ID"] ||
                (string?)play["$type"] != "Beyond_Gameplay_Actions_StartDialogAction" ||
                (string?)Value(play, "_dialogId") != dialog || (bool?)Value(play, "_shouldWaitForFinish") != true ||
                (int?)play["_nextID"] != (int?)call["_ID"] ||
                (string?)call["$type"] != "Beyond_Gameplay_Actions_CallServer" ||
                (string?)Value(call, "_eventName") is not { Length: > 0 } callback ||
                callback != "#" + (string?)call["_uid"] || (int?)call["_nextID"] != -1 ||
                (bool?)call["_useCustomEvent"] != false || (bool?)call["_withEventArgs"] != false ||
                (bool?)call["_waitForCallback"] != true)
                throw new InvalidDataException("The Valley farm intro must finish Weila's scene before its server callback.");

            var volume = ((JArray)script["triggerVolumes"]!).OfType<JArray>().Single(row => (int?)row[0] == slot)[1];
            if ((string?)volume["$type"] != "Beyond_Gameplay_LevelScriptTriggerVolumeDataForLeader" ||
                (int?)volume["slotId"] != slot || (int?)volume["triggerCountLimit"] != 1 ||
                volume["shapeList"] is not JArray { Count: 1 } shapes ||
                (int?)shapes[0]["shapeType"] != 1 || shapes[0]["position"] is not JObject position ||
                shapes[0]["rotation"] is not JObject rotation || shapes[0]["size"] is not JObject size ||
                (float?)rotation["x"] != 0 || (float?)rotation["z"] != 0 || (float?)rotation["y"] is not float yaw || !float.IsFinite(yaw))
                throw new InvalidDataException("Invalid authored Valley farm intro trigger.");

            var finishes = ((JArray)dialogue["nodes"]!).Where(node =>
                (string?)node["$type"] == "Beyond.Gameplay.DialogTreeFinishNode").ToArray();
            if ((int?)dialogue["derivedData"]?["_dialogType"] != 2 || finishes.Length != 1 ||
                ((int?)finishes[0]["finishId"] ?? 0) != 0 || ((int?)finishes[0]["dialogFinishType"] ?? 0) != 0 ||
                finishes[0]["finishNum"] != null)
                throw new InvalidDataException("Weila's introductory cinematic no longer has its authored finish.");

            var center = new[] { Axis(position, "x"), Axis(position, "y"), Axis(position, "z") };
            var half = new[] { Axis(size, "x") / 2, Axis(size, "y") / 2, Axis(size, "z") / 2 };
            if (half.Any(axis => axis <= 0))
                throw new InvalidDataException("Weila's intro volume has invalid bounds.");
            var result = Objective(missionId, 11, condition);
            result.Add("missionId", missionId);
            result.Add("previousQuestId", "f1m10_q#21");
            result.Add("sceneId", sceneId);
            result.Add("scriptId", scriptId);
            result.Add("callback", callback);
            result.Add("dialogId", wireDialog);
            result.Add("finishId", 0);
            result.Add("center", new JArray(center));
            result.Add("yaw", yaw);
            result.Add("half", new JArray(half));
            return result;
        }

        private static float Axis(JObject vector, string key) => (float?)vector[key] is float axis && float.IsFinite(axis)
            ? axis : throw new InvalidDataException($"Invalid Valley farming trigger axis {key}.");
    }
}

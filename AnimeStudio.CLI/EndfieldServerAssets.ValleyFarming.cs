#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static partial class EndfieldServerAssets
    {
        private static JObject ValleyFarmingPerformance(
            string json, JToken mission, JToken registry, JObject dialogue, int quest, int previous,
            string conditionId, string dialog, ulong scriptId, bool terminal = false)
        {
            const string missionId = "f1m10";
            const string levelId = "map01_lv005";
            const int sceneId = 34;
            var condition = Condition(mission, missionId, quest, previous, "GameConditionServerPlaceHolder");
            if ((string?)condition["uniqueId"] != conditionId || (int?)Value(condition, "_comparer") != 0 ||
                (int?)Value(condition, "_progressToCompare") != 1 || (int?)registry[dialog] is not int wireDialog)
                throw new InvalidDataException($"Farming Toils no longer has the authored Vera performance for q#{quest}.");
            if (terminal && ((string?)((JArray)mission["mainPathQuests"]!).Last != $"{missionId}_q#{quest}" ||
                (string?)mission["rewardId"] != "reward_mission_f1m10"))
                throw new InvalidDataException("The terminal Valley performance no longer concludes Farming Toils.");
            var layer = Data(Path.Combine(json, "LevelData", levelId, levelId + "_lv_data_sub_f1m10.json"));
            var brief = ((JArray)layer["levelScriptBriefDataDict"]!).OfType<JArray>()
                .Single(row => (ulong?)row[0] == scriptId)[1];
            if ((string?)layer["sceneId"] != levelId || (int?)layer["levelIdNum"] != sceneId ||
                (int?)brief["levelScriptType"] != 1 || (int?)brief["maxStage"] != 1)
                throw new InvalidDataException($"The Valley farm level no longer mounts the performance for q#{quest}.");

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
                throw new InvalidDataException("The Valley farm performance must finish Vera's scene before its server callback.");

            var volume = ((JArray)script["triggerVolumes"]!).OfType<JArray>().Single(row => (int?)row[0] == slot)[1];
            if ((string?)volume["$type"] != "Beyond_Gameplay_LevelScriptTriggerVolumeDataForLeader" ||
                (int?)volume["slotId"] != slot || (int?)volume["triggerCountLimit"] != 1 ||
                volume["shapeList"] is not JArray { Count: 1 } shapes ||
                (int?)shapes[0]["shapeType"] != 1 || shapes[0]["position"] is not JObject position ||
                shapes[0]["rotation"] is not JObject rotation || shapes[0]["size"] is not JObject size ||
                (float?)rotation["x"] != 0 || (float?)rotation["z"] != 0 || (float?)rotation["y"] is not float yaw || !float.IsFinite(yaw))
                throw new InvalidDataException("Invalid authored Valley farm performance trigger.");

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
            var result = Objective(missionId, quest, condition);
            result.Add("missionId", missionId);
            result.Add("previousQuestId", $"{missionId}_q#{previous}");
            if (terminal) result.Add("terminal", true);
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

        private static (JObject Submission, JObject Report) ValleyTartpepperSubmission(
            string tables, string gameplay, JToken mission, JToken registry, JToken proxies, JObject graph)
        {
            const string id = "f1m10";
            const string quest = "f1m10_q#19";
            const string previous = "f1m10_q#8";
            const string dialogue = "dlg_f1m10_2";
            const string submitId = "submit_item_gm01m10_1";
            const string proxyId = "weila_map01_f1m1001";
            const string itemId = "item_plant_sp_2";
            const int count = 5;
            var condition = Condition(mission, id, 19, 8, "GameConditionServerPlaceHolder");
            var report = Condition(mission, id, 13, 8, "CheckTalkOptionFinish");
            var proxy = proxies[proxyId];
            var nodes = (JArray)graph["nodes"]!;
            var conditionNode = nodes.Single(row => (string?)row["$type"] == "Beyond.Gameplay.DialogTreeIfNode")["_dialogIfData"]?["condition"];
            var ui = nodes.Single(row => (string?)row["$type"] == "Beyond.Gameplay.DialogTreeOpenUINode")["_actionData"];
            var param = JObject.Parse((string)ui!["param"]!);
            var finishIds = nodes.Where(row => (string?)row["$type"] == "Beyond.Gameplay.DialogTreeFinishNode")
                .Select(row => (int?)row["finishId"] ?? 0).Order().ToArray();
            var data = Read(Path.Combine(tables, "SubmitItem.json"))[submitId];
            var bill = Only(data?["paramData"]);
            var terms = bill?["paramList"] as JArray;
            if ((string?)condition["uniqueId"] != "b1de761e" || (int?)Value(condition, "_comparer") != 0 ||
                (int?)Value(condition, "_progressToCompare") != 1 ||
                (string?)Value(report, "_dialogId") != dialogue || (int?)Value(report, "_finishId") != 1 ||
                (int?)registry[dialogue] is not int dialogId || (int?)proxy?["proxyNumId"] is not int proxyNum ||
                (string?)proxy["placement"]?["levelId"] != "map01_lv005" || (string?)proxy["dialogueVariants"]?[1]?["dialogId"] != dialogue ||
                (string?)conditionNode?["$type"] != "Beyond.Gameplay.CheckQuestState" ||
                (string?)conditionNode["_questId"]?["constValue"] != quest ||
                (int?)conditionNode["_targetQuestState"]?["constValue"] != 3 ||
                (int?)ui["actionEnum"] != 57 || (string?)param["submitId"] != submitId || (string?)param["questId"] != quest ||
                !finishIds.SequenceEqual(new[] { 1, 2 }) || (int?)bill?["type"] != 1 ||
                terms is not { Count: 2 } || (string?)Only(terms[0]["valueStringList"]) != itemId ||
                (int?)Only(terms[1]["valueIntList"]) != count)
                throw new InvalidDataException("Vera's story turn-in no longer matches five Tartpeppers and the authored quest branches.");

            var proxyFile = Path.Combine(gameplay, "NpcProxyTable.json");
            var placement = Pairs(Data(proxyFile)["dataTable"], proxyFile).Single(row => row.Key == proxyId).Value;
            if ((bool?)placement["overrideInteractRange"] != false || (ulong?)placement["subDataParentId"] != 3400280000)
                throw new InvalidDataException("Vera no longer uses the standard conversation range at the Eco-Farm.");
            var at = new JArray(CommVector(placement["position"]));
            var payment = Objective(id, 19, condition);
            payment.Add("missionId", id);
            payment.Add("previousQuestId", previous);
            payment.Add("reportQuestId", "f1m10_q#13");
            payment.Add("sceneId", 34);
            payment.Add("dialogId", dialogId);
            payment.Add("submitId", submitId);
            payment.Add("itemId", itemId);
            payment.Add("count", count);
            payment.Add("position", at);

            var finish = Objective(id, 13, report);
            finish.Add("sceneId", 34);
            finish.Add("dialogId", dialogId);
            finish.Add("proxyId", proxyId);
            finish.Add("proxyNumId", proxyNum);
            finish.Add("slot", 2);
            finish.Add("finishes", new JArray(1));
            return (payment, finish);
        }

        private static float Axis(JObject vector, string key) => (float?)vector[key] is float axis && float.IsFinite(axis)
            ? axis : throw new InvalidDataException($"Invalid Valley farming trigger axis {key}.");
    }
}

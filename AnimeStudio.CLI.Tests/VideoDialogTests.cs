using System;
using System.IO;
using System.Linq;
using AnimeStudio.CLI;
using Newtonsoft.Json.Linq;

/// <summary>Dialog videos: the soundtrack is what the dialog Timeline plays during the video clip, on the video's clock.</summary>
internal static class VideoDialogTests
{
    public static void Run()
    {
        var root = Path.Combine(Path.GetTempPath(), "animestudio-dialog-" + Guid.NewGuid().ToString("N"));
        try
        {
            const string dialog = "assets/beyond/dynamicassets/gameplay/dialog/timeline/dlgtl_t_sub_1";
            Write(root, 1, dialog + "/playable/dlgtl_t_sub_1_actor.playable", new JObject { ["m_Name"] = "BeyondFMVPlayableAsset", ["fmvId"] = "cs_video_dlg_t" });
            Write(root, 2, dialog + "/playable/dlgtl_t_sub_1_actor.playable", Track("Beyond FMV Track", Clip(1, 56.1, 5.2, 0)));
            Write(root, 10, dialog + "/playable/dlgtl_t_sub_1_audio.playable", new JObject { ["m_Name"] = "AudioDlgEventPlayable", ["_audioEventKey"] = "au_sfx_flashback", ["_stopEventAtClipEnd"] = 1 });
            Write(root, 11, dialog + "/playable/dlgtl_t_sub_1_audio.playable", new JObject { ["m_Name"] = "AudioMusicPlayable", ["_audioEventKey"] = "au_music_b", ["musicActionType"] = 0 });
            Write(root, 12, dialog + "/playable/dlgtl_t_sub_1_audio.playable", new JObject { ["m_Name"] = "AudioDlgEventPlayable", ["_audioEventKey"] = "au_sfx_later" });
            Write(root, 13, dialog + "/playable/dlgtl_t_sub_1_audio.playable", new JObject { ["m_Name"] = "AudioDlgEventPlayable", ["_audioEventKey"] = "au_sfx_muted" });
            Write(root, 14, dialog + "/playable/dlgtl_t_sub_1_audio.playable", new JObject { ["m_Name"] = "AudioMusicPlayable", ["_audioEventKey"] = "au_music_bed", ["musicActionType"] = 0 });
            Write(root, 15, dialog + "/playable/dlgtl_t_sub_1_audio.playable", new JObject { ["m_Name"] = "AudioDlgEventPlayable", ["_audioEventKey"] = "au_sfx_ended", ["_stopEventAtClipEnd"] = 1 });
            Write(root, 3, dialog + "/playable/dlgtl_t_sub_1_audio.playable", Track("Audio Track", Clip(10, 55.8, 7.1, 0), Clip(12, 70, 2, 0)));
            Write(root, 4, dialog + "/playable/dlgtl_t_sub_1_audio.playable", Track("Audio Track (7)", Clip(11, 58, 3, 0.5), Clip(14, 40, 5, 0), Clip(15, 41, 5, 0)));
            var muted = Track("Audio Track (2)", Clip(13, 57, 1, 0));
            muted["m_Muted"] = 1;
            Write(root, 5, dialog + "/playable/dlgtl_t_sub_1_audio.playable", muted);
            Write(root, 20, dialog + "/playable/dlgtl_t_sub_1_actor.playable", new JObject { ["m_Name"] = "DialogLipSyncPlayableAsset", ["playVoice"] = 1, ["_trunkId"] = "dlg_t_008" });
            // Some tracks are stored in the dialog prefab rather than under playable/.
            Write(root, 6, "assets/beyond/dynamicassets/gameplay/dialog/timeline/dlgtl_t_sub_1.prefab", Track("Dialog Trunk Track", Clip(20, 50.1, 12.4, 0)));

            var catalog = new EndfieldVideoExport.FmvCatalog();
            catalog.LoadDialogs(root);
            Expect(catalog.Has("cs_video_dlg_t"), "a video played by a dialog is known");
            var clips = catalog.DialogClipsOf("cs_video_dlg_t")!;
            Expect(clips.Count == 4, $"four sounds may play during the video; muted, later and already stopped ones do not (got {clips.Count})");
            var voice = clips.Single(c => c.Kind == "trunk");
            Expect(voice.Key == "dlg_t_008" && voice.Start == 0 && Math.Abs(voice.ClipIn - 6.0) < 1e-9 && Math.Abs(voice.Duration - 6.4) < 1e-9,
                "a voiced line that started before the video continues from its point at the video's start");
            var flashback = clips.Single(c => c.Key == "au_sfx_flashback");
            Expect(flashback.Start == 0 && Math.Abs(flashback.ClipIn - 0.3) < 1e-9 && flashback.StopAtEnd, "an earlier sound is trimmed to the video start");
            var bed = clips.Single(c => c.Key == "au_music_bed");
            Expect(bed.Start == 0 && Math.Abs(bed.ClipIn - 16.1) < 1e-9, "music started earlier keeps playing from its point at the video start");
            var music = clips.Single(c => c.Key == "au_music_b");
            Expect(Math.Abs(music.Start - 1.9) < 1e-9 && music.ClipIn == 0.5, "a later sound keeps its offset on the video clock");
            Console.WriteLine("Dialog video soundtrack fixtures passed");
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private static JObject Track(string name, params JObject[] clips) => new() { ["m_Name"] = name, ["m_Muted"] = 0, ["m_Clips"] = new JArray(clips) };

    private static JObject Clip(long asset, double start, double duration, double clipIn) => new()
    {
        ["m_Start"] = start, ["m_Duration"] = duration, ["m_ClipIn"] = clipIn, ["m_Asset"] = new JObject { ["m_FileID"] = 0, ["m_PathID"] = asset },
    };

    private static void Write(string root, long pathId, string container, JObject doc)
    {
        doc["$animestudio"] = new JObject { ["pathId"] = pathId, ["container"] = container };
        var folder = Path.Combine(root, "block", "chunk.chk", "MonoBehaviour");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, $"doc_p{pathId:X16}.json"), doc.ToString());
    }

    private static void Expect(bool condition, string what)
    {
        if (!condition)
            throw new InvalidDataException("Dialog video soundtrack: " + what);
    }
}

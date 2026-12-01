#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AnimeStudio.Endfield;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    /// <summary>
    /// <c>export-videos</c>: the game's videos with their soundtrack. Endfield's USM videos carry no audio; a cutscene's
    /// sound is a Timeline per voice language (I18NSingleFMVSubtitleConfig) whose clips post Wwise events (voice,
    /// effects, music states) and dialog voice lines. This command reads those Timelines from the bundle export,
    /// resolves every event to its media in the language's banks, decodes them with vgmstream, mixes them at their
    /// clip times with ffmpeg and muxes the untouched video stream with one audio track per selected language.
    /// </summary>
    internal static class EndfieldVideoExport
    {
        internal const string Command = "export-videos";

        internal const string Help = """
            Usage: AnimeStudio.CLI.exe export-videos <DECOMPILE_OUTPUT> -o <OUTPUT> [OPTIONS]

            Export the videos of a decompile-game output (steps vfs and assets) with their soundtrack in one or more
            voice languages. The video stream is copied untouched; each language becomes its own audio track.

            Options:
              -o, --output <OUTPUT>        Output folder (required unless --list).
                  --languages <LIST>       chinese,english,japanese,korean (or cn,en,jp,ko). Default: all four.
                  --videos <REGEX>         Only videos whose path matches the regex (repeatable).
                  --video-list <FILE>      Only the videos listed in FILE, one path per line as --list prints it.
                  --container <mkv|mp4>    Audio is lossless in both: FLAC in mkv (default), ALAC in mp4.
                  --upscale <HEIGHT>       Optional: upscale videos shorter than HEIGHT lines (2160 for 4K) with Lanczos and
                                           encode them losslessly (x265 lossless, 10-bit), so the upscaled frames are kept
                                           exactly; expect very large files and slow encoding. The game ships cutscenes at 1080 lines; without
                                           this option the original stream is copied untouched, which is its best quality.
                  --list                   Print one JSON line per video: path, cutscene id, languages with a soundtrack.
            Requires vgmstream (ANIMESTUDIO_VGMSTREAM_CLI) and ffmpeg (PATH or ANIMESTUDIO_FFMPEG).
            """;

        internal sealed record Language(string Name, int AudioLang, string Code, string Iso, string Title);

        internal static readonly Language[] Languages =
        {
            new("chinese", 0, "cn", "zho", "Chinese"),
            new("english", 1, "en", "eng", "English"),
            new("japanese", 2, "jp", "jpn", "Japanese"),
            new("korean", 3, "ko", "kor", "Korean"),
        };

        internal static Language ParseLanguage(string value) =>
            Languages.FirstOrDefault(l => value.Equals(l.Name, StringComparison.OrdinalIgnoreCase) || value.Equals(l.Code, StringComparison.OrdinalIgnoreCase)
                                          || value.Equals(l.Iso, StringComparison.OrdinalIgnoreCase) || (l.Code == "jp" && value.Equals("ja", StringComparison.OrdinalIgnoreCase))
                                          || (l.Code == "cn" && value.Equals("zh", StringComparison.OrdinalIgnoreCase)) || (l.Code == "ko" && value.Equals("kr", StringComparison.OrdinalIgnoreCase)))
            ?? throw new ArgumentException($"Unknown language '{value}'; use chinese, english, japanese or korean.");

        public static int Run(string[] args)
        {
            string? source = null, output = null;
            var languages = Languages.ToList();
            var filters = new List<Regex>();
            HashSet<string>? chosen = null;
            var container = "mkv";
            var list = false;
            int? upscale = null;
            for (var i = 1; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "-o":
                    case "--output":
                        output = Next(args, ref i);
                        break;
                    case "--languages":
                        languages = Next(args, ref i).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(ParseLanguage).Distinct().ToList();
                        if (languages.Count == 0)
                            throw new ArgumentException("Select at least one language.");
                        break;
                    case "--videos":
                        filters.Add(new Regex(Next(args, ref i), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
                        break;
                    case "--video-list":
                        chosen = File.ReadAllLines(Next(args, ref i)).Select(l => l.Trim().Replace('\\', '/')).Where(l => l.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
                        break;
                    case "--container":
                        container = Next(args, ref i).ToLowerInvariant();
                        if (container is not ("mkv" or "mp4"))
                            throw new ArgumentException("--container is mkv or mp4.");
                        break;
                    case "--upscale":
                        if (!int.TryParse(Next(args, ref i), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var height) || height is < 240 or > 8640 || height % 2 != 0)
                            throw new ArgumentException("--upscale is an even height in lines, for example 2160.");
                        upscale = height;
                        break;
                    case "--list":
                        list = true;
                        break;
                    default:
                        if (args[i].StartsWith('-') || source != null)
                            throw new ArgumentException($"Unexpected argument '{args[i]}'.");
                        source = args[i];
                        break;
                }
            }
            if (source == null || !Directory.Exists(Path.Combine(source, "vfs", "Video")))
                throw new ArgumentException("Give a decompile-game output folder that contains vfs/Video.");
            source = Path.GetFullPath(source);
            var videos = FindVideos(source).Where(v => (filters.Count == 0 || filters.Any(f => f.IsMatch(v.Relative))) && (chosen == null || chosen.Contains(v.Relative))).ToList();
            if (!list && videos.Count == 0)
                throw new ArgumentException("No exported videos match the selection. Use --list to check the video paths.");
            // The soundtrack Timelines come from the bundles; collect them directly unless the asset export already has them.
            EndfieldDecompileGame.PrepareFmvTimelines(source, Console.Out);
            var catalog = FmvCatalog.Load(source, Console.Out);

            if (list)
            {
                foreach (var video in videos)
                {
                    var languagesWithAudio = catalog.Has(video.FmvId) ? Languages.Where(l => catalog.TimelineOf(video.FmvId, l.AudioLang) != null || catalog.DialogClipsOf(video.FmvId) != null).Select(l => l.Name).ToArray() : Array.Empty<string>();
                    Console.WriteLine(JsonConvert.SerializeObject(new { path = video.Relative, fmvId = video.FmvId, languages = languagesWithAudio }));
                }
                return 0;
            }
            if (output == null)
                throw new ArgumentException("Give the output folder with -o.");
            output = Path.GetFullPath(output);
            var ffmpeg = EndfieldUsmConverter.ResolveFfmpeg() ?? throw new FileNotFoundException(EndfieldUsmConverter.FfmpegMissingMessage);
            var vgmstream = EndfieldVgmstreamConverter.CreateDefault();
            Console.WriteLine("[videos] indexing Wwise banks");
            var wwise = EndfieldWwiseIndex.Load(Path.Combine(source, "vfs"));
            var dialog = LoadDialog(source);
            var exporter = new Exporter(output, ffmpeg, vgmstream, wwise, dialog, catalog, languages, container, upscale);
            Directory.CreateDirectory(output);
            var failures = 0;
            using var report = new StreamWriter(Path.Combine(output, "videos-report.jsonl"), false, new UTF8Encoding(false));
            for (var i = 0; i < videos.Count; i++)
            {
                Console.WriteLine($"[progress] videos {i} {videos.Count}");
                var row = exporter.Export(videos[i]);
                if ((string?)row["status"] == "failed")
                    failures++;
                report.WriteLine(row.ToString(Formatting.None));
                report.Flush();
            }
            Console.WriteLine($"[progress] videos {videos.Count} {videos.Count}");
            Console.WriteLine($"[videos] {videos.Count} videos written to {output}; {failures} failed. See videos-report.jsonl.");
            exporter.Dispose();
            return failures > 0 ? 2 : 0;
        }

        private static string Next(string[] args, ref int i) =>
            ++i < args.Length ? args[i] : throw new ArgumentException($"{args[i - 1]} needs a value.");

        internal sealed record Video(string Path, string Relative, string FmvId);

        private static IEnumerable<Video> FindVideos(string source)
        {
            var root = System.IO.Path.Combine(source, "vfs", "Video");
            return Directory.EnumerateFiles(root, "*.mp4", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
                .Select(p => new Video(p, System.IO.Path.GetRelativePath(root, p).Replace('\\', '/'), System.IO.Path.GetFileNameWithoutExtension(p)));
        }

        /// <summary>AudioDialog key (FNV-1 32 of the lowercase file name) to its voice path.</summary>
        private static Dictionary<string, string> LoadDialog(string source)
        {
            var path = Directory.EnumerateFiles(System.IO.Path.Combine(source, "vfs"), "AudioDialog.json", SearchOption.AllDirectories).FirstOrDefault();
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            if (path == null)
                return map;
            foreach (var (key, value) in JObject.Parse(File.ReadAllText(path)))
                if ((string?)value?["path"] is { Length: > 0 } voice)
                    map[key] = voice;
            return map;
        }

        /// <summary>The subtitle and audio Timelines of every cutscene, read from the bundle export's MonoBehaviour JSON.</summary>
        internal sealed class FmvCatalog
        {
            private static readonly Regex ContainerLine = new("\"container\":\\s*\"([^\"]*)\"", RegexOptions.CultureInvariant);
            private readonly Dictionary<long, JObject> _docs = new();
            private readonly Dictionary<string, Dictionary<int, long>> _configs = new(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<long, List<JObject>> _tracksByParent = new();
            // Soundtrack Timelines named <video>_Others_AU_<CN|EN|JP|KO|KR>, for videos whose config lacks a language or is empty.
            private readonly Dictionary<(string FmvId, int AudioLang), long> _named = new();
            private static readonly Regex NamedTimeline = new(@"^(?<prefix>[mf]_cutscene_|)(?<id>.+)_Others_AU_(?<lang>CN|EN|JP|KO|KR)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

            public static FmvCatalog Load(string source, TextWriter log)
            {
                var catalog = new FmvCatalog();
                var assets = System.IO.Path.Combine(source, "assets");
                var collected = System.IO.Path.Combine(source, "_decompile", EndfieldDecompileGame.FmvTimelinesFolder);
                var cachePath = System.IO.Path.Combine(source, "_decompile", "fmv-timelines.json");
                var roots = new[] { assets, collected }.Where(Directory.Exists).ToList();
                var marker = roots.Sum(root => Directory.EnumerateFiles(root, ".done", SearchOption.AllDirectories).Count());
                List<string> files;
                if (File.Exists(cachePath) && JObject.Parse(File.ReadAllText(cachePath)) is { } cache && (int?)cache["chunks"] == marker)
                    files = cache["files"]!.Select(f => System.IO.Path.Combine(source, (string)f!)).Where(File.Exists).ToList();
                else
                {
                    log.WriteLine("[videos] indexing cutscene Timelines in the bundle export");
                    files = new List<string>();
                    foreach (var root in roots)
                        foreach (var directory in Directory.EnumerateDirectories(root, "MonoBehaviour", SearchOption.AllDirectories))
                            foreach (var file in Directory.EnumerateFiles(directory, "*.json"))
                                if (ReadContainer(file) is { } container && container.Contains("/gamedata/subtitle/", StringComparison.Ordinal))
                                    files.Add(file);
                    files.Sort(StringComparer.Ordinal);
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(cachePath)!);
                    File.WriteAllText(cachePath, new JObject
                    {
                        ["chunks"] = marker,
                        ["files"] = new JArray(files.Select(f => System.IO.Path.GetRelativePath(source, f).Replace('\\', '/'))),
                    }.ToString(Formatting.Indented));
                }
                foreach (var file in files)
                    catalog.Add(JObject.Parse(File.ReadAllText(file)));
                catalog.LoadDialogs(System.IO.Path.Combine(source, "_decompile", EndfieldDecompileGame.FmvDialogFolder),
                    System.IO.Path.Combine(source, "_decompile", EndfieldDecompileGame.FmvCutsceneFolder));
                log.WriteLine($"[videos] {catalog._configs.Count} cutscenes with audio Timelines and {catalog._dialogClips.Count} videos played in dialogs ({marker} bundle chunks read)");
                return catalog;
            }

            private static string? ReadContainer(string file)
            {
                var buffer = new char[4096];
                using var reader = new StreamReader(file, Encoding.UTF8);
                var read = reader.ReadBlock(buffer, 0, buffer.Length);
                var match = ContainerLine.Match(new string(buffer, 0, read));
                return match.Success ? match.Groups[1].Value : null;
            }

            private void Add(JObject doc)
            {
                var pathId = (long?)doc["$animestudio"]?["pathId"];
                if (pathId == null)
                    return;
                _docs[pathId.Value] = doc;
                if (doc["m_Clips"] == null && (string?)doc["m_Name"] is { } name && NamedTimeline.Match(name) is { Success: true } named)
                {
                    var audioLang = named.Groups["lang"].Value.ToUpperInvariant() switch { "CN" => 0, "EN" => 1, "JP" => 2, _ => 3 };
                    // m_cutscene_<id> is the male-protagonist variant of the cs_video_<id> video.
                    var id = named.Groups["prefix"].Length > 0 ? named.Groups["prefix"].Value[..2] + "cs_video_" + named.Groups["id"].Value : named.Groups["id"].Value;
                    _named[(id, audioLang)] = pathId.Value;
                    if (named.Groups["prefix"].Length > 0)
                        _named.TryAdd(("cs_video_" + named.Groups["id"].Value, audioLang), pathId.Value);
                }
                if (doc["m_Clips"] is JArray && (long?)doc["m_Parent"]?["m_PathID"] is { } parent and not 0)
                {
                    if (!_tracksByParent.TryGetValue(parent, out var tracks))
                        _tracksByParent[parent] = tracks = new List<JObject>();
                    tracks.Add(doc);
                }
                if ((string?)doc["fmvId"] is { Length: > 0 } fmvId && doc["config"] is JObject config)
                {
                    var byLanguage = new Dictionary<int, long>();
                    if ((long?)config["defaultPlayable"]?["m_PathID"] is { } fallback and not 0)
                        byLanguage[-1] = fallback;
                    if (config["audioLangKey2SubtitleTrack"] is JObject map && map["_keys"] is JArray keys && map["_values"] is JArray values)
                        for (var i = 0; i < Math.Min(keys.Count, values.Count); i++)
                            if ((long?)values[i]["m_PathID"] is { } timeline and not 0)
                                byLanguage[(int)keys[i]] = timeline;
                    _configs[fmvId] = byLanguage;
                }
            }

            public bool Has(string fmvId) => _configs.ContainsKey(fmvId) || _dialogClips.ContainsKey(fmvId) || Languages.Any(l => _named.ContainsKey((fmvId, l.AudioLang)));

            // Videos played by a dialog Timeline: the sounds and voiced lines that play during the video clip, on the video's clock.
            private readonly Dictionary<string, List<Clip>> _dialogClips = new(StringComparer.OrdinalIgnoreCase);
            private static readonly Regex DialogName = new(@"/dialog/timeline/([^/]+?)(?:\.prefab|\.playable)?(?:/|$)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

            public List<Clip>? DialogClipsOf(string fmvId) => _dialogClips.TryGetValue(fmvId, out var clips) ? clips : null;

            /// <summary>
            /// Reads the dialog Timeline objects collected per chunk. A dialog plays a video from a Beyond FMV track and its
            /// sounds and voice from the audio and dialog tracks of the same dialog (all sub-Timelines share the dialog's
            /// clock), so the video's soundtrack is every unmuted sound or voiced line overlapping the video clip.
            /// </summary>
            internal void LoadDialogs(params string[] roots)
            {
                var docs = new Dictionary<long, (JObject Doc, string Dialog)>();
                foreach (var root in roots.Where(Directory.Exists))
                    foreach (var file in Directory.EnumerateDirectories(root, "MonoBehaviour", SearchOption.AllDirectories).SelectMany(d => Directory.EnumerateFiles(d, "*.json")))
                    {
                        var doc = JObject.Parse(File.ReadAllText(file));
                        if ((long?)doc["$animestudio"]?["pathId"] is not { } id)
                            continue;
                        // The dialog (dlgtl_<id>_sub_N): its sub-Timelines are under <dialog>/playable/, some tracks in <dialog>.prefab.
                        // A bundle without container paths (a protagonist variant of a dialog's actor) is grouped by its serialized file.
                        var container = (string?)doc["$animestudio"]?["container"] ?? "";
                        var dialog = DialogName.Match(container);
                        // The same object can be exported by both passes; the copy with its dialog container path wins.
                        if (!dialog.Success && docs.ContainsKey(id))
                            continue;
                        docs[id] = (doc, dialog.Success ? dialog.Groups[1].Value : (string?)doc["$animestudio"]?["sourceFile"] ?? container);
                    }
                var tracks = docs.Values.Where(d => d.Doc["m_Clips"] is JArray && (int?)d.Doc["m_Muted"] != 1).GroupBy(d => d.Dialog)
                    .ToDictionary(g => g.Key, g => g.Select(d => d.Doc).ToList(), StringComparer.Ordinal);

                List<Clip> Collect(List<JObject> groupTracks, double windowStart, double windowEnd, double videoZero, string fmvId)
                {
                    var clips = new List<Clip>();
                    foreach (var track in groupTracks)
                        foreach (var clip in (JArray)track["m_Clips"]!)
                        {
                            if ((long?)clip["m_Asset"]?["m_PathID"] is not { } assetId || !docs.TryGetValue(assetId, out var sound))
                                continue;
                            var start = (double?)clip["m_Start"] ?? 0;
                            var duration = (double?)clip["m_Duration"] ?? 0;
                            // A sound that does not stop at its clip end (music, one-shot effects) may still play during the video;
                            // placing it skips what has already ended.
                            var stopsAtEnd = (int?)sound.Doc["_stopEventAtClipEnd"] == 1 || sound.Doc["_trunkId"] != null;
                            if (start >= windowEnd || stopsAtEnd && start + duration <= windowStart)
                                continue;
                            var clipIn = (double?)clip["m_ClipIn"] ?? 0;
                            var onVideo = start - videoZero;
                            if (onVideo < 0)
                            {
                                clipIn -= onVideo;
                                duration += onVideo;
                                onVideo = 0;
                            }
                            var name = (string?)track["m_Name"] ?? "";
                            if ((string?)sound.Doc["_audioEventKey"] is { Length: > 0 } eventKey)
                                clips.Add(new Clip(sound.Doc["musicActionType"] != null ? "music" : "event", eventKey, onVideo, duration, clipIn,
                                    (int?)sound.Doc["_stopEventAtClipEnd"] == 1, name));
                            else if ((int?)sound.Doc["playVoice"] == 1 && (string?)sound.Doc["_trunkId"] is { Length: > 0 } trunk)
                                // The protagonist variant (f_/m_ video) picks the line's _f/_m recording where the line has both.
                                clips.Add(new Clip("trunk", fmvId.StartsWith("f_", StringComparison.Ordinal) ? trunk + "|f" : fmvId.StartsWith("m_", StringComparison.Ordinal) ? trunk + "|m" : trunk,
                                    onVideo, duration, clipIn, true, name));
                        }
                    return clips;
                }

                foreach (var (fmvAssetId, (asset, dialog)) in docs)
                {
                    if ((string?)asset["fmvId"] is not { Length: > 0 } fmvId || !tracks.TryGetValue(dialog, out var dialogTracks))
                        continue;
                    var videoClip = dialogTracks.SelectMany(t => (JArray)t["m_Clips"]!).FirstOrDefault(c => (long?)c["m_Asset"]?["m_PathID"] == fmvAssetId);
                    if (videoClip == null)
                        continue;
                    var windowStart = (double?)videoClip["m_Start"] ?? 0;
                    var windowEnd = windowStart + ((double?)videoClip["m_Duration"] ?? 0);
                    var videoZero = windowStart - ((double?)videoClip["m_ClipIn"] ?? 0);
                    var clips = Collect(dialogTracks, windowStart, windowEnd, videoZero, fmvId);
                    // A protagonist variant's actor bundle holds only the video clip; the sound is in the dialog the video is
                    // named after ([mf]_cs_video_<base><letter> plays in dlgtl_<base>_sub_N), on the same clock.
                    if (clips.Count == 0 && VideoBase.Match(fmvId) is { Success: true } match)
                        foreach (var (key, other) in tracks)
                            if (key.StartsWith("dlgtl_" + match.Groups["base"].Value + "_sub_", StringComparison.OrdinalIgnoreCase) &&
                                Collect(other, windowStart, windowEnd, videoZero, fmvId) is { Count: > 0 } found && found.Count > clips.Count)
                                clips = found;
                    // A video reused by several dialogs keeps the dialog with the most sound.
                    if (clips.Count > 0 && (!_dialogClips.TryGetValue(fmvId, out var existing) || existing.Count < clips.Count))
                        _dialogClips[fmvId] = clips.OrderBy(c => c.Start).ThenBy(c => c.Key, StringComparer.Ordinal).ToList();
                }
            }

            private static readonly Regex VideoBase = new(@"^(?:[mf]_)?cs_video_(?:dlg_)?(?<base>.+?)(?:[a-z]|_\d\d)?$", RegexOptions.CultureInvariant);

            // A Timeline is present when its tracks are; the TimelineAsset object itself carries no audio.
            private bool Present(long timeline) => _tracksByParent.ContainsKey(timeline) || _docs.ContainsKey(timeline);

            /// <summary>
            /// The language's Timeline from the video's config, else the Timeline named for the video and language, else the
            /// config's default, else the video's Chinese (default) Timeline.
            /// </summary>
            public long? TimelineOf(string fmvId, int audioLang)
            {
                _configs.TryGetValue(fmvId, out var map);
                if (map != null && map.TryGetValue(audioLang, out var own) && Present(own))
                    return own;
                if (_named.TryGetValue((fmvId, audioLang), out var named) && Present(named))
                    return named;
                if (map != null && map.TryGetValue(-1, out var fallback) && Present(fallback))
                    return fallback;
                return _named.TryGetValue((fmvId, 0), out var chinese) && Present(chinese) ? chinese : null;
            }

            internal sealed record Clip(string Kind, string Key, double Start, double Duration, double ClipIn, bool StopAtEnd, string Track);

            /// <summary>The audio clips of a Timeline, through group tracks, without muted tracks.</summary>
            public List<Clip> ClipsOf(long timeline)
            {
                var clips = new List<Clip>();
                var pending = new Queue<long>(new[] { timeline });
                var seen = new HashSet<long>();
                while (pending.Count > 0)
                {
                    var parent = pending.Dequeue();
                    if (!seen.Add(parent) || !_tracksByParent.TryGetValue(parent, out var tracks))
                        continue;
                    foreach (var track in tracks)
                    {
                        if ((int?)track["m_Muted"] == 1)
                            continue;
                        var trackId = (long)track["$animestudio"]!["pathId"]!;
                        pending.Enqueue(trackId);
                        foreach (var clip in (JArray)track["m_Clips"]!)
                        {
                            if ((long?)clip["m_Asset"]?["m_PathID"] is not { } assetId || !_docs.TryGetValue(assetId, out var asset))
                                continue;
                            var start = (double?)clip["m_Start"] ?? 0;
                            var duration = (double?)clip["m_Duration"] ?? 0;
                            var clipIn = (double?)clip["m_ClipIn"] ?? 0;
                            var name = (string?)track["m_Name"] ?? "";
                            if ((string?)asset["_audioEventKey"] is { Length: > 0 } eventKey)
                                clips.Add(new Clip(asset["musicActionType"] != null ? "music" : "event", eventKey, start, duration, clipIn,
                                    (int?)asset["_stopEventAtClipEnd"] == 1, name));
                            else if ((string?)asset["_dialogVoiceAudioId"] is { Length: > 0 } voiceId)
                                clips.Add(new Clip("voice", voiceId, start, duration, clipIn, true, name));
                        }
                    }
                }
                return clips.OrderBy(c => c.Start).ThenBy(c => c.Key, StringComparer.Ordinal).ToList();
            }
        }

        private sealed class Exporter : IDisposable
        {
            private readonly string _output;
            private readonly string _ffmpeg;
            private readonly EndfieldVgmstreamConverter _vgmstream;
            private readonly EndfieldWwiseIndex _wwise;
            private readonly Dictionary<string, string> _dialog;
            private readonly Dictionary<string, string> _dialogByName;
            private readonly FmvCatalog _catalog;
            private readonly List<Language> _languages;
            private readonly string _container;
            private readonly int? _upscale;
            private readonly string _cache;
            private readonly Dictionary<string, string> _decoded = new(StringComparer.Ordinal);

            public Exporter(string output, string ffmpeg, EndfieldVgmstreamConverter vgmstream, EndfieldWwiseIndex wwise, Dictionary<string, string> dialog,
                FmvCatalog catalog, List<Language> languages, string container, int? upscale)
            {
                _output = output;
                _ffmpeg = ffmpeg;
                _vgmstream = vgmstream;
                _wwise = wwise;
                _dialog = dialog;
                _dialogByName = dialog.Values.GroupBy(v => System.IO.Path.GetFileNameWithoutExtension(v), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
                _catalog = catalog;
                _languages = languages;
                _container = container;
                _upscale = upscale;
                _cache = System.IO.Path.Combine(output, ".audio-cache");
                Directory.CreateDirectory(_cache);
            }

            public void Dispose()
            {
                try { Directory.Delete(_cache, recursive: true); }
                catch (IOException) { /* a decoder may still hold a file; the next run reuses or replaces it */ }
            }

            private sealed record Placed(string Wav, double Start, double Offset, double? Length, double GainDb = 0);

            public JObject Export(Video video)
            {
                var target = System.IO.Path.Combine(_output, System.IO.Path.ChangeExtension(video.Relative, _container));
                var row = new JObject { ["video"] = video.Relative, ["fmvId"] = video.FmvId, ["output"] = System.IO.Path.GetRelativePath(_output, target).Replace('\\', '/') };
                var tracks = new List<(Language Language, string File)>();
                var languageRows = new JObject();
                var work = System.IO.Path.Combine(_cache, "mix");
                Directory.CreateDirectory(work);
                try
                {
                    foreach (var language in _languages)
                    {
                        var info = new JObject();
                        languageRows[language.Name] = info;
                        var clips = _catalog.TimelineOf(video.FmvId, language.AudioLang) is { } timeline ? _catalog.ClipsOf(timeline) : _catalog.DialogClipsOf(video.FmvId);
                        if (clips == null)
                        {
                            info["status"] = "no-timeline";
                            continue;
                        }
                        var placed = new List<Placed>();
                        var notes = new List<string>();
                        foreach (var clip in clips)
                            placed.AddRange(Place(clip, language, notes));
                        info["clips"] = new JArray(clips.Select(c => string.Create(CultureInfo.InvariantCulture, $"{c.Start:0.###}s {c.Kind} {c.Key}")));
                        info["sounds"] = new JArray(placed.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Start:0.###}s {System.IO.Path.GetFileNameWithoutExtension(p.Wav)} {p.GainDb:+0.#;-0.#;0} dB from {p.Offset:0.###}s") + (p.Length is { } l ? string.Create(CultureInfo.InvariantCulture, $" for {l:0.###}s") : "")));
                        if (notes.Count > 0)
                            info["notes"] = new JArray(notes.Distinct());
                        if (placed.Count == 0)
                        {
                            info["status"] = "silent";
                            continue;
                        }
                        var mix = System.IO.Path.Combine(work, $"{language.Code}.flac");
                        Mix(placed, mix);
                        tracks.Add((language, mix));
                        info["status"] = "mixed";
                    }
                    row["languages"] = languageRows;
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
                    Mux(video.Path, tracks, target);
                    row["audioTracks"] = new JArray(tracks.Select(t => t.Language.Name));
                    row["status"] = tracks.Count > 0 ? "ok" : _catalog.Has(video.FmvId) ? "silent" : "no-audio-timeline";
                    Console.WriteLine($"[videos] {video.Relative}: {(tracks.Count > 0 ? string.Join(", ", tracks.Select(t => t.Language.Title)) : "no soundtrack resolved from this export")}");
                }
                catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    row["status"] = "failed";
                    row["error"] = e.Message;
                    Console.Error.WriteLine($"[videos] {video.Relative}: {e.Message}");
                }
                finally
                {
                    foreach (var file in Directory.EnumerateFiles(work))
                        File.Delete(file);
                }
                return row;
            }

            /// <summary>Where each sound of a clip plays on the video timeline.</summary>
            private IEnumerable<Placed> Place(FmvCatalog.Clip clip, Language language, List<string> notes)
            {
                var end = clip.Start + clip.Duration;
                if (clip.Kind is "voice" or "trunk")
                {
                    // A dialog line (trunk) is voiced by au_<trunk id> in the AudioDialog table.
                    string? path = null;
                    var found = clip.Kind == "voice" ? _dialog.TryGetValue(clip.Key, out path) : TrunkVoice(clip.Key, out path);
                    if (!found || _wwise.FindVoice(path!, language.Name) is not { } voice)
                    {
                        notes.Add($"voice line {clip.Key} is not in the {language.Name} voice data");
                        yield break;
                    }
                    yield return new Placed(Decode(voice), clip.Start, clip.ClipIn, clip.Duration);
                    yield break;
                }
                var resolution = _wwise.ResolveEvent(clip.Key, language.Name);
                notes.AddRange(resolution.Notes);
                foreach (var playback in resolution.Playbacks)
                {
                    var start = clip.Start + playback.DelaySeconds - clip.ClipIn;
                    var offset = playback.SourceOffsetSeconds;
                    double? length = playback.DurationSeconds;
                    if (start < clip.Start)
                    {
                        var skipped = clip.Start - start;
                        offset += skipped;
                        length -= skipped;
                        start = clip.Start;
                    }
                    if (clip.StopAtEnd)
                        length = Math.Min(length ?? double.MaxValue, end - start);
                    if (length is <= 0)
                        continue;
                    yield return new Placed(Decode(playback.Media), start, offset, length, playback.GainDb);
                }
            }

            /// <summary>The AudioDialog path of a dialog line: au_&lt;trunk&gt;, else its _f/_m recording (the video's variant first).</summary>
            private bool TrunkVoice(string key, out string? path)
            {
                var parts = key.Split('|');
                var name = "au_" + parts[0];
                var variants = parts.Length > 1 ? new[] { "", "_" + parts[1], parts[1] == "f" ? "_m" : "_f" } : new[] { "", "_m", "_f" };
                foreach (var variant in variants)
                    if (_dialogByName.TryGetValue(name + variant, out path))
                        return true;
                path = null;
                return false;
            }

            private string Decode(EndfieldWwiseMedia media)
            {
                var key = $"{media.Language ?? "shared"}-{media.MediaId}";
                if (_decoded.TryGetValue(key, out var wav))
                    return wav;
                wav = System.IO.Path.Combine(_cache, key + ".wav");
                if (!File.Exists(wav))
                {
                    var wem = System.IO.Path.Combine(_cache, key + ".wem");
                    media.WriteTo(wem);
                    _vgmstream.ConvertBytes(File.ReadAllBytes(wem), wav);
                    File.Delete(wem);
                }
                _decoded[key] = wav;
                return wav;
            }

            /// <summary>Places every sound at its time and sums them (no normalisation, like the game's mixer) into one FLAC track.</summary>
            private void Mix(List<Placed> placed, string output)
            {
                var script = new StringBuilder();
                var arguments = new List<string> { "-y", "-loglevel", "error" };
                for (var i = 0; i < placed.Count; i++)
                {
                    var p = placed[i];
                    arguments.AddRange(new[] { "-i", p.Wav });
                    script.Append(CultureInfo.InvariantCulture, $"[{i}:a]atrim=start={p.Offset:0.######}");
                    if (p.Length is { } length)
                        script.Append(CultureInfo.InvariantCulture, $":duration={length:0.######}");
                    script.Append(CultureInfo.InvariantCulture, $",asetpts=PTS-STARTPTS,aformat=sample_rates=48000:channel_layouts=stereo,volume={p.GainDb:0.###}dB,adelay=delays={Math.Round(p.Start * 1000)}:all=1[a{i}];");
                }
                for (var i = 0; i < placed.Count; i++)
                    script.Append(CultureInfo.InvariantCulture, $"[a{i}]");
                // A -1 dBFS limiter only catches peaks the summed layers push over full scale.
                script.Append(CultureInfo.InvariantCulture, $"amix=inputs={placed.Count}:normalize=0:dropout_transition=0,alimiter=limit=0.891:attack=5:release=50:level=0[mix]");
                var scriptPath = output + ".filter";
                File.WriteAllText(scriptPath, script.ToString());
                arguments.AddRange(new[] { "-/filter_complex", scriptPath, "-map", "[mix]", "-c:a", "flac", output });
                RunFfmpeg(arguments);
                File.Delete(scriptPath);
            }

            private void Mux(string video, List<(Language Language, string File)> tracks, string target)
            {
                var temporary = target + ".partial" + System.IO.Path.GetExtension(target);
                var arguments = new List<string> { "-y", "-loglevel", "error", "-i", video };
                foreach (var (_, file) in tracks)
                    arguments.AddRange(new[] { "-i", file });
                // Pad each soundtrack with silence so -shortest ends every stream with the video, never earlier.
                var filters = tracks.Select((_, i) => $"[{i + 1}:a:0]apad[a{i}]").ToList();
                if (_upscale is { } height)
                    filters.Insert(0, $"[0:v:0]scale=-2:'if(lt(ih,{height}),{height},ih)':flags=lanczos+accurate_rnd+full_chroma_int[v]");
                if (filters.Count > 0)
                    arguments.AddRange(new[] { "-filter_complex", string.Join(";", filters) });
                arguments.AddRange(new[] { "-map", _upscale == null ? "0:v:0" : "[v]" });
                for (var i = 0; i < tracks.Count; i++)
                    arguments.AddRange(new[] { "-map", $"[a{i}]" });
                arguments.AddRange(_upscale == null ? new[] { "-c:v", "copy" }
                    : new[] { "-c:v", "libx265", "-preset", "medium", "-pix_fmt", "yuv420p10le", "-tag:v", "hvc1", "-x265-params", "lossless=1:log-level=error" });
                if (tracks.Count > 0)
                {
                    arguments.AddRange(_container == "mkv" ? new[] { "-c:a", "flac" } : new[] { "-c:a", "alac" });
                    for (var i = 0; i < tracks.Count; i++)
                    {
                        arguments.AddRange(new[] { $"-metadata:s:a:{i}", $"language={tracks[i].Language.Iso}", $"-metadata:s:a:{i}", $"title={tracks[i].Language.Title}" });
                        arguments.AddRange(new[] { $"-disposition:a:{i}", i == 0 ? "default" : "0" });
                    }
                    // Music tails can run past the last frame and padding never ends, so the video's length wins.
                    arguments.Add("-shortest");
                }
                if (_container == "mp4")
                    arguments.AddRange(new[] { "-movflags", "+faststart" });
                arguments.Add(temporary);
                RunFfmpeg(arguments);
                File.Move(temporary, target, overwrite: true);
            }

            private void RunFfmpeg(List<string> arguments)
            {
                var info = new ProcessStartInfo(_ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
                foreach (var argument in arguments)
                    info.ArgumentList.Add(argument);
                using var process = Process.Start(info) ?? throw new InvalidOperationException("ffmpeg did not start.");
                var error = process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode != 0)
                    throw new InvalidDataException($"ffmpeg failed ({process.ExitCode}): {error.Trim()}");
            }
        }
    }
}

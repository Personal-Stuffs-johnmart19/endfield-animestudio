using System.Buffers.Binary;
using System.Text;
using AnimeStudio.Endfield;

// EndfieldWwiseIndex: the game's id hashes, event -> action -> sound with node volume, media embedded in a bank,
// language media overriding shared media, and music chosen by SetState actions through a music switch tree.
static class WwiseIndexTests
{
    public static void Run()
    {
        Expect(EndfieldWwiseIndex.Fnv1Hash32("au_global_contr_fmv_pause") == 0x1E9ED82Du, "event names hash with FNV-1 32 over the lowercase name");
        Expect(EndfieldWwiseIndex.Fnv1Hash32("AU_DLG_E1M10_2D5_001") == 3541657006u, "AudioDialog keys are the same hash of the file name");

        var root = Path.Combine(Path.GetTempPath(), $"animestudio-wwise-{Guid.NewGuid():N}");
        try
        {
            const uint sfxEvent = 0x1000, playAction = 0x1001, sound = 0x1002, media = 777;
            const uint musicEvent = 0x2000, stateAction = 0x2001, musicSwitch = 0x2002, musicTrack = 0x2003, music = 888;
            const uint stateGroup = 0xAAAA, state = 0xBBBB;
            var hirc = new List<byte[]>
            {
                HircObject(4, sfxEvent, Concat(new byte[] { 1 }, U32(playAction))),
                HircObject(3, playAction, Concat(U16(0x0403), U32(sound), new byte[] { 0, 0, 0 })),
                HircObject(2, sound, SoundBody(media, volumeDb: -6f)),
                HircObject(4, musicEvent, Concat(new byte[] { 1 }, U32(stateAction))),
                HircObject(3, stateAction, Concat(U16(0x1204), U32(state), new byte[] { 0, 0, 0 }, U32(stateGroup), U32(state))),
                HircObject(0x0C, musicSwitch, MusicSwitchBody(stateGroup, state, musicTrack)),
                HircObject(0x0B, musicTrack, MusicTrackBody(music, playAtMs: 500, beginTrimMs: 1000, endTrimMs: -2000, durationMs: 10000)),
            };
            var embedded = new byte[] { 1, 2, 3, 4, 5, 6 };
            var shared = Path.Combine(root, "vfs", "Audio", "Data");
            Directory.CreateDirectory(shared);
            File.WriteAllBytes(Path.Combine(shared, "sfx_1.bnk"), Bank(hirc, (media, embedded)));
            File.WriteAllBytes(Path.Combine(shared, $"sfx_{music}.wem"), new byte[] { 9 });
            var english = Path.Combine(root, "vfs", "AudioEnglish", "Data");
            Directory.CreateDirectory(english);
            var voicePath = "v1d0/Narrating/e1m1/au_dlg_e1m1_1_001.wem";
            File.WriteAllBytes(Path.Combine(english, $"sfx_{EndfieldWwiseIndex.Fnv1Hash64("voice/english/" + voicePath)}.wem"), new byte[] { 7 });
            File.WriteAllBytes(Path.Combine(english, $"english_{media}.wem"), new byte[] { 8 });

            var index = EndfieldWwiseIndex.Load(Path.Combine(root, "vfs"));
            var sfx = index.ResolveEvent("ignored", "english");
            Expect(sfx.Playbacks.Count == 0 && sfx.Notes.Count == 1, "an unknown event resolves to nothing, with a note");

            var resolved = ResolveById(index, sfxEvent, "korean");
            Expect(resolved.Playbacks.Count == 1 && resolved.Playbacks[0].Media.Embedded, "the shared sound plays the media embedded in its bank");
            Expect(Math.Abs(resolved.Playbacks[0].GainDb + 6) < 1e-6, "the sound's Volume property is applied");
            var extracted = Path.Combine(root, "out.wem");
            resolved.Playbacks[0].Media.WriteTo(extracted);
            Expect(File.ReadAllBytes(extracted).SequenceEqual(embedded), "embedded media is cut from the bank's DATA section");
            var localized = ResolveById(index, sfxEvent, "english");
            Expect(localized.Playbacks.Single().Media.Language == "english", "language media overrides the shared copy of the same id");

            var musicResult = ResolveById(index, musicEvent, "english");
            var track = musicResult.Playbacks.SingleOrDefault();
            Expect(track != null && track.Media.MediaId == music, "SetState selects the music switch branch and its track");
            Expect(Math.Abs(track!.DelaySeconds - 1.5) < 1e-9 && Math.Abs(track.SourceOffsetSeconds - 1) < 1e-9 && Math.Abs(track.DurationSeconds!.Value - 7) < 1e-9,
                "the track plays from play-at plus begin trim, for duration minus both trims");

            Expect(index.FindVoice(voicePath, "english") != null, "voice lines are found by FNV-1 64 of voice/<language>/<path>");
            Expect(index.FindVoice(voicePath, "japanese") == null, "a language without the line has no voice file");
            Console.WriteLine("Wwise index tests passed.");
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    // Events are found by name hash; the tests use known ids through a name whose hash matches.
    private static EndfieldWwiseResolution ResolveById(EndfieldWwiseIndex index, uint eventId, string language)
    {
        var name = EventNames.TryGetValue(eventId, out var known) ? known : throw new InvalidOperationException("no name for event");
        return index.ResolveEvent(name, language);
    }

    private static readonly Dictionary<uint, string> EventNames = new();

    private static byte[] HircObject(byte type, uint id, byte[] body)
    {
        if (type == 4)
        {
            // Rename the event to the hash of a generated name so ResolveEvent(name) finds it.
            var name = $"test_event_{id:x}";
            EventNames[id] = name;
            id = EndfieldWwiseIndex.Fnv1Hash32(name);
            EventNames[id] = name;
        }
        return Concat(new[] { type }, U32((uint)body.Length + 4), U32(id), body);
    }

    private static byte[] SoundBody(uint media, float volumeDb) => Concat(
        U32(0x00040001), new byte[] { 0 }, U32(media), U32(6), new byte[] { 0 }, // source: plugin, stream type, id, size, bits
        new byte[] { 0, 0 }, new byte[] { 0, 0 },                                   // FX and metadata groups
        U32(0), U32(0), new byte[] { 0 },                                           // override bus, parent, bit vector
        new byte[] { 1, 0x00 }, BitConverter.GetBytes(volumeDb));                   // props: Volume

    private static byte[] MusicSwitchBody(uint group, uint state, uint leaf)
    {
        // Only the decision tree at the end is read: depth 1, the group, its type, size, mode, root + one leaf.
        var nodes = Concat(U32(0), U16(1), U16(1), U16(0), U16(0), U32(state), U32(leaf), U16(50), U16(100));
        return Concat(new byte[] { 0, 1, 2, 3 }, U32(1), U32(group), new byte[] { 0 }, U32((uint)nodes.Length), new byte[] { 0 }, nodes);
    }

    private static byte[] MusicTrackBody(uint media, double playAtMs, double beginTrimMs, double endTrimMs, double durationMs) => Concat(
        new byte[] { 0 }, U32(1), U32(0x00140001), new byte[] { 2 }, U32(media), U32(0), new byte[] { 0 },
        U32(1), U32(0), U32(media), U32(0), BitConverter.GetBytes(playAtMs), BitConverter.GetBytes(beginTrimMs),
        BitConverter.GetBytes(endTrimMs), BitConverter.GetBytes(durationMs));

    private static byte[] Bank(List<byte[]> objects, (uint Id, byte[] Data) media)
    {
        var hirc = Concat(new[] { U32((uint)objects.Count) }.Concat(objects).ToArray());
        return Concat(Section("BKHD", U32(150)), Section("DIDX", Concat(U32(media.Id), U32(0), U32((uint)media.Data.Length))),
            Section("DATA", media.Data), Section("HIRC", hirc));
    }

    private static byte[] Section(string tag, byte[] body) => Concat(Encoding.ASCII.GetBytes(tag), U32((uint)body.Length), body);

    private static byte[] U16(ushort value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
        return bytes;
    }

    private static byte[] U32(uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return bytes;
    }

    private static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    private static void Expect(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("Wwise index: " + message);
    }
}

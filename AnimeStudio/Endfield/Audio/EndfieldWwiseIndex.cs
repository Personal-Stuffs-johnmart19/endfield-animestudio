#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace AnimeStudio.Endfield
{
    /// <summary>A playable piece of Wwise media: a loose .wem, or a media range embedded in a bank.</summary>
    public sealed record EndfieldWwiseMedia(uint MediaId, string? Language, string Path, long Offset, long Length)
    {
        public bool Embedded => Offset >= 0;

        /// <summary>Writes the media as a standalone .wem file.</summary>
        public void WriteTo(string destination)
        {
            if (!Embedded)
            {
                File.Copy(Path, destination, overwrite: true);
                return;
            }
            using var source = File.OpenRead(Path);
            source.Position = Offset;
            using var target = File.Create(destination);
            var buffer = new byte[81920];
            var remaining = Length;
            while (remaining > 0)
            {
                var read = source.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                if (read <= 0)
                    throw new EndOfStreamException($"Bank media range is truncated: {Path} at {Offset} (+{Length})");
                target.Write(buffer, 0, read);
                remaining -= read;
            }
        }
    }

    /// <summary>
    /// One sound an event plays: it starts <paramref name="DelaySeconds"/> after the event, from
    /// <paramref name="SourceOffsetSeconds"/> into the media, for <paramref name="DurationSeconds"/> (null = to its end).
    /// </summary>
    public sealed record EndfieldWwisePlayback(EndfieldWwiseMedia Media, double DelaySeconds, uint SoundId,
        double SourceOffsetSeconds = 0, double? DurationSeconds = null, double GainDb = 0);

    /// <summary>What an event resolved to, and every choice or gap on the way.</summary>
    public sealed class EndfieldWwiseResolution
    {
        public List<EndfieldWwisePlayback> Playbacks { get; } = new();
        public List<string> Notes { get; } = new();
    }

    /// <summary>
    /// Wwise banks and media of an extracted Endfield VFS (the Audio, InitAudio and Audio&lt;Language&gt; blocks after
    /// vfs-extract): HIRC objects per language, loose and embedded media, event resolution and the id hashes the
    /// game uses. Event names hash with FNV-1 32 over the lowercase name; voice lines are external files named by
    /// FNV-1 64 of <c>voice/&lt;language&gt;/&lt;AudioDialog path&gt;</c> in lowercase (VoiceI18n.GetVoicePath).
    /// </summary>
    public sealed class EndfieldWwiseIndex
    {
        public const byte TypeSound = 0x02, TypeAction = 0x03, TypeEvent = 0x04, TypeRandomSequence = 0x05, TypeSwitch = 0x06,
            TypeActorMixer = 0x07, TypeLayer = 0x09, TypeMusicSegment = 0x0A, TypeMusicTrack = 0x0B, TypeMusicSwitch = 0x0C, TypeMusicRandomSequence = 0x0D;

        public static readonly string[] Languages = { "chinese", "english", "japanese", "korean" };
        private static readonly Regex MediaName = new(@"_(\d+)\.wem$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private sealed record HircObject(byte Type, byte[] Body, string Bank);

        // Language null holds the shared Audio and InitAudio banks.
        private readonly Dictionary<string, Dictionary<uint, HircObject>> _objects = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Dictionary<ulong, EndfieldWwiseMedia>> _media = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Dictionary<uint, List<uint>>> _childrenByParent = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Dictionary<uint, uint>> _parentOf = new(StringComparer.Ordinal);
        private const string Shared = "";

        public IReadOnlyCollection<string> LoadedLanguages => _media.Keys.Where(k => k.Length > 0).ToList();

        /// <summary>Indexes the audio blocks under <paramref name="vfsRoot"/> (a decompile-game or vfs-extract output's vfs/ folder).</summary>
        public static EndfieldWwiseIndex Load(string vfsRoot)
        {
            var index = new EndfieldWwiseIndex();
            foreach (var directory in Directory.EnumerateDirectories(vfsRoot).OrderBy(d => d, StringComparer.Ordinal))
            {
                var name = Path.GetFileName(directory);
                string? language = name is "Audio" or "InitAudio" ? Shared
                    : name.StartsWith("Audio", StringComparison.Ordinal) && Languages.Contains(name[5..].ToLowerInvariant()) ? name[5..].ToLowerInvariant()
                    : null;
                if (language == null)
                    continue;
                foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                {
                    if (file.EndsWith(".bnk", StringComparison.OrdinalIgnoreCase))
                        index.AddBank(language, file);
                    else if (MediaName.Match(file) is { Success: true } match && ulong.TryParse(match.Groups[1].Value, out var id))
                        index.MediaOf(language).TryAdd(id, new EndfieldWwiseMedia((uint)id, language.Length == 0 ? null : language, file, -1, new FileInfo(file).Length));
                }
            }
            index.LinkChildren();
            return index;
        }

        private Dictionary<ulong, EndfieldWwiseMedia> MediaOf(string language)
        {
            if (!_media.TryGetValue(language, out var media))
                _media[language] = media = new Dictionary<ulong, EndfieldWwiseMedia>();
            return media;
        }

        private Dictionary<uint, HircObject> ObjectsOf(string language)
        {
            if (!_objects.TryGetValue(language, out var objects))
                _objects[language] = objects = new Dictionary<uint, HircObject>();
            return objects;
        }

        private void AddBank(string language, string path)
        {
            var data = File.ReadAllBytes(path);
            var offset = 0;
            var didx = new List<(uint Id, uint Offset, uint Size)>();
            long dataStart = -1;
            while (offset + 8 <= data.Length)
            {
                var tag = Encoding.ASCII.GetString(data, offset, 4);
                var size = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset + 4));
                var bodyStart = offset + 8;
                if (size > data.Length - bodyStart)
                    throw new InvalidDataException($"Bank section {tag} runs past the end of {path}");
                var body = data.AsSpan(bodyStart, (int)size);
                switch (tag)
                {
                    case "HIRC":
                        ReadHirc(language, path, body);
                        break;
                    case "DIDX":
                        for (var i = 0; i + 12 <= body.Length; i += 12)
                            didx.Add((BinaryPrimitives.ReadUInt32LittleEndian(body[i..]), BinaryPrimitives.ReadUInt32LittleEndian(body[(i + 4)..]),
                                BinaryPrimitives.ReadUInt32LittleEndian(body[(i + 8)..])));
                        break;
                    case "DATA":
                        dataStart = bodyStart;
                        break;
                }
                offset = bodyStart + (int)size;
            }
            if (dataStart >= 0)
                foreach (var (id, mediaOffset, mediaSize) in didx)
                    MediaOf(language).TryAdd(id, new EndfieldWwiseMedia(id, language.Length == 0 ? null : language, path, dataStart + mediaOffset, mediaSize));
        }

        private void ReadHirc(string language, string bank, ReadOnlySpan<byte> body)
        {
            var count = BinaryPrimitives.ReadUInt32LittleEndian(body);
            var cursor = 4;
            var objects = ObjectsOf(language);
            for (var i = 0; i < count; i++)
            {
                if (cursor + 9 > body.Length)
                    throw new InvalidDataException($"HIRC object header is truncated in {bank}");
                var type = body[cursor];
                var size = BinaryPrimitives.ReadInt32LittleEndian(body[(cursor + 1)..]);
                var id = BinaryPrimitives.ReadUInt32LittleEndian(body[(cursor + 5)..]);
                if (size < 4 || cursor + 5 + size > body.Length)
                    throw new InvalidDataException($"HIRC object {id} in {bank} runs past the section");
                objects.TryAdd(id, new HircObject(type, body.Slice(cursor + 9, size - 4).ToArray(), bank));
                cursor += 5 + size;
            }
        }

        /// <summary>Children of each container: its own child list, read after NodeBaseParams.</summary>
        private void LinkChildren()
        {
            foreach (var (language, objects) in _objects)
            {
                var children = new Dictionary<uint, List<uint>>();
                foreach (var (id, item) in objects)
                    if (TryReadChildren(item, out var list))
                        children[id] = list;
                _childrenByParent[language] = children;
                var parents = new Dictionary<uint, uint>();
                foreach (var (parent, list) in children)
                    foreach (var child in list)
                        parents.TryAdd(child, parent);
                _parentOf[language] = parents;
            }
        }

        private static bool TryReadChildren(HircObject item, out List<uint> children)
        {
            children = new List<uint>();
            var body = item.Body.AsSpan();
            var cursor = item.Type is TypeMusicSegment or TypeMusicSwitch or TypeMusicRandomSequence ? 1 : 0;
            if (item.Type is not (TypeRandomSequence or TypeSwitch or TypeActorMixer or TypeLayer or TypeMusicSegment or TypeMusicSwitch or TypeMusicRandomSequence))
                return false;
            if (!EndfieldAkpkPackage.TrySkipNodeBaseParams(body, ref cursor))
                return false;
            cursor += item.Type switch
            {
                TypeRandomSequence => 24, // loop counts, transition times, avoid-repeat, modes and flags
                TypeSwitch => 10,         // group type, group id, default switch, continuous validation
                _ => 0,
            };
            if (cursor + 4 > body.Length)
                return false;
            var count = BinaryPrimitives.ReadUInt32LittleEndian(body[cursor..]);
            cursor += 4;
            if (count > 4096 || cursor + count * 4 > body.Length)
                return false;
            for (var i = 0; i < count; i++)
                children.Add(BinaryPrimitives.ReadUInt32LittleEndian(body[(cursor + i * 4)..]));
            return true;
        }

        /// <summary>
        /// The node's Volume (prop id 0x00 of the NodeBaseParams prop bundle, in dB) summed
        /// with every parent's up the actor-mixer and music hierarchy. Bus volumes and RTPC curves are not applied.
        /// </summary>
        public double NodeGainDb(uint id, string language)
        {
            var gain = 0.0;
            var seen = new HashSet<uint>();
            while (id != 0 && seen.Add(id) && seen.Count < 64 && TryGetObject(id, language, out var item, out var scope))
            {
                if (item.Type == TypeMusicTrack)
                {
                    // The track's own header precedes several variable lists; its segment's child list names it exactly.
                    id = _parentOf.TryGetValue(scope, out var parents) && parents.TryGetValue(id, out var segment) ? segment : 0;
                    continue;
                }
                if (!TryReadNodeHeader(item, out var parent, out var props))
                    break;
                foreach (var (prop, value) in props)
                    // Prop 0x00 is Volume in dB. 0x06 is not make-up gain in this bank version (it holds 98 on the music root).
                    if (prop == 0x00 && value is >= -96 and <= 24)
                        gain += value;
                id = parent;
            }
            return gain;
        }

        /// <summary>DirectParentID and the f32 props of Group C, for the node types that open with (or after) NodeBaseParams.</summary>
        private static bool TryReadNodeHeader(HircObject item, out uint parent, out List<(byte Prop, float Value)> props)
        {
            parent = 0;
            props = new List<(byte, float)>();
            var body = item.Body;
            int cursor;
            switch (item.Type)
            {
                case TypeSound:
                {
                    if (body.Length < 14)
                        return false;
                    var plugin = BinaryPrimitives.ReadUInt32LittleEndian(body);
                    cursor = 14;
                    if ((plugin & 0xF) == 2)
                    {
                        if (cursor + 4 > body.Length)
                            return false;
                        cursor += 4 + (int)BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(cursor));
                    }
                    break;
                }
                case TypeRandomSequence or TypeSwitch or TypeActorMixer or TypeLayer:
                    cursor = 0;
                    break;
                case TypeMusicSegment or TypeMusicSwitch or TypeMusicRandomSequence:
                    cursor = 1;
                    break;
                default:
                    return false;
            }
            if (cursor + 2 > body.Length)
                return false;
            var fxCount = body[cursor + 1];
            cursor += 2 + (fxCount > 0 ? 1 + fxCount * 6 : 0);
            if (cursor + 2 > body.Length)
                return false;
            cursor += 2 + body[cursor + 1] * 6;
            if (cursor + 9 > body.Length)
                return false;
            parent = BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(cursor + 4));
            cursor += 9;
            if (cursor + 1 > body.Length)
                return false;
            var count = body[cursor];
            if (cursor + 1 + count * 5 > body.Length)
                return true;
            for (var i = 0; i < count; i++)
                props.Add((body[cursor + 1 + i], BitConverter.ToSingle(body, cursor + 1 + count + i * 4)));
            return true;
        }

        public static uint Fnv1Hash32(string value)
        {
            var hash = 2166136261u;
            foreach (var b in Encoding.UTF8.GetBytes(value.ToLowerInvariant()))
            {
                hash *= 16777619u;
                hash ^= b;
            }
            return hash;
        }

        public static ulong Fnv1Hash64(string value)
        {
            var hash = 14695981039346656037ul;
            foreach (var b in Encoding.UTF8.GetBytes(value.ToLowerInvariant()))
            {
                hash *= 1099511628211ul;
                hash ^= b;
            }
            return hash;
        }

        /// <summary>The external voice file of an AudioDialog path in one language, if this build ships it.</summary>
        public EndfieldWwiseMedia? FindVoice(string dialogPath, string language) =>
            _media.TryGetValue(language, out var media) && media.TryGetValue(Fnv1Hash64($"voice/{language}/{dialogPath}"), out var found) ? found : null;

        private bool TryGetObject(uint id, string language, out HircObject item, out string scope)
        {
            if (_objects.TryGetValue(language, out var own) && own.TryGetValue(id, out item!))
            {
                scope = language;
                return true;
            }
            scope = Shared;
            item = null!;
            return _objects.TryGetValue(Shared, out var shared) && shared.TryGetValue(id, out item!);
        }

        private EndfieldWwiseMedia? FindMedia(uint id, string language) =>
            _media.TryGetValue(language, out var own) && own.TryGetValue(id, out var media) ? media
            : _media.TryGetValue(Shared, out var shared) && shared.TryGetValue(id, out media) ? media : null;

        public bool HasEvent(string name, string language) =>
            TryGetObject(Fnv1Hash32(name), language, out var item, out _) && item.Type == TypeEvent;

        /// <summary>
        /// The media an event plays in <paramref name="language"/>. Play actions are followed to their target; a sound
        /// gives its source, a layer or actor-mixer all children, a random/sequence or switch container its first child
        /// (the game picks one at run time; the choice is noted), a music segment its tracks.
        /// </summary>
        public EndfieldWwiseResolution ResolveEvent(string name, string language)
        {
            var resolution = new EndfieldWwiseResolution();
            var id = Fnv1Hash32(name);
            if (!TryGetObject(id, language, out var item, out _) || item.Type != TypeEvent)
            {
                resolution.Notes.Add($"event {name} ({id}) is not in the loaded banks");
                return resolution;
            }
            var body = item.Body.AsSpan();
            var cursor = 0;
            var count = ReadVariable(body, ref cursor);
            var states = new Dictionary<uint, uint>();
            for (var i = 0; i < count && cursor + 4 <= body.Length; i++)
            {
                var actionId = BinaryPrimitives.ReadUInt32LittleEndian(body[cursor..]);
                cursor += 4;
                ResolveAction(actionId, language, resolution, name, states);
            }
            if (states.Count > 0)
                ResolveMusicStates(states, language, resolution, name);
            return resolution;
        }

        private sealed record DecisionTree(uint[] Groups, (uint Key, uint Value)[] Nodes);

        private Dictionary<uint, DecisionTree>? _musicTrees;

        /// <summary>
        /// The decision tree that ends a v150 music switch body: u32 depth, depth x u32 group, depth x u8 group type,
        /// u32 tree size, u8 mode, then 12-byte nodes {u32 key, u32 audio node or u16 first child + u16 count, u16 weight, u16 probability}.
        /// </summary>
        private static DecisionTree? ReadDecisionTree(byte[] body)
        {
            for (var nodes = 1; nodes * 12 + 5 < body.Length; nodes++)
            {
                var size = nodes * 12;
                var sizeAt = body.Length - size - 5;
                if (BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(sizeAt)) != size)
                    continue;
                for (var depth = 1; depth <= 16; depth++)
                {
                    var depthAt = sizeAt - depth * 5 - 4;
                    if (depthAt < 0 || BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(depthAt)) != depth)
                        continue;
                    var groups = new uint[depth];
                    for (var i = 0; i < depth; i++)
                        groups[i] = BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(depthAt + 4 + i * 4));
                    var tree = new (uint, uint)[nodes];
                    var start = sizeAt + 5;
                    for (var i = 0; i < nodes; i++)
                        tree[i] = (BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(start + i * 12)), BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(start + i * 12 + 4)));
                    return new DecisionTree(groups, tree);
                }
            }
            return null;
        }

        /// <summary>
        /// Music played through states: every music switch whose tree uses a state group the event set is evaluated
        /// with those states (unset groups take the wildcard branch); the switch matching the most set states plays.
        /// </summary>
        private void ResolveMusicStates(Dictionary<uint, uint> states, string language, EndfieldWwiseResolution resolution, string eventName)
        {
            if (_musicTrees == null)
            {
                _musicTrees = new Dictionary<uint, DecisionTree>();
                foreach (var objects in _objects.Values)
                    foreach (var (id, item) in objects)
                        if (item.Type == TypeMusicSwitch && !_musicTrees.ContainsKey(id) && ReadDecisionTree(item.Body) is { } tree)
                            _musicTrees[id] = tree;
            }
            var candidates = new List<(uint Switch, uint Leaf, int Score)>();
            foreach (var (id, tree) in _musicTrees.OrderBy(t => t.Key))
            {
                if (!tree.Groups.Any(states.ContainsKey))
                    continue;
                var (leaf, score) = Evaluate(tree, states);
                if (leaf != 0 && score > 0)
                    candidates.Add((id, leaf, score));
            }
            // A switch that another matching switch leads to is reached through it, not on its own.
            var nested = candidates.Select(c => c.Leaf).ToHashSet();
            var roots = candidates.Where(c => !nested.Contains(c.Switch)).ToList();
            if (roots.Count == 0)
            {
                resolution.Notes.Add($"{eventName}: no music switch plays for the states it sets");
                return;
            }
            var bestScore = roots.Max(c => c.Score);
            var best = roots.Where(c => c.Score == bestScore).ToList();
            if (best.Count > 1)
                resolution.Notes.Add($"{eventName}: {best.Count} music switches match its states equally; using music switch {best[0].Switch}");
            Walk(best[0].Switch, language, 0, resolution, new HashSet<uint>(), eventName, states);
        }

        private static (uint Leaf, int Score) Evaluate(DecisionTree tree, IReadOnlyDictionary<uint, uint> states)
        {
            var node = 0;
            var score = 0;
            for (var level = 0; level < tree.Groups.Length; level++)
            {
                var value = tree.Nodes[node].Value;
                int first = (ushort)value, count = (ushort)(value >> 16);
                if (count == 0 || first + count > tree.Nodes.Length)
                    return (0, 0);
                var wanted = states.TryGetValue(tree.Groups[level], out var state) ? state : 0u;
                var next = -1;
                for (var i = first; i < first + count; i++)
                    if (tree.Nodes[i].Key == wanted && wanted != 0)
                    {
                        next = i;
                        score++;
                        break;
                    }
                if (next < 0)
                    for (var i = first; i < first + count; i++)
                        if (tree.Nodes[i].Key == 0)
                        {
                            next = i;
                            break;
                        }
                if (next < 0)
                    return (0, 0);
                node = next;
            }
            return (tree.Nodes[node].Value, score);
        }

        private static uint ReadVariable(ReadOnlySpan<byte> body, ref int cursor)
        {
            uint value = 0;
            for (var shift = 0; cursor < body.Length && shift < 35; shift += 7)
            {
                var b = body[cursor++];
                value |= (uint)(b & 0x7F) << shift;
                if ((b & 0x80) == 0)
                    break;
            }
            return value;
        }

        private void ResolveAction(uint actionId, string language, EndfieldWwiseResolution resolution, string eventName, Dictionary<uint, uint> states)
        {
            if (!TryGetObject(actionId, language, out var action, out _) || action.Type != TypeAction || action.Body.Length < 7)
            {
                resolution.Notes.Add($"{eventName}: action {actionId} is missing");
                return;
            }
            var actionType = BinaryPrimitives.ReadUInt16LittleEndian(action.Body);
            var target = BinaryPrimitives.ReadUInt32LittleEndian(action.Body.AsSpan(2));
            if (actionType == 0x1204)
            {
                // SetState: u16 type, u32 target, u8 is-bus, the two property bundles, then u32 group and u32 state.
                var cursor = 7;
                if (cursor < action.Body.Length)
                    cursor += 1 + action.Body[cursor] * 5;
                if (cursor < action.Body.Length)
                    cursor += 1 + action.Body[cursor] * 9;
                if (cursor + 8 <= action.Body.Length)
                    states[BinaryPrimitives.ReadUInt32LittleEndian(action.Body.AsSpan(cursor))] = BinaryPrimitives.ReadUInt32LittleEndian(action.Body.AsSpan(cursor + 4));
                return;
            }
            // 0x04xx are the play actions; stop, pause, set-state and bus actions carry no media.
            if ((actionType >> 8) != 0x04)
                return;
            Walk(target, language, 0, resolution, new HashSet<uint>(), eventName);
        }

        private void Walk(uint id, string language, double delay, EndfieldWwiseResolution resolution, HashSet<uint> seen, string eventName,
            IReadOnlyDictionary<uint, uint>? states = null)
        {
            if (!seen.Add(id) || seen.Count > 4096)
                return;
            if (!TryGetObject(id, language, out var item, out var scope))
            {
                resolution.Notes.Add($"{eventName}: object {id} is not in the loaded banks");
                return;
            }
            switch (item.Type)
            {
                case TypeSound:
                    AddSource(item.Body, 0, id, language, delay, resolution, eventName);
                    break;
                case TypeMusicTrack:
                    AddMusicTrack(item.Body, id, language, delay, resolution, eventName);
                    break;
                case TypeMusicSwitch when states != null && _musicTrees != null && _musicTrees.TryGetValue(id, out var tree):
                {
                    var (leaf, _) = Evaluate(tree, states);
                    if (leaf == 0)
                        resolution.Notes.Add($"{eventName}: music switch {id} has no branch for its states");
                    else
                        Walk(leaf, language, delay, resolution, seen, eventName, states);
                    break;
                }
                default:
                {
                    var children = _childrenByParent.TryGetValue(scope, out var map) && map.TryGetValue(id, out var list) ? list : null;
                    if (children == null || children.Count == 0)
                    {
                        resolution.Notes.Add($"{eventName}: node {id} (type 0x{item.Type:X2}) has no readable children");
                        return;
                    }
                    if (item.Type is TypeRandomSequence or TypeSwitch or TypeMusicSwitch or TypeMusicRandomSequence)
                    {
                        if (children.Count > 1)
                            resolution.Notes.Add($"{eventName}: node {id} (type 0x{item.Type:X2}) chooses at run time; using the first of {children.Count} children");
                        Walk(children[0], language, delay, resolution, seen, eventName, states);
                    }
                    else
                        foreach (var child in children)
                            Walk(child, language, delay, resolution, seen, eventName, states);
                    break;
                }
            }
        }

        /// <summary>
        /// A music track: u8 flags, u32 source count, 14-byte sources, u32 playlist count, then per item u32 track,
        /// u32 source, u32 event, f64 play-at, f64 begin trim, f64 end trim (negative), f64 source duration (all ms).
        /// </summary>
        private void AddMusicTrack(byte[] body, uint trackId, string language, double delay, EndfieldWwiseResolution resolution, string eventName)
        {
            if (body.Length < 9)
                return;
            var sources = BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(1));
            var cursor = 5 + (int)Math.Min(sources, 4096) * 14;
            if (cursor + 4 > body.Length)
                return;
            var items = BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(cursor));
            cursor += 4;
            const int itemSize = 44;
            if (items == 0 || cursor + items * itemSize > body.Length)
            {
                for (var i = 0; i < sources; i++)
                    AddSource(body, 5 + i * 14, trackId, language, delay, resolution, eventName);
                return;
            }
            for (var i = 0; i < items; i++)
            {
                var at = cursor + i * itemSize;
                var source = BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(at + 4));
                var playAt = BitConverter.ToDouble(body, at + 12) / 1000;
                var beginTrim = BitConverter.ToDouble(body, at + 20) / 1000;
                var endTrim = BitConverter.ToDouble(body, at + 28) / 1000;
                var duration = BitConverter.ToDouble(body, at + 36) / 1000;
                var media = FindMedia(source, language);
                if (media == null)
                {
                    resolution.Notes.Add($"{eventName}: media {source} of music track {trackId} is not in this build");
                    continue;
                }
                var length = duration + endTrim - beginTrim;
                resolution.Playbacks.Add(new EndfieldWwisePlayback(media, delay + playAt + beginTrim, trackId, beginTrim, length > 0 ? length : null, NodeGainDb(trackId, language)));
            }
        }

        private void AddSource(byte[] body, int offset, uint soundId, string language, double delay, EndfieldWwiseResolution resolution, string eventName)
        {
            if (offset + 9 > body.Length)
                return;
            var source = BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(offset + 5));
            var media = FindMedia(source, language);
            if (media == null)
                resolution.Notes.Add($"{eventName}: media {source} of sound {soundId} is not in this build");
            else
                resolution.Playbacks.Add(new EndfieldWwisePlayback(media, delay, soundId, GainDb: NodeGainDb(soundId, language)));
        }
    }
}

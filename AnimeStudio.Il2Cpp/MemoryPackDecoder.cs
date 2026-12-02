using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.Il2Cpp
{
    public sealed class MemoryPackDecodeException : Exception
    {
        public MemoryPackDecodeException(string message) : base(message) { }
    }

    /// <summary>
    /// Schema-driven decoder for Endfield's MemoryPack game data (JsonData binaries). Port of the corpus decoder
    /// (Decompiled/scripts/memorypack_decode.py) with the same wire rules:
    /// object = u8 member count (255 null) then members in mirror order; string = i32 string-pool index (-2 null,
    /// -1 empty); T[]/List = i32 count (-1 null), unmanaged element arrays raw; dictionaries = i32 count then pairs;
    /// enums and primitives raw little-endian; unmanaged structs without a formatter raw in field-offset order.
    /// </summary>
    public sealed class MemoryPackDecoder
    {
        private static readonly Dictionary<string, int> PrimitiveSizes = new(StringComparer.Ordinal)
        {
            ["bool"] = 1, ["byte"] = 1, ["sbyte"] = 1, ["short"] = 2, ["ushort"] = 2, ["int"] = 4, ["uint"] = 4,
            ["long"] = 8, ["ulong"] = 8, ["float"] = 4, ["double"] = 8, ["char"] = 2, ["nint"] = 8, ["nuint"] = 8,
        };

        private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
        {
            ["System.Boolean"] = "bool", ["System.Byte"] = "byte", ["System.SByte"] = "sbyte", ["System.Int16"] = "short",
            ["System.UInt16"] = "ushort", ["System.Int32"] = "int", ["System.UInt32"] = "uint", ["System.Int64"] = "long",
            ["System.UInt64"] = "ulong", ["System.Single"] = "float", ["System.Double"] = "double", ["System.Char"] = "char",
            ["System.String"] = "string",
        };

        /// <summary>Engine structs whose layout IL2CPP metadata gives through UnityEngine.CoreModule but that the corpus pins.</summary>
        private static readonly Dictionary<string, (string Name, string Type, int Offset)[]> BuiltinStructs = new(StringComparer.Ordinal)
        {
            ["UnityEngine.Vector2Int"] = new[] { ("x", "int", 0), ("y", "int", 4) },
            ["UnityEngine.Vector3Int"] = new[] { ("x", "int", 0), ("y", "int", 4), ("z", "int", 8) },
            ["UnityEngine.RectInt"] = new[] { ("x", "int", 0), ("y", "int", 4), ("width", "int", 8), ("height", "int", 12) },
        };

        /// <summary>Hand-written formatter (LevelSplineData+BezierKnotFormatter): the struct is copied raw, 56 bytes.</summary>
        private static readonly HashSet<string> RawFormatterTypes = new(StringComparer.Ordinal) { "UnityEngine.Splines.BezierKnot" };

        /// <summary>Unmanaged structs written as objects (header + members) because a formatter is registered for them.</summary>
        private static readonly HashSet<string> ObjectStructTypes = new(StringComparer.Ordinal) { "Beyond.Gameplay.TrackingBounds" };

        private static readonly Dictionary<string, int> SendLuaEventJson = new(StringComparer.Ordinal)
        {
            ["Beyond.Gameplay.Actions.SendLuaEvent1"] = 1,
            ["Beyond.Gameplay.Actions.SendLuaEvent2"] = 2,
        };

        private const int MaxDepth = 64;
        private const int MaxCount = 10_000_000;

        private readonly MemoryPackSchema _schema;
        private readonly IReadOnlyList<string> _strings;
        private readonly Dictionary<string, string> _mirrorByKey;
        private readonly Dictionary<string, List<MemoryPackMember>> _membersCache = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int?> _sizeCache = new(StringComparer.Ordinal);
        private readonly HashSet<string> _sizing = new(StringComparer.Ordinal);
        private readonly Dictionary<int, List<string>> _mirrorsByMemberCount;

        /// <summary>
        /// A decoder over the same schema and string pool with its own caches, for another thread: one instance keeps
        /// lazy member and size caches and a recursion guard, so it must not be shared between threads.
        /// </summary>
        public MemoryPackDecoder Fork() => new(this);

        private MemoryPackDecoder(MemoryPackDecoder source)
        {
            _schema = source._schema;
            _strings = source._strings;
            _mirrorByKey = source._mirrorByKey;
            _mirrorsByMemberCount = source._mirrorsByMemberCount;
        }

        public MemoryPackDecoder(MemoryPackSchema schema, IReadOnlyList<string> stringPool)
        {
            _schema = schema;
            _strings = stringPool;
            _mirrorByKey = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var mirror in schema.Mirrors.Keys)
            {
                var core = mirror.Substring(MemoryPackSchema.MirrorNamespace.Length + 1, mirror.Length - MemoryPackSchema.MirrorNamespace.Length - 1 - MemoryPackSchema.MirrorSuffix.Length);
                _mirrorByKey[core] = mirror;
            }
            _mirrorsByMemberCount = schema.Mirrors.Keys
                .GroupBy(m => MirrorMembers(m).Count)
                .ToDictionary(g => g.Key, g => g.ToList());
        }

        public MemoryPackSchema Schema => _schema;

        /// <summary>Mirrors whose full member count (parents first) is <paramref name="count"/>, in ordinal name order.</summary>
        public IReadOnlyList<string> MirrorsWithMemberCount(int count)
            => _mirrorsByMemberCount.TryGetValue(count, out var list) ? list : Array.Empty<string>();

        /// <summary>Decodes a whole file as <paramref name="mirror"/>. Returns the value and the number of bytes consumed.</summary>
        public JToken DecodeMirror(byte[] data, string mirror, out int consumed)
        {
            var reader = new Reader(this, data);
            var value = reader.MirrorObject(mirror, 0);
            consumed = reader.Position;
            return value;
        }

        public static string ShortName(string mirror)
            => mirror.Substring(MemoryPackSchema.MirrorNamespace.Length + 1, mirror.Length - MemoryPackSchema.MirrorNamespace.Length - 1 - MemoryPackSchema.MirrorSuffix.Length);

        private string? MirrorFor(string type) => _mirrorByKey.TryGetValue(MemoryPackSchema.MirrorKey(type), out var m) ? m : null;

        private List<MemoryPackMember> MirrorMembers(string mirror)
        {
            if (_membersCache.TryGetValue(mirror, out var cached))
                return cached;

            var chain = new List<string>();
            for (string? m = mirror; m != null; m = _schema.Mirrors.TryGetValue(m, out var mm) ? mm.Parent : null)
            {
                if (chain.Contains(m))
                    break;
                chain.Add(m);
            }

            var members = new List<MemoryPackMember>();
            for (var i = chain.Count - 1; i >= 0; i--)
            {
                if (_schema.Mirrors.TryGetValue(chain[i], out var mm))
                    members.AddRange(mm.Members);
            }
            _membersCache[mirror] = members;
            return members;
        }

        private List<MemoryPackMember>? MembersOf(string type) => MirrorFor(type) is { } m ? MirrorMembers(m) : null;

        private static string Alias(string type) => Aliases.TryGetValue(type, out var a) ? a : type;

        private string? EnumUnderlying(string type)
            => _schema.Enums.TryGetValue(type, out var u) ? Alias(u) : null;

        private bool IsValueType(string type) => BuiltinStructs.ContainsKey(type) || _schema.Structs.ContainsKey(type);

        private IReadOnlyList<(string Name, string Type, int Offset)> StructFields(string type)
        {
            if (BuiltinStructs.TryGetValue(type, out var builtin))
                return builtin;
            if (_schema.Structs.TryGetValue(type, out var layout))
                return layout.Fields.Select(f => (f.Name, Alias(f.Type), f.Offset)).ToList();
            return Array.Empty<(string, string, int)>();
        }

        private int? UnmanagedSize(string type)
        {
            type = Alias(type);
            if (_sizeCache.TryGetValue(type, out var cached))
                return cached;
            if (!_sizing.Add(type))
                return null; // self-referential: not unmanaged
            try
            {
                var size = ComputeUnmanagedSize(type);
                _sizeCache[type] = size;
                return size;
            }
            finally
            {
                _sizing.Remove(type);
            }
        }

        private int? ComputeUnmanagedSize(string type)
        {
            if (PrimitiveSizes.TryGetValue(type, out var p))
                return p;
            if (EnumUnderlying(type) is { } u)
                return PrimitiveSizes[u];
            var fields = StructFields(type);
            if (fields.Count == 0 || !IsValueType(type))
                return null;
            var end = 0;
            foreach (var (_, fieldType, offset) in fields)
            {
                var s = UnmanagedSize(fieldType);
                if (s == null)
                    return null;
                end = Math.Max(end, offset + s.Value);
            }
            if (_schema.Structs.TryGetValue(type, out var layout) && layout.Size is { } real)
                return real; // IL2CPP instance size minus the object header: respects StructLayout packing.
            var align = Alignment(type);
            return (end + align - 1) / align * align;
        }

        private int Alignment(string type)
        {
            type = Alias(type);
            if (PrimitiveSizes.TryGetValue(type, out var p))
                return p;
            if (EnumUnderlying(type) is { } u)
                return PrimitiveSizes[u];
            var fields = StructFields(type);
            return fields.Count == 0 ? 1 : fields.Max(f => Alignment(f.Type));
        }

        private bool IsPrimitiveOrEnum(string type) => PrimitiveSizes.ContainsKey(type) || EnumUnderlying(type) != null;

        private static (string Base, List<string> Args) SplitGeneric(string type)
        {
            var tick = type.IndexOf('`');
            var open = type.IndexOf('<');
            if (tick < 0 || open < 0 || !type.EndsWith(">", StringComparison.Ordinal) || open < tick)
                return (type, new List<string>());
            var args = new List<string>();
            var depth = 0;
            var current = new StringBuilder();
            foreach (var ch in type.AsSpan(open + 1, type.Length - open - 2))
            {
                if (ch == ',' && depth == 0)
                {
                    args.Add(current.ToString().Trim());
                    current.Clear();
                    continue;
                }
                if (ch == '<') depth++;
                if (ch == '>') depth--;
                current.Append(ch);
            }
            args.Add(current.ToString().Trim());
            return (type.Substring(0, tick), args);
        }

        private sealed class Reader
        {
            private readonly MemoryPackDecoder _d;
            private readonly byte[] _data;

            public Reader(MemoryPackDecoder decoder, byte[] data)
            {
                _d = decoder;
                _data = data;
            }

            public int Position { get; private set; }

            private ReadOnlySpan<byte> Take(int n)
            {
                if (n < 0 || Position < 0 || Position + n > _data.Length)
                    throw new MemoryPackDecodeException($"read past end at {Position} (+{n})");
                var span = _data.AsSpan(Position, n);
                Position += n;
                return span;
            }

            private int I32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));

            private byte U8() => Take(1)[0];

            private JToken Primitive(string type)
            {
                var size = PrimitiveSizes[type];
                var b = Take(size);
                return type switch
                {
                    "bool" => new JValue(b[0] != 0),
                    "byte" => new JValue(b[0]),
                    "sbyte" => new JValue((sbyte)b[0]),
                    "short" => new JValue(BinaryPrimitives.ReadInt16LittleEndian(b)),
                    "ushort" or "char" => new JValue(BinaryPrimitives.ReadUInt16LittleEndian(b)),
                    "int" => new JValue(BinaryPrimitives.ReadInt32LittleEndian(b)),
                    "uint" => new JValue(BinaryPrimitives.ReadUInt32LittleEndian(b)),
                    "long" or "nint" => new JValue(BinaryPrimitives.ReadInt64LittleEndian(b)),
                    "ulong" or "nuint" => new JValue(BinaryPrimitives.ReadUInt64LittleEndian(b)),
                    "float" => new JValue((double)BinaryPrimitives.ReadSingleLittleEndian(b)),
                    "double" => new JValue(BinaryPrimitives.ReadDoubleLittleEndian(b)),
                    _ => throw new MemoryPackDecodeException($"not a primitive: {type}"),
                };
            }

            private void CheckCount(int n)
            {
                if (n < 0 || n > MaxCount)
                    throw new MemoryPackDecodeException($"bad length {n} at {Position - 4}");
            }

            private JToken RawOrValue(string type, int depth)
                => !_d.IsPrimitiveOrEnum(type) ? RawStruct(type) : Value(type, depth + 1);

            public JToken Value(string type, int depth, bool element = false)
            {
                if (depth > MaxDepth)
                    throw new MemoryPackDecodeException("nesting too deep");
                type = Alias(type);

                if (type == "string")
                {
                    var index = I32();
                    if (index == -2) return JValue.CreateNull();
                    if (index == -1) return new JValue("");
                    if (index < 0 || index >= _d._strings.Count)
                        throw new MemoryPackDecodeException($"string index {index} out of pool range at {Position - 4}");
                    return new JValue(_d._strings[index]);
                }
                if (PrimitiveSizes.ContainsKey(type))
                    return Primitive(type);
                if (_d.EnumUnderlying(type) is { } underlying)
                    return Primitive(underlying);
                if (RawFormatterTypes.Contains(type))
                    return RawStruct(type);
                if (SendLuaEventJson.TryGetValue(type, out var jsonCount))
                    return SendLuaEvent(jsonCount, depth);

                var (genericBase, args) = SplitGeneric(type);
                if (genericBase == "System.ValueTuple" && args.Count > 0 && args.All(a => _d.UnmanagedSize(a) != null))
                {
                    var start = Position;
                    var offset = 0;
                    var tuple = new JObject();
                    for (var i = 0; i < args.Count; i++)
                    {
                        var align = _d.Alignment(args[i]);
                        offset = (offset + align - 1) / align * align;
                        Position = start + offset;
                        tuple[$"Item{i + 1}"] = RawOrValue(Alias(args[i]), depth);
                        offset += _d.UnmanagedSize(args[i])!.Value;
                    }
                    var tupleAlign = args.Max(a => _d.Alignment(a));
                    Position = start + (offset + tupleAlign - 1) / tupleAlign * tupleAlign;
                    return tuple;
                }

                if (type.EndsWith("[]", StringComparison.Ordinal))
                {
                    var elementType = Alias(type.Substring(0, type.Length - 2));
                    var n = I32();
                    if (n == -1) return JValue.CreateNull();
                    CheckCount(n);
                    var array = new JArray();
                    // T[] of an unmanaged T is one raw block (WriteUnmanagedArray); only List<T> uses T's formatter.
                    if (elementType != "string" && _d.UnmanagedSize(elementType) != null && _d.IsValueType(elementType))
                    {
                        for (var i = 0; i < n; i++)
                            array.Add(RawOrValue(elementType, depth));
                    }
                    else
                    {
                        for (var i = 0; i < n; i++)
                            array.Add(Value(elementType, depth + 1, true));
                    }
                    return array;
                }

                if (genericBase is "System.Collections.Generic.List" or "System.Collections.Generic.HashSet" or "System.Collections.Generic.Queue" or "System.Collections.Generic.Stack")
                {
                    var n = I32();
                    if (n == -1) return JValue.CreateNull();
                    CheckCount(n);
                    var elementType = Alias(args[0]);
                    var mode = ListStructMode(elementType, n);
                    var list = new JArray();
                    for (var i = 0; i < n; i++)
                    {
                        list.Add(mode switch
                        {
                            ListMode.Raw => RawStruct(elementType),
                            ListMode.Object => MirrorObject(_d.MirrorFor(elementType)!, depth + 1),
                            _ => Value(args[0], depth + 1, true),
                        });
                    }
                    return list;
                }

                if (genericBase is "Beyond.SerializeFieldDictionary" or "Beyond.SerializeFieldDictionarySorted" or "Beyond.SerializeFieldDictionaryPaired")
                {
                    // DeserializeV2: header byte (255 = null), i32 count, then key/value pairs.
                    if (U8() == 255) return JValue.CreateNull();
                    var n = I32();
                    if (n == -1) return JValue.CreateNull();
                    CheckCount(n);
                    var pairs = new JArray();
                    for (var i = 0; i < n; i++)
                        pairs.Add(new JArray(Value(args[0], depth + 1, true), Value(args[1], depth + 1, true)));
                    return pairs;
                }

                if (genericBase is "System.Collections.Generic.Dictionary" or "System.Collections.Generic.SortedDictionary")
                    return Dictionary(args, depth);

                if (genericBase == "System.Nullable" && _d.UnmanagedSize(args[0]) == null)
                {
                    // Nullable of a struct with references: header byte, then the value.
                    var has = U8() != 0;
                    var v = Value(args[0], depth + 1);
                    return has ? v : JValue.CreateNull();
                }

                if (genericBase is "Beyond.Optional" or "System.Nullable" && _d.UnmanagedSize(args[0]) is { } innerSize)
                {
                    // Unmanaged Nullable<T>/Optional<T>: bool hasValue, padding to T's alignment, then T. A managed
                    // Optional<T> has its own generated mirror and falls through to it.
                    var inner = Alias(args[0]);
                    var align = _d.Alignment(inner);
                    var start = Position;
                    var has = _data[Position] != 0;
                    var pad = (1 + align - 1) / align * align;
                    Position = start + pad;
                    var v = RawOrValue(inner, depth);
                    Position = start + (pad + innerSize + align - 1) / align * align;
                    return has ? v : JValue.CreateNull();
                }

                if (genericBase == "Beyond.Gameplay.Actions.Param" && _d.MirrorFor(type) == null)
                {
                    // ParamFormatter<T>: object header, then a standard MemoryPack string holding JSON.
                    if (U8() == 255) return JValue.CreateNull();
                    var s = StandardString();
                    return new JObject { ["$param"] = ParseJsonOrString(s) };
                }

                if (type == "UnityEngine.AnimationCurve")
                {
                    // MemoryPack.AnimationCurveFormatter: header, pre/post wrap modes, Keyframe[] (28 bytes each).
                    if (U8() == 255) return JValue.CreateNull();
                    var curve = new JObject { ["preWrapMode"] = I32(), ["postWrapMode"] = I32() };
                    var n = I32();
                    var keys = new JArray();
                    for (var i = 0; n != -1 && i < n; i++)
                    {
                        var k = Take(28);
                        keys.Add(new JObject
                        {
                            ["time"] = (double)BinaryPrimitives.ReadSingleLittleEndian(k),
                            ["value"] = (double)BinaryPrimitives.ReadSingleLittleEndian(k.Slice(4)),
                            ["inTangent"] = (double)BinaryPrimitives.ReadSingleLittleEndian(k.Slice(8)),
                            ["outTangent"] = (double)BinaryPrimitives.ReadSingleLittleEndian(k.Slice(12)),
                            ["weightedMode"] = BinaryPrimitives.ReadInt32LittleEndian(k.Slice(16)),
                            ["inWeight"] = (double)BinaryPrimitives.ReadSingleLittleEndian(k.Slice(20)),
                            ["outWeight"] = (double)BinaryPrimitives.ReadSingleLittleEndian(k.Slice(24)),
                        });
                    }
                    curve["keys"] = keys;
                    return curve;
                }

                var isUnmanagedStruct = _d.IsValueType(type) && _d.UnmanagedSize(type) != null;
                var mirror = _d.MirrorFor(type);
                if (isUnmanagedStruct && element && mirror != null && Position < _data.Length && _data[Position] != _d.MirrorMembers(mirror).Count)
                {
                    // Element of an unmanaged struct with a mirror: a header byte equal to the member count means object.
                    return RawStruct(type);
                }
                if (isUnmanagedStruct && !ObjectStructTypes.Contains(type) && (!element || mirror == null))
                {
                    // Members of unmanaged struct type are read raw; collection elements go through the mirror formatter.
                    return RawStruct(type);
                }

                if (mirror != null && _d._schema.Unions.TryGetValue(mirror, out var union))
                {
                    int tag = U8();
                    if (tag == 255) return JValue.CreateNull();
                    if (tag == 250) tag = BinaryPrimitives.ReadUInt16LittleEndian(Take(2));
                    if (!union.TryGetValue(tag, out var concrete))
                        throw new MemoryPackDecodeException($"{type}: unknown union tag {tag} at {Position}");
                    var obj = MirrorObject(concrete, depth);
                    if (obj is JObject o)
                    {
                        var tagged = new JObject { ["$type"] = ShortName(concrete) };
                        foreach (var property in o.Properties())
                            tagged.Add(property.Name, property.Value);
                        return tagged;
                    }
                    return obj;
                }

                if (mirror != null)
                    return MembersObject(type, _d.MirrorMembers(mirror), depth);

                if (_d.UnmanagedSize(type) != null)
                    return RawStruct(type);

                throw new MemoryPackDecodeException($"no schema for {type} at {Position}");
            }

            private JToken Dictionary(List<string> args, int depth)
            {
                var n = I32();
                if (n == -1) return JValue.CreateNull();
                CheckCount(n);
                var keyType = Alias(args[0]);
                var valueType = Alias(args[1]);
                var keySize = _d.UnmanagedSize(keyType);
                var valueSize = _d.UnmanagedSize(valueType);
                bool UnmanagedValueType(string t) => _d.IsPrimitiveOrEnum(t) || _d.IsValueType(t);
                var pairs = new JArray();
                if (keySize != null && valueSize != null && UnmanagedValueType(keyType) && UnmanagedValueType(valueType))
                {
                    // An unmanaged KeyValuePair<K,V> is written as the raw struct: value at K's size rounded to V's
                    // alignment, total rounded to the larger alignment.
                    var ka = _d.Alignment(keyType);
                    var va = _d.Alignment(valueType);
                    var valueOffset = (keySize.Value + va - 1) / va * va;
                    var max = Math.Max(ka, va);
                    var size = (valueOffset + valueSize.Value + max - 1) / max * max;
                    for (var i = 0; i < n; i++)
                    {
                        var start = Position;
                        var k = RawOrValue(keyType, depth);
                        Position = start + valueOffset;
                        var v = RawOrValue(valueType, depth);
                        Position = start + size;
                        pairs.Add(new JArray(k, v));
                    }
                    return pairs;
                }
                for (var i = 0; i < n; i++)
                    pairs.Add(new JArray(Value(args[0], depth + 1, true), Value(args[1], depth + 1, true)));
                return pairs;
            }

            private enum ListMode { None, Raw, Object }

            /// <summary>
            /// List&lt;T&gt; of an unmanaged struct T with a mirror: formatter registration is per type, so every element has
            /// the same form. Accept "object" only if all n elements at the object stride start with the member count.
            /// </summary>
            private ListMode ListStructMode(string elementType, int n)
            {
                if (n == 0 || _d.IsPrimitiveOrEnum(elementType) || !_d.IsValueType(elementType))
                    return ListMode.None;
                var size = _d.UnmanagedSize(elementType);
                var mirror = _d.MirrorFor(elementType);
                if (size == null || mirror == null)
                    return ListMode.None;
                var members = _d.MirrorMembers(mirror);
                if (members.Count == 0)
                    return ListMode.None;
                var stride = 1;
                foreach (var member in members)
                {
                    var s = _d.UnmanagedSize(Alias(member.Type));
                    if (s == null)
                        return ListMode.None;
                    stride += s.Value;
                }
                if ((long)Position + (long)n * stride <= _data.Length)
                {
                    var all = true;
                    for (var i = 0; i < n && all; i++)
                        all = _data[Position + i * stride] == members.Count;
                    if (all)
                        return ListMode.Object;
                }
                return ListMode.Raw;
            }

            public JToken MirrorObject(string mirror, int depth)
            {
                if (_d._schema.Unions.ContainsKey(mirror))
                    throw new MemoryPackDecodeException($"nested union {mirror}");
                return MembersObject(mirror, _d.MirrorMembers(mirror), depth);
            }

            private JToken MembersObject(string what, List<MemoryPackMember> members, int depth)
            {
                var header = U8();
                if (header == 255) return JValue.CreateNull();
                if (header > members.Count)
                    throw new MemoryPackDecodeException($"{what}: header {header} > schema {members.Count} at {Position - 1}");
                var obj = new JObject();
                for (var i = 0; i < header; i++)
                    obj[members[i].Name] = Value(members[i].Type, depth + 1);
                return obj;
            }

            private JToken RawStruct(string type)
            {
                var size = _d.UnmanagedSize(type) ?? throw new MemoryPackDecodeException($"{type} has no unmanaged layout at {Position}");
                var start = Position;
                var obj = new JObject();
                foreach (var (name, fieldType, offset) in _d.StructFields(type))
                {
                    Position = start + offset;
                    obj[name] = _d.IsPrimitiveOrEnum(fieldType) ? Primitive(_d.EnumUnderlying(fieldType) ?? fieldType) : RawStruct(fieldType);
                }
                Position = start + size;
                return obj;
            }

            /// <summary>String as read by the hand-written Gameplay formatters: i32 byte length (negative null), then UTF-8.</summary>
            private string? LengthString()
            {
                var n = I32();
                return n < 0 ? null : Encoding.UTF8.GetString(Take(n));
            }

            /// <summary>
            /// Standard MemoryPack string: i32 header; -1 null, 0 empty; &gt;0 UTF-16 char count; &lt;0 means
            /// ~utf8ByteCount followed by an i32 UTF-16 length, then UTF-8 bytes.
            /// </summary>
            private string? StandardString()
            {
                var n = I32();
                if (n == -1) return null;
                if (n == 0) return "";
                if (n > 0) return Encoding.Unicode.GetString(Take(checked(n * 2)));
                var size = ~n;
                I32();
                return Encoding.UTF8.GetString(Take(size));
            }

            private static JToken ParseJsonOrString(string? s)
            {
                if (string.IsNullOrEmpty(s))
                    return s == null ? JValue.CreateNull() : new JValue(s);
                try
                {
                    return JToken.Parse(s);
                }
                catch (Newtonsoft.Json.JsonReaderException)
                {
                    return new JValue(s);
                }
            }

            private JToken SendLuaEvent(int jsonCount, int depth)
            {
                // SendLuaEvent1/2Formatter.Deserialize: header, int _ID, string _uid, bool, int, bool, Param<string>,
                // then one or two JSON strings.
                var header = U8();
                if (header == 255) return JValue.CreateNull();
                var obj = new JObject
                {
                    ["$header"] = header,
                    ["_ID"] = I32(),
                    ["_uid"] = LengthString(),
                    ["flag0"] = U8() != 0,
                    ["int1"] = I32(),
                    ["flag1"] = U8() != 0,
                    ["param"] = Value("Beyond.Gameplay.Actions.Param`1<string>", depth + 1),
                };
                for (var k = 0; k < jsonCount; k++)
                    obj[$"json{k}"] = ParseJsonOrString(LengthString());
                return obj;
            }
        }
    }
}

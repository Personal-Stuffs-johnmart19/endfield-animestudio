#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.Endfield
{
    /// <summary>
    /// FlatBuffers schemas recovered from the generated C# accessors in an IL2CPP map. Table fields are the instance
    /// getters in declaration order (vtable slot i is field i); struct fields are laid out with the FlatBuffers
    /// alignment rules from their getters' types.
    /// </summary>
    public sealed class EndfieldFlatBufferSchema
    {
        public const string Format = "endfield.flatbuffers-schema.v1";
        public const string SplitMapHeaderFile = "il2cpp-map.header.json";

        public sealed class FieldDef
        {
            public string Name { get; set; } = "";
            /// <summary>bool, int8, uint8, int16, uint16, int32, uint32, int64, uint64, float32, float64, string, or a type full name.</summary>
            public string Type { get; set; } = "";
            public bool Vector { get; set; }
            /// <summary>Byte offset inside a struct; unused for tables.</summary>
            public int Offset { get; set; }
        }

        public sealed class TypeDef
        {
            public string Name { get; set; } = "";
            public bool IsStruct { get; set; }
            public bool IsRoot { get; set; }
            public int Size { get; set; }
            public int Alignment { get; set; } = 1;
            public List<FieldDef> Fields { get; set; } = new();
        }

        public string SchemaFormat { get; set; } = Format;
        public SortedDictionary<string, TypeDef> Types { get; set; } = new(StringComparer.Ordinal);

        [JsonIgnore]
        public IEnumerable<TypeDef> Roots => Types.Values.Where(t => t.IsRoot);

        private static readonly Dictionary<string, (string Name, int Size)> Scalars = new(StringComparer.Ordinal)
        {
            ["System.Boolean"] = ("bool", 1), ["System.SByte"] = ("int8", 1), ["System.Byte"] = ("uint8", 1),
            ["System.Int16"] = ("int16", 2), ["System.UInt16"] = ("uint16", 2), ["System.Int32"] = ("int32", 4),
            ["System.UInt32"] = ("uint32", 4), ["System.Int64"] = ("int64", 8), ["System.UInt64"] = ("uint64", 8),
            ["System.Single"] = ("float32", 4), ["System.Double"] = ("float64", 8),
        };

        internal static int ScalarSize(string type) => type switch
        {
            "bool" or "int8" or "uint8" => 1,
            "int16" or "uint16" => 2,
            "int32" or "uint32" or "float32" => 4,
            "int64" or "uint64" or "float64" => 8,
            _ => 0,
        };

        private static readonly Regex Getter = new(@"^(?<ret>\S+) [^:]+::(?:get_(?<prop>[A-Za-z0-9_]+)\(\)|(?<vec>[A-Za-z0-9_]+)\(System\.Int32 j\))$", RegexOptions.CultureInvariant);

        public static EndfieldFlatBufferSchema Load(string path)
        {
            var schema = JsonConvert.DeserializeObject<EndfieldFlatBufferSchema>(File.ReadAllText(path))
                ?? throw new InvalidDataException($"{path} is empty.");
            if (schema.SchemaFormat != Format)
                throw new InvalidDataException($"{path} is not a {Format} file.");
            return schema;
        }

        public void Save(string path) => EndfieldDecompileTask.WriteAtomic(path, JsonConvert.SerializeObject(this, Formatting.Indented));

        /// <summary>Reads accessor types from an IL2CPP dump or the split type map published by export-resources.</summary>
        public static EndfieldFlatBufferSchema FromIl2CppMap(string mapPath)
        {
            if (Directory.Exists(mapPath))
                mapPath = Path.Combine(mapPath, SplitMapHeaderFile);
            if (string.Equals(Path.GetFileName(mapPath), SplitMapHeaderFile, StringComparison.OrdinalIgnoreCase))
                return FromSplitIl2CppMap(mapPath);

            var raw = new List<JObject>();
            using (var reader = new JsonTextReader(File.OpenText(mapPath)))
            {
                while (reader.Read())
                {
                    if (reader.TokenType != JsonToken.PropertyName || (string?)reader.Value != "types" || reader.Depth != 1)
                        continue;
                    reader.Read();
                    while (reader.Read() && reader.TokenType == JsonToken.StartObject)
                    {
                        AddAccessor(raw, JObject.Load(reader));
                    }
                    break;
                }
            }
            return FromTypes(raw);
        }

        private static EndfieldFlatBufferSchema FromSplitIl2CppMap(string headerPath)
        {
            var header = JObject.Parse(File.ReadAllText(headerPath));
            if ((int?)header["format"] != 1 || header["assemblies"] is not JObject assemblies ||
                (int?)header["typeCount"] is not int typeCount)
                throw new InvalidDataException($"{headerPath} is not a split IL2CPP type map header.");

            var directory = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(headerPath))!, "types");
            var shardNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var raw = new List<JObject>();
            var total = 0;
            foreach (var assembly in assemblies.Properties())
            {
                if (assembly.Value is not JObject info || info["parts"] is not JArray parts ||
                    (int?)info["types"] is not int expected)
                    throw new InvalidDataException($"{headerPath} has an invalid split type map entry for {assembly.Name}.");

                var count = 0;
                foreach (var part in parts)
                {
                    if (part.Type != JTokenType.String || (string?)part is not string name ||
                        name != Path.GetFileName(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                        !name.EndsWith(".jsonl", StringComparison.Ordinal) || !shardNames.Add(name))
                        throw new InvalidDataException($"{headerPath} has an invalid or duplicate type shard for {assembly.Name}.");

                    var shardPath = Path.Combine(directory, name);
                    try
                    {
                        foreach (var line in File.ReadLines(shardPath))
                        {
                            if (string.IsNullOrWhiteSpace(line))
                                continue;
                            AddAccessor(raw, JObject.Parse(line));
                            count++;
                        }
                    }
                    catch (JsonReaderException ex)
                    {
                        throw new InvalidDataException($"{shardPath} contains invalid type JSON.", ex);
                    }
                }

                if (count != expected)
                    throw new InvalidDataException($"{headerPath} declares {expected} types for {assembly.Name}, but its shards contain {count}.");
                total += count;
            }

            if (total != typeCount)
                throw new InvalidDataException($"{headerPath} declares {typeCount} types, but its shards contain {total}.");
            return FromTypes(raw);
        }

        private static void AddAccessor(List<JObject> raw, JObject type)
        {
            if (type["fields"] is JArray { Count: 1 } fields && (string?)fields[0]["name"] == "__p" &&
                (string?)fields[0]["type"] is "Google.FlatBuffers.Table" or "Google.FlatBuffers.Struct")
                raw.Add(type);
        }

        internal static EndfieldFlatBufferSchema FromTypes(IReadOnlyList<JObject> raw)
        {
            var schema = new EndfieldFlatBufferSchema();
            var names = raw.Select(t => (string)t["fullName"]!).ToHashSet(StringComparer.Ordinal);
            foreach (var type in raw)
            {
                var name = (string)type["fullName"]!;
                var def = new TypeDef { Name = name, IsStruct = (string?)type["fields"]![0]!["type"] == "Google.FlatBuffers.Struct" };
                foreach (var method in type["methods"]?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
                {
                    var methodName = (string?)method["name"] ?? "";
                    if ((bool?)method["static"] == true)
                    {
                        if (methodName.StartsWith("GetRootAs", StringComparison.Ordinal))
                            def.IsRoot = true;
                        continue;
                    }
                    var match = Getter.Match((string?)method["signature"] ?? "");
                    if (!match.Success)
                        continue;
                    var ret = match.Groups["ret"].Value;
                    var field = match.Groups["prop"].Success ? match.Groups["prop"].Value : match.Groups["vec"].Value;
                    if (match.Groups["prop"].Success && (field == "ByteBuffer" || (field.EndsWith("Length", StringComparison.Ordinal) && ret == "System.Int32" &&
                        def.Fields.Any(f => f.Vector && f.Name + "Length" == field))))
                        continue;
                    string fieldType;
                    if (Scalars.TryGetValue(ret, out var scalar))
                        fieldType = scalar.Name;
                    else if (ret == "System.String")
                        fieldType = "string";
                    else if (names.Contains(ret))
                        fieldType = ret;
                    else
                        throw new InvalidDataException($"{name}.{field} returns {ret}, which is not a FlatBuffers type.");
                    def.Fields.Add(new FieldDef { Name = field, Type = fieldType, Vector = match.Groups["vec"].Success });
                }
                schema.Types[name] = def;
            }
            foreach (var def in schema.Types.Values.Where(t => t.IsStruct))
                schema.Layout(def, new HashSet<string>(StringComparer.Ordinal));
            return schema;
        }

        private void Layout(TypeDef def, HashSet<string> visiting)
        {
            if (def.Size > 0 || def.Fields.Count == 0)
                return;
            if (!visiting.Add(def.Name))
                throw new InvalidDataException($"Struct {def.Name} contains itself.");
            var offset = 0;
            var alignment = 1;
            foreach (var field in def.Fields)
            {
                if (field.Vector || field.Type == "string")
                    throw new InvalidDataException($"Struct field {def.Name}.{field.Name} cannot be a vector or string.");
                int size, align;
                if (ScalarSize(field.Type) is > 0 and var scalar)
                    (size, align) = (scalar, scalar);
                else if (Types.TryGetValue(field.Type, out var nested) && nested.IsStruct)
                {
                    Layout(nested, visiting);
                    (size, align) = (nested.Size, nested.Alignment);
                }
                else
                    throw new InvalidDataException($"Struct field {def.Name}.{field.Name} has type {field.Type}.");
                offset = (offset + align - 1) / align * align;
                field.Offset = offset;
                offset += size;
                alignment = Math.Max(alignment, align);
            }
            def.Alignment = alignment;
            def.Size = (offset + alignment - 1) / alignment * alignment;
            visiting.Remove(def.Name);
        }

        internal int ElementSize(FieldDef field) =>
            ScalarSize(field.Type) is > 0 and var scalar ? scalar : field.Type == "string" || !Types[field.Type].IsStruct ? 4 : Types[field.Type].Size;
    }

    /// <summary>
    /// Decodes Endfield FlatBuffers files: plain buffers, or an LZ4Inv stream behind a little-endian uncompressed-size
    /// header. Every offset, vtable, string and vector is bounds-checked; a buffer that does not match the schema exactly
    /// is rejected rather than partially decoded.
    /// </summary>
    public sealed class EndfieldFlatBufferDecoder
    {
        public const int MaxUncompressedLength = 512 * 1024 * 1024;
        private static readonly UTF8Encoding StrictUtf8 = new(false, true);
        private readonly EndfieldFlatBufferSchema _schema;

        public EndfieldFlatBufferDecoder(EndfieldFlatBufferSchema schema) => _schema = schema;

        public sealed record Result(string RootType, bool Compressed, JObject Json);

        /// <summary>The FlatBuffer inside a file: the bytes themselves, or the LZ4Inv-decompressed payload.</summary>
        public static IEnumerable<(byte[] Buffer, bool Compressed)> Candidates(byte[] data)
        {
            if (data.Length >= 8)
            {
                var size = BinaryPrimitives.ReadUInt32LittleEndian(data);
                if (size is > 0 and <= MaxUncompressedLength)
                {
                    byte[]? decompressed = null;
                    try
                    {
                        var buffer = new byte[size];
                        if (LZ4Inv.Instance.Decompress(data.AsSpan(4), buffer) == buffer.Length)
                            decompressed = buffer;
                    }
                    catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or ArgumentOutOfRangeException)
                    {
                        decompressed = null;
                    }
                    if (decompressed != null)
                        yield return (decompressed, true);
                }
            }
            yield return (data, false);
        }

        /// <summary>Root tables named by the game's file names, for buffers that several schemas read exactly.</summary>
        private static readonly (string Prefix, string Type)[] FileRoots =
        {
            ("fb_version", "FBDynamicSceneVersionData"), ("fb_main_", "FBDynamicSceneChunkData"),
            ("FBStreamArea", "FBStreamAreaTotalData"), ("FBSceneFixPatch", "FBSceneFixPatchData"),
            ("fbgrids_", "FBFactoryChunkData"),
        };

        /// <summary>Decodes the file with the only root table type that matches it exactly, or null.</summary>
        public Result? Decode(byte[] data, string? fileName = null)
        {
            var hint = fileName == null ? null : FileRoots.FirstOrDefault(r => fileName.StartsWith(r.Prefix, StringComparison.OrdinalIgnoreCase)).Type;
            foreach (var (buffer, compressed) in Candidates(data))
            {
                var matches = new List<(string Type, JObject Json)>();
                foreach (var root in _schema.Roots)
                {
                    var json = TryRoot(buffer, root);
                    if (json != null)
                        matches.Add((root.Name, json));
                }
                if (matches.Count == 1)
                    return new Result(matches[0].Type, compressed, matches[0].Json);
                if (matches.Count > 1)
                {
                    // Prefer the type whose schema accounts for every vtable slot and leaves the fewest absent fields.
                    var named = matches.Where(m => hint != null && m.Type.EndsWith("." + hint, StringComparison.Ordinal)).ToList();
                    if (named.Count == 1)
                        return new Result(named[0].Type, compressed, named[0].Json);
                    var best = matches.OrderByDescending(m => m.Json.Count).ToList();
                    if (best[0].Json.Count > best[1].Json.Count)
                        return new Result(best[0].Type, compressed, best[0].Json);
                    throw new InvalidDataException($"The buffer matches several root types: {string.Join(", ", matches.Select(m => m.Type))}.");
                }
            }
            return null;
        }

        public sealed class TreeSummary
        {
            public int Decoded { get; set; }
            public int Undecoded { get; set; }
            /// <summary>
            /// Valid FlatBuffers whose schema is compiled into the native engine: written decompressed as &lt;path&gt;.fb (when
            /// compressed) and, on request, as an inferred &lt;path&gt;.structure.json.
            /// </summary>
            public int NativeSchema { get; set; }
            public SortedDictionary<string, int> RootTypes { get; set; } = new(StringComparer.Ordinal);
        }

        /// <summary>
        /// Decodes every *.bytes file under <paramref name="inputRoot"/> to <c>&lt;outputRoot&gt;/&lt;path&gt;.json</c>. Each file
        /// gets a line in decode-results.jsonl; decode-summary.json is written last, so its presence marks a finished tree.
        /// </summary>
        public TreeSummary DecodeTree(string inputRoot, string outputRoot, Action<int, int>? progress = null, bool inferStructure = false,
            System.Threading.CancellationToken cancellationToken = default)
            => DecodeTree(EndfieldFileTree.FromDirectory(inputRoot), outputRoot, progress, inferStructure, cancellationToken);

        /// <summary>Decodes every *.bytes file of <paramref name="input"/> (a folder or a VFS block read in memory).</summary>
        public TreeSummary DecodeTree(EndfieldFileTree input, string outputRoot, Action<int, int>? progress = null, bool inferStructure = false,
            System.Threading.CancellationToken cancellationToken = default)
        {
            var summary = new TreeSummary();
            Directory.CreateDirectory(outputRoot);
            File.Delete(Path.Combine(outputRoot, "decode-summary.json"));
            var files = input.Files.Where(f => f.EndsWith(".bytes", StringComparison.OrdinalIgnoreCase)).ToList();
            // Files decode independently (the schema is read-only), in parallel batches; results keep the listing order.
            (string Line, int Kind, string? RootType) Process(string relative)
            {
                Result? result;
                string? error = null;
                byte[]? data = null;
                try
                {
                    data = input.Read(relative);
                    result = Decode(data, Path.GetFileName(relative));
                }
                catch (InvalidDataException e)
                {
                    (result, error) = (null, e.Message);
                }
                if (result == null)
                {
                    if (data != null && EndfieldFlatBufferStructure.Locate(data) is var (buffer, compressed))
                    {
                        if (compressed)
                            WriteBytes(Path.Combine(outputRoot, relative + ".fb"), buffer);
                        if (inferStructure && EndfieldFlatBufferStructure.Infer(data) is { } structure)
                            WriteJson(Path.Combine(outputRoot, relative + ".structure.json"), structure.Json, indented: false);
                        return (JsonConvert.SerializeObject(new { path = relative, decoded = false, nativeSchema = true, compressed,
                            error = error ?? "A FlatBuffer whose schema is compiled into the native engine." }), 1, null);
                    }
                    return (JsonConvert.SerializeObject(new { path = relative, decoded = false, error = error ?? "No recovered FlatBuffers schema matches this file." }), 2, null);
                }
                WriteJson(Path.Combine(outputRoot, relative + ".json"), result.Json);
                return (JsonConvert.SerializeObject(new { path = relative, decoded = true, rootType = result.RootType, compressed = result.Compressed }), 0, result.RootType);
            }
            using (var results = new StreamWriter(Path.Combine(outputRoot, "decode-results.jsonl"), false, new UTF8Encoding(false)))
            {
                foreach (var (line, kind, rootType) in EndfieldFileTree.ProcessInOrder(files, Process, progress, cancellationToken))
                {
                    results.WriteLine(line);
                    if (kind == 0)
                    {
                        summary.Decoded++;
                        summary.RootTypes[rootType!] = summary.RootTypes.GetValueOrDefault(rootType!) + 1;
                    }
                    else if (kind == 1)
                        summary.NativeSchema++;
                    else
                        summary.Undecoded++;
                }
            }
            progress?.Invoke(files.Count, files.Count);
            EndfieldDecompileTask.WriteAtomic(Path.Combine(outputRoot, "decode-summary.json"), JsonConvert.SerializeObject(summary, Formatting.Indented));
            return summary;
        }

        internal static void WriteJson(string target, JToken document, bool indented = true)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var temporary = target + ".partial";
            using (var writer = new StreamWriter(temporary, false, new UTF8Encoding(false)))
            using (var json = new JsonTextWriter(writer) { Formatting = indented ? Formatting.Indented : Formatting.None, Indentation = 1 })
                document.WriteTo(json);
            File.Move(temporary, target, overwrite: true);
        }

        private static void WriteBytes(string target, byte[] data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllBytes(target + ".partial", data);
            File.Move(target + ".partial", target, overwrite: true);
        }

        private JObject? TryRoot(byte[] buffer, EndfieldFlatBufferSchema.TypeDef root)
        {
            try
            {
                if (buffer.Length < 8)
                    return null;
                var json = ReadTable(buffer, (int)U32(buffer, 0), root, 0);
                json.AddFirst(new JProperty("$type", root.Name));
                return json;
            }
            catch (InvalidDataException)
            {
                return null;
            }
        }

        private JObject ReadTable(byte[] b, long position, EndfieldFlatBufferSchema.TypeDef type, int depth)
        {
            if (type.IsStruct)
                throw new InvalidDataException($"{type.Name} is a struct.");
            if (depth > 64)
                throw new InvalidDataException("Tables nest too deeply.");
            Check(b, position, 4);
            var vtable = position - BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan((int)position));
            Check(b, vtable, 4);
            var vtableSize = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan((int)vtable));
            var objectSize = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan((int)vtable + 2));
            if (vtableSize < 4 || (vtableSize & 1) != 0 || objectSize < 4)
                throw new InvalidDataException("Invalid vtable header.");
            Check(b, vtable, vtableSize);
            Check(b, position, objectSize);
            var slots = (vtableSize - 4) / 2;
            if (slots > type.Fields.Count)
                throw new InvalidDataException($"{type.Name} has {slots} slots but the schema has {type.Fields.Count} fields.");
            var json = new JObject();
            for (var slot = 0; slot < slots; slot++)
            {
                var fieldOffset = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan((int)vtable + 4 + slot * 2));
                if (fieldOffset == 0)
                    continue;
                var field = type.Fields[slot];
                var width = field.Vector || field.Type == "string" || !IsInline(field) ? 4 : InlineSize(field);
                if (fieldOffset < 4 || fieldOffset + width > objectSize)
                    throw new InvalidDataException($"{type.Name}.{field.Name} lies outside its table.");
                var at = position + fieldOffset;
                json[field.Name] = field.Vector ? ReadVector(b, Deref(b, at), field, depth)
                    : field.Type == "string" ? ReadString(b, Deref(b, at))
                    : IsInline(field) ? ReadInline(b, at, field.Type)
                    : ReadTable(b, Deref(b, at), _schema.Types[field.Type], depth + 1);
            }
            return json;
        }

        private bool IsInline(EndfieldFlatBufferSchema.FieldDef field) =>
            EndfieldFlatBufferSchema.ScalarSize(field.Type) > 0 || _schema.Types[field.Type].IsStruct;

        private int InlineSize(EndfieldFlatBufferSchema.FieldDef field) => _schema.ElementSize(field);

        private JToken ReadInline(byte[] b, long at, string type)
        {
            if (EndfieldFlatBufferSchema.ScalarSize(type) is > 0 and var size)
            {
                Check(b, at, size);
                var s = b.AsSpan((int)at);
                return type switch
                {
                    "bool" => s[0] switch { 0 => false, 1 => true, _ => throw new InvalidDataException("Boolean is not 0 or 1.") },
                    "int8" => (sbyte)s[0],
                    "uint8" => s[0],
                    "int16" => BinaryPrimitives.ReadInt16LittleEndian(s),
                    "uint16" => BinaryPrimitives.ReadUInt16LittleEndian(s),
                    "int32" => BinaryPrimitives.ReadInt32LittleEndian(s),
                    "uint32" => BinaryPrimitives.ReadUInt32LittleEndian(s),
                    "int64" => BinaryPrimitives.ReadInt64LittleEndian(s),
                    "uint64" => BinaryPrimitives.ReadUInt64LittleEndian(s),
                    "float32" => Float32(BinaryPrimitives.ReadSingleLittleEndian(s)),
                    _ => Float(BinaryPrimitives.ReadDoubleLittleEndian(s)),
                };
            }
            var def = _schema.Types[type];
            Check(b, at, def.Size);
            var json = new JObject();
            foreach (var field in def.Fields)
                json[field.Name] = ReadInline(b, at + field.Offset, field.Type);
            return json;
        }

        /// <summary>Finite floats as numbers; NaN and infinities as strings so the output stays valid JSON.</summary>
        private static JToken Float(double value) => double.IsFinite(value) ? new JValue(value) : new JValue(value.ToString(System.Globalization.CultureInfo.InvariantCulture));

        private static JToken Float32(float value) => float.IsFinite(value) ? new JValue(value) : new JValue(value.ToString(System.Globalization.CultureInfo.InvariantCulture));

        private JArray ReadVector(byte[] b, long position, EndfieldFlatBufferSchema.FieldDef field, int depth)
        {
            Check(b, position, 4);
            var count = U32(b, position);
            var element = _schema.ElementSize(field);
            Check(b, position + 4, count * element);
            var array = new JArray();
            for (long i = 0, at = position + 4; i < count; i++, at += element)
                array.Add(field.Type == "string" ? ReadString(b, Deref(b, at))
                    : IsInline(field) ? ReadInline(b, at, field.Type)
                    : ReadTable(b, Deref(b, at), _schema.Types[field.Type], depth + 1));
            return array;
        }

        private static string ReadString(byte[] b, long position)
        {
            Check(b, position, 4);
            var length = U32(b, position);
            Check(b, position + 4, length + 1);
            if (b[position + 4 + length] != 0)
                throw new InvalidDataException("String is not null-terminated.");
            try
            {
                return StrictUtf8.GetString(b, (int)position + 4, (int)length);
            }
            catch (DecoderFallbackException e)
            {
                throw new InvalidDataException("String is not UTF-8.", e);
            }
        }

        private static long Deref(byte[] b, long at)
        {
            Check(b, at, 4);
            return at + U32(b, at);
        }

        private static long U32(byte[] b, long at) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan((int)at));

        private static void Check(byte[] b, long at, long length)
        {
            if (at < 0 || length < 0 || at + length > b.Length)
                throw new InvalidDataException("Offset outside the buffer.");
        }
    }
}

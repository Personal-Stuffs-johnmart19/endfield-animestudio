using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Cpp2IL.Core.Model.Contexts;
using Cpp2IL.Core.Model.CustomAttributes;
using Cpp2IL.Core.Utils;
using Iced.Intel;
using LibCpp2IL;
using Newtonsoft.Json;

namespace AnimeStudio.Il2Cpp
{
    /// <summary>One protobuf field of a client message; <paramref name="Wire"/> is its ProtoMember attribute, when it has one.</summary>
    public sealed record ProtocolField(string Name, int Number, string CsType, string Type, bool Repeated, ProtocolWire? Wire = null);

    /// <summary>
    /// A <c>ProtoBuf.ProtoMemberAttribute</c> on a message property, decoded from its metadata attribute blob: the wire
    /// name, field number, packing and data format protobuf-net serializes the property with. Named properties the
    /// blob omits keep the attribute's defaults (not packed, <c>DataFormat.Default</c> = 0).
    /// </summary>
    public sealed record ProtocolWire(string Owner, string Property, uint Token, string ReturnType, int Number, string? Name, bool Packed, int DataFormat,
        IReadOnlyList<object?> ConstructorArguments, IReadOnlyDictionary<string, object?> NamedProperties, string BlobHex);

    /// <summary>A message id registration: the message class and the id it is sent with.</summary>
    public sealed record ProtocolRegistration(string Message, int Id);

    /// <summary>The client's protobuf protocol, recovered from the IL2CPP model.</summary>
    public sealed class ProtocolSchema
    {
        public SortedDictionary<string, List<ProtocolField>> Messages { get; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, List<KeyValuePair<string, long>>> Enums { get; } = new(StringComparer.Ordinal);
        /// <summary>Message class name to packet id, from the CS/SC message id enums.</summary>
        public SortedDictionary<string, int> PacketIds { get; } = new(StringComparer.Ordinal);
        public List<ProtocolRegistration> Registrations { get; } = new();
        public string RegistrySource { get; set; } = "";
        /// <summary>Every ProtoMember attribute on a Proto property, including types without field number constants.</summary>
        public List<ProtocolWire> WireAttributes { get; } = new();

        /// <summary>Registered ids that disagree with the enum packet ids (empty for a consistent client).</summary>
        public IEnumerable<string> Mismatches =>
            Registrations.Where(r => PacketIds.TryGetValue(r.Message, out var id) && id != r.Id).Select(r => $"{r.Message}: registry {r.Id}, enum {PacketIds[r.Message]}");

        public void Save(string directory)
        {
            Directory.CreateDirectory(directory);
            var schema = new
            {
                messages = Messages.ToDictionary(m => m.Key, m => new { fields = m.Value.Select(f => new
                {
                    name = f.Name, number = f.Number, cs_type = f.CsType, type = f.Type, repeated = f.Repeated,
                    wire_name = f.Wire?.Name, packed = f.Wire?.Packed, data_format = f.Wire?.DataFormat,
                }) }),
                enums = Enums.ToDictionary(e => e.Key, e => e.Value.Select(v => new { name = v.Key, value = v.Value })),
                packet_ids = PacketIds,
            };
            File.WriteAllText(Path.Combine(directory, "schema.json"), JsonConvert.SerializeObject(schema, Formatting.Indented));
            var registry = new
            {
                source = RegistrySource,
                registrations = Registrations.Select(r => new { message = r.Message, id = r.Id }),
                mismatch = Mismatches,
                not_in_schema = Registrations.Where(r => !Messages.ContainsKey(r.Message)).Select(r => r.Message),
                schema_ids_not_registered = PacketIds.Keys.Except(Registrations.Select(r => r.Message)),
            };
            File.WriteAllText(Path.Combine(directory, "registry.json"), JsonConvert.SerializeObject(registry, Formatting.Indented));
            File.WriteAllText(Path.Combine(directory, "endfield.proto"), ToProto());
            var wire = new
            {
                schema_version = 1,
                limits = new[]
                {
                    "Static ProtoMember attribute blobs from the IL2CPP metadata; omitted named properties keep the attribute defaults.",
                    "Packing and DataFormat describe serialization only; they do not prove transport fragmentation or state ownership.",
                },
                records = WireAttributes.Select(w => new
                {
                    owner = "Proto." + w.Owner,
                    property = new { name = w.Property, token = $"0x{w.Token:x8}" },
                    return_type = w.ReturnType,
                    attribute_blob_bytes = w.BlobHex.Length / 2,
                    attribute_blob_hex = w.BlobHex,
                    attributes = new[] { new { type = ProtocolExtractor.ProtoMemberAttribute, constructor_arguments = w.ConstructorArguments, named_properties = w.NamedProperties } },
                    field_number = w.Number,
                    is_packed = w.Packed,
                    data_format = w.DataFormat,
                }),
            };
            File.WriteAllText(Path.Combine(directory, "wire-attributes.json"), JsonConvert.SerializeObject(wire, Formatting.Indented));
        }

        private static readonly HashSet<string> PackableTypes = new(StringComparer.Ordinal)
            { "int32", "uint32", "int64", "uint64", "sint32", "sint64", "fixed32", "fixed64", "sfixed32", "sfixed64", "bool", "float", "double" };

        /// <summary>proto3 text: field numbers and names are exact metadata constants; types follow the C# property types.</summary>
        public string ToProto()
        {
            var text = new StringBuilder();
            text.AppendLine("// Reconstructed by AnimeStudio from the client's IL2CPP metadata (Cpp2IL model).");
            text.AppendLine("// Field numbers and names are exact metadata constants; types come from C# property types.");
            text.AppendLine("syntax = \"proto3\";");
            text.AppendLine("package Proto;");
            foreach (var (name, members) in Enums.Where(e => !e.Key.Contains('.')))
            {
                text.AppendLine().AppendLine($"enum {name} {{");
                foreach (var (member, value) in members)
                    text.AppendLine($"  {name}_{member} = {value};");
                text.AppendLine("}");
            }
            foreach (var (name, fields) in Messages)
            {
                text.AppendLine().AppendLine($"message {name.Replace('.', '_')} {{");
                if (PacketIds.TryGetValue(name, out var id))
                    text.AppendLine($"  // packet id {id}");
                foreach (var field in fields.OrderBy(f => f.Number))
                {
                    // proto3 packs repeated scalars by default; the client's attribute says what it actually writes.
                    var packed = field.Repeated && field.Wire != null && (PackableTypes.Contains(field.Type) || Enums.ContainsKey(field.Type)) ? $" [packed = {(field.Wire.Packed ? "true" : "false")}]" : "";
                    text.AppendLine($"  {(field.Repeated ? "repeated " : "")}{field.Type.Replace('.', '_')} {field.Name} = {field.Number}{packed};");
                }
                text.AppendLine("}");
            }
            return text.ToString();
        }
    }

    /// <summary>
    /// Recovers the client's protobuf protocol from the IL2CPP model:
    /// <list type="bullet">
    /// <item>Messages: generated classes in namespace <c>Proto</c> keep <c>const int &lt;Name&gt;FieldNumber</c> and a
    /// property <c>&lt;Name&gt;</c> whose C# type gives the wire type.</item>
    /// <item>Packet ids: the <c>Proto.CSMessageID</c> / <c>Proto.SCMessageID</c> enum members, joined to message classes
    /// by their alphanumeric name (<c>CsGmCommand</c> is <c>CS_GM_COMMAND</c>).</item>
    /// <item>Registry: <c>Proto.ProtoRegistry..cctor</c> loads <c>typeof(Proto.Message)</c> from a metadata cell, then
    /// <c>mov edx, id</c> and calls the <c>ProtoMessageRegistration</c> constructor once per message. The whole function
    /// is disassembled (Iced) up to the next method, so long functions are not truncated.</item>
    /// </list>
    /// </summary>
    public static class ProtocolExtractor
    {
        private const string Namespace = "Proto";
        public const string ProtoMemberAttribute = "ProtoBuf.ProtoMemberAttribute";

        private static readonly Dictionary<string, (string Cs, string Proto)> Scalars = new(StringComparer.Ordinal)
        {
            ["System.Int32"] = ("int", "int32"), ["System.UInt32"] = ("uint", "uint32"), ["System.Int64"] = ("long", "int64"),
            ["System.UInt64"] = ("ulong", "uint64"), ["System.Boolean"] = ("bool", "bool"), ["System.Single"] = ("float", "float"),
            ["System.Double"] = ("double", "double"), ["System.String"] = ("string", "string"), ["System.Byte[]"] = ("byte[]", "bytes"),
            ["Google.Protobuf.ByteString"] = ("ByteString", "bytes"),
        };

        public static ProtocolSchema Extract(ApplicationAnalysisContext context, Action<string>? log = null)
        {
            var schema = new ProtocolSchema();
            var candidates = new List<string>(); // fieldless classes: messages only if a packet id names them
            var types = context.AllTypes.Where(t => t.Namespace == Namespace || t.UltimateDeclaringType.Namespace == Namespace).ToList();
            foreach (var type in types)
            {
                var name = LocalName(type);
                var wires = new Dictionary<string, ProtocolWire>(StringComparer.Ordinal);
                foreach (var property in type.Properties)
                    if (ReadWire(name, property) is { } wire)
                    {
                        wires[property.Name] = wire;
                        schema.WireAttributes.Add(wire);
                    }
                if (type.IsEnumType)
                {
                    var members = type.Fields.Where(f => f.IsStatic && f.DefaultConstantValue != null)
                        .Select(f => new KeyValuePair<string, long>(f.Name, Convert.ToInt64(f.DefaultConstantValue))).ToList();
                    if (members.Count > 0)
                        schema.Enums[name] = members;
                    continue;
                }
                var fields = new List<ProtocolField>();
                foreach (var constant in type.Fields.Where(f => f.IsStatic && f.Name.EndsWith("FieldNumber", StringComparison.Ordinal) && f.DefaultConstantValue is int))
                {
                    var fieldName = constant.Name[..^"FieldNumber".Length];
                    // Bytes fields are exposed as <Name>Bytes (ProtoBytes) with span/memory accessors.
                    var property = type.Properties.FirstOrDefault(p => p.Name == fieldName) ?? type.Properties.FirstOrDefault(p => p.Name == fieldName + "Bytes");
                    if (property == null)
                        continue;
                    var (cs, proto, repeated) = Describe(property.PropertyType);
                    fields.Add(new ProtocolField(fieldName, (int)constant.DefaultConstantValue!, cs, proto, repeated, wires.GetValueOrDefault(property.Name)));
                }
                if (fields.Count > 0)
                    schema.Messages[name] = fields.OrderBy(f => f.Number).ToList();
                else if (type.DeclaringType == null && !type.IsValueType && !type.IsStatic)
                    candidates.Add(name);
            }

            // Packet ids from the message id enums, joined by alphanumeric name.
            static string Key(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
            var byKey = schema.Messages.Keys.Where(k => !k.Contains('.')).Concat(candidates).GroupBy(Key).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single());
            foreach (var enumName in new[] { "CSMessageID", "SCMessageID" })
                if (schema.Enums.TryGetValue(enumName, out var members))
                    foreach (var (member, value) in members)
                        if (byKey.TryGetValue(Key(member), out var message))
                        {
                            schema.PacketIds[message] = (int)value;
                            if (!schema.Messages.ContainsKey(message))
                                schema.Messages[message] = new List<ProtocolField>();
                        }

            ReadRegistry(context, schema, log);
            log?.Invoke($"Protocol: {schema.Messages.Count} messages, {schema.Enums.Count} enums, {schema.PacketIds.Count} packet ids, {schema.Registrations.Count} registrations.");
            return schema;
        }

        /// <summary>The property's ProtoMember attribute (constructor field number, named Name/IsPacked/DataFormat), or null.</summary>
        private static ProtocolWire? ReadWire(string owner, PropertyAnalysisContext property)
        {
            if (property.RawIl2CppCustomAttributeData.Length == 0)
                return null;
            try
            {
                property.AnalyzeCustomAttributeData(allowAnalysis: false);
            }
            catch (Exception)
            {
                return null; // an attribute blob Cpp2IL cannot read
            }
            var attribute = property.CustomAttributes?.FirstOrDefault(a => a.Constructor.DeclaringType?.FullName == ProtoMemberAttribute);
            if (attribute == null)
                return null;
            var arguments = attribute.ConstructorParameters.Select(Value).ToList();
            var named = new SortedDictionary<string, object?>(StringComparer.Ordinal);
            foreach (var set in attribute.Properties)
                named[set.Property.Name] = Value(set.Value);
            foreach (var set in attribute.Fields)
                named[set.Field.Name] = Value(set.Value);
            var number = arguments.Count > 0 && arguments[0] is IConvertible tag ? Convert.ToInt32(tag) : -1;
            var packed = named.TryGetValue("IsPacked", out var isPacked) && isPacked is true;
            var format = named.TryGetValue("DataFormat", out var dataFormat) && dataFormat is IConvertible f ? Convert.ToInt32(f) : 0;
            return new ProtocolWire(owner, property.Name, property.Token, property.PropertyType.FullName, number, named.GetValueOrDefault("Name") as string, packed, format,
                arguments, named, Convert.ToHexString(property.RawIl2CppCustomAttributeData.ToArray()).ToLowerInvariant());
        }

        private static object? Value(BaseCustomAttributeParameter parameter) => parameter switch
        {
            CustomAttributeEnumParameter e => e.UnderlyingPrimitiveParameter.PrimitiveValue,
            CustomAttributePrimitiveParameter p => p.PrimitiveValue,
            CustomAttributeArrayParameter a => a.IsNullArray ? null : a.ArrayElements.Select(Value).ToList(),
            CustomAttributeTypeParameter t => t.ToString(),
            _ => null,
        };

        private static (string Cs, string Proto, bool Repeated) Describe(TypeAnalysisContext type)
        {
            if (type is GenericInstanceTypeAnalysisContext generic)
            {
                var genericName = generic.GenericType.Name.Split('`')[0];
                var arguments = generic.GenericArguments.Select(a => Describe(a)).ToList();
                var cs = $"{genericName}<{string.Join(", ", arguments.Select(a => a.Cs))}>";
                if (genericName == "MapField" && arguments.Count == 2)
                    return (cs, $"map<{arguments[0].Proto}, {arguments[1].Proto}>", false);
                if (genericName.EndsWith("RepeatedField", StringComparison.Ordinal) && arguments.Count == 1)
                    return (cs, arguments[0].Proto, true);
                return (cs, cs, false);
            }
            if (Scalars.TryGetValue(type.FullName, out var scalar))
                return (scalar.Cs, scalar.Proto, false);
            if (type.Name is "ProtoBytes" or "ByteString")
                return (type.Name, "bytes", false);
            var local = type.Namespace == Namespace || type.UltimateDeclaringType.Namespace == Namespace ? LocalName(type) : type.Name;
            return (local, local, false);
        }

        /// <summary>A Proto type's name without the namespace, nested types joined with '.'.</summary>
        private static string LocalName(TypeAnalysisContext type) =>
            type.DeclaringType == null ? type.Name : LocalName(type.DeclaringType) + "." + type.Name;

        private static void ReadRegistry(ApplicationAnalysisContext context, ProtocolSchema schema, Action<string>? log)
        {
            var registry = context.AllTypes.FirstOrDefault(t => t.Namespace == Namespace && t.Name == "ProtoRegistry");
            var cctor = registry?.Methods.FirstOrDefault(m => m.Name == ".cctor");
            var registration = context.AllTypes.FirstOrDefault(t => t.Namespace == Namespace && t.Name == "ProtoMessageRegistration");
            var targets = registration?.Methods.Where(m => m.Name == ".ctor" && m.UnderlyingPointer != 0).Select(m => m.UnderlyingPointer).ToHashSet() ?? new HashSet<ulong>();
            if (cctor == null || cctor.UnderlyingPointer == 0 || targets.Count == 0)
            {
                log?.Invoke("Protocol: Proto.ProtoRegistry..cctor or the ProtoMessageRegistration constructor was not found; no registry.");
                return;
            }
            var start = cctor.UnderlyingPointer;
            // The function ends where the next method begins.
            var end = context.AllTypes.SelectMany(t => t.Methods).Select(m => m.UnderlyingPointer).Where(p => p > start).DefaultIfEmpty(start + 0x100000).Min();
            var binary = context.Binary;
            var raw = binary.MapVirtualAddressToRaw(start);
            var content = binary.GetRawBinaryContent();
            var length = (int)Math.Min((long)(end - start), content.Length - raw);
            var code = content.Slice((int)raw, length).ToArray();

            var decoder = Iced.Intel.Decoder.Create(binary.is32Bit ? 32 : 64, new ByteArrayCodeReader(code), start);
            string? message = null;
            int? id = null;
            var calls = 0;
            while (decoder.IP < start + (ulong)length)
            {
                var instruction = decoder.Decode();
                if (instruction.IsInvalid)
                    continue;
                if (instruction.IsIPRelativeMemoryOperand && context.LibCpp2IlContext.GetAnyGlobalByAddress(instruction.IPRelativeMemoryAddress) is { Type: MetadataUsageType.TypeInfo or MetadataUsageType.Type } usage)
                {
                    var resolved = context.ResolveIl2CppType(usage.AsType());
                    if (resolved != null && (resolved.Namespace == Namespace || resolved.UltimateDeclaringType.Namespace == Namespace))
                        message = LocalName(resolved);
                }
                else if (instruction.Mnemonic == Mnemonic.Mov && instruction.Op0Kind == OpKind.Register && instruction.Op0Register == Register.EDX
                         && instruction.Op1Kind is OpKind.Immediate32 or OpKind.Immediate8to32)
                    id = (int)instruction.GetImmediate(1);
                else if (instruction.FlowControl == FlowControl.Call && targets.Contains(instruction.NearBranchTarget))
                {
                    calls++;
                    if (message != null && id != null)
                        schema.Registrations.Add(new ProtocolRegistration(message, id.Value));
                    message = null;
                    id = null;
                }
            }
            schema.RegistrySource = $"Proto.ProtoRegistry..cctor @ 0x{start:x}, {length} bytes, {calls} registration calls";
        }
    }
}

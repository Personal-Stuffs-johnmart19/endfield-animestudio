using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Cpp2IL.Core.Model.Contexts;
using Newtonsoft.Json;

namespace AnimeStudio.Il2Cpp
{
    /// <summary>What the iFix decoder needs from the game's managed code.</summary>
    public interface IIFixSymbols
    {
        /// <summary>The name of an <c>IFix.Core.Code</c> opcode (the enum is shuffled per build), or null.</summary>
        string? OpcodeName(int code);

        /// <summary>How many methods an anonymous storey implements for an interface (its public instance methods), or null when the interface is unknown or ambiguous.</summary>
        int? InterfaceMethodCount(string interfaceType);

        /// <summary>The managed methods a patch target may replace: same declaring type, name and parameter count.</summary>
        IReadOnlyList<IFixNativeMethod> Methods(string typeName, string name, int parameterCount);
    }

    /// <summary>A managed method that a patch target may replace, with its native code address.</summary>
    public sealed record IFixNativeMethod(string Type, string Name, IReadOnlyList<string> ParameterTypes, ulong Rva, uint Token, string Image);

    /// <summary>
    /// Decodes InjectFix (iFix) hot patches (<c>IFixPatchOut/*.patch.bytes</c>): the VM methods that replace managed methods
    /// at run time, their external types, methods, fields and strings, and the patch targets matched to the managed
    /// methods (and native addresses) they replace. The layout follows <c>IFix.Core.PatchManager.LoadInternal</c>: a
    /// 128-byte prefix (kept, not validated), magic <c>0x2df86fa52cf233a2</c>, then the serialized tables. Strings use
    /// .NET's 7-bit length prefix.
    /// </summary>
    public static class IFixPatchDecoder
    {
        public const ulong Magic = 0x2df86fa52cf233a2;
        public const int PayloadOffset = 128;

        public sealed class Result
        {
            public string File { get; set; } = "";
            public string Sha256 { get; set; } = "";
            public bool Complete { get; set; }
            public string? Error { get; set; }
            public long? ErrorOffset { get; set; }
            public int PayloadOffset { get; set; } = IFixPatchDecoder.PayloadOffset;
            public string Magic { get; set; } = "";
            public string Bridge { get; set; } = "";
            public List<string> ExternalTypes { get; set; } = new();
            public List<VmMethod> VmMethods { get; set; } = new();
            public List<MethodRef> ExternalMethods { get; set; } = new();
            public List<string> Strings { get; set; } = new();
            public List<FieldRef> Fields { get; set; } = new();
            public List<StaticField> StaticFields { get; set; } = new();
            public List<AnonymousStorey> AnonymousStoreys { get; set; } = new();
            public string Wrappers { get; set; } = "";
            public string Assembly { get; set; } = "";
            public long TargetTableOffset { get; set; }
            public List<Target> Targets { get; set; } = new();
            public List<string> NewClasses { get; set; } = new();
            public long EndOffset { get; set; }
            public long RemainingBytes { get; set; }
        }

        public sealed record Instruction(int Pc, int Code, string Opcode, int Operand);
        public sealed record VmMethod(int Id, long FileOffset, List<Instruction> Instructions, List<int[]> ExceptionHandlers);
        public sealed record Parameter(string? Type, string? GenericName);

        public class MethodRef
        {
            public long FileOffset { get; set; }
            public bool Generic { get; set; }
            public string Owner { get; set; } = "";
            public string Name { get; set; } = "";
            public List<string> GenericArguments { get; set; } = new();
            public List<Parameter> Parameters { get; set; } = new();
        }

        public sealed record FieldRef(long FileOffset, bool New, string Owner, string Name, string? FieldType, int? InitializerVmMethod);
        public sealed record StaticField(string Type, int CctorVmMethod);
        public sealed record InterfaceImplementation(string Type, List<int> VmMethods);
        public sealed record AnonymousStorey(List<int> FieldTypes, int Ctor, int CtorParameters, List<InterfaceImplementation> Interfaces, List<int> Vtable);
        public sealed record ExternalCall(int VmMethodId, int Pc, int ExternalIndex, string Owner, string Name, int ArgumentCount);
        public sealed record DynamicCall(int VmMethodId, int Pc, string Opcode, int Operand);

        public sealed class Target : MethodRef
        {
            public int VmMethodId { get; set; }
            public List<IFixNativeMethod> NativeCandidates { get; set; } = new();
            /// <summary>The single candidate whose parameter types match exactly, or null.</summary>
            public IFixNativeMethod? NativeMatch { get; set; }
            public List<int> ReachableVmMethods { get; set; } = new();
            public List<ExternalCall> ExternalCallSites { get; set; } = new();
            public List<DynamicCall> UnresolvedDynamicDispatchSites { get; set; } = new();
        }

        private sealed class Reader
        {
            private readonly byte[] _data;
            public long Position;
            public Reader(byte[] data, long position) { _data = data; Position = position; }

            public byte[] Read(int count)
            {
                if (count < 0 || Position + count > _data.Length)
                    throw new InvalidDataException($"end of data at {Position} (needs {count} bytes)");
                var result = _data.AsSpan((int)Position, count).ToArray();
                Position += count;
                return result;
            }

            public int Int() => BitConverter.ToInt32(Read(4));
            public ulong ULong() => BitConverter.ToUInt64(Read(8));

            public bool Bool()
            {
                var value = Read(1)[0];
                if (value > 1)
                    throw new InvalidDataException($"not a boolean ({value}) at {Position - 1}");
                return value == 1;
            }

            public int Count(string label)
            {
                var count = Int();
                if (count is < 0 or > 200_000)
                    throw new InvalidDataException($"invalid {label} count {count} at {Position - 4}");
                return count;
            }

            public string String()
            {
                int length = 0, shift = 0;
                for (var i = 0; i < 5; i++)
                {
                    var b = Read(1)[0];
                    length |= (b & 0x7F) << shift;
                    if ((b & 0x80) == 0)
                        return Encoding.UTF8.GetString(Read(length));
                    shift += 7;
                }
                throw new InvalidDataException($"bad 7-bit string length at {Position}");
            }
        }

        /// <summary>The type name without its assembly qualifier or generic argument list.</summary>
        public static string TypeName(string assemblyQualified) => assemblyQualified.Split("[[", 2)[0].Split(',', 2)[0].Trim();

        public static Result Decode(byte[] data, string file, IIFixSymbols symbols)
        {
            var result = new Result { File = file, Sha256 = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant() };
            var reader = new Reader(data, PayloadOffset);
            try
            {
                var magic = reader.ULong();
                result.Magic = $"0x{magic:x}";
                if (magic != Magic)
                    throw new InvalidDataException($"magic {result.Magic} is not iFix's 0x{Magic:x}");
                result.Bridge = reader.String();
                var types = result.ExternalTypes;
                for (int i = 0, n = reader.Count("external types"); i < n; i++)
                    types.Add(reader.String());
                string TypeRef()
                {
                    var index = reader.Int();
                    if (index < 0 || index >= types.Count)
                        throw new InvalidDataException($"type index {index} outside the pool at {reader.Position - 4}");
                    return types[index];
                }
                for (int m = 0, n = reader.Count("VM methods"); m < n; m++)
                {
                    var offset = reader.Position;
                    var instructions = new List<Instruction>();
                    for (int pc = 0, count = reader.Count("instructions"); pc < count; pc++)
                    {
                        var code = reader.Int();
                        var operand = reader.Int();
                        instructions.Add(new Instruction(pc, code, symbols.OpcodeName(code) ?? "<inline-data-or-unresolved>", operand));
                    }
                    var handlers = new List<int[]>();
                    for (int h = 0, count = reader.Count("exception handlers"); h < count; h++)
                        handlers.Add(Enumerable.Range(0, 6).Select(_ => reader.Int()).ToArray());
                    result.VmMethods.Add(new VmMethod(m, offset, instructions, handlers));
                }
                void ReadMethod(MethodRef method)
                {
                    method.FileOffset = reader.Position;
                    method.Generic = reader.Bool();
                    method.Owner = TypeRef();
                    method.Name = reader.String();
                    if (method.Generic)
                    {
                        for (int i = 0, n = reader.Count("generic arguments"); i < n; i++)
                            method.GenericArguments.Add(TypeRef());
                        for (int i = 0, n = reader.Count("generic parameters"); i < n; i++)
                            method.Parameters.Add(reader.Bool() ? new Parameter(null, reader.String()) : new Parameter(TypeRef(), null));
                    }
                    else
                        for (int i = 0, n = reader.Count("parameters"); i < n; i++)
                            method.Parameters.Add(new Parameter(TypeRef(), null));
                }
                for (int i = 0, n = reader.Count("external methods"); i < n; i++)
                {
                    var method = new MethodRef();
                    ReadMethod(method);
                    result.ExternalMethods.Add(method);
                }
                for (int i = 0, n = reader.Count("strings"); i < n; i++)
                    result.Strings.Add(reader.String());
                for (int i = 0, n = reader.Count("fields"); i < n; i++)
                {
                    var offset = reader.Position;
                    var isNew = reader.Bool();
                    var owner = TypeRef();
                    var name = reader.String();
                    result.Fields.Add(isNew ? new FieldRef(offset, true, owner, name, TypeRef(), reader.Int()) : new FieldRef(offset, false, owner, name, null, null));
                }
                for (int i = 0, n = reader.Count("static fields"); i < n; i++)
                    result.StaticFields.Add(new StaticField(TypeRef(), reader.Int()));
                for (int i = 0, n = reader.Count("anonymous storeys"); i < n; i++)
                {
                    var fieldTypes = Enumerable.Range(0, reader.Count("anonymous fields")).Select(_ => reader.Int()).ToList();
                    var ctor = reader.Int();
                    var ctorParameters = reader.Int();
                    var interfaces = new List<InterfaceImplementation>();
                    for (int j = 0, count = reader.Count("interfaces"); j < count; j++)
                    {
                        var type = TypeRef();
                        var methods = symbols.InterfaceMethodCount(type)
                            ?? throw new InvalidDataException($"interface {type} is unknown or ambiguous in the managed code");
                        interfaces.Add(new InterfaceImplementation(type, Enumerable.Range(0, methods).Select(_ => reader.Int()).ToList()));
                    }
                    var vtable = Enumerable.Range(0, reader.Count("vtable")).Select(_ => reader.Int()).ToList();
                    result.AnonymousStoreys.Add(new AnonymousStorey(fieldTypes, ctor, ctorParameters, interfaces, vtable));
                }
                result.Wrappers = reader.String();
                result.Assembly = reader.String();
                result.TargetTableOffset = reader.Position;
                for (int i = 0, n = reader.Count("patch targets"); i < n; i++)
                {
                    var target = new Target();
                    ReadMethod(target);
                    target.VmMethodId = reader.Int();
                    if (target.VmMethodId < 0 || target.VmMethodId >= result.VmMethods.Count)
                        throw new InvalidDataException($"patch target VM method {target.VmMethodId} is outside the method table");
                    target.NativeCandidates = symbols.Methods(TypeName(target.Owner), target.Name, target.Parameters.Count).ToList();
                    var exact = target.NativeCandidates.Where(c => target.Parameters.Select(p => p.Type == null ? null : TypeName(p.Type))
                        .SequenceEqual(c.ParameterTypes, StringComparer.Ordinal)).ToList();
                    target.NativeMatch = exact.Count == 1 ? exact[0] : null;
                    result.Targets.Add(target);
                }
                for (int i = 0, n = reader.Count("new classes"); i < n; i++)
                    result.NewClasses.Add(reader.String());
                result.EndOffset = reader.Position;
                result.RemainingBytes = data.Length - reader.Position;
                if (result.RemainingBytes != 0)
                    throw new InvalidDataException($"{result.RemainingBytes} trailing bytes");
                foreach (var target in result.Targets)
                    Trace(result, target);
                result.Complete = true;
            }
            catch (InvalidDataException e)
            {
                result.Error = e.Message;
                result.ErrorOffset = reader.Position;
                result.RemainingBytes = data.Length - reader.Position;
            }
            return result;
        }

        private static readonly HashSet<string> VmCalls = new(StringComparer.Ordinal) { "Call", "Callvirt", "Ldftn" };
        private static readonly HashSet<string> ExternCalls = new(StringComparer.Ordinal) { "CallExtern", "Newobj" };
        private static readonly HashSet<string> DynamicCalls = new(StringComparer.Ordinal) { "Callvirtvirt", "Ldvirtftn2" };

        /// <summary>The VM methods a target reaches through direct calls, and its external and dynamic call sites.</summary>
        private static void Trace(Result result, Target target)
        {
            var pending = new Stack<int>(new[] { target.VmMethodId });
            var seen = new SortedSet<int>();
            while (pending.Count > 0)
            {
                var id = pending.Pop();
                if (id < 0 || id >= result.VmMethods.Count || !seen.Add(id))
                    continue;
                foreach (var instruction in result.VmMethods[id].Instructions)
                {
                    var low = instruction.Operand & 0xFFFF;
                    var arguments = instruction.Operand >> 16;
                    if (VmCalls.Contains(instruction.Opcode) && low < result.VmMethods.Count)
                        pending.Push(low);
                    if (ExternCalls.Contains(instruction.Opcode) && low < result.ExternalMethods.Count)
                        target.ExternalCallSites.Add(new ExternalCall(id, instruction.Pc, low, result.ExternalMethods[low].Owner, result.ExternalMethods[low].Name, arguments));
                    if (DynamicCalls.Contains(instruction.Opcode))
                        target.UnresolvedDynamicDispatchSites.Add(new DynamicCall(id, instruction.Pc, instruction.Opcode, instruction.Operand));
                }
            }
            target.ReachableVmMethods = seen.ToList();
        }

        /// <summary>A readable listing of one VM method: operands resolved to callees, fields, strings, types and branch targets.</summary>
        public static string Listing(Result result, VmMethod method)
        {
            var text = new StringBuilder();
            text.AppendLine($"; IFix VM method {method.Id}; payload SHA-256 {result.Sha256}");
            text.AppendLine("; Opcode names come from this build's IFix.Core.Code; operands follow the InjectFix VM format.");
            foreach (var instruction in method.Instructions)
            {
                var (op, v) = (instruction.Opcode, instruction.Operand);
                var low = v & 0xFFFF;
                var extra = op switch
                {
                    "Call" or "Callvirt" or "Ldftn" => $"vm_method={low} argc={v >> 16}",
                    "CallExtern" or "Newobj" when low < result.ExternalMethods.Count => $"{TypeName(result.ExternalMethods[low].Owner)}.{result.ExternalMethods[low].Name} argc={v >> 16}",
                    "Ldfld" or "Ldflda" or "Stfld" when v >= 0 && v < result.Fields.Count => $"{TypeName(result.Fields[v].Owner)}.{result.Fields[v].Name}",
                    "Ldstr" when v >= 0 && v < result.Strings.Count => JsonConvert.ToString(result.Strings[v]),
                    "Isinst" or "Castclass" or "Initobj" or "Box" or "Unbox" or "Unbox_Any" or "Newarr" when v >= 0 && v < result.ExternalTypes.Count => result.ExternalTypes[v],
                    _ when op.StartsWith("Br", StringComparison.Ordinal) || op.StartsWith("Beq", StringComparison.Ordinal) || op.StartsWith("Bge", StringComparison.Ordinal)
                        || op.StartsWith("Bgt", StringComparison.Ordinal) || op.StartsWith("Ble", StringComparison.Ordinal) || op.StartsWith("Blt", StringComparison.Ordinal)
                        || op.StartsWith("Bne", StringComparison.Ordinal) => $"target_pc={instruction.Pc + v}",
                    _ => "",
                };
                text.AppendLine($"{instruction.Pc:D4}  {op,-20} {v,11}  {extra}".TrimEnd());
            }
            return text.ToString();
        }

        /// <summary>Writes &lt;file&gt;.json, a listing per VM method under &lt;stem&gt;/, and target-manifest.json for all payloads.</summary>
        public static void Save(IReadOnlyList<Result> results, string directory, object? sourceIdentity = null)
        {
            Directory.CreateDirectory(directory);
            var settings = new JsonSerializerSettings
            {
                Formatting = Formatting.Indented,
                ContractResolver = new Newtonsoft.Json.Serialization.DefaultContractResolver { NamingStrategy = new Newtonsoft.Json.Serialization.SnakeCaseNamingStrategy() },
            };
            foreach (var result in results)
            {
                System.IO.File.WriteAllText(Path.Combine(directory, result.File + ".json"), JsonConvert.SerializeObject(result, settings));
                var listings = Path.Combine(directory, result.File.Replace(".patch.bytes", "", StringComparison.Ordinal));
                Directory.CreateDirectory(listings);
                foreach (var method in result.VmMethods)
                    System.IO.File.WriteAllText(Path.Combine(listings, $"vm-{method.Id:D4}.il.txt"), Listing(result, method));
            }
            var manifest = new
            {
                schema_version = 1,
                source = sourceIdentity,
                magic = $"0x{Magic:x}",
                cryptographic_prefix_validation = "Not performed; the 128-byte prefix is kept and the payload magic and complete serialization are checked.",
                complete = results.All(r => r.Complete),
                target_count = results.Sum(r => r.Targets.Count),
                payloads = results.Select(r => new
                {
                    file = r.File,
                    sha256 = r.Sha256,
                    complete = r.Complete,
                    error = r.Error,
                    error_offset = r.ErrorOffset,
                    targets = r.Targets.Select(t => new
                    {
                        owner = TypeName(t.Owner),
                        name = t.Name,
                        vm_method_id = t.VmMethodId,
                        native_rva = t.NativeMatch?.Rva,
                        reachable_vm_methods = t.ReachableVmMethods,
                        external_calls = t.ExternalCallSites.Count,
                        dynamic_calls = t.UnresolvedDynamicDispatchSites.Count,
                    }),
                }),
            };
            System.IO.File.WriteAllText(Path.Combine(directory, "target-manifest.json"), JsonConvert.SerializeObject(manifest, Formatting.Indented));
        }
    }

    /// <summary>iFix symbols from a loaded Cpp2IL model.</summary>
    public sealed class IFixModelSymbols : IIFixSymbols
    {
        private readonly Dictionary<int, string> _opcodes = new();
        private readonly ILookup<string, TypeAnalysisContext> _types;

        public IFixModelSymbols(ApplicationAnalysisContext context)
        {
            var types = context.AllTypes.ToList();
            _types = types.ToLookup(t => t.FullName.Replace('/', '+'), StringComparer.Ordinal);
            foreach (var code in _types["IFix.Core.Code"].Take(1).SelectMany(t => t.Fields))
                if (code.IsStatic && code.DefaultConstantValue is { } value)
                    _opcodes[Convert.ToInt32(value)] = code.Name;
        }

        public bool HasOpcodes => _opcodes.Count > 0;

        public string? OpcodeName(int code) => _opcodes.TryGetValue(code, out var name) ? name : null;

        public int? InterfaceMethodCount(string interfaceType)
        {
            var matches = _types[IFixPatchDecoder.TypeName(interfaceType)].ToList();
            if (matches.Count != 1)
                return null;
            return matches[0].Methods.Count(m => (m.Attributes & MethodAttributes.MemberAccessMask) == MethodAttributes.Public && !m.IsStatic);
        }

        public IReadOnlyList<IFixNativeMethod> Methods(string typeName, string name, int parameterCount) =>
            _types[typeName].SelectMany(t => t.Methods.Where(m => m.Name == name && m.Parameters.Count == parameterCount).Select(m => new IFixNativeMethod(
                t.FullName, m.Name, m.Parameters.Select(p => p.ParameterType.FullName).ToList(), m.Rva, m.Token, t.DeclaringAssembly.CleanAssemblyName))).ToList();
    }
}

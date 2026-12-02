using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cpp2IL.Core.Model.Contexts;
using Cpp2IL.Core.Utils;
using Iced.Intel;
using LibCpp2IL;
using LibCpp2IL.Metadata;
using Microsoft.Data.Sqlite;
using Newtonsoft.Json;

namespace AnimeStudio.Il2Cpp
{
    /// <summary>
    /// Writes code-index.sqlite: the managed model and what the native code does with it, without a disassembler
    /// project. The model tables follow the corpus's source-map.sqlite (images, types, methods, fields, constants and an
    /// FTS5 <c>search</c> table), so tools written for it can read this file. Every compiled body is also disassembled
    /// (Iced) up to the next body:
    /// <list type="bullet">
    /// <item><c>code_refs</c>: each IL2CPP metadata cell a body reads (types, methods, fields, string literals), decoded
    /// from its encoded token, as the runtime resolves it (a view over <c>code_ref_rows</c> and the distinct
    /// <c>targets</c>; <c>strings</c> lists the string literals);</item>
    /// <item><c>code_calls</c>: each direct call or jump to another body: a method's, or a concrete generic instance's
    /// (<c>generic_bodies</c> names those, for example <c>T Proto.ProtoBufFactory.Allocate&lt;Proto.CS_X&gt;</c>; view
    /// <c>generic_calls</c>);</item>
    /// <item><c>field_accesses</c>: the protocol message fields a body writes or reads with plain stores and loads (accessors
    /// the compiler inlined), found by following messages through registers (<see cref="MessageFieldTracker"/>); a read's
    /// <c>null_check</c> says whether the loaded value is tested for null before use (checked, throws, unchecked, unused);</item>
    /// <item>views <c>method_refs</c> and <c>method_calls</c> join them to every method at that address (identical bodies
    /// are folded, so one body can serve several methods), <c>send_sites</c> lists, like the corpus's protocol.sqlite,
    /// the methods outside Proto that use a top-level protocol type (a CS_ request is usually allocated through
    /// <c>ProtoBufFactory.Allocate&lt;T&gt;</c>, read from its method reference or a call to its generic instance), or
    /// that end in a jump to such a method (<c>via</c> = tail_jump), and <c>handlers</c> the methods that take a reply
    /// type (Proto.SC_*).</item>
    /// </list>
    /// </summary>
    public static class CodeIndexWriter
    {
        public const int SchemaVersion = 5;

        /// <summary>Counts of the written index.</summary>
        public sealed class Summary
        {
            public int Types { get; set; }
            public int Methods { get; set; }
            public int Bodies { get; set; }
            public int Fields { get; set; }
            public int Constants { get; set; }
            public long References { get; set; }
            public long Calls { get; set; }
            public int Strings { get; set; }
            public int GenericBodies { get; set; }
            public long FieldAccesses { get; set; }
        }

        /// <summary>The tables (run first) and the indexes and views (run after the rows are written).</summary>
        public const string Schema = """
            CREATE TABLE meta(key TEXT PRIMARY KEY, value TEXT);
            CREATE TABLE images(name TEXT PRIMARY KEY, type_count INT, method_pointer_count INT);
            CREATE TABLE types(id INT PRIMARY KEY, image TEXT, name TEXT, field_count INT, method_count INT, token TEXT,
                namespace TEXT, kind TEXT, base_type TEXT, declaring_type TEXT, instance_size INT);
            CREATE TABLE methods(id INT PRIMARY KEY, image TEXT, type_name TEXT, name TEXT, token TEXT, return_type TEXT,
                parameters TEXT, rva INT, va TEXT, file_offset INT, section TEXT, status TEXT, address INT, size INT, is_static INT);
            CREATE TABLE fields(id INT PRIMARY KEY, type_name TEXT, name TEXT, type TEXT, token TEXT, native_offset INT, is_static INT);
            CREATE TABLE constants(field_id INT PRIMARY KEY, owner TEXT, name TEXT, value_json TEXT, status TEXT, metadata_offset INT);
            CREATE TABLE targets(id INTEGER PRIMARY KEY, kind TEXT, target TEXT, owner TEXT, member TEXT);
            CREATE TABLE code_ref_rows(address INT, instruction INT, target_id INT);
            CREATE TABLE code_calls(address INT, instruction INT, target INT, kind TEXT);
            CREATE TABLE generic_bodies(address INT, method TEXT, owner TEXT, name TEXT);
            CREATE TABLE field_accesses(address INT, instruction INT, message TEXT, field TEXT, access TEXT, null_check TEXT);
            CREATE VIRTUAL TABLE search USING fts5(kind, id UNINDEXED, image, type_name, name, signature);
            """;

        public const string Indexes = """
            CREATE INDEX methods_address ON methods(address);
            CREATE INDEX methods_type ON methods(type_name);
            CREATE INDEX fields_type ON fields(type_name);
            CREATE INDEX code_refs_address ON code_ref_rows(address);
            CREATE INDEX code_refs_target ON code_ref_rows(target_id);
            CREATE INDEX targets_target ON targets(target);
            CREATE VIEW code_refs AS SELECT r.address, r.instruction, t.kind, t.target, t.owner, t.member, r.target_id
                FROM code_ref_rows r JOIN targets t ON t.id = r.target_id;
            CREATE VIEW strings AS SELECT id, target AS value FROM targets WHERE kind = 'StringLiteral';
            CREATE INDEX code_calls_address ON code_calls(address);
            CREATE INDEX code_calls_target ON code_calls(target);
            CREATE INDEX generic_bodies_address ON generic_bodies(address);
            CREATE INDEX field_accesses_address ON field_accesses(address);
            CREATE VIEW method_field_accesses AS SELECT m.id AS method_id, m.type_name, m.name AS method, a.message, a.field, a.access, a.null_check, a.instruction
                FROM field_accesses a JOIN methods m ON m.address = a.address;
            CREATE VIEW generic_calls AS SELECT c.address AS caller_address, caller.id AS caller_id, caller.type_name AS caller_type,
                caller.name AS caller, g.method AS callee, g.owner AS callee_type, g.name AS callee_name, c.kind, c.instruction
                FROM code_calls c JOIN methods caller ON caller.address = c.address JOIN generic_bodies g ON g.address = c.target;
            CREATE VIEW method_refs AS SELECT m.id AS method_id, m.type_name, m.name AS method, r.kind, r.target, r.owner, r.member,
                r.instruction FROM code_refs r JOIN methods m ON m.address = r.address;
            CREATE VIEW method_calls AS SELECT c.address AS caller_address, caller.id AS caller_id, caller.type_name AS caller_type,
                caller.name AS caller, callee.id AS callee_id, callee.type_name AS callee_type, callee.name AS callee, c.kind, c.instruction
                FROM code_calls c JOIN methods caller ON caller.address = c.address LEFT JOIN methods callee ON callee.address = c.target;
            CREATE VIEW direct_send_sites AS SELECT DISTINCT message, method_id, type_name, method, image, va, address FROM (SELECT
                CASE WHEN r.kind = 'MethodRef'
                    THEN substr(r.target, instr(r.target, '<Proto.') + 7, instr(substr(r.target, instr(r.target, '<Proto.') + 7), '>') - 1)
                    ELSE substr(r.target, 7) END AS message,
                m.id AS method_id, m.type_name, m.name AS method, m.image, m.va, m.address
                FROM code_refs r JOIN methods m ON m.address = r.address
                WHERE m.type_name NOT LIKE 'Proto.%'
                  AND ((r.kind IN ('TypeInfo', 'Type') AND r.target LIKE 'Proto.%')
                    OR (r.kind = 'MethodRef' AND r.target LIKE '%ProtoBufFactory.Allocate<Proto.%'))
                UNION ALL SELECT substr(g.callee, instr(g.callee, '<Proto.') + 7, instr(substr(g.callee, instr(g.callee, '<Proto.') + 7), '>') - 1),
                    m.id, m.type_name, m.name, m.image, m.va, m.address
                FROM generic_calls g JOIN methods m ON m.id = g.caller_id
                WHERE m.type_name NOT LIKE 'Proto.%' AND g.callee LIKE '%ProtoBufFactory.Allocate<Proto.%')
                WHERE message GLOB '[A-Z]*' AND message NOT GLOB '*[^A-Z0-9_]*';
            CREATE VIEW send_sites AS
                SELECT message, method_id, type_name, method, image, va, NULL AS via FROM direct_send_sites
                UNION SELECT d.message, m.id, m.type_name, m.name, m.image, m.va, 'tail_jump'
                FROM code_calls c JOIN direct_send_sites d ON d.address = c.target JOIN methods m ON m.address = c.address
                WHERE c.kind = 'jump' AND m.type_name NOT LIKE 'Proto.%'
                  AND NOT EXISTS (SELECT 1 FROM direct_send_sites x WHERE x.method_id = m.id AND x.message = d.message);
            CREATE VIEW handlers AS SELECT id AS method_id, type_name, name AS method, parameters, va FROM methods
                WHERE parameters LIKE '%Proto.SC\_%' ESCAPE '\';
            """;

        public static Summary Write(ApplicationAnalysisContext context, Il2CppModelInfo info, string path, Action<string>? log = null)
        {
            var summary = new Summary();
            var temporary = path + ".partial";
            foreach (var file in new[] { temporary, temporary + "-journal" })
                File.Delete(file);
            using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = temporary, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString()))
            {
                connection.Open();
                Execute(connection, "PRAGMA journal_mode=OFF; PRAGMA synchronous=OFF;");
                Execute(connection, Schema);
                Execute(connection, "BEGIN");
                var metadata = context.Metadata;
                var typeIndex = Index(metadata.typeDefs);
                var methodIndex = Index(metadata.methodDefs);
                var sizes = TypeSizeTable.Read(context);
                var binary = context.Binary;

                // Bodies: each distinct compiled address, ending where the next one starts.
                var methods = context.Assemblies.SelectMany(a => a.Types).SelectMany(t => t.Methods).Where(m => m.Definition != null).ToList();
                var addresses = methods.Select(m => m.UnderlyingPointer).Where(p => p != 0).Distinct().Order().ToArray();
                // Concrete generic instances have bodies of their own: they bound the method bodies and are call targets.
                var generics = binary.ConcreteGenericImplementationsByAddress.Where(g => g.Key != 0).ToDictionary(g => g.Key, g => g.Value);
                var boundaries = addresses.Concat(generics.Keys).Distinct().Order().ToArray();
                ulong BodySize(ulong address)
                {
                    var next = Array.BinarySearch(boundaries, address) + 1;
                    return next > 0 && next < boundaries.Length ? boundaries[next] - address : 0;
                }

                var insertImage = Command(connection, "INSERT INTO images VALUES ($1, $2, $3)");
                var insertType = Command(connection, "INSERT INTO types VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11)");
                var insertMethod = Command(connection, "INSERT INTO methods VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15)");
                var insertField = Command(connection, "INSERT OR IGNORE INTO fields VALUES ($1, $2, $3, $4, $5, $6, $7)");
                var insertSearch = Command(connection, "INSERT INTO search VALUES ($1, $2, $3, $4, $5, $6)");
                foreach (var assembly in context.Assemblies)
                {
                    var image = assembly.Definition?.Image.Name ?? assembly.Name;
                    var pointers = 0;
                    foreach (var type in assembly.Types)
                    {
                        if (type.Definition == null)
                            continue;
                        var id = typeIndex[type.Definition];
                        sizes.TryGet(id, out var size);
                        Run(insertType, id, image, type.FullName, type.Fields.Count, type.Methods.Count, $"0x{type.Definition.Token:x}", type.Namespace,
                            AddressMapWriter.Kind(type), type.BaseType?.FullName, type.DeclaringType?.FullName, sizes.TryGet(id, out _) ? size.InstanceSize : null);
                        Run(insertSearch, "type", id, image, type.FullName, type.Name, "");
                        summary.Types++;
                        foreach (var field in type.Fields)
                        {
                            if (field.BackingData?.Field is not { } definition)
                                continue;
                            var fieldId = definition.FieldIndex.Value;
                            Run(insertField, fieldId, type.FullName, field.Name, field.FieldType.FullName, $"0x{definition.token:x}", field.Offset, field.IsStatic ? 1 : 0);
                            Run(insertSearch, "field", fieldId, image, type.FullName, field.Name, field.FieldType.FullName + " " + field.Name);
                            summary.Fields++;
                        }
                        foreach (var method in type.Methods)
                        {
                            if (method.Definition == null || !methodIndex.TryGetValue(method.Definition, out var methodId))
                                continue;
                            var pointer = method.UnderlyingPointer;
                            if (pointer != 0)
                                pointers++;
                            var parameters = JsonConvert.SerializeObject(method.Parameters.Select(p => new { name = p.Name, type = p.ReadableTypeName }));
                            long? fileOffset = pointer != 0 && binary.TryMapVirtualAddressToRaw(pointer, out var raw) ? (long)raw : null;
                            Run(insertMethod, methodId, image, type.FullName, method.Name, $"0x{method.Definition.token:x}", method.ReturnType.FullName, parameters,
                                pointer == 0 ? null : (long)method.Rva, pointer == 0 ? null : $"0x{pointer:x}", fileOffset, pointer == 0 ? "" : "il2cpp",
                                pointer == 0 ? "no_native_pointer" : "mapped_native", pointer == 0 ? null : (long)pointer, pointer == 0 ? null : (long)BodySize(pointer),
                                method.IsStatic ? 1 : 0);
                            Run(insertSearch, "method", methodId, image, type.FullName, method.Name, method.FullNameWithSignature);
                            summary.Methods++;
                        }
                    }
                    Run(insertImage, image, assembly.Types.Count, pointers);
                }
                log?.Invoke($"Code index: {summary.Types} types, {summary.Methods} methods, {summary.Fields} fields.");

                var insertConstant = Command(connection, "INSERT OR IGNORE INTO constants VALUES ($1, $2, $3, $4, $5, $6)");
                foreach (var row in ConstantsWriter.Rows(context))
                {
                    Run(insertConstant, row["field_index"], row["owner"], row["name"], JsonConvert.SerializeObject(row["value"]), row["value_type"], row["metadata_offset"]);
                    summary.Constants++;
                }

                using (var insertGeneric = Command(connection, "INSERT INTO generic_bodies VALUES ($1, $2, $3, $4)"))
                    foreach (var (address, references) in generics.OrderBy(g => g.Key))
                        foreach (var name in references.Select(r => (Text: r.ToString(), Owner: r.BaseMethod.DeclaringType?.FullName, r.BaseMethod.Name)).Distinct().OrderBy(r => r.Text, StringComparer.Ordinal))
                        {
                            Run(insertGeneric, (long)address, name.Text, name.Owner, name.Name);
                            summary.GenericBodies++;
                        }
                // Protocol messages (top-level Proto types named like CS_X) by short name, their instance fields by offset
                // (a property's backing field under the property's name), and the message parameters of each body.
                var messageFields = new Dictionary<string, IReadOnlyDictionary<int, string>>(StringComparer.Ordinal);
                foreach (var type in context.Assemblies.SelectMany(a => a.Types))
                    if (type.Namespace == "Proto" && type.DeclaringType == null && MessageName(type.Name) && !type.IsEnumType)
                    {
                        var byOffset = new Dictionary<int, string>();
                        foreach (var field in type.Fields.Where(f => !f.IsStatic && f.Offset > 0))
                            byOffset.TryAdd(field.Offset, BackingFieldName(field.Name));
                        messageFields[type.Name] = byOffset;
                    }
                var bodyParameters = new Dictionary<ulong, (bool IsStatic, string?[] Parameters)>();
                foreach (var method in methods.Where(m => m.UnderlyingPointer != 0))
                {
                    var parameters = method.Parameters.Select(p => p.ReadableTypeName is { } name && name.StartsWith("Proto.", StringComparison.Ordinal) && messageFields.ContainsKey(name[6..]) ? name[6..] : null).ToArray();
                    if (parameters.Any(p => p != null))
                        bodyParameters.TryAdd(method.UnderlyingPointer, (method.IsStatic, parameters));
                }
                var allocators = new Dictionary<ulong, string>();
                foreach (var (address, references) in generics)
                    foreach (var reference in references)
                        if (AllocatedMessage(reference.ToString()) is { } message)
                            allocators.TryAdd(address, message);
                ScanBodies(context, addresses, generics.Keys, BodySize, connection, insertSearch, summary,
                    new MessageFieldTracker(messageFields), bodyParameters, allocators);
                Execute(connection, "COMMIT");
                Execute(connection, Indexes);
                using (var meta = Command(connection, "INSERT INTO meta VALUES ($1, $2)"))
                    foreach (var (key, value) in new[]
                    {
                        ("schema_version", SchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                        ("binary_sha256", info.BinarySha256), ("metadata_sha256", info.MetadataSha256),
                        ("unity_version", info.UnityVersion.ToString()), ("cpp2il_commit", Cpp2IlInfo.Commit),
                        ("summary", JsonConvert.SerializeObject(summary)),
                    })
                        Run(meta, key, value);
                Execute(connection, "INSERT INTO search(search) VALUES('optimize'); ANALYZE;");
            }
            SqliteConnection.ClearAllPools();
            File.Move(temporary, path, overwrite: true);
            log?.Invoke($"Code index: {summary.Bodies} bodies, {summary.References} metadata references ({summary.Strings} distinct strings), {summary.Calls} direct calls ({summary.GenericBodies} generic instance bodies named), {summary.FieldAccesses} message field accesses.");
            return summary;
        }

        /// <summary>Disassembles every body and records its metadata references and direct calls.</summary>
        private static void ScanBodies(ApplicationAnalysisContext context, ulong[] addresses, IEnumerable<ulong> genericBodies, Func<ulong, ulong> bodySize, SqliteConnection connection,
            SqliteCommand insertSearch, Summary summary, MessageFieldTracker tracker, IReadOnlyDictionary<ulong, (bool IsStatic, string?[] Parameters)> bodyParameters,
            IReadOnlyDictionary<ulong, string> allocators)
        {
            var insertAccess = Command(connection, "INSERT INTO field_accesses VALUES ($1, $2, $3, $4, $5, $6)");
            var accesses = new List<MessageFieldTracker.Access>();
            var targetAllocates = new Dictionary<int, string>();
            var binary = context.Binary;
            var content = binary.GetRawBinaryContent();
            var bodies = new HashSet<ulong>(addresses.Concat(genericBodies));
            var insertRef = Command(connection, "INSERT INTO code_ref_rows VALUES ($1, $2, $3)");
            var insertCall = Command(connection, "INSERT INTO code_calls VALUES ($1, $2, $3, $4)");
            var insertTarget = Command(connection, "INSERT INTO targets VALUES ($1, $2, $3, $4, $5)");
            // Cells and targets are many-to-one (one string literal or type has a cell per image), so references store a
            // target id: 2.3M references name 280k distinct targets.
            var targets = new Dictionary<(string Kind, string Target, string? Owner, string? Member), int>();
            var cells = new Dictionary<ulong, int?>();
            const ulong MaxBody = 4 * 1024 * 1024;
            foreach (var start in addresses)
            {
                var size = bodySize(start);
                if (size == 0 || size > MaxBody || !binary.TryMapVirtualAddressToRaw(start, out var raw) || raw < 0 || raw >= content.Length)
                    continue;
                var length = (int)Math.Min((long)size, content.Length - raw);
                var decoder = Decoder.Create(binary.is32Bit ? 32 : 64, new ByteArrayCodeReader(content.Slice((int)raw, length).ToArray()), start);
                var end = start + (ulong)length;
                summary.Bodies++;
                bodyParameters.TryGetValue(start, out var entry);
                tracker.Begin(start, entry.IsStatic, entry.Parameters ?? Array.Empty<string?>());
                while (decoder.IP < end)
                {
                    var instruction = decoder.Decode();
                    if (instruction.IsInvalid)
                        continue;
                    var offset = (long)(instruction.IP - start);
                    string? allocates = null;
                    if (instruction.FlowControl == FlowControl.Call && instruction.Op0Kind is OpKind.NearBranch64 or OpKind.NearBranch32)
                        allocators.TryGetValue(instruction.NearBranchTarget, out allocates);
                    if (tracker.Active || allocates != null)
                    {
                        accesses.Clear();
                        tracker.Observe(instruction, allocates, accesses);
                        InsertAccesses(insertAccess, start, accesses, summary);
                    }
                    if (instruction.FlowControl is FlowControl.Call or FlowControl.UnconditionalBranch && instruction.Op0Kind is OpKind.NearBranch64 or OpKind.NearBranch32
                        && instruction.NearBranchTarget is var target && (target < start || target >= end) && bodies.Contains(target))
                    {
                        Run(insertCall, (long)start, offset, (long)target, instruction.FlowControl == FlowControl.Call ? "call" : "jump");
                        summary.Calls++;
                        continue;
                    }
                    if (!instruction.IsIPRelativeMemoryOperand)
                        continue;
                    var cell = instruction.IPRelativeMemoryAddress;
                    if (!cells.TryGetValue(cell, out var targetId))
                    {
                        targetId = null;
                        if (Resolve(context, cell) is { } found)
                        {
                            if (!targets.TryGetValue(found, out var id))
                            {
                                targets[found] = id = targets.Count;
                                if (found.Kind == nameof(MetadataUsageType.MethodRef) && AllocatedMessage(found.Target) is { } allocated)
                                    targetAllocates[id] = allocated;
                                Run(insertTarget, id, found.Kind, found.Target, found.Owner, found.Member);
                                if (found.Kind == nameof(MetadataUsageType.StringLiteral))
                                {
                                    Run(insertSearch, "string", id, "", "", found.Target, "");
                                    summary.Strings++;
                                }
                            }
                            targetId = id;
                        }
                        cells[cell] = targetId;
                    }
                    if (targetId is not { } reference)
                        continue;
                    if (targetAllocates.TryGetValue(reference, out var message))
                        tracker.AllocationReference(message);
                    Run(insertRef, (long)start, offset, reference);
                    summary.References++;
                }
                accesses.Clear();
                tracker.End(accesses);
                InsertAccesses(insertAccess, start, accesses, summary);
            }
        }

        private static void InsertAccesses(SqliteCommand insert, ulong start, List<MessageFieldTracker.Access> accesses, Summary summary)
        {
            foreach (var access in accesses)
            {
                Run(insert, (long)start, access.Instruction, access.Type, access.Field, access.Write ? "write" : "read", access.Check);
                summary.FieldAccesses++;
            }
        }

        /// <summary>A protocol message name: CS_X, SC_X or another upper-case top-level Proto type.</summary>
        private static bool MessageName(string name) =>
            name.Length > 0 && char.IsAsciiLetterUpper(name[0]) && name.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || c == '_');

        /// <summary>The message a ProtoBufFactory.Allocate&lt;Proto.M&gt; method reference allocates, or null.</summary>
        private static string? AllocatedMessage(string method)
        {
            const string Marker = "ProtoBufFactory.Allocate<Proto.";
            var at = method.IndexOf(Marker, StringComparison.Ordinal);
            if (at < 0)
                return null;
            var start = at + Marker.Length;
            var close = method.IndexOf('>', start);
            return close > start ? method[start..close] : null;
        }

        /// <summary>A property's backing field (&lt;Name&gt;k__BackingField) under the property's name; other fields as declared.</summary>
        private static string BackingFieldName(string name) =>
            name.StartsWith('<') && name.EndsWith(">k__BackingField", StringComparison.Ordinal) ? name[1..^">k__BackingField".Length] : name;

        /// <summary>The metadata a cell's encoded token names, or null when the address is not a metadata cell.</summary>
        private static (string Kind, string Target, string? Owner, string? Member)? Resolve(ApplicationAnalysisContext context, ulong cell)
        {
            try
            {
                if (context.LibCpp2IlContext.GetAnyGlobalByAddress(cell) is not { } usage)
                    return null;
                switch (usage.Type)
                {
                    case MetadataUsageType.TypeInfo or MetadataUsageType.Type:
                        var type = usage.AsType();
                        var name = context.ResolveIl2CppType(type)?.FullName ?? type.ToString();
                        return (usage.Type.ToString(), name, null, null);
                    case MetadataUsageType.MethodDef:
                        var method = usage.AsMethod();
                        var owner = method.DeclaringType?.FullName;
                        return (usage.Type.ToString(), $"{owner}::{method.Name}", owner, method.Name);
                    case MetadataUsageType.MethodRef:
                        var reference = usage.AsGenericMethodRef();
                        var refOwner = reference.BaseMethod.DeclaringType?.FullName;
                        return (usage.Type.ToString(), reference.ToString(), refOwner, reference.BaseMethod.Name);
                    case MetadataUsageType.FieldInfo:
                        var field = usage.AsField();
                        var fieldOwner = field.DeclaringType?.FullName;
                        return (usage.Type.ToString(), $"{fieldOwner}::{field.Name}", fieldOwner, field.Name);
                    case MetadataUsageType.StringLiteral:
                        return (usage.Type.ToString(), usage.AsLiteral(), null, null);
                    default:
                        return null;
                }
            }
            // A RIP-relative operand that is data rather than a metadata cell can decode to an out-of-range token; Cpp2IL
            // reports that with plain exceptions, and such an operand is not a reference.
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                return null;
            }
        }

        private static Dictionary<T, int> Index<T>(T[] items) where T : class
        {
            var index = new Dictionary<T, int>(items.Length, ReferenceEqualityComparer.Instance);
            for (var i = 0; i < items.Length; i++)
                index[items[i]] = i;
            return index;
        }

        private static void Execute(SqliteConnection connection, string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        private static SqliteCommand Command(SqliteConnection connection, string sql)
        {
            var command = connection.CreateCommand();
            command.CommandText = sql;
            var count = sql.Count(c => c == '$');
            for (var i = 1; i <= count; i++)
                command.Parameters.Add(new SqliteParameter("$" + i, null));
            command.Prepare();
            return command;
        }

        private static void Run(SqliteCommand command, params object?[] values)
        {
            for (var i = 0; i < values.Length; i++)
                command.Parameters[i].Value = values[i] ?? DBNull.Value;
            command.ExecuteNonQuery();
        }
    }
}

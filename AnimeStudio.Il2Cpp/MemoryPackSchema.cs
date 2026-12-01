using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Cpp2IL.Core.Model.Contexts;
using LibCpp2IL.Metadata;
using Newtonsoft.Json;

namespace AnimeStudio.Il2Cpp
{
    /// <summary>One serialized member of a MemoryPack mirror.</summary>
    public sealed class MemoryPackMember
    {
        public string Name { get; set; } = "";
        public string Type { get; set; } = "";
    }

    /// <summary>A generated Beyond.MemoryPack.&lt;Type&gt;ForMemoryPack class.</summary>
    public sealed class MemoryPackMirror
    {
        public string Original { get; set; } = "";
        public string? Parent { get; set; }

        /// <summary>The mirror's own members in wire order (its set___&lt;name&gt;__ setters in metadata order).</summary>
        public List<MemoryPackMember> Members { get; set; } = new();
    }

    /// <summary>Instance field of a value type, at its offset inside the unboxed value.</summary>
    public sealed class MemoryPackStructField
    {
        public string Name { get; set; } = "";
        public string Type { get; set; } = "";
        public int Offset { get; set; }
    }

    public sealed class MemoryPackStruct
    {
        /// <summary>sizeof(T) of the unboxed value (instance size minus the object header), when known.</summary>
        public int? Size { get; set; }
        public List<MemoryPackStructField> Fields { get; set; } = new();
    }

    /// <summary>
    /// Everything the MemoryPack decoder needs from IL2CPP metadata: mirrors, their parents, union tag tables,
    /// enum underlying types and value-type layouts. Type names use C# keywords for primitives, `N arity
    /// suffixes with &lt;args&gt;, T[] arrays and + for nesting.
    /// </summary>
    public sealed class MemoryPackSchema
    {
        public const int FormatVersion = 1;
        public const string MirrorNamespace = "Beyond.MemoryPack";
        public const string MirrorSuffix = "ForMemoryPack";

        public int Format { get; set; } = FormatVersion;
        public string Cpp2IlCommit { get; set; } = Cpp2IlInfo.Commit;
        public SortedDictionary<string, MemoryPackMirror> Mirrors { get; set; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, SortedDictionary<int, string>> Unions { get; set; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, string> Enums { get; set; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, MemoryPackStruct> Structs { get; set; } = new(StringComparer.Ordinal);

        /// <summary>Reference types named by members, so the decoder can tell them from unknown structs.</summary>
        public SortedSet<string> ReferenceTypes { get; set; } = new(StringComparer.Ordinal);

        public List<string> Warnings { get; set; } = new();

        public void Save(string path)
        {
            using var writer = new StreamWriter(path, false, new UTF8Encoding(false));
            JsonSerializer.Create(new JsonSerializerSettings { Formatting = Formatting.Indented }).Serialize(writer, this);
        }

        public static MemoryPackSchema Load(string path)
        {
            using var reader = new StreamReader(path);
            var schema = JsonSerializer.Create().Deserialize<MemoryPackSchema>(new JsonTextReader(reader))
                ?? throw new InvalidDataException($"{path} is not a MemoryPack schema.");
            if (schema.Format != FormatVersion)
                throw new InvalidDataException($"{path} has schema format {schema.Format}; this build reads {FormatVersion}.");
            return schema;
        }

        /// <summary>
        /// The mirror generator names a mirror after its original type with every separator replaced by "_", generic
        /// arity suffixes dropped and an array suffix "[]" written as one "_".
        /// </summary>
        public static string MirrorKey(string typeName)
        {
            var noArity = Regex.Replace(typeName, @"`\d+", "");
            return Regex.Replace(noArity.Replace("[]", "_"), @"[.+<>,\[\] ]", "_");
        }

        public static string MirrorName(string typeName) => $"{MirrorNamespace}.{MirrorKey(typeName)}{MirrorSuffix}";
    }

    /// <summary>Builds a <see cref="MemoryPackSchema"/> from a loaded Cpp2IL model.</summary>
    public static class MemoryPackSchemaExtractor
    {
        private static readonly Regex SetterName = new(@"^set___(.+)__$", RegexOptions.Compiled);

        public static MemoryPackSchema Extract(ApplicationAnalysisContext context)
        {
            var schema = new MemoryPackSchema();
            var sizes = TypeSizeTable.Read(context);
            var typeIndex = new Dictionary<Il2CppTypeDefinition, int>(context.Metadata.typeDefs.Length, ReferenceEqualityComparer.Instance);
            for (var i = 0; i < context.Metadata.typeDefs.Length; i++)
                typeIndex[context.Metadata.typeDefs[i]] = i;

            var pending = new Queue<TypeAnalysisContext>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var mirrorTypes = context.AllTypes
                .Where(t => t.DeclaringType == null && t.Namespace == MemoryPackSchema.MirrorNamespace && t.Name.EndsWith(MemoryPackSchema.MirrorSuffix, StringComparison.Ordinal))
                .ToList();

            foreach (var mirrorType in mirrorTypes)
            {
                var mirror = new MemoryPackMirror();
                foreach (var method in mirrorType.Methods)
                {
                    var match = SetterName.Match(method.Name);
                    if (!match.Success || match.Groups[1].Value == "instance" || method.Parameters.Count != 1)
                        continue;

                    var parameterType = method.Parameters[0].ParameterType;
                    mirror.Members.Add(new MemoryPackMember { Name = match.Groups[1].Value, Type = TypeNames.Of(parameterType) });
                    pending.Enqueue(parameterType);
                }

                if (mirrorType.BaseType is { } baseType && baseType.Namespace == MemoryPackSchema.MirrorNamespace && baseType.Name.EndsWith(MemoryPackSchema.MirrorSuffix, StringComparison.Ordinal))
                    mirror.Parent = TypeNames.Of(baseType);

                mirror.Original = OriginalOf(mirrorType) ?? "";
                schema.Mirrors[TypeNames.Of(mirrorType)] = mirror;
            }

            while (pending.Count > 0)
                Describe(pending.Dequeue(), schema, sizes, typeIndex, pending, seen);

            MemoryPackUnionExtractor.Extract(context, schema);
            return schema;
        }

        /// <summary>The original type is the T of the mirror's IMemoryPackDeSerializeWrapper&lt;T&gt; interface.</summary>
        private static string? OriginalOf(TypeAnalysisContext mirror)
        {
            foreach (var iface in mirror.InterfaceContexts)
            {
                if (iface is GenericInstanceTypeAnalysisContext generic && generic.GenericType.Name.StartsWith("IMemoryPackDeSerializeWrapper", StringComparison.Ordinal) && generic.GenericArguments.Count == 1)
                    return TypeNames.Of(generic.GenericArguments[0]);
            }
            return null;
        }

        private static void Describe(TypeAnalysisContext type, MemoryPackSchema schema, TypeSizeTable sizes, Dictionary<Il2CppTypeDefinition, int> typeIndex, Queue<TypeAnalysisContext> pending, HashSet<string> seen)
        {
            var name = TypeNames.Of(type);
            if (!seen.Add(name))
                return;

            switch (type)
            {
                case SzArrayTypeAnalysisContext array:
                    pending.Enqueue(array.ElementType);
                    return;
                case ArrayTypeAnalysisContext array:
                    pending.Enqueue(array.ElementType);
                    return;
                case GenericInstanceTypeAnalysisContext generic:
                    foreach (var argument in generic.GenericArguments)
                        pending.Enqueue(argument);
                    if (generic.GenericType.IsValueType && !TypeNames.IsPrimitive(name))
                        DescribeStruct(type, name, generic.GenericType, schema, sizes, typeIndex, pending);
                    return;
                case GenericParameterTypeAnalysisContext:
                case ByRefTypeAnalysisContext:
                case PointerTypeAnalysisContext:
                    return;
            }

            if (TypeNames.IsPrimitive(name))
                return;

            if (type.IsEnumType)
            {
                if (type.EnumUnderlyingType is { } underlying)
                    schema.Enums[name] = TypeNames.Of(underlying);
                else
                    schema.Warnings.Add($"enum {name} has no underlying type");
                return;
            }

            if (type.IsValueType)
            {
                DescribeStruct(type, name, type, schema, sizes, typeIndex, pending);
                return;
            }

            schema.ReferenceTypes.Add(name);
        }

        private static void DescribeStruct(TypeAnalysisContext type, string name, TypeAnalysisContext definitionType, MemoryPackSchema schema, TypeSizeTable sizes, Dictionary<Il2CppTypeDefinition, int> typeIndex, Queue<TypeAnalysisContext> pending)
        {
            var layout = new MemoryPackStruct();
            if (definitionType.Definition != null && sizes.TryGet(typeIndex[definitionType.Definition], out var size) && size.InstanceSize > ObjectHeaderSize && type is not GenericInstanceTypeAnalysisContext)
                layout.Size = (int)size.InstanceSize - ObjectHeaderSize;

            // Generic instance structs (ValueTuple<,>, Nullable<>, KeyValuePair<,>) are laid out by the decoder from
            // their arguments; field offsets of the open definition do not apply to every instantiation.
            if (type is GenericInstanceTypeAnalysisContext)
                return;

            foreach (var field in definitionType.Fields)
            {
                if (field.IsStatic)
                    continue;
                var fieldName = Regex.Replace(field.Name, @"^<(.+)>k__BackingField$", "$1");
                layout.Fields.Add(new MemoryPackStructField { Name = fieldName, Type = TypeNames.Of(field.FieldType), Offset = field.Offset });
                pending.Enqueue(field.FieldType);
            }

            schema.Structs[name] = layout;
        }

        /// <summary>
        /// Instance sizes of value types count the two-pointer object header of the boxed form (64-bit). Cpp2IL
        /// already reports value-type field offsets relative to the unboxed value.
        /// </summary>
        private const int ObjectHeaderSize = 16;
    }

    /// <summary>Canonical type names shared by the schema and the decoder.</summary>
    public static class TypeNames
    {
        private static readonly Dictionary<string, string> Keywords = new(StringComparer.Ordinal)
        {
            ["System.Boolean"] = "bool", ["System.Byte"] = "byte", ["System.SByte"] = "sbyte", ["System.Int16"] = "short",
            ["System.UInt16"] = "ushort", ["System.Int32"] = "int", ["System.UInt32"] = "uint", ["System.Int64"] = "long",
            ["System.UInt64"] = "ulong", ["System.Single"] = "float", ["System.Double"] = "double", ["System.Char"] = "char",
            ["System.String"] = "string", ["System.IntPtr"] = "nint", ["System.UIntPtr"] = "nuint", ["System.Object"] = "object",
        };

        public static bool IsPrimitive(string name) => Keywords.ContainsValue(name) && name != "object";

        public static string Of(TypeAnalysisContext type)
        {
            switch (type)
            {
                case SzArrayTypeAnalysisContext array:
                    return Of(array.ElementType) + "[]";
                case ArrayTypeAnalysisContext array:
                    return Of(array.ElementType) + "[" + new string(',', array.Rank - 1) + "]";
                case GenericInstanceTypeAnalysisContext generic:
                    return Of(generic.GenericType) + "<" + string.Join(",", generic.GenericArguments.Select(Of)) + ">";
                case ByRefTypeAnalysisContext byRef:
                    return Of(byRef.ElementType) + "&";
                case PointerTypeAnalysisContext pointer:
                    return Of(pointer.ElementType) + "*";
                case GenericParameterTypeAnalysisContext parameter:
                    return parameter.Name;
            }

            var full = type.DeclaringType != null ? Of(type.DeclaringType) + "+" + type.Name : (string.IsNullOrEmpty(type.Namespace) ? type.Name : type.Namespace + "." + type.Name);
            return Keywords.TryGetValue(full, out var keyword) ? keyword : full;
        }
    }
}

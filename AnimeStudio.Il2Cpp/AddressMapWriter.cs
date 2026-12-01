using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cpp2IL.Core.Model.Contexts;
using LibCpp2IL.Metadata;
using Newtonsoft.Json;

namespace AnimeStudio.Il2Cpp
{
    /// <summary>
    /// Writes il2cpp-map.json: every type definition in metadata order with its assembly, layout size, fields
    /// (offsets, static flag) and methods (token, RVA, virtual address, signature).
    /// </summary>
    public static class AddressMapWriter
    {
        public const int FormatVersion = 1;

        /// <summary>Writes the map and returns the number of methods that have a compiled body.</summary>
        public static int Write(ApplicationAnalysisContext context, Il2CppModelInfo info, string path)
        {
            var metadata = context.Metadata;
            var sizes = TypeSizeTable.Read(context);
            var typeIndex = new Dictionary<Il2CppTypeDefinition, int>(metadata.typeDefs.Length, ReferenceEqualityComparer.Instance);
            for (var i = 0; i < metadata.typeDefs.Length; i++)
                typeIndex[metadata.typeDefs[i]] = i;

            var withBodies = 0;
            using var stream = new StreamWriter(path, false, new System.Text.UTF8Encoding(false), 1 << 20);
            using var json = new JsonTextWriter(stream) { Formatting = Formatting.None };
            json.WriteStartObject();
            json.WritePropertyName("format"); json.WriteValue(FormatVersion);
            json.WritePropertyName("cpp2ilCommit"); json.WriteValue(Cpp2IlInfo.Commit);
            json.WritePropertyName("binarySha256"); json.WriteValue(info.BinarySha256);
            json.WritePropertyName("metadataSha256"); json.WriteValue(info.MetadataSha256);
            json.WritePropertyName("unityVersion"); json.WriteValue(info.UnityVersion.ToString());
            json.WritePropertyName("metadataVersion"); json.WriteValue(metadata.MetadataVersion);
            json.WritePropertyName("codeRegistration"); json.WriteValue($"0x{context.Binary.CodeRegistrationAddress:x}");
            json.WritePropertyName("metadataRegistration"); json.WriteValue($"0x{context.Binary.MetadataRegistrationAddress:x}");
            json.WritePropertyName("types");
            json.WriteStartArray();

            foreach (var assembly in context.Assemblies)
            {
                var assemblyName = assembly.Definition?.Image.Name ?? assembly.Name;
                foreach (var type in assembly.Types)
                {
                    if (type.Definition == null)
                        continue;

                    var index = typeIndex[type.Definition];
                    json.WriteStartObject();
                    json.WritePropertyName("index"); json.WriteValue(index);
                    json.WritePropertyName("assembly"); json.WriteValue(assemblyName);
                    json.WritePropertyName("fullName"); json.WriteValue(type.FullName);
                    json.WritePropertyName("namespace"); json.WriteValue(type.Namespace);
                    json.WritePropertyName("name"); json.WriteValue(type.Name);
                    json.WritePropertyName("token"); json.WriteValue($"0x{type.Definition.Token:x8}");
                    json.WritePropertyName("kind"); json.WriteValue(Kind(type));
                    if (type.DeclaringType != null)
                    {
                        json.WritePropertyName("declaringType"); json.WriteValue(type.DeclaringType.FullName);
                    }
                    if (type.BaseType != null)
                    {
                        json.WritePropertyName("baseType"); json.WriteValue(type.BaseType.FullName);
                    }
                    if (type.IsEnumType && type.EnumUnderlyingType != null)
                    {
                        json.WritePropertyName("enumUnderlyingType"); json.WriteValue(type.EnumUnderlyingType.FullName);
                    }
                    if (sizes.TryGet(index, out var size))
                    {
                        json.WritePropertyName("instanceSize"); json.WriteValue(size.InstanceSize);
                        json.WritePropertyName("nativeSize"); json.WriteValue(size.NativeSize);
                        json.WritePropertyName("staticFieldsSize"); json.WriteValue(size.StaticFieldsSize);
                    }

                    json.WritePropertyName("fields");
                    json.WriteStartArray();
                    foreach (var field in type.Fields)
                    {
                        json.WriteStartObject();
                        json.WritePropertyName("name"); json.WriteValue(field.Name);
                        json.WritePropertyName("type"); json.WriteValue(field.FieldType.FullName);
                        json.WritePropertyName("offset"); json.WriteValue(field.Offset);
                        if (field.IsStatic)
                        {
                            json.WritePropertyName("static"); json.WriteValue(true);
                        }
                        if (field.BackingData?.Field != null)
                        {
                            json.WritePropertyName("token"); json.WriteValue($"0x{field.BackingData.Field.token:x8}");
                        }
                        json.WriteEndObject();
                    }
                    json.WriteEndArray();

                    json.WritePropertyName("methods");
                    json.WriteStartArray();
                    foreach (var method in type.Methods)
                    {
                        if (method.Definition == null)
                            continue;

                        json.WriteStartObject();
                        json.WritePropertyName("name"); json.WriteValue(method.Name);
                        json.WritePropertyName("signature"); json.WriteValue(method.FullNameWithSignature);
                        json.WritePropertyName("token"); json.WriteValue($"0x{method.Definition.token:x8}");
                        var pointer = method.UnderlyingPointer;
                        if (pointer != 0)
                        {
                            withBodies++;
                            json.WritePropertyName("va"); json.WriteValue($"0x{pointer:x}");
                            json.WritePropertyName("rva"); json.WriteValue($"0x{method.Rva:x}");
                        }
                        if (method.IsStatic)
                        {
                            json.WritePropertyName("static"); json.WriteValue(true);
                        }
                        json.WriteEndObject();
                    }
                    json.WriteEndArray();
                    json.WriteEndObject();
                }
            }

            json.WriteEndArray();
            json.WriteEndObject();
            return withBodies;
        }

        internal static string Kind(TypeAnalysisContext type)
            => type.IsInterface ? "interface" : type.IsEnumType ? "enum" : type.IsValueType ? "struct" : type.IsDelegate ? "delegate" : "class";
    }

    /// <summary>One Il2CppTypeDefinitionSizes record.</summary>
    public readonly record struct TypeSize(uint InstanceSize, int NativeSize, uint StaticFieldsSize);

    /// <summary>
    /// MetadataRegistration.typeDefinitionsSizes: one pointer per type definition, in metadata order, to
    /// {uint32 instance_size; int32 native_size; uint32 static_fields_size; uint32 thread_static_fields_size}.
    /// </summary>
    public sealed class TypeSizeTable
    {
        private readonly TypeSize?[] _sizes;

        private TypeSizeTable(TypeSize?[] sizes) => _sizes = sizes;

        public int Count => _sizes.Length;

        public bool TryGet(int typeIndex, out TypeSize size)
        {
            if (typeIndex >= 0 && typeIndex < _sizes.Length && _sizes[typeIndex] is { } s)
            {
                size = s;
                return true;
            }
            size = default;
            return false;
        }

        public static TypeSizeTable Read(ApplicationAnalysisContext context)
        {
            var binary = context.Binary;
            var registration = binary.MetadataRegistration;
            if (registration.typeDefinitionsSizes == 0 || registration.typeDefinitionsSizesCount <= 0)
                return new TypeSizeTable(Array.Empty<TypeSize?>());

            var pointers = binary.ReadNUintArrayAtVirtualAddress(registration.typeDefinitionsSizes, registration.typeDefinitionsSizesCount);
            var sizes = new TypeSize?[pointers.Length];
            for (var i = 0; i < pointers.Length; i++)
            {
                if (pointers[i] == 0 || !binary.TryMapVirtualAddressToRaw(pointers[i], out _))
                    continue;
                var words = binary.ReadClassArrayAtVirtualAddress<uint>(pointers[i], 3);
                sizes[i] = new TypeSize(words[0], unchecked((int)words[1]), words[2]);
            }
            return new TypeSizeTable(sizes);
        }
    }
}

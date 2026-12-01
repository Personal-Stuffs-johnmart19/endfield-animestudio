using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace AnimeStudio.Il2Cpp
{
    public sealed class AddressMapField
    {
        [JsonProperty("name")] public string Name { get; set; } = "";
        [JsonProperty("type")] public string Type { get; set; } = "";
        [JsonProperty("offset")] public int Offset { get; set; }
        [JsonProperty("static")] public bool Static { get; set; }
        [JsonProperty("token")] public string? Token { get; set; }
    }

    public sealed class AddressMapMethod
    {
        [JsonProperty("name")] public string Name { get; set; } = "";
        [JsonProperty("signature")] public string Signature { get; set; } = "";
        [JsonProperty("token")] public string Token { get; set; } = "";
        [JsonProperty("va")] public string? Va { get; set; }
        [JsonProperty("rva")] public string? Rva { get; set; }
        [JsonProperty("static")] public bool Static { get; set; }
    }

    public sealed class AddressMapType
    {
        [JsonProperty("index")] public int Index { get; set; }
        [JsonProperty("assembly")] public string Assembly { get; set; } = "";
        [JsonProperty("fullName")] public string FullName { get; set; } = "";
        [JsonProperty("namespace")] public string Namespace { get; set; } = "";
        [JsonProperty("name")] public string Name { get; set; } = "";
        [JsonProperty("token")] public string Token { get; set; } = "";
        [JsonProperty("kind")] public string Kind { get; set; } = "";
        [JsonProperty("declaringType")] public string? DeclaringType { get; set; }
        [JsonProperty("baseType")] public string? BaseType { get; set; }
        [JsonProperty("enumUnderlyingType")] public string? EnumUnderlyingType { get; set; }
        [JsonProperty("instanceSize")] public uint? InstanceSize { get; set; }
        [JsonProperty("nativeSize")] public int? NativeSize { get; set; }
        [JsonProperty("staticFieldsSize")] public uint? StaticFieldsSize { get; set; }
        [JsonProperty("fields")] public List<AddressMapField> Fields { get; set; } = new();
        [JsonProperty("methods")] public List<AddressMapMethod> Methods { get; set; } = new();

        /// <summary>A C#-like declaration with field offsets and method addresses.</summary>
        public string Describe()
        {
            var sb = new StringBuilder();
            sb.AppendLine($"// Assembly: {Assembly}   Type index: {Index}   Token: {Token}");
            if (InstanceSize != null)
                sb.AppendLine($"// Instance size: 0x{InstanceSize:X}   Native size: {NativeSize}   Static fields size: 0x{StaticFieldsSize:X}");
            var declaration = $"{Kind} {FullName}";
            var bases = new List<string>();
            if (BaseType != null && Kind != "enum" && Kind != "struct")
                bases.Add(BaseType);
            if (EnumUnderlyingType != null)
                bases.Add(EnumUnderlyingType);
            sb.AppendLine(bases.Count > 0 ? $"{declaration} : {string.Join(", ", bases)}" : declaration);
            sb.AppendLine("{");
            if (Fields.Count > 0)
            {
                sb.AppendLine("    // Fields");
                foreach (var field in Fields)
                    sb.AppendLine($"    {(field.Static ? "static " : "")}{field.Type} {field.Name}; // 0x{field.Offset:X}{(field.Token != null ? "  token " + field.Token : "")}");
            }
            if (Methods.Count > 0)
            {
                if (Fields.Count > 0)
                    sb.AppendLine();
                sb.AppendLine("    // Methods");
                foreach (var method in Methods)
                {
                    var where = method.Va != null ? $"RVA {method.Rva}  VA {method.Va}" : "no body";
                    sb.AppendLine($"    // {where}  token {method.Token}");
                    sb.AppendLine($"    {(method.Static ? "static " : "")}{method.Signature};");
                }
            }
            sb.AppendLine("}");
            return sb.ToString();
        }
    }

    /// <summary>Reader for il2cpp-map.json (<see cref="AddressMapWriter"/>).</summary>
    public sealed class AddressMap
    {
        [JsonProperty("format")] public int Format { get; set; }
        [JsonProperty("cpp2ilCommit")] public string Cpp2IlCommit { get; set; } = "";
        [JsonProperty("binarySha256")] public string BinarySha256 { get; set; } = "";
        [JsonProperty("unityVersion")] public string UnityVersion { get; set; } = "";
        [JsonProperty("codeRegistration")] public string CodeRegistration { get; set; } = "";
        [JsonProperty("metadataRegistration")] public string MetadataRegistration { get; set; } = "";
        [JsonProperty("types")] public List<AddressMapType> Types { get; set; } = new();

        public static AddressMap Load(string path)
        {
            using var reader = new JsonTextReader(new StreamReader(path, Encoding.UTF8, false, 1 << 20));
            var map = JsonSerializer.CreateDefault().Deserialize<AddressMap>(reader) ?? throw new InvalidDataException($"{path} is empty.");
            if (map.Format != AddressMapWriter.FormatVersion)
                throw new InvalidDataException($"{path} has map format {map.Format}; this build reads {AddressMapWriter.FormatVersion}. Dump again.");
            return map;
        }

        /// <summary>Types whose full name contains <paramref name="text"/>, or that own a member or address matching it.</summary>
        public IEnumerable<AddressMapType> Search(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return Types;
            text = text.Trim();
            var address = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text.ToLowerInvariant() : null;
            return Types.Where(t => t.FullName.Contains(text, StringComparison.OrdinalIgnoreCase)
                || (address != null && t.Methods.Any(m => m.Va == address || m.Rva == address))
                || t.Methods.Any(m => m.Name.Equals(text, StringComparison.OrdinalIgnoreCase))
                || t.Fields.Any(f => f.Name.Equals(text, StringComparison.OrdinalIgnoreCase)));
        }
    }
}

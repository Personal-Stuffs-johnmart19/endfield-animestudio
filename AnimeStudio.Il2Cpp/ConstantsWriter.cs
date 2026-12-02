using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Cpp2IL.Core.Model.Contexts;
using Newtonsoft.Json;

namespace AnimeStudio.Il2Cpp
{
    /// <summary>
    /// Writes every field default value the IL2CPP metadata stores (const fields and enum members, from the
    /// fieldDefaultValues table and fieldAndParameterDefaultValueData) to constants.jsonl, one row per field with its
    /// metadata location, and counts to constant-summary.json. Protocol field numbers, enum values and message ids are
    /// among them; protocol/ has the joined protocol view.
    /// </summary>
    public static class ConstantsWriter
    {
        /// <summary>Counts of the written constants.</summary>
        public sealed class Summary
        {
            public int Constants { get; set; }
            public int Owners { get; set; }
            public SortedDictionary<string, int> ValueTypes { get; } = new(StringComparer.Ordinal);
            public int NotDecoded { get; set; }
        }

        public static Summary Write(ApplicationAnalysisContext context, Il2CppModelInfo info, string directory)
        {
            Directory.CreateDirectory(directory);
            var summary = new Summary();
            var owners = new HashSet<string>(StringComparer.Ordinal);
            var path = Path.Combine(directory, "constants.jsonl");
            var temporary = path + ".tmp";
            using (var stream = new StreamWriter(temporary, false, new UTF8Encoding(false)))
            {
                foreach (var row in Rows(context))
                {
                    var valueType = (string)row["value_type"]!;
                    if (row["value"] == null)
                        summary.NotDecoded++;
                    summary.ValueTypes[valueType] = summary.ValueTypes.GetValueOrDefault(valueType) + 1;
                    summary.Constants++;
                    owners.Add((string)row["owner"]!);
                    stream.Write(JsonConvert.SerializeObject(row, Formatting.None));
                    stream.Write('\n');
                }
            }
            File.Move(temporary, path, overwrite: true);
            summary.Owners = owners.Count;
            File.WriteAllText(Path.Combine(directory, "constant-summary.json"), JsonConvert.SerializeObject(new
            {
                schema_version = 1,
                binary_sha256 = info.BinarySha256,
                metadata_sha256 = info.MetadataSha256,
                constants = summary.Constants,
                owners = summary.Owners,
                value_types = summary.ValueTypes,
                not_decoded = summary.NotDecoded,
                source = "global-metadata.dat fieldDefaultValues and fieldAndParameterDefaultValueData, typed through the binary's Il2CppType entries",
            }, Formatting.Indented));
            return summary;
        }

        /// <summary>
        /// One row per field the metadata gives a default value, ordered by owner: owner, name, field_type, value_type,
        /// value (JSON-safe), field_index, default_type_index, data_index, metadata_offset and, when undecodable, error.
        /// </summary>
        public static IEnumerable<SortedDictionary<string, object?>> Rows(ApplicationAnalysisContext context)
        {
            var metadata = context.Metadata;
            foreach (var type in context.AllTypes.OrderBy(t => t.FullName, StringComparer.Ordinal))
            {
                foreach (var field in type.Fields)
                {
                    if (field.BackingData?.Field is not { } definition || (field.Attributes & FieldAttributes.HasDefault) == 0)
                        continue;
                    var entry = metadata.GetFieldDefaultValue(definition);
                    if (entry == null || entry.dataIndex.IsNull)
                        continue;
                    object? value;
                    string? error = null;
                    try
                    {
                        value = entry.Value;
                    }
                    catch (Exception e) when (e is ArgumentException or InvalidOperationException or IndexOutOfRangeException or NotSupportedException or IOException)
                    {
                        value = null;
                        error = e.Message;
                    }
                    var row = new SortedDictionary<string, object?>(StringComparer.Ordinal)
                    {
                        ["owner"] = type.FullName,
                        ["name"] = field.Name,
                        ["field_type"] = definition.FieldType?.ToString(),
                        ["value_type"] = value?.GetType().Name ?? "null",
                        ["value"] = Portable(value),
                        ["field_index"] = definition.FieldIndex.Value,
                        ["default_type_index"] = entry.typeIndex.Value,
                        ["data_index"] = entry.dataIndex.Value,
                        ["metadata_offset"] = metadata.GetDefaultValueFromIndex(entry.dataIndex),
                    };
                    if (error != null)
                        row["error"] = error;
                    yield return row;
                }
            }
        }

        /// <summary>
        /// A JSON-safe value: non-finite floats as the strings "NaN", "Infinity" and "-Infinity" (value_type tells them
        /// from string constants), 64-bit unsigned values above long.MaxValue as decimal strings, finite singles as doubles.
        /// </summary>
        public static object? Portable(object? value) => value switch
        {
            float f when !float.IsFinite(f) => f.ToString(CultureInfo.InvariantCulture),
            // Widened, so a reader parsing doubles gets the exact single value (float.Epsilon is 1.401298464324817e-45, not 1e-45).
            float f => (double)f,
            double d when !double.IsFinite(d) => d.ToString(CultureInfo.InvariantCulture),
            ulong u when u > long.MaxValue => u.ToString(CultureInfo.InvariantCulture),
            char c => c.ToString(),
            byte[] bytes => Convert.ToHexString(bytes).ToLowerInvariant(),
            _ => value,
        };
    }
}

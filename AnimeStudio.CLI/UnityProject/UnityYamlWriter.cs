#nullable enable
using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace AnimeStudio.CLI.UnityProject
{
    /// <summary>A reference as Unity's text serialization writes it: a local fileID, or a fileID in the asset with a GUID.</summary>
    internal readonly record struct UnityReference(long FileId, string? Guid = null, int Type = 0)
    {
        public static readonly UnityReference None = new(0);

        public override string ToString() => Guid == null
            ? $"{{fileID: {FileId.ToString(CultureInfo.InvariantCulture)}}}"
            : $"{{fileID: {FileId.ToString(CultureInfo.InvariantCulture)}, guid: {Guid}, type: {Type.ToString(CultureInfo.InvariantCulture)}}}";
    }

    /// <summary>
    /// Writes Unity's YAML text serialization (ForceText) of objects read through their type trees: one
    /// <c>--- !u!classID &amp;fileID</c> document per object, serializedVersion on versioned classes, byte data as hex and
    /// PPtrs rewritten by the caller to local fileIDs or asset GUIDs.
    /// </summary>
    internal sealed class UnityYamlWriter
    {
        public const string Header = "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n";

        private readonly TextWriter _writer;
        private readonly Func<TypeTreeValue, UnityReference> _resolve;

        public UnityYamlWriter(TextWriter writer, Func<TypeTreeValue, UnityReference> resolve)
        {
            _writer = writer;
            _resolve = resolve;
        }

        public void WriteDocument(int classId, long fileId, TypeTreeValue root, string? extraHeader = null)
        {
            _writer.Write($"--- !u!{classId.ToString(CultureInfo.InvariantCulture)} &{fileId.ToString(CultureInfo.InvariantCulture)}{extraHeader}\n");
            _writer.Write(root.Type);
            _writer.Write(":\n");
            WriteFields(root, 1);
        }

        private void WriteFields(TypeTreeValue value, int indent)
        {
            var pad = new string(' ', indent * 2);
            if (value.Version > 1)
                _writer.Write($"{pad}serializedVersion: {value.Version.ToString(CultureInfo.InvariantCulture)}\n");
            foreach (var field in value.Children)
            {
                _writer.Write(pad);
                _writer.Write(Key(field.Name));
                _writer.Write(':');
                WriteValue(field, indent);
            }
        }

        /// <summary>Writes the value after "key:" (inline or as a nested block) and ends the line.</summary>
        private void WriteValue(TypeTreeValue value, int indent)
        {
            switch (value.Kind)
            {
                case TypeTreeValueKind.Scalar:
                    _writer.Write(' ');
                    _writer.Write(Scalar(value.Value));
                    _writer.Write('\n');
                    return;
                case TypeTreeValueKind.String:
                    _writer.Write(' ');
                    _writer.Write(Text((string?)value.Value ?? ""));
                    _writer.Write('\n');
                    return;
                case TypeTreeValueKind.Bytes:
                    _writer.Write(' ');
                    _writer.Write(Convert.ToHexString((byte[])value.Value!).ToLowerInvariant());
                    _writer.Write('\n');
                    return;
                case TypeTreeValueKind.Class when value.IsPPtr:
                    _writer.Write(' ');
                    _writer.Write(_resolve(value).ToString());
                    _writer.Write('\n');
                    return;
                case TypeTreeValueKind.Class:
                    if (value.Children.Count == 0 && value.Version <= 1)
                    {
                        _writer.Write(" {}\n");
                        return;
                    }
                    if (IsFlowVector(value))
                    {
                        _writer.Write(" {");
                        for (var i = 0; i < value.Children.Count; i++)
                        {
                            if (i > 0)
                                _writer.Write(", ");
                            _writer.Write(value.Children[i].Name);
                            _writer.Write(": ");
                            _writer.Write(Scalar(value.Children[i].Value));
                        }
                        _writer.Write("}\n");
                        return;
                    }
                    _writer.Write('\n');
                    WriteFields(value, indent + 1);
                    return;
                case TypeTreeValueKind.Array:
                    if (value.Children.Count == 0)
                    {
                        _writer.Write(" []\n");
                        return;
                    }
                    _writer.Write('\n');
                    var pad = new string(' ', indent * 2);
                    foreach (var element in value.Children)
                        WriteElement(element, pad, indent);
                    return;
            }
        }

        private void WriteElement(TypeTreeValue element, string pad, int indent)
        {
            // Pairs with a string key are written as "- key: value", as Unity writes material property lists.
            if (element.Kind == TypeTreeValueKind.Class && element.Children.Count == 2 && element.Children[0].Name == "first" &&
                element.Children[1].Name == "second" && element.Children[0].Kind == TypeTreeValueKind.String)
            {
                _writer.Write(pad);
                _writer.Write("- ");
                _writer.Write(Key((string?)element.Children[0].Value ?? ""));
                _writer.Write(':');
                WriteValue(element.Children[1], indent + 1);
                return;
            }
            if (element.Kind == TypeTreeValueKind.Class && !element.IsPPtr && !IsFlowVector(element) && (element.Children.Count > 0 || element.Version > 1))
            {
                // A block mapping in a sequence: the first key follows "- ", the rest align with it.
                using var nested = new StringWriter(CultureInfo.InvariantCulture);
                new UnityYamlWriter(nested, _resolve).WriteFields(element, indent + 1);
                var text = nested.ToString();
                var inner = new string(' ', (indent + 1) * 2);
                _writer.Write(pad);
                _writer.Write("- ");
                _writer.Write(text.AsSpan(inner.Length));
                return;
            }
            _writer.Write(pad);
            _writer.Write('-');
            WriteValue(element, indent);
        }

        private static bool IsFlowVector(TypeTreeValue value) =>
            value.Version <= 1 && value.Children.Count is >= 2 and <= 4 &&
            value.Type is "Vector2f" or "Vector3f" or "Vector4f" or "Quaternionf" or "ColorRGBA" or "float2" or "float3" or "float4" or "int2_storage" or "int3_storage" &&
            value.Children.TrueForAll(c => c.Kind == TypeTreeValueKind.Scalar);

        internal static string Scalar(object? value) => value switch
        {
            bool b => b ? "1" : "0",
            float f => FloatText(f),
            double d => double.IsNaN(d) ? "NaN" : double.IsPositiveInfinity(d) ? "Infinity" : double.IsNegativeInfinity(d) ? "-Infinity" : d.ToString("R", CultureInfo.InvariantCulture),
            char c => ((int)c).ToString(CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            null => "",
            _ => value.ToString() ?? "",
        };

        internal static string FloatText(float value) =>
            float.IsNaN(value) ? "NaN" : float.IsPositiveInfinity(value) ? "Infinity" : float.IsNegativeInfinity(value) ? "-Infinity"
            : value.ToString("R", CultureInfo.InvariantCulture);

        private static string Key(string name) => name.Length > 0 && IsPlain(name) ? name : Quote(name);

        /// <summary>A string scalar: plain when YAML reads it back unchanged as a string, otherwise double-quoted.</summary>
        internal static string Text(string value)
        {
            if (value.Length == 0)
                return "";
            return IsPlain(value) && !LooksTyped(value) ? value : Quote(value);
        }

        private static bool IsPlain(string value)
        {
            if (value.Length == 0 || char.IsWhiteSpace(value[0]) || char.IsWhiteSpace(value[^1]))
                return false;
            if ("-?:,[]{}#&*!|>'\"%@`".IndexOf(value[0]) >= 0)
                return false;
            foreach (var c in value)
                if (c < 0x20 || c == 0x7f || c > 0x7e)
                    return false;
            return !value.Contains(": ", StringComparison.Ordinal) && !value.Contains(" #", StringComparison.Ordinal) && !value.EndsWith(':');
        }

        private static bool LooksTyped(string value) =>
            value is "~" or "null" or "Null" or "NULL" or "true" or "True" or "TRUE" or "false" or "False" or "FALSE" or "yes" or "no" or "on" or "off" ||
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _) || value.StartsWith("0x", StringComparison.OrdinalIgnoreCase);

        private static string Quote(string value)
        {
            var builder = new StringBuilder(value.Length + 2).Append('"');
            foreach (var c in value)
            {
                switch (c)
                {
                    case '"': builder.Append("\\\""); break;
                    case '\\': builder.Append("\\\\"); break;
                    case '\n': builder.Append("\\n"); break;
                    case '\r': builder.Append("\\r"); break;
                    case '\t': builder.Append("\\t"); break;
                    case '\0': builder.Append("\\0"); break;
                    default:
                        // Other text stays as UTF-8; C0/C1 controls and YAML line breaks are escaped.
                        if (c < 0x20 || c is >= (char)0x7f and <= (char)0x9f)
                            builder.Append("\\x").Append(((int)c).ToString("x2", CultureInfo.InvariantCulture));
                        else if (c is (char)0x2028 or (char)0x2029 or (char)0xfeff)
                            builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            builder.Append(c);
                        break;
                }
            }
            return builder.Append('"').ToString();
        }
    }
}

#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.Endfield
{
    /// <summary>
    /// Describes a FlatBuffer whose schema is not available (the native streaming chunks). The vtables are exact; field
    /// widths come from the gaps between field offsets, and a 4-byte field is shown as a string, table or vector only when
    /// its target is a valid one. Values are labelled with the interpretation used, so the output is an inferred view of
    /// the data and not a decode.
    /// </summary>
    public static class EndfieldFlatBufferStructure
    {
        public sealed record Inferred(bool Compressed, JObject Json);

        private const int MaxDepth = 24;
        private const int MaxNodes = 200_000;
        private const int MaxHex = 64;
        private static readonly UTF8Encoding StrictUtf8 = new(false, true);

        /// <summary>The FlatBuffer inside the file (decompressed when needed) when its root is a valid table, else null.</summary>
        public static (byte[] Buffer, bool Compressed)? Locate(byte[] data)
        {
            foreach (var (buffer, compressed) in EndfieldFlatBufferDecoder.Candidates(data))
                if (buffer.Length >= 8 && IsTable(buffer, BinaryPrimitives.ReadUInt32LittleEndian(buffer)))
                    return (buffer, compressed);
            return null;
        }

        public static Inferred? Infer(byte[] data)
        {
            if (Locate(data) is not var (buffer, compressed))
                return null;
            {
                var root = BinaryPrimitives.ReadUInt32LittleEndian(buffer);
                var nodes = 0;
                _starts = ObjectStarts(buffer, root);
                var json = new JObject
                {
                    ["$schema"] = "inferred: the schema of this FlatBuffer is compiled into the native engine",
                    ["compressed"] = compressed,
                    ["length"] = buffer.Length,
                    ["root"] = Table(buffer, root, 0, ref nodes),
                };
                if (nodes >= MaxNodes)
                    json["truncated"] = $"Stopped after {MaxNodes} tables and vectors.";
                return new Inferred(compressed, json);
            }
        }

        /// <summary>The start of every object the root reaches (tables, vtables, strings, vectors), sorted, ending with the buffer length.</summary>
        [ThreadStatic] private static long[]? _starts;

        /// <summary>
        /// Every object start reachable from the root. FlatBuffers lays objects out one after another, so the next start after a
        /// vector bounds its data, which gives the element width of scalar and struct vectors.
        /// </summary>
        private static long[] ObjectStarts(byte[] b, long root)
        {
            var starts = new System.Collections.Generic.HashSet<long> { b.Length };
            var visited = new System.Collections.Generic.HashSet<long>();
            var pending = new System.Collections.Generic.Stack<long>();
            pending.Push(root);
            while (pending.Count > 0 && visited.Count < MaxNodes)
            {
                var table = pending.Pop();
                if (!visited.Add(table) || !IsTable(b, table))
                    continue;
                starts.Add(table);
                var vtable = table - BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan((int)table));
                starts.Add(vtable);
                var size = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan((int)vtable));
                for (var slot = 0; slot < (size - 4) / 2; slot++)
                {
                    var offset = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan((int)vtable + 4 + slot * 2));
                    var at = table + offset;
                    if (offset == 0 || (at & 3) != 0 || at + 4 > b.Length)
                        continue;
                    var target = at + BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan((int)at));
                    if (target <= at || target + 4 > b.Length || (target & 3) != 0)
                        continue;
                    if (String(b, target) != null)
                    {
                        starts.Add(target);
                        continue;
                    }
                    if (IsTable(b, target))
                    {
                        pending.Push(target);
                        continue;
                    }
                    starts.Add(target);
                    var count = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan((int)target));
                    if (count == 0 || target + 4 + count * 4L > b.Length)
                        continue;
                    for (var i = 0L; i < count; i++)
                    {
                        var element = target + 4 + i * 4;
                        var elementTarget = element + BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan((int)element));
                        if (elementTarget <= target || elementTarget >= b.Length || (elementTarget & 3) != 0)
                            break;
                        if (String(b, elementTarget) != null)
                            starts.Add(elementTarget);
                        else if (IsTable(b, elementTarget))
                            pending.Push(elementTarget);
                        else
                            break;
                    }
                }
            }
            var sorted = starts.ToArray();
            Array.Sort(sorted);
            return sorted;
        }

        /// <summary>
        /// A scalar or struct vector decoded with the element width its bounds allow: the data runs from the count to the next
        /// object start, up to 7 bytes of alignment padding.
        /// </summary>
        private static JObject? TypedVector(byte[] b, long target, uint count)
        {
            if (_starts == null || count == 0)
                return null;
            var index = Array.BinarySearch(_starts, target + 1);
            var next = _starts[index >= 0 ? index : ~index];
            var gap = next - (target + 4);
            if (gap < count)
                return null;
            var width = gap / count;
            if (gap - width * count >= 8 || width > 256)
                return null;
            var data = b.AsSpan((int)target + 4, (int)(width * count)).ToArray();
            var json = new JObject { ["vector"] = count, ["elementWidth"] = width };
            if (count > 65_536)
            {
                json["headHex"] = Convert.ToHexString(data, 0, Math.Min(data.Length, MaxHex));
                return json;
            }
            switch (width)
            {
                case 1:
                    json["uint8"] = new JArray(data.Select(v => (int)v));
                    break;
                case 2:
                    json["int16"] = new JArray(Enumerable.Range(0, (int)count).Select(i => (int)BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(i * 2))));
                    break;
                case 4:
                    json["int32"] = new JArray(Enumerable.Range(0, (int)count).Select(i => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(i * 4))));
                    var floats = Enumerable.Range(0, (int)count).Select(i => BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(i * 4))).ToArray();
                    if (floats.All(f => Plausible(f)) && floats.Any(f => f != 0 && Math.Abs(BitConverter.SingleToInt32Bits(f)) > 0x00800000))
                        json["float32"] = new JArray(floats.Select(Float));
                    break;
                case 8:
                    json["int64"] = new JArray(Enumerable.Range(0, (int)count).Select(i => BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(i * 8))));
                    break;
                default:
                    if (width % 4 == 0)
                    {
                        // Structs: each element as its 32-bit words, read as integers and as floats.
                        var words = (int)(width / 4);
                        json["structInt32"] = new JArray(Enumerable.Range(0, (int)count).Select(i =>
                            new JArray(Enumerable.Range(0, words).Select(w => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan((int)(i * width) + w * 4))))));
                        json["structFloat32"] = new JArray(Enumerable.Range(0, (int)count).Select(i =>
                            new JArray(Enumerable.Range(0, words).Select(w => Float(BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan((int)(i * width) + w * 4)))))));
                    }
                    else
                        json["hex"] = Convert.ToHexString(data, 0, Math.Min(data.Length, 4096));
                    break;
            }
            return json;
        }

        private static bool IsTable(byte[] b, long position)
        {
            if (position < 4 || position + 4 > b.Length || (position & 3) != 0)
                return false;
            var vtable = position - BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan((int)position));
            if (vtable < 0 || vtable + 4 > b.Length || (vtable & 1) != 0)
                return false;
            var size = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan((int)vtable));
            var objectSize = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan((int)vtable + 2));
            if (size < 4 || (size & 1) != 0 || size > 4 + 2 * 256 || vtable + size > b.Length || objectSize < 4 || position + objectSize > b.Length)
                return false;
            for (var slot = 0; slot < (size - 4) / 2; slot++)
            {
                var offset = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan((int)vtable + 4 + slot * 2));
                if (offset != 0 && (offset < 4 || offset >= objectSize))
                    return false;
            }
            return true;
        }

        private static JObject Table(byte[] b, long position, int depth, ref int nodes)
        {
            nodes++;
            var vtable = position - BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan((int)position));
            var size = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan((int)vtable));
            var objectSize = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan((int)vtable + 2));
            var offsets = Enumerable.Range(0, (size - 4) / 2)
                .Select(slot => (Slot: slot, Offset: (int)BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan((int)vtable + 4 + slot * 2))))
                .ToList();
            var starts = offsets.Where(o => o.Offset != 0).Select(o => o.Offset).Distinct().OrderBy(o => o).ToList();
            var table = new JObject { ["$offset"] = position, ["$slots"] = offsets.Count };
            foreach (var (slot, offset) in offsets)
            {
                if (offset == 0)
                    continue;
                var next = starts.FirstOrDefault(s => s > offset);
                var width = (next == 0 ? objectSize : next) - offset;
                table["f" + slot] = Value(b, position + offset, width, depth, ref nodes);
            }
            return table;
        }

        private static JToken Value(byte[] b, long at, int width, int depth, ref int nodes)
        {
            var span = b.AsSpan((int)at, width);
            switch (width)
            {
                case 1:
                    return new JObject { ["uint8"] = span[0] };
                case 2:
                    return new JObject { ["int16"] = BinaryPrimitives.ReadInt16LittleEndian(span) };
                case 3:
                    return new JObject { ["hex"] = Convert.ToHexString(span) };
                case 8 when (at & 3) != 0:
                case 5 or 6 or 7:
                    return new JObject { ["hex"] = Convert.ToHexString(span) };
                case 8:
                    var raw = BinaryPrimitives.ReadInt64LittleEndian(span);
                    var real = BitConverter.Int64BitsToDouble(raw);
                    return Plausible(real) ? new JObject { ["int64"] = raw, ["float64"] = real } : new JObject { ["int64"] = raw };
            }
            if (width >= 4 && (at & 3) == 0 && depth < MaxDepth && nodes < MaxNodes)
            {
                var reference = Reference(b, at, depth, ref nodes);
                if (reference != null)
                    return width == 4 ? reference : new JObject { ["first"] = reference, ["hex"] = Hex(span) };
            }
            if (width == 4)
                return Scalar32(span);
            var inline = new JObject { ["hex"] = Hex(span) };
            if (width % 4 == 0)
            {
                var integers = new JArray();
                var reals = new JArray();
                for (var i = 0; i < width; i += 4)
                {
                    integers.Add(BinaryPrimitives.ReadInt32LittleEndian(span[i..]));
                    reals.Add(Float(BinaryPrimitives.ReadSingleLittleEndian(span[i..])));
                }
                inline["int32"] = integers;
                inline["float32"] = reals;
            }
            return inline;
        }

        private static JToken? Reference(byte[] b, long at, int depth, ref int nodes)
        {
            var target = at + BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan((int)at));
            if (target <= at || target + 4 > b.Length || (target & 3) != 0)
                return null;
            if (String(b, target) is { } text)
                return new JObject { ["string"] = text };
            var count = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan((int)target));
            if (count > 0 && target + 4 + count * 4L <= b.Length)
            {
                var elements = Enumerable.Range(0, (int)count).Select(i => target + 4 + i * 4L).ToList();
                var targets = elements.Select(e => e + BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan((int)e))).ToList();
                if (targets.All(t => t > target && t < b.Length))
                {
                    if (targets.All(t => String(b, t) != null))
                        return new JObject { ["strings"] = new JArray(targets.Select(t => String(b, t)!)) };
                    if (targets.All(t => IsTable(b, t)))
                    {
                        nodes++;
                        var tables = new JArray();
                        foreach (var t in targets)
                        {
                            if (nodes >= MaxNodes)
                                break;
                            tables.Add(Table(b, t, depth + 1, ref nodes));
                        }
                        return new JObject { ["tables"] = tables };
                    }
                }
            }
            if (IsTable(b, target))
                return new JObject { ["table"] = Table(b, target, depth + 1, ref nodes) };
            if (count <= b.Length - target - 4)
            {
                nodes++;
                if (TypedVector(b, target, count) is { } typed)
                    return typed;
                var bytes = b.AsSpan((int)target + 4, (int)Math.Min(MaxHex, b.Length - target - 4));
                return new JObject { ["vector"] = count, ["elementWidth"] = "unknown", ["headHex"] = Convert.ToHexString(bytes) };
            }
            return null;
        }

        private static string? String(byte[] b, long position)
        {
            if (position + 4 > b.Length)
                return null;
            var length = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan((int)position));
            if (length == 0 || length > 4096 || position + 4 + length + 1 > b.Length || b[position + 4 + length] != 0)
                return null;
            var bytes = b.AsSpan((int)position + 4, (int)length);
            if (bytes.IndexOfAnyInRange((byte)0, (byte)8) >= 0 || bytes.IndexOfAnyInRange((byte)11, (byte)12) >= 0 || bytes.IndexOfAnyInRange((byte)14, (byte)31) >= 0)
                return null;
            try
            {
                return StrictUtf8.GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                return null;
            }
        }

        private static JObject Scalar32(ReadOnlySpan<byte> span)
        {
            var integer = BinaryPrimitives.ReadInt32LittleEndian(span);
            var real = BinaryPrimitives.ReadSingleLittleEndian(span);
            return Plausible(real) && Math.Abs(integer) > 0x00800000
                ? new JObject { ["float32"] = real, ["int32"] = integer }
                : new JObject { ["int32"] = integer };
        }

        private static bool Plausible(double value) => double.IsFinite(value) && (value == 0 || Math.Abs(value) is >= 1e-6 and <= 1e9);

        private static JToken Float(float value) => float.IsFinite(value) ? new JValue(value) : new JValue(value.ToString(System.Globalization.CultureInfo.InvariantCulture));

        private static string Hex(ReadOnlySpan<byte> span) => Convert.ToHexString(span[..Math.Min(span.Length, MaxHex)]);
    }
}

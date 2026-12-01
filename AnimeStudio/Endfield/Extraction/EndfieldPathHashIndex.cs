using System;
using System.Buffers.Binary;
using System.Collections;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace AnimeStudio.Endfield
{
    /// <summary>Reads the StringPathHashBinary bucket table and its UTF-16 string pool.</summary>
    public static class EndfieldPathHashIndex
    {
        private const int HeaderBytes = 8;
        private const int BucketBytes = 8;
        private const int EntryBytes = 16;
        private static readonly Encoding StrictUtf16 = new UnicodeEncoding(false, false, true);

        public static void WriteJson(ReadOnlySpan<byte> data, TextWriter output)
        {
            if (data.Length < HeaderBytes)
                throw new InvalidDataException("StringPathHash header is truncated.");
            var poolStart = BinaryPrimitives.ReadInt32LittleEndian(data);
            var buckets = BinaryPrimitives.ReadInt32LittleEndian(data[4..]);
            var entriesStart = HeaderBytes + (long)buckets * BucketBytes;
            if (buckets < 0 || entriesStart > poolStart || poolStart > data.Length || (poolStart - entriesStart) % EntryBytes != 0)
                throw new InvalidDataException("StringPathHash table boundaries are invalid.");
            var entryCount = (int)((poolStart - entriesStart) / EntryBytes);

            // Bucket offsets are relative to the hash table at byte 4, after the string pool pointer.
            var claimed = new BitArray(entryCount);
            var claimedCount = 0;
            for (var bucket = 0; bucket < buckets; bucket++)
            {
                var row = data[(HeaderBytes + bucket * BucketBytes)..];
                var offset = (long)BinaryPrimitives.ReadUInt32LittleEndian(row) + 4;
                var count = BinaryPrimitives.ReadUInt32LittleEndian(row[4..]);
                if (count == 0) continue;
                if (offset < entriesStart || (offset - entriesStart) % EntryBytes != 0 || offset + count * (long)EntryBytes > poolStart)
                    throw new InvalidDataException($"StringPathHash bucket {bucket} points outside the records.");
                var start = (int)((offset - entriesStart) / EntryBytes);
                for (var index = start; index < start + count; index++)
                {
                    if (claimed[index]) throw new InvalidDataException("StringPathHash buckets overlap.");
                    claimed[index] = true;
                    claimedCount++;
                }
            }
            if (claimedCount != entryCount) throw new InvalidDataException("StringPathHash records are missing from the bucket table.");

            using var writer = new JsonTextWriter(output) { CloseOutput = false, Formatting = Formatting.None };
            writer.WriteStartObject();
            writer.WritePropertyName("count");
            writer.WriteValue(entryCount);
            writer.WritePropertyName("entries");
            writer.WriteStartArray();
            var nextString = poolStart;
            for (var index = 0; index < entryCount; index++)
            {
                var entry = data[((int)entriesStart + index * EntryBytes)..];
                var hash = BinaryPrimitives.ReadUInt64LittleEndian(entry);
                var relative = BinaryPrimitives.ReadUInt64LittleEndian(entry[8..]);
                if (relative != (ulong)(nextString - poolStart) || data.Length - nextString < 6)
                    throw new InvalidDataException($"StringPathHash record {index} has an invalid string offset.");
                var length = BinaryPrimitives.ReadInt32LittleEndian(data[nextString..]);
                if (length < 0 || length % 2 != 0 || length > data.Length - nextString - 6 ||
                    BinaryPrimitives.ReadUInt16LittleEndian(data[(nextString + 4 + length)..]) != 0)
                    throw new InvalidDataException($"StringPathHash record {index} has an invalid UTF-16 string.");

                writer.WriteStartObject();
                writer.WritePropertyName("hash");
                writer.WriteValue(hash.ToString("x16"));
                writer.WritePropertyName("path");
                writer.WriteValue(StrictUtf16.GetString(data.Slice(nextString + 4, length)));
                writer.WriteEndObject();
                nextString += length + 6;
            }
            if (nextString != data.Length) throw new InvalidDataException("StringPathHash has trailing bytes after its string pool.");
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
    }
}

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using Newtonsoft.Json;

namespace AnimeStudio.Endfield
{
    /// <summary>Beyond.ManifestBinary.ManifestDataBinary for the observed Endfield 1.7.2 layout.</summary>
    public static class EndfieldBundleManifest
    {
        private const string Layout = "2954fa80-23c1-1579-2b22-4ecfd6d70418";
        private const int BundleSize = 48;
        private const int AssetSize = 24;
        private const int MaxExpandedSize = 512 * 1024 * 1024;
        private static readonly Encoding Utf16 = new UnicodeEncoding(false, false, true);

        public static void WriteJson(byte[] compressed, TextWriter output, bool includeRecords = true)
        {
            var manifest = new Manifest(Expand(compressed));
            using var writer = new JsonTextWriter(output) { CloseOutput = false };
            writer.WriteStartObject();
            Property(writer, "layout", Layout);
            Property(writer, "manifestHash", manifest.Hash);
            Property(writer, "versionFile", manifest.VersionFile);
            Property(writer, "assetCount", manifest.AssetCount);
            Property(writer, "bundleCount", manifest.BundleCount);
            if (includeRecords)
            {
                writer.WritePropertyName("bundles");
                writer.WriteStartArray();
                for (var i = 0; i < manifest.BundleCount; i++)
                    WriteBundle(writer, manifest.Bundle(i), manifest.References, manifest.BundleCount, null);
                writer.WriteEndArray();
                WriteBuckets(writer, "bundleHashIndex", manifest.HashedBundles, BundleSize, manifest.References, manifest.BundleCount);
                WriteBuckets(writer, "assets", manifest.Assets, AssetSize, manifest.References, manifest.BundleCount);
            }
            writer.WriteEndObject();
            writer.Flush();
        }

        /// <summary>Resolve authored Unity container paths to names relative to the platform's bundle directory.</summary>
        public static (HashSet<string> Bundles, int AssetCount) FindBundles(byte[] compressed, Func<string, bool> matches)
        {
            var manifest = new Manifest(Expand(compressed));
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var pathBuffer = new byte[64 * 1024];
            var capacity = ReadInt(manifest.Assets, 0);
            var matched = 0;
            for (var i = 0; i < capacity; i++)
            {
                var offset = ReadInt(manifest.Assets, 4 + i * 8);
                var records = ReadInt(manifest.Assets, 8 + i * 8);
                for (var j = 0; j < records; j++)
                {
                    var record = manifest.Assets.Slice(offset + j * AssetSize, AssetSize);
                    if (!matches(ReadAssetPath(record, manifest.References, pathBuffer)))
                        continue;
                    var index = ReadBundleIndex(record, manifest.BundleCount);
                    var bundle = manifest.Bundle(index);
                    if (ReadInt(bundle, 0) != index)
                        throw new InvalidDataException("The bundle manifest records are out of index order.");
                    names.Add(ReadBundleName(bundle, manifest.References));
                    matched++;
                }
            }
            return (names, matched);
        }

        private static ReadOnlySpan<byte> Expand(byte[] compressed)
        {
            using var source = new MemoryStream(compressed, writable: false);
            using var brotli = new BrotliStream(source, CompressionMode.Decompress);
            using var expanded = new MemoryStream();
            var buffer = new byte[64 * 1024];
            int read;
            while ((read = brotli.Read(buffer)) != 0)
            {
                if (read > MaxExpandedSize - expanded.Length)
                    throw new InvalidDataException("The expanded bundle manifest exceeds the supported size.");
                expanded.Write(buffer, 0, read);
            }

            return expanded.GetBuffer().AsSpan(0, (int)expanded.Length);
        }

        private readonly ref struct Manifest
        {
            private readonly ReadOnlySpan<byte> _bundles;
            public readonly ReadOnlySpan<byte> Assets, HashedBundles, References;
            public readonly string Hash, VersionFile;
            public readonly int AssetCount, BundleCount;

            public Manifest(ReadOnlySpan<byte> bytes)
            {
                var cursor = 0;
                if (ReadInt(bytes, ref cursor) != unchecked((int)0xff11ff11))
                    throw new InvalidDataException("The bundle manifest signature is invalid.");
                var layout = ReadHeaderString(bytes, ref cursor);
                if (layout != Layout || ReadInt(bytes, ref cursor) != unchecked((int)0xf1f2f3f4))
                    throw new InvalidDataException($"Unsupported bundle manifest layout '{layout}'.");
                Hash = ReadHeaderString(bytes, ref cursor);
                VersionFile = ReadHeaderString(bytes, ref cursor);
                Assets = ReadSection(bytes, ref cursor);
                HashedBundles = ReadSection(bytes, ref cursor);
                _bundles = ReadSection(bytes, ref cursor);
                References = ReadSection(bytes, ref cursor);
                if (ReadInt(bytes, ref cursor) != References.Length || cursor != bytes.Length)
                    throw new InvalidDataException("The bundle manifest reference data footer is invalid.");
                AssetCount = ValidateBuckets(Assets, AssetSize);
                var hashedBundleCount = ValidateBuckets(HashedBundles, BundleSize);
                BundleCount = ReadInt(_bundles, 0);
                if (BundleCount < 0 || 4 + (long)BundleCount * BundleSize != _bundles.Length || hashedBundleCount != BundleCount)
                    throw new InvalidDataException("The bundle manifest array and hash table counts disagree.");
            }

            public ReadOnlySpan<byte> Bundle(int index) => _bundles.Slice(4 + index * BundleSize, BundleSize);
        }

        private static int ValidateBuckets(ReadOnlySpan<byte> table, int recordSize)
        {
            var capacity = ReadInt(table, 0);
            if (capacity < 0 || capacity > (table.Length - 4) / 8)
                throw new InvalidDataException("A bundle manifest hash directory is truncated.");
            var end = 4 + capacity * 8;
            var buckets = new List<(int Offset, int Limit)>();
            var count = 0;
            for (var i = 0; i < capacity; i++)
            {
                var offset = ReadInt(table, 4 + i * 8);
                var records = ReadInt(table, 8 + i * 8);
                if (records == 0)
                    continue;
                if (offset < end || offset > table.Length || records < 0 || records > (table.Length - offset) / recordSize)
                    throw new InvalidDataException("A bundle manifest hash bucket is outside its section.");
                buckets.Add((offset, offset + records * recordSize));
                count = checked(count + records);
            }
            buckets.Sort((a, b) => a.Offset.CompareTo(b.Offset));
            foreach (var bucket in buckets)
            {
                if (bucket.Offset != end)
                    throw new InvalidDataException("The bundle manifest hash buckets overlap or leave bytes unparsed.");
                end = bucket.Limit;
            }
            if (end != table.Length)
                throw new InvalidDataException("The bundle manifest hash section has unparsed bytes.");
            return count;
        }

        private static void WriteBuckets(JsonTextWriter writer, string name, ReadOnlySpan<byte> table, int recordSize,
            ReadOnlySpan<byte> references, int bundleCount)
        {
            writer.WritePropertyName(name);
            writer.WriteStartArray();
            var pathBuffer = new byte[64 * 1024];
            var capacity = ReadInt(table, 0);
            for (var i = 0; i < capacity; i++)
            {
                var offset = ReadInt(table, 4 + i * 8);
                var records = ReadInt(table, 8 + i * 8);
                for (var j = 0; j < records; j++)
                {
                    var record = table.Slice(offset + j * recordSize, recordSize);
                    if (recordSize == BundleSize)
                    {
                        WriteBundle(writer, record, references, bundleCount, i);
                        continue;
                    }
                    writer.WriteStartObject();
                    Property(writer, "bucket", i);
                    Property(writer, "pathHashHead", Hex64(record));
                    Property(writer, "path", ReadAssetPath(record, references, pathBuffer));
                    Property(writer, "bundleIndex", ReadBundleIndex(record, bundleCount));
                    Property(writer, "assetSize", ReadInt(record, 16));
                    writer.WriteEndObject();
                }
            }
            writer.WriteEndArray();
        }

        private static void WriteBundle(JsonTextWriter writer, ReadOnlySpan<byte> record, ReadOnlySpan<byte> references,
            int bundleCount, int? bucket)
        {
            writer.WriteStartObject();
            if (bucket.HasValue)
                Property(writer, "bucket", bucket.Value);
            Property(writer, "bundleIndex", ReadInt(record, 0));
            Property(writer, "name", ReadBundleName(record, references));
            WriteIndices(writer, "dependencies", references, ReadInt(record, 8), bundleCount);
            WriteIndices(writer, "directReverseDependencies", references, ReadInt(record, 12), bundleCount);
            WriteIndices(writer, "directDependencies", references, ReadInt(record, 16), bundleCount);
            Property(writer, "bundleFlags", ReadInt(record, 20));
            Property(writer, "hashName", Hex64(record[24..]));
            Property(writer, "hashVersion", Hex64(record[32..]));
            Property(writer, "category", ReadInt(record, 40));
            writer.WriteEndObject();
        }

        private static string ReadAssetPath(ReadOnlySpan<byte> record, ReadOnlySpan<byte> references, byte[] buffer)
        {
            var offset = ReadInt(record, 8);
            if (!BrotliDecoder.TryDecompress(ReadSection(references, ref offset), buffer, out var written))
                throw new InvalidDataException("A bundle manifest asset path could not be decompressed.");
            return Utf16.GetString(buffer.AsSpan(0, written));
        }

        private static int ReadBundleIndex(ReadOnlySpan<byte> record, int count)
        {
            var index = ReadInt(record, 12);
            if ((uint)index >= (uint)count)
                throw new InvalidDataException("A bundle manifest asset references an invalid bundle index.");
            return index;
        }

        private static string ReadBundleName(ReadOnlySpan<byte> record, ReadOnlySpan<byte> references)
        {
            var offset = ReadInt(record, 4);
            return Utf16.GetString(ReadSection(references, ref offset));
        }

        private static void WriteIndices(JsonTextWriter writer, string name, ReadOnlySpan<byte> references, int offset, int bundleCount)
        {
            var count = ReadInt(references, ref offset);
            if (count < 0 || count > (references.Length - offset) / 4)
                throw new InvalidDataException("A bundle dependency array is outside the reference data.");
            writer.WritePropertyName(name);
            writer.WriteStartArray();
            for (var i = 0; i < count; i++)
            {
                var value = ReadInt(references, ref offset);
                if ((uint)value >= (uint)bundleCount)
                    throw new InvalidDataException("A bundle dependency references an invalid bundle index.");
                writer.WriteValue(value);
            }
            writer.WriteEndArray();
        }

        private static string Hex64(ReadOnlySpan<byte> record) => BinaryPrimitives.ReadUInt64LittleEndian(record).ToString("X16");

        private static string ReadHeaderString(ReadOnlySpan<byte> data, ref int offset)
        {
            var count = ReadInt(data, ref offset);
            if (count < 0 || count > (data.Length - offset) / 2)
                throw new InvalidDataException("A bundle manifest header string is truncated.");
            var value = Utf16.GetString(data.Slice(offset, count * 2));
            offset += count * 2;
            return value;
        }

        private static ReadOnlySpan<byte> ReadSection(ReadOnlySpan<byte> data, scoped ref int offset)
        {
            var size = ReadInt(data, ref offset);
            if (size < 0 || size > data.Length - offset)
                throw new InvalidDataException("A bundle manifest section is truncated.");
            var section = data.Slice(offset, size);
            offset += size;
            return section;
        }

        private static int ReadInt(ReadOnlySpan<byte> data, ref int offset)
        {
            var value = ReadInt(data, offset);
            offset += 4;
            return value;
        }

        private static int ReadInt(ReadOnlySpan<byte> data, int offset)
        {
            if (offset < 0 || offset > data.Length - 4)
                throw new InvalidDataException("A bundle manifest field is outside its section.");
            return BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);
        }

        private static void Property(JsonTextWriter writer, string name, object value)
        {
            writer.WritePropertyName(name);
            writer.WriteValue(value);
        }
    }
}

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace AnimeStudio.Il2Cpp
{
    /// <summary>
    /// The RuntimeUniqueStringPool blocks (Data/Json/StringPool/StringPool&lt;n&gt;.byte): a "USPC" header
    /// {magic, version, flags, perBlock, rawLength, compressedLength} and an LZ4 block of
    /// [count][offsets][length + UTF-8]... MemoryPack strings in game data are indices into the concatenated pool.
    /// </summary>
    public static class MemoryPackStringPool
    {
        private static readonly Regex PoolName = new(@"^StringPool(\d+)\.byte$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>The block number of a StringPool&lt;n&gt;.byte file name, or null for any other name.</summary>
        public static long? PoolIndex(string fileName)
        {
            var match = PoolName.Match(fileName);
            return match.Success ? long.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : null;
        }

        /// <summary>Finds the StringPool folder from a JsonData root, its Data/Json folder or the StringPool folder itself.</summary>
        public static string? FindDirectory(string path)
        {
            foreach (var candidate in new[] { path, Path.Combine(path, "StringPool"), Path.Combine(path, "Json", "StringPool"), Path.Combine(path, "Data", "Json", "StringPool") })
            {
                if (Directory.Exists(candidate) && Directory.EnumerateFiles(candidate, "StringPool*.byte").Any(f => PoolName.IsMatch(Path.GetFileName(f))))
                    return candidate;
            }
            return null;
        }

        public static List<string> Load(string directory)
        {
            var files = Directory.EnumerateFiles(directory, "StringPool*.byte")
                .Select(f => (Path: f, Match: PoolName.Match(Path.GetFileName(f))))
                .Where(f => f.Match.Success)
                .OrderBy(f => long.Parse(f.Match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))
                .Select(f => f.Path)
                .ToList();
            if (files.Count == 0)
                throw new FileNotFoundException($"No StringPool<n>.byte files in {directory}.");

            var strings = new List<string>();
            foreach (var file in files)
                Append(File.ReadAllBytes(file), strings, file);
            return strings;
        }

        public static void Append(byte[] block, List<string> strings, string what)
        {
            var pos = block.AsSpan().IndexOf("USPC"u8);
            if (pos < 0 || pos + 24 > block.Length)
                throw new InvalidDataException($"{what} has no USPC header.");
            var rawLength = BinaryPrimitives.ReadInt32LittleEndian(block.AsSpan(pos + 16));
            var compressedLength = BinaryPrimitives.ReadInt32LittleEndian(block.AsSpan(pos + 20));
            if (compressedLength < 0 || pos + 24 + compressedLength > block.Length)
                throw new InvalidDataException($"{what}: compressed length {compressedLength} exceeds the file.");

            var data = Lz4Block.Decode(block.AsSpan(pos + 24, compressedLength), rawLength);
            var count = BinaryPrimitives.ReadInt32LittleEndian(data);
            var baseOffset = 4 + 4 * count;
            for (var i = 0; i < count; i++)
            {
                var offset = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4 + 4 * i));
                var length = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(baseOffset + offset));
                strings.Add(Encoding.UTF8.GetString(data, baseOffset + offset + 4, length));
            }
        }
    }

    /// <summary>LZ4 block format decoder (no frame).</summary>
    public static class Lz4Block
    {
        public static byte[] Decode(ReadOnlySpan<byte> src, int expectedLength)
        {
            var dst = new List<byte>(Math.Max(expectedLength, 0));
            var i = 0;
            while (i < src.Length)
            {
                var token = src[i++];
                var literal = token >> 4;
                if (literal == 15)
                {
                    byte b;
                    do { b = src[i++]; literal += b; } while (b == 255);
                }
                for (var k = 0; k < literal; k++)
                    dst.Add(src[i + k]);
                i += literal;
                if (i >= src.Length)
                    break;

                var offset = src[i] | (src[i + 1] << 8);
                i += 2;
                var match = token & 15;
                if (match == 15)
                {
                    byte b;
                    do { b = src[i++]; match += b; } while (b == 255);
                }
                match += 4;
                var start = dst.Count - offset;
                if (offset == 0 || start < 0)
                    throw new InvalidDataException($"LZ4 match offset {offset} before the start of the output.");
                for (var k = 0; k < match; k++)
                    dst.Add(dst[start + k]);
            }
            if (expectedLength >= 0 && dst.Count != expectedLength)
                throw new InvalidDataException($"LZ4 block decoded to {dst.Count} bytes, header says {expectedLength}.");
            return dst.ToArray();
        }
    }
}

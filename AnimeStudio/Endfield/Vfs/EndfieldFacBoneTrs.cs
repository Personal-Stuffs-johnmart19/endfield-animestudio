using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace AnimeStudio.Endfield
{
    /// <summary>Factory bone transform frames stored in FacBoneTRS.bin.</summary>
    public static class EndfieldFacBoneTrs
    {
        private const int BucketSize = 8;
        private const int EntrySize = 16;
        private const int MatrixSize = 64;

        private sealed record Bone(ulong Hash, int Offset, int FrameCount);
        private sealed record Unit(long Key, List<Bone> Bones);

        public static void WriteJson(ReadOnlySpan<byte> data, TextWriter output, bool includeFrames = true)
        {
            if (data.Length < 8)
                throw new InvalidDataException("FacBoneTRS header is truncated.");

            // FacBoneTRSBinary._InitTable gives RefMultiHashTable the address at file offset 4.
            // TryGetBoneTRS uses file-relative offsets for bone entries and matrices.
            var bucketCount = ReadInt(data, 4);
            var directory = CheckedRange(data, 8, bucketCount, BucketSize);
            var occupied = new List<(int Start, int End)> { (0, 8 + directory.Length) };
            var units = new List<Unit>();
            var frameCount = 0;
            for (var i = 0; i < directory.Length; i += BucketSize)
            {
                var count = ReadInt(directory, i + 4);
                if (count == 0)
                    continue;
                var offset = ReadInt(directory, i);
                if (offset < 0 || offset > data.Length - 4)
                    throw new InvalidDataException("FacBoneTRS bucket offset is outside the file.");
                offset += 4;
                var entries = CheckedRange(data, offset, count, EntrySize);
                occupied.Add((offset, offset + entries.Length));
                for (var entry = 0; entry < entries.Length; entry += EntrySize)
                {
                    var key = BinaryPrimitives.ReadInt64LittleEndian(entries[entry..]);
                    var boneOffset = ReadInt(entries, entry + 12);
                    var boneEntries = CheckedRange(data, boneOffset, ReadInt(entries, entry + 8), EntrySize);
                    if (!boneEntries.IsEmpty)
                        occupied.Add((boneOffset, boneOffset + boneEntries.Length));
                    var bones = new List<Bone>();
                    for (var bone = 0; bone < boneEntries.Length; bone += EntrySize)
                    {
                        var hash = BinaryPrimitives.ReadUInt64LittleEndian(boneEntries[bone..]);
                        var frames = ReadInt(boneEntries, bone + 8);
                        var matrixOffset = ReadInt(boneEntries, bone + 12);
                        var matrices = CheckedRange(data, matrixOffset, frames, MatrixSize);
                        if (!matrices.IsEmpty)
                            occupied.Add((matrixOffset, matrixOffset + matrices.Length));
                        bones.Add(new Bone(hash, matrixOffset, frames));
                        frameCount = checked(frameCount + frames);
                    }
                    units.Add(new Unit(key, bones));
                }
            }

            occupied.Sort((left, right) => left.Start.CompareTo(right.Start));
            var end = 0;
            foreach (var range in occupied)
            {
                if (range.Start != end)
                    throw new InvalidDataException("FacBoneTRS contains gaps or overlapping arrays.");
                end = range.End;
            }
            if (end != data.Length)
                throw new InvalidDataException("FacBoneTRS has unparsed bytes after its arrays.");

            using var writer = new JsonTextWriter(output) { CloseOutput = false };
            writer.WriteStartObject();
            writer.WritePropertyName("headerWord");
            writer.WriteValue(ReadInt(data, 0));
            writer.WritePropertyName("unitsCount");
            writer.WriteValue(units.Count);
            writer.WritePropertyName("frameCount");
            writer.WriteValue(frameCount);
            writer.WritePropertyName("matrixLayout");
            writer.WriteValue("Unity Matrix4x4 column-major");
            writer.WritePropertyName("units");
            writer.WriteStartArray();
            foreach (var unit in units)
            {
                writer.WriteStartObject();
                writer.WritePropertyName("key");
                writer.WriteValue(unit.Key.ToString("X16"));
                writer.WritePropertyName("bones");
                writer.WriteStartArray();
                foreach (var bone in unit.Bones)
                {
                    writer.WriteStartObject();
                    writer.WritePropertyName("boneNameHash");
                    writer.WriteValue(bone.Hash.ToString("X16"));
                    writer.WritePropertyName("frameCount");
                    writer.WriteValue(bone.FrameCount);
                    if (includeFrames)
                    {
                        writer.WritePropertyName("frames");
                        writer.WriteStartArray();
                        for (var frame = 0; frame < bone.FrameCount; frame++)
                        {
                            writer.WriteStartArray();
                            var matrix = data.Slice(bone.Offset + frame * MatrixSize, MatrixSize);
                            for (var cell = 0; cell < MatrixSize; cell += sizeof(float))
                            {
                                var value = BinaryPrimitives.ReadSingleLittleEndian(matrix[cell..]);
                                if (!float.IsFinite(value))
                                    throw new InvalidDataException("FacBoneTRS contains a non-finite matrix value.");
                                writer.WriteValue(value);
                            }
                            writer.WriteEndArray();
                        }
                        writer.WriteEndArray();
                    }
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.Flush();
        }

        private static int ReadInt(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);

        private static ReadOnlySpan<byte> CheckedRange(ReadOnlySpan<byte> data, int offset, int count, int stride)
        {
            if (offset < 0 || offset > data.Length || count < 0 || count > (data.Length - offset) / stride)
                throw new InvalidDataException("FacBoneTRS array is outside the file.");
            return data.Slice(offset, count * stride);
        }
    }
}

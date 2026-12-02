#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.Endfield
{
    /// <summary>
    /// Arknights: Endfield baked irradiance volumes (VFS block IV, read by the engine's <c>HGIrradianceVolume</c>). Each scene
    /// folder holds an <c>index.bytes</c> and the volume files it names; cabins add <c>regionIv_*</c> files. The layouts were
    /// recovered from the data and every rule below is checked on every file:
    /// <list type="bullet">
    /// <item>v3 index (<c>v3/index.bytes</c>, header <c>rr 00 00 03</c>, revisions 2–4): scene state names; variants (state hash
    /// with the indices of the states it combines); volume file names; two grid sizes and a B×B×B cell table; root bricks
    /// (brick index, variant hash); brick records (cell x/y/z and level, an unknown value, offset, stored size, from revision 3
    /// the raw size, header and data size, flags and a link); from revision 3 one 20-byte record per root brick. The index is
    /// consumed exactly, and the bricks of each volume file follow each other from offset 0 to its end.</item>
    /// <item>Bricks whose stored size is below the raw size are Hypergryph LZ4 (<see cref="LZ4Inv"/>) blocks that inflate to
    /// exactly the raw size, a header of HeaderSize bytes followed by DataSize bytes of probe data.</item>
    /// <item>v1 index (the older gacha layout, header <c>43 00 00 01</c>): the same state, variant and file lists, then
    /// 36-byte records (cell origin, two values, packed codes, file index, offset, size) that tile their volume files.</item>
    /// <item>Region files (<c>regionIv_*</c>): version, header size 44, bounds (min and max), grid size x/y/z, then one
    /// 16-byte cell per grid point.</item>
    /// </list>
    /// What the probe data inside a brick encodes (spherical-harmonics layout, packing) is not decoded; it is written as
    /// inflated bytes.
    /// </summary>
    public static class EndfieldIrradianceVolume
    {
        public sealed record Variant(uint Hash, int[] States);

        public sealed record Brick(int X, int Y, int Z, int Level, uint Value, uint Offset, uint StoredSize, uint RawSize,
            uint HeaderSize, uint DataSize, uint Flags, int Link)
        {
            public bool Compressed => StoredSize < RawSize;
        }

        public sealed record RootRecord(uint A, uint B, uint C, uint D, uint E);

        public sealed record V1Record(int X, int Y, int Z, uint A, uint B, uint Codes, int File, uint Offset, uint Size);

        public sealed class Index
        {
            public string Layout { get; set; } = "";
            public int Revision { get; set; }
            public List<string> States { get; set; } = new();
            public List<Variant> Variants { get; set; } = new();
            public List<string> Files { get; set; } = new();
            public uint GridA { get; set; }
            public uint GridSize { get; set; }
            public uint[] GridCells { get; set; } = Array.Empty<uint>();
            public List<(uint Brick, uint VariantHash)> Roots { get; set; } = new();
            public List<Brick> Bricks { get; set; } = new();
            public List<RootRecord> RootRecords { get; set; } = new();
            public List<V1Record> V1Records { get; set; } = new();
        }

        public sealed record Region(uint Version, uint HeaderSize, float[] BoundsMin, float[] BoundsMax, uint SizeX, uint SizeY, uint SizeZ, int CellBytes);

        private sealed class Reader
        {
            private readonly byte[] _data;
            public int Position;
            public Reader(byte[] data, int position) { _data = data; Position = position; }
            public int Remaining => _data.Length - Position;

            private ReadOnlySpan<byte> Take(int count)
            {
                if (count < 0 || Position + count > _data.Length)
                    throw new InvalidDataException($"end of data at {Position} (needs {count} bytes)");
                var span = _data.AsSpan(Position, count);
                Position += count;
                return span;
            }

            public uint U32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
            public int I32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
            public byte U8() => Take(1)[0];
            public float F32() => BinaryPrimitives.ReadSingleLittleEndian(Take(4));

            public int Count(string label, int max = 1_000_000)
            {
                var count = U32();
                if (count > max)
                    throw new InvalidDataException($"implausible {label} count {count} at {Position - 4}");
                return (int)count;
            }

            public string Utf16()
            {
                var length = Count("string byte", 4096);
                if (length % 2 != 0)
                    throw new InvalidDataException($"odd UTF-16 byte length {length} at {Position - 4}");
                return Encoding.Unicode.GetString(Take(length));
            }
        }

        /// <summary>Parses an index; throws <see cref="InvalidDataException"/> unless the layout consumes the file exactly.</summary>
        public static Index ParseIndex(byte[] data)
        {
            if (data.Length < 4)
                throw new InvalidDataException("The index is shorter than its header.");
            var index = new Index();
            var reader = new Reader(data, 4);
            int revision = data[0], major = data[3];
            if (data[1] != 0 || data[2] != 0)
                throw new InvalidDataException($"Unknown irradiance volume index header {Convert.ToHexString(data, 0, 4)}.");
            index.Revision = revision;
            for (int i = 0, n = reader.Count("state"); i < n; i++)
                index.States.Add(reader.Utf16());
            for (int i = 0, n = reader.Count("variant"); i < n; i++)
            {
                var hash = reader.U32();
                var states = Enumerable.Range(0, reader.Count("variant state", 64)).Select(_ => (int)reader.U32()).ToArray();
                if (states.Any(s => s >= index.States.Count))
                    throw new InvalidDataException($"Variant {hash} names a state outside the {index.States.Count} states.");
                index.Variants.Add(new Variant(hash, states));
            }
            for (int i = 0, n = reader.Count("file", 4096); i < n; i++)
                index.Files.Add(reader.Utf16());

            if (major == 3 && revision is >= 2 and <= 4)
            {
                index.Layout = "v3";
                index.GridA = reader.U32();
                index.GridSize = reader.U32();
                if (index.GridSize > 64)
                    throw new InvalidDataException($"implausible grid size {index.GridSize}");
                index.GridCells = Enumerable.Range(0, (int)(index.GridSize * index.GridSize * index.GridSize)).Select(_ => reader.U32()).ToArray();
                for (int i = 0, n = reader.Count("root"); i < n; i++)
                    index.Roots.Add((reader.U32(), reader.U32()));
                // Revision 2 bricks have one size (stored uncompressed); revision 3 adds the raw size and the root records.
                var hasRawSize = revision >= 3;
                for (int i = 0, n = reader.Count("brick"); i < n; i++)
                {
                    var (x, y, z, level) = (reader.U8(), reader.U8(), reader.U8(), reader.U8());
                    var value = reader.U32();
                    var offset = reader.U32();
                    var stored = reader.U32();
                    var raw = hasRawSize ? reader.U32() : stored;
                    var header = reader.U32();
                    var dataSize = reader.U32();
                    var flags = reader.U32();
                    var link = reader.I32();
                    index.Bricks.Add(new Brick(x, y, z, level, value, offset, stored, raw, header, dataSize, flags, link));
                    if (header + dataSize != raw)
                        throw new InvalidDataException($"Brick {i}: header {header} + data {dataSize} is not its raw size {raw}.");
                }
                if (index.Roots.Any(r => r.Brick >= index.Bricks.Count))
                    throw new InvalidDataException("A root names a brick outside the brick table.");
                if (hasRawSize)
                    for (int i = 0, n = reader.Count("root record"); i < n; i++)
                        index.RootRecords.Add(new RootRecord(reader.U32(), reader.U32(), reader.U32(), reader.U32(), reader.U32()));
            }
            else if (major == 1)
            {
                index.Layout = "v1";
                for (int i = 0, n = reader.Count("record"); i < n; i++)
                {
                    var record = new V1Record(reader.I32(), reader.I32(), reader.I32(), reader.U32(), reader.U32(), reader.U32(), reader.I32(), reader.U32(), reader.U32());
                    if (record.File < 0 || record.File >= index.Files.Count)
                        throw new InvalidDataException($"Record {i} names file {record.File} outside the {index.Files.Count} files.");
                    index.V1Records.Add(record);
                }
            }
            else
                throw new InvalidDataException($"Unknown irradiance volume index layout {Convert.ToHexString(data, 0, 4)}.");
            if (reader.Remaining != 0)
                throw new InvalidDataException($"{reader.Remaining} bytes after the {index.Layout} index layout.");
            return index;
        }

        /// <summary>The bricks (or v1 records) of each volume file, checked to cover it from offset 0 to its end.</summary>
        public static IReadOnlyList<List<(uint Offset, uint Size, Brick? Brick)>> Placement(Index index, IReadOnlyList<long> fileSizes)
        {
            var groups = index.Files.Select(_ => new List<(uint, uint, Brick?)>()).ToList();
            if (index.Layout == "v1")
            {
                foreach (var record in index.V1Records)
                    groups[record.File].Add((record.Offset, record.Size, null));
                foreach (var group in groups)
                    group.Sort((a, b) => a.Item1.CompareTo(b.Item1));
            }
            else
            {
                // v3 lists each file's bricks in file order, offsets restarting at 0.
                var file = -1;
                foreach (var brick in index.Bricks)
                {
                    if (brick.Offset == 0)
                        file++;
                    if (file < 0 || file >= groups.Count)
                        throw new InvalidDataException("The bricks name more volume files than the index lists.");
                    groups[file].Add((brick.Offset, brick.StoredSize, brick));
                }
            }
            for (var f = 0; f < groups.Count; f++)
            {
                long position = 0;
                foreach (var (offset, size, _) in groups[f])
                {
                    if (offset != position)
                        throw new InvalidDataException($"{index.Files[f]}: a brick starts at {offset}, expected {position}.");
                    position += size;
                }
                if (position != fileSizes[f])
                    throw new InvalidDataException($"{index.Files[f]}: the bricks cover {position} of {fileSizes[f]} bytes.");
            }
            return groups;
        }

        /// <summary>A brick inflated to its raw size (header then probe data).</summary>
        public static byte[] Inflate(ReadOnlySpan<byte> stored, Brick brick)
        {
            if (!brick.Compressed)
                return stored.ToArray();
            var raw = new byte[brick.RawSize];
            var written = LZ4Inv.Instance.Decompress(stored, raw);
            if (written != raw.Length)
                throw new InvalidDataException($"A brick inflated to {written} bytes instead of {raw.Length}.");
            return raw;
        }

        public static Region ParseRegion(byte[] data)
        {
            var reader = new Reader(data, 0);
            var version = reader.U32();
            var headerSize = reader.U32();
            var min = new[] { reader.F32(), reader.F32(), reader.F32() };
            var max = new[] { reader.F32(), reader.F32(), reader.F32() };
            var (x, y, z) = (reader.U32(), reader.U32(), reader.U32());
            if (headerSize != reader.Position)
                throw new InvalidDataException($"Region header size {headerSize} is not {reader.Position}.");
            var cells = (long)x * y * z;
            if (cells == 0 || (data.Length - headerSize) % cells != 0)
                throw new InvalidDataException($"{data.Length - headerSize} cell bytes are not a whole number of cells for a {x}×{y}×{z} grid.");
            return new Region(version, headerSize, min, max, x, y, z, (int)((data.Length - headerSize) / cells));
        }

        public sealed class TreeSummary
        {
            public int Indexes { get; set; }
            public int Volumes { get; set; }
            public int Bricks { get; set; }
            public int Regions { get; set; }
            public int Decoded { get; set; }
            public int Undecoded { get; set; }
            /// <summary>Volume files no index names: shipped but never loaded, kept byte for byte.</summary>
            public int Unreferenced { get; set; }
        }

        /// <summary>
        /// Decodes every scene folder under <paramref name="inputRoot"/>: <c>&lt;folder&gt;/index.json</c>, per volume file
        /// <c>&lt;file&gt;.bricks</c> (the inflated bricks one after another, at the raw offsets index.json lists) and per
        /// region file <c>&lt;file&gt;.json</c> with the cell payload in <c>&lt;file&gt;.cells</c>. decode-summary.json is
        /// written last, so its presence marks a finished tree.
        /// </summary>
        public static TreeSummary DecodeTree(string inputRoot, string outputRoot, Action<int, int>? progress = null)
            => DecodeTree(EndfieldFileTree.FromDirectory(inputRoot), outputRoot, progress);

        /// <summary>Decodes every scene folder of <paramref name="input"/> (a folder or a VFS block read in memory).</summary>
        public static TreeSummary DecodeTree(EndfieldFileTree input, string outputRoot, Action<int, int>? progress = null)
        {
            var summary = new TreeSummary();
            Directory.CreateDirectory(outputRoot);
            File.Delete(Path.Combine(outputRoot, "decode-summary.json"));
            var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var indexes = input.Files.Where(f => string.Equals(Path.GetFileName(f), "index.bytes", StringComparison.OrdinalIgnoreCase)).ToList();
            var all = input.Files;
            using var results = new StreamWriter(Path.Combine(outputRoot, "decode-results.jsonl"), false, new UTF8Encoding(false));
            void Result(string path, bool decoded, string? error = null)
            {
                if (decoded) summary.Decoded++; else summary.Undecoded++;
                results.WriteLine(JsonConvert.SerializeObject(new { path, decoded, error }));
            }
            for (var i = 0; i < indexes.Count; i++)
            {
                progress?.Invoke(i, indexes.Count);
                var slash = indexes[i].LastIndexOf('/');
                var folder = slash < 0 ? "" : indexes[i][..slash];
                var relative = folder.Length == 0 ? "." : folder;
                var target = Path.Combine(outputRoot, relative);
                try
                {
                    var index = ParseIndex(input.Read(indexes[i]));
                    var paths = index.Files.Select(f => folder.Length == 0 ? f : folder + "/" + f).ToList();
                    var missing = paths.FirstOrDefault(p => !input.Contains(p));
                    if (missing != null)
                        throw new InvalidDataException($"The index names {Path.GetFileName(missing)}, which is not extracted.");
                    var groups = Placement(index, paths.Select(input.Length).ToList());
                    Directory.CreateDirectory(target);
                    var rawOffsets = new Dictionary<Brick, long>(ReferenceEqualityComparer.Instance);
                    for (var f = 0; f < paths.Count; f++)
                    {
                        var data = input.Read(paths[f]);
                        if (index.Layout == "v3")
                        {
                            using var output = File.Create(Path.Combine(target, index.Files[f] + ".bricks"));
                            foreach (var (offset, size, brick) in groups[f])
                            {
                                rawOffsets[brick!] = output.Position;
                                output.Write(Inflate(data.AsSpan((int)offset, (int)size), brick!));
                                summary.Bricks++;
                            }
                        }
                        claimed.Add(paths[f]);
                        summary.Volumes++;
                        Result($"{relative}/{index.Files[f]}", true);
                    }
                    File.WriteAllText(Path.Combine(target, "index.json"), JsonConvert.SerializeObject(new
                    {
                        layout = index.Layout,
                        revision = index.Revision,
                        states = index.States,
                        variants = index.Variants.Select(v => new { hash = v.Hash, states = v.States }),
                        files = index.Files,
                        gridA = index.GridA,
                        gridSize = index.GridSize,
                        gridCells = index.GridCells,
                        roots = index.Roots.Select(r => new { brick = r.Brick, variantHash = r.VariantHash }),
                        bricks = index.Bricks.Select(b => new
                        {
                            cell = new[] { b.X, b.Y, b.Z }, level = b.Level, value = b.Value, offset = b.Offset, storedSize = b.StoredSize,
                            rawSize = b.RawSize, headerSize = b.HeaderSize, dataSize = b.DataSize, flags = b.Flags, link = b.Link,
                            compressed = b.Compressed, rawOffset = rawOffsets.TryGetValue(b, out var o) ? o : (long?)null,
                        }),
                        rootRecords = index.RootRecords,
                        records = index.V1Records,
                    }, Formatting.Indented));
                    claimed.Add(indexes[i]);
                    summary.Indexes++;
                    Result(relative + "/index.bytes", true);
                }
                catch (InvalidDataException e)
                {
                    Result(relative + "/index.bytes", false, e.Message);
                }
            }
            foreach (var file in all.Where(f => !claimed.Contains(f)))
            {
                var relative = file;
                if (!Path.GetFileName(file).StartsWith("regionIv", StringComparison.OrdinalIgnoreCase))
                {
                    if (file.EndsWith("index.bytes", StringComparison.OrdinalIgnoreCase))
                        continue; // reported above
                    // Not a decode failure: the engine only loads the volumes an index names.
                    summary.Unreferenced++;
                    results.WriteLine(JsonConvert.SerializeObject(new { path = relative, decoded = false, unreferenced = true, error = "No irradiance volume index names this file; the engine does not load it." }));
                    continue;
                }
                try
                {
                    var data = input.Read(file);
                    var region = ParseRegion(data);
                    var target = Path.Combine(outputRoot, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.WriteAllText(target + ".json", JsonConvert.SerializeObject(region, Formatting.Indented));
                    File.WriteAllBytes(target + ".cells", data.AsSpan((int)region.HeaderSize).ToArray());
                    summary.Regions++;
                    Result(relative, true);
                }
                catch (InvalidDataException e)
                {
                    Result(relative, false, e.Message);
                }
            }
            progress?.Invoke(indexes.Count, indexes.Count);
            results.Flush();
            File.WriteAllText(Path.Combine(outputRoot, "decode-summary.json"), JsonConvert.SerializeObject(summary, Formatting.Indented));
            return summary;
        }
    }
}

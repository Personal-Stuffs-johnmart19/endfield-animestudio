#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace AnimeStudio.Endfield
{
    /// <summary>
    /// Terrain tiles of the Terrain block (<c>Terrain_x_y_z_{A,C,H,N,S,T}.bytes</c> and the <c>Layers</c> files): an LZ4Inv
    /// stream behind a little-endian uncompressed size that holds a <c>TRET</c> texture: magic, uint32 version 1, uint16
    /// width, height and mip count, uint16 Unity GraphicsFormat, uint32 pixel byte count, then the pixels of every mip.
    /// </summary>
    public static class EndfieldTerrainTexture
    {
        public const int HeaderLength = 20;

        public sealed record Texture(int Version, int Width, int Height, int Mips, int GraphicsFormat, bool Compressed, byte[] Pixels)
        {
            public string FormatName => FormatOf(GraphicsFormat)?.Name ?? $"GraphicsFormat {GraphicsFormat}";
        }

        /// <summary>The Unity GraphicsFormat values seen in Endfield terrain, with their AnimeStudio texture format and bytes per 4x4 block or pixel.</summary>
        private static readonly Dictionary<int, (string Name, TextureFormat Format, int BlockBytes, int BlockSize)> Formats = new()
        {
            [4] = ("R8G8B8A8_SRGB", TextureFormat.RGBA32, 4, 1),
            [5] = ("R8_UNorm", TextureFormat.R8, 1, 1),
            [6] = ("R8G8_UNorm", TextureFormat.RG16, 2, 1),
            [8] = ("R8G8B8A8_UNorm", TextureFormat.RGBA32, 4, 1),
            [21] = ("R16_UNorm", TextureFormat.R16, 2, 1),
            [96] = ("RGBA_DXT1_SRGB", TextureFormat.DXT1, 8, 4),
            [97] = ("RGBA_DXT1_UNorm", TextureFormat.DXT1, 8, 4),
            [100] = ("RGBA_DXT5_SRGB", TextureFormat.DXT5, 16, 4),
            [101] = ("RGBA_DXT5_UNorm", TextureFormat.DXT5, 16, 4),
            [102] = ("R_BC4_UNorm", TextureFormat.BC4, 8, 4),
            [104] = ("RG_BC5_UNorm", TextureFormat.BC5, 16, 4),
            [108] = ("RGBA_BC7_SRGB", TextureFormat.BC7, 16, 4),
            [109] = ("RGBA_BC7_UNorm", TextureFormat.BC7, 16, 4),
            // Mobile (Android) terrain: ETC2/EAC and ASTC, Unity's GraphicsFormat numbering.
            [118] = ("RGB_ETC_UNorm", TextureFormat.ETC_RGB4, 8, 4),
            [119] = ("RGB_ETC2_SRGB", TextureFormat.ETC2_RGB, 8, 4),
            [120] = ("RGB_ETC2_UNorm", TextureFormat.ETC2_RGB, 8, 4),
            [121] = ("RGB_A1_ETC2_SRGB", TextureFormat.ETC2_RGBA1, 8, 4),
            [122] = ("RGB_A1_ETC2_UNorm", TextureFormat.ETC2_RGBA1, 8, 4),
            [123] = ("RGBA_ETC2_SRGB", TextureFormat.ETC2_RGBA8, 16, 4),
            [124] = ("RGBA_ETC2_UNorm", TextureFormat.ETC2_RGBA8, 16, 4),
            [125] = ("R_EAC_UNorm", TextureFormat.EAC_R, 8, 4),
            [126] = ("R_EAC_SNorm", TextureFormat.EAC_R_SIGNED, 8, 4),
            [127] = ("RG_EAC_UNorm", TextureFormat.EAC_RG, 16, 4),
            [128] = ("RG_EAC_SNorm", TextureFormat.EAC_RG_SIGNED, 16, 4),
            [129] = ("RGBA_ASTC4X4_SRGB", TextureFormat.ASTC_4x4, 16, 4),
            [130] = ("RGBA_ASTC4X4_UNorm", TextureFormat.ASTC_4x4, 16, 4),
            [131] = ("RGBA_ASTC5X5_SRGB", TextureFormat.ASTC_5x5, 16, 5),
            [132] = ("RGBA_ASTC5X5_UNorm", TextureFormat.ASTC_5x5, 16, 5),
            [133] = ("RGBA_ASTC6X6_SRGB", TextureFormat.ASTC_6x6, 16, 6),
            [134] = ("RGBA_ASTC6X6_UNorm", TextureFormat.ASTC_6x6, 16, 6),
            [135] = ("RGBA_ASTC8X8_SRGB", TextureFormat.ASTC_8x8, 16, 8),
            [136] = ("RGBA_ASTC8X8_UNorm", TextureFormat.ASTC_8x8, 16, 8),
            [137] = ("RGBA_ASTC10X10_SRGB", TextureFormat.ASTC_10x10, 16, 10),
            [138] = ("RGBA_ASTC10X10_UNorm", TextureFormat.ASTC_10x10, 16, 10),
            [139] = ("RGBA_ASTC12X12_SRGB", TextureFormat.ASTC_12x12, 16, 12),
            [140] = ("RGBA_ASTC12X12_UNorm", TextureFormat.ASTC_12x12, 16, 12),
        };

        private static (string Name, TextureFormat Format, int BlockBytes, int BlockSize)? FormatOf(int graphicsFormat) =>
            Formats.TryGetValue(graphicsFormat, out var format) ? format : null;

        /// <summary>The texture in a Terrain block file, or null when the file is not a TRET texture.</summary>
        public static Texture? Read(byte[] data)
        {
            foreach (var (buffer, compressed) in EndfieldFlatBufferDecoder.Candidates(data))
            {
                if (buffer.Length < HeaderLength || !buffer.AsSpan(0, 4).SequenceEqual("TRET"u8))
                    continue;
                var span = buffer.AsSpan();
                var version = BinaryPrimitives.ReadInt32LittleEndian(span[4..]);
                var width = BinaryPrimitives.ReadUInt16LittleEndian(span[8..]);
                var height = BinaryPrimitives.ReadUInt16LittleEndian(span[10..]);
                var mips = BinaryPrimitives.ReadUInt16LittleEndian(span[12..]);
                var format = BinaryPrimitives.ReadUInt16LittleEndian(span[14..]);
                var length = BinaryPrimitives.ReadUInt32LittleEndian(span[16..]);
                if (version != 1 || width == 0 || height == 0 || mips == 0 || length != buffer.Length - HeaderLength)
                    throw new InvalidDataException($"TRET header does not match the data: version {version}, {width}x{height}, {mips} mips, {length} of {buffer.Length - HeaderLength} bytes.");
                if (FormatOf(format) is { } known && MipBytes(known, width, height, mips) != length)
                    throw new InvalidDataException($"TRET {known.Name} {width}x{height} with {mips} mips needs {MipBytes(known, width, height, mips)} bytes, not {length}.");
                return new Texture(version, width, height, mips, format, compressed, buffer[HeaderLength..]);
            }
            return null;
        }

        private static long MipBytes((string Name, TextureFormat Format, int BlockBytes, int BlockSize) format, int width, int height, int mips)
        {
            long total = 0;
            for (var mip = 0; mip < mips; mip++)
            {
                var w = Math.Max(1, width >> mip);
                var h = Math.Max(1, height >> mip);
                total += (long)((w + format.BlockSize - 1) / format.BlockSize) * ((h + format.BlockSize - 1) / format.BlockSize) * format.BlockBytes;
            }
            return total;
        }

        /// <summary>The first mip as a PNG (heightmaps as 16-bit grayscale), or null for a pixel format AnimeStudio cannot decode.</summary>
        public static byte[]? ToPng(Texture texture, bool heightMap = false)
        {
            if (FormatOf(texture.GraphicsFormat) is not { } format)
                return null;
            var firstMip = (int)MipBytes(format, texture.Width, texture.Height, 1);
            if (heightMap && texture.GraphicsFormat == 6)
                return Gray16Png(texture.Pixels.AsSpan(0, firstMip), texture.Width, texture.Height);
            using var image = Texture2DExtensions.ConvertRawToImage(format.Format, texture.Width, texture.Height, texture.Pixels[..firstMip], flip: true);
            if (image == null)
                return null;
            using var stream = new MemoryStream();
            image.WriteToStream(stream, ImageFormat.Png);
            return stream.ToArray();
        }

        /// <summary>Height tiles (<c>_H</c>) keep one little-endian uint16 height per R8G8 texel.</summary>
        public static bool IsHeightMap(string fileName) => Path.GetFileNameWithoutExtension(fileName).EndsWith("_H", StringComparison.Ordinal);

        /// <summary>
        /// A 16-bit grayscale PNG of little-endian uint16 samples, rows flipped to top-down like the other exports.
        /// </summary>
        internal static byte[] Gray16Png(ReadOnlySpan<byte> samples, int width, int height)
        {
            var raw = new byte[height * (1 + width * 2)];
            for (var y = 0; y < height; y++)
            {
                var source = samples.Slice((height - 1 - y) * width * 2, width * 2);
                var row = y * (1 + width * 2);
                for (var x = 0; x < width; x++)
                {
                    raw[row + 1 + x * 2] = source[x * 2 + 1];
                    raw[row + 2 + x * 2] = source[x * 2];
                }
            }
            using var png = new MemoryStream();
            png.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
            var header = new byte[13];
            BinaryPrimitives.WriteInt32BigEndian(header, width);
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
            header[8] = 16; // bit depth
            header[9] = 0;  // grayscale
            Chunk(png, "IHDR", header);
            using (var data = new MemoryStream())
            {
                using (var zlib = new System.IO.Compression.ZLibStream(data, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
                    zlib.Write(raw);
                Chunk(png, "IDAT", data.ToArray());
            }
            Chunk(png, "IEND", Array.Empty<byte>());
            return png.ToArray();
        }

        private static void Chunk(Stream png, string type, byte[] data)
        {
            Span<byte> number = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
            png.Write(number);
            var typed = new byte[4 + data.Length];
            Encoding.ASCII.GetBytes(type).CopyTo(typed, 0);
            data.CopyTo(typed, 4);
            png.Write(typed);
            BinaryPrimitives.WriteUInt32BigEndian(number, Crc32(typed));
            png.Write(number);
        }

        private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
        {
            var c = (uint)n;
            for (var k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            return c;
        }).ToArray();

        private static uint Crc32(ReadOnlySpan<byte> data)
        {
            var crc = 0xFFFFFFFFu;
            foreach (var b in data)
                crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
            return crc ^ 0xFFFFFFFFu;
        }

        public sealed class TreeSummary
        {
            public int Decoded { get; set; }
            public int Undecoded { get; set; }
            public SortedDictionary<string, int> Formats { get; set; } = new(StringComparer.Ordinal);
        }

        /// <summary>
        /// Every file under <paramref name="inputRoot"/> to <c>&lt;outputRoot&gt;/&lt;path&gt;.png</c> plus <c>&lt;path&gt;.tret.json</c>
        /// (the header) and <c>&lt;path&gt;.pixels</c> (the decompressed pixel data of all mips, for formats without PNG output).
        /// </summary>
        public static TreeSummary DecodeTree(string inputRoot, string outputRoot, Action<int, int>? progress = null, System.Threading.CancellationToken cancellationToken = default)
            => DecodeTree(EndfieldFileTree.FromDirectory(inputRoot), outputRoot, progress, cancellationToken);

        /// <summary>Decodes every file of <paramref name="input"/> (a folder or a VFS block read in memory).</summary>
        public static TreeSummary DecodeTree(EndfieldFileTree input, string outputRoot, Action<int, int>? progress = null, System.Threading.CancellationToken cancellationToken = default)
        {
            var summary = new TreeSummary();
            Directory.CreateDirectory(outputRoot);
            File.Delete(Path.Combine(outputRoot, "decode-summary.json"));
            var files = input.Files;
            // Tiles decode and encode independently, in parallel batches; results keep the listing order.
            (string Line, string? Format) Process(string relative)
            {
                Texture? texture;
                string? error = null;
                try
                {
                    texture = Read(input.Read(relative));
                }
                catch (InvalidDataException e)
                {
                    (texture, error) = (null, e.Message);
                }
                var png = texture == null ? null : ToPng(texture, IsHeightMap(relative));
                if (texture == null || png == null)
                {
                    if (texture != null)
                        Write(Path.Combine(outputRoot, relative + ".pixels"), texture.Pixels);
                    return (JsonConvert.SerializeObject(new { path = relative, decoded = false,
                        error = error ?? (texture == null ? "Not a TRET texture." : $"No decoder for {texture.FormatName}; the pixels were written decompressed.") }), null);
                }
                Write(Path.Combine(outputRoot, relative + ".png"), png);
                var header = new { texture.Version, texture.Width, texture.Height, texture.Mips, texture.GraphicsFormat, Format = texture.FormatName, texture.Compressed };
                Write(Path.Combine(outputRoot, relative + ".tret.json"), Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(header, Formatting.Indented)));
                return (JsonConvert.SerializeObject(new { path = relative, decoded = true, format = texture.FormatName, texture.Width, texture.Height, texture.Mips }), texture.FormatName);
            }
            using (var results = new StreamWriter(Path.Combine(outputRoot, "decode-results.jsonl"), false, new UTF8Encoding(false)))
            {
                foreach (var (line, format) in EndfieldFileTree.ProcessInOrder(files, Process, progress, cancellationToken))
                {
                    results.WriteLine(line);
                    if (format == null)
                        summary.Undecoded++;
                    else
                    {
                        summary.Decoded++;
                        summary.Formats[format] = summary.Formats.GetValueOrDefault(format) + 1;
                    }
                }
            }
            progress?.Invoke(files.Count, files.Count);
            EndfieldDecompileTask.WriteAtomic(Path.Combine(outputRoot, "decode-summary.json"), JsonConvert.SerializeObject(summary, Formatting.Indented));
            return summary;
        }

        private static void Write(string target, byte[] data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllBytes(target + ".partial", data);
            File.Move(target + ".partial", target, overwrite: true);
        }
    }
}

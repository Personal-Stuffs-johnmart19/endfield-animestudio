#nullable enable
using System;
using System.IO;
using AnimeStudio.Endfield;
using Newtonsoft.Json;

namespace AnimeStudio.CLI
{
    /// <summary>Converts Endfield Terrain block tiles (TRET textures) to PNG.</summary>
    internal static class EndfieldTerrainCli
    {
        internal const string Command = "terrain-decode";

        internal const string Help = """
            Usage: AnimeStudio.CLI.exe terrain-decode <INPUT> -o <OUTPUT>

            Convert Endfield terrain tiles (Terrain block: Terrain_x_y_z_{A,C,H,N,S,T}.bytes and Layers) to PNG.
            Each file is an LZ4Inv-compressed TRET texture: width, height, mip count and Unity GraphicsFormat
            (DXT5 colour and normal, R8G8 control, RGBA8, BC7 and R8 layers). Height tiles (_H) are
            written as 16-bit grayscale PNG heightmaps.

              <INPUT>   one terrain file (PNG to -o) or a folder; every file in the folder is written to
                        <OUTPUT>/<path>.png with <path>.tret.json (header), decode-results.jsonl and
                        decode-summary.json. Pixel formats without a decoder are written as <path>.pixels.

            Options:
              -o, --output <PATH>  Output PNG file or folder (required).

            Exit code 2 when a file is not a TRET texture or has no PNG decoder.
            """;

        internal static int Run(string[] args)
        {
            string? input = null, output = null;
            for (var i = 1; i < args.Length; i++)
            {
                if (args[i] is "-o" or "--output")
                    output = ++i < args.Length ? args[i] : throw new ArgumentException("-o needs a value.");
                else if (args[i].StartsWith('-') || input != null)
                    throw new ArgumentException($"Unexpected argument '{args[i]}'.");
                else
                    input = args[i];
            }
            if (input == null || output == null)
                throw new ArgumentException("Pass a terrain file or folder and the output with -o.");
            if (File.Exists(input))
            {
                var texture = EndfieldTerrainTexture.Read(File.ReadAllBytes(input)) ?? throw new InvalidDataException("The file is not a TRET texture.");
                var png = EndfieldTerrainTexture.ToPng(texture, EndfieldTerrainTexture.IsHeightMap(input)) ?? throw new InvalidDataException($"No decoder for {texture.FormatName}.");
                File.WriteAllBytes(output, png);
                Console.WriteLine($"{texture.Width}x{texture.Height} {texture.FormatName}, {texture.Mips} mips -> {output}");
                return 0;
            }
            if (!Directory.Exists(input))
                throw new FileNotFoundException("The input does not exist.", input);
            var summary = EndfieldTerrainTexture.DecodeTree(input, output, (done, total) => Console.WriteLine($"[terrain] {done}/{total}"));
            Console.WriteLine(JsonConvert.SerializeObject(summary));
            return summary.Undecoded == 0 ? 0 : 2;
        }
    }
}

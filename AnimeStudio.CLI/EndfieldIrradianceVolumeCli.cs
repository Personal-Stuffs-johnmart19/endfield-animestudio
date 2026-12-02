#nullable enable
using System;
using System.IO;
using AnimeStudio.Endfield;
using Newtonsoft.Json;

namespace AnimeStudio.CLI
{
    /// <summary>Decodes Endfield irradiance volumes (VFS block IV).</summary>
    internal static class EndfieldIrradianceVolumeCli
    {
        internal const string Command = "iv-decode";

        internal const string Help = """
            Usage: AnimeStudio.CLI.exe iv-decode <INPUT> -o <OUTPUT>

            Decode Endfield irradiance volumes (IV block: <scene>/[v3/]index.bytes, the iv_*.bytes volumes it names and
            regionIv_* cabin files). Every index layout is checked to consume its file exactly and the bricks to cover
            each volume file from its start to its end.

              <INPUT>   the extracted IV folder (for example <decompile output>/vfs/IV).

            Output (per scene folder):
              index.json           states, variants, files, grid, root bricks, brick records (with rawOffset)
              <volume>.bricks      the volume's bricks inflated (LZ4Inv) one after another
              regionIv_*.json      region header (bounds, grid size, cell size), cells in regionIv_*.cells
            decode-results.jsonl and decode-summary.json list every file.

            Options:
              -o, --output <PATH>  Output folder (required).

            Exit code 2 when a file does not decode.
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
                throw new ArgumentException("Pass the IV folder and the output with -o.");
            if (!Directory.Exists(input))
                throw new FileNotFoundException("The input folder does not exist.", input);
            var summary = EndfieldIrradianceVolume.DecodeTree(input, output, (done, total) => Console.WriteLine($"[iv] {done}/{total}"));
            Console.WriteLine(JsonConvert.SerializeObject(summary));
            return summary.Undecoded == 0 ? 0 : 2;
        }
    }
}

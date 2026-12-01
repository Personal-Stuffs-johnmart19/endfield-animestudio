#nullable enable
using System;
using System.Linq;
using AnimeStudio.Endfield;
using Newtonsoft.Json;

namespace AnimeStudio.CLI
{
    internal static class EndfieldInspectExtraction
    {
        internal const string Command = "inspect-extraction";
        internal const string Help = """
            Usage: AnimeStudio.CLI.exe inspect-extraction <FOLDER> [--find <TEXT>] [--limit <COUNT>]

            List AnimeStudio decompile outputs and generated platform trees in a folder.
            The result includes the recorded VFS version, managed binary hash and the source of the version label.

            Options:
              --find <TEXT>    List existing output paths that contain the text.
              --limit <COUNT>  Maximum matching paths per extraction (default: 100).
            """;

        internal static int Run(string[] args)
        {
            if (args.Length < 2 || args[1].StartsWith('-'))
                throw new ArgumentException("Give an extraction or resources folder.");
            string? query = null;
            var limit = 100;
            for (var i = 2; i < args.Length; i++)
            {
                var flag = args[i];
                if (++i == args.Length)
                    throw new ArgumentException($"{flag} needs a value.");
                if (flag == "--find")
                    query = args[i];
                else if (flag != "--limit" || !int.TryParse(args[i], out limit) || limit < 1)
                    throw new ArgumentException($"Invalid option '{flag}' or value '{args[i]}'.");
            }
            var entries = EndfieldExtractionIndex.Discover(args[1]);
            if (entries.Count == 0)
                throw new ArgumentException("No AnimeStudio extraction or generated resources platform was found.");
            foreach (var extraction in entries)
            {
                Console.WriteLine(JsonConvert.SerializeObject(new
                {
                    extraction,
                    files = query == null ? null : EndfieldExtractionIndex.FindFiles(extraction, query.Replace('\\', '/')).Take(limit).ToArray(),
                }));
            }
            return 0;
        }
    }
}

#nullable enable
using System;
using AnimeStudio.Endfield;
using Newtonsoft.Json;

namespace AnimeStudio.CLI
{
    /// <summary>Prints the game version found locally in a game folder, extracted package or decompile output.</summary>
    internal static class EndfieldGameVersionCli
    {
        internal const string Command = "game-version";

        internal const string Help = """
            Usage: AnimeStudio.CLI.exe game-version <PATH>...

            Detect the game version of each local game folder, *_Data folder, globalgamemanagers file or
            decompile-game output, without network access. The version is the player's bundle version
            (Application.version) from *_Data/globalgamemanagers; a decompile output uses the game folder saved in
            its task. Prints one JSON line per path. Exit code 2 when a version could not be found.
            """;

        internal static int Run(string[] args)
        {
            if (args.Length < 2)
                throw new ArgumentException("Pass at least one game folder or decompile output.");
            var exit = 0;
            foreach (var path in args[1..])
            {
                var detected = EndfieldGameVersion.Detect(path);
                if (detected == null)
                    exit = 2;
                Console.WriteLine(JsonConvert.SerializeObject(new { path, version = detected?.Version, source = detected?.Source, file = detected?.File }));
            }
            return exit;
        }
    }
}

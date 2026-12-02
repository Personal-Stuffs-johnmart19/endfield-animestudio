#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnimeStudio.Il2Cpp;

namespace AnimeStudio.CLI
{
    /// <summary>The ifix-decode command: InjectFix hot patches decoded against the game's managed code.</summary>
    internal static class IFixCli
    {
        public const string Command = "ifix-decode";

        public const string Help = """
            Usage: AnimeStudio.CLI.exe ifix-decode <GAME_FOLDER> --patch <FILE_OR_FOLDER> [--patch ...] -o <OUTPUT>

            Decodes InjectFix hot patches (IFixPatchOut/*.patch.bytes, extracted by vfs-extract or decompile-game) into
            the VM methods that replace managed methods at run time. Opcode names, interface methods and the replaced
            methods (with native RVAs) come from the game's IL2CPP code, so GAME_FOLDER must be the same build.

            Output:
              <patch>.json            every table of the payload, patch targets with their managed/native matches
              <patch>/vm-NNNN.il.txt  one listing per VM method (callees, fields, strings, branch targets resolved)
              target-manifest.json    the patched methods of every payload, their reachable VM methods and calls

            Options:
              --patch <PATH>     A .patch.bytes file, or a folder searched for them (repeatable).
              --metadata <FILE>  global-metadata.dat, if not in the game folder.
              -o, --output <DIR> Output folder (required).
            """;

        public static int Run(string[] args)
        {
            string? game = null, output = null, metadata = null;
            var patches = new List<string>();
            for (var i = 1; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "-o":
                    case "--output":
                        output = Next(args, ref i);
                        break;
                    case "--patch":
                        patches.Add(Next(args, ref i));
                        break;
                    case "--metadata":
                        metadata = Next(args, ref i);
                        break;
                    default:
                        if (args[i].StartsWith('-') || game != null)
                            throw new ArgumentException($"Unknown argument '{args[i]}'.");
                        game = args[i];
                        break;
                }
            }
            if (game == null || output == null || patches.Count == 0)
                throw new ArgumentException("Give the game folder, at least one --patch and -o <OUTPUT>.");
            var files = FindPatches(patches);
            if (files.Count == 0)
                throw new FileNotFoundException("No .patch.bytes files were found in the given --patch paths.");
            var results = Decode(Il2CppInputs.Locate(game, metadata), files, output, Console.WriteLine);
            return results.All(r => r.Complete) ? 0 : 1;
        }

        /// <summary>The .patch.bytes files named directly or found under the given folders, in a stable order.</summary>
        public static List<string> FindPatches(IEnumerable<string> paths) =>
            paths.SelectMany(p => File.Exists(p) ? new[] { Path.GetFullPath(p) }
                    : Directory.Exists(p) ? Directory.EnumerateFiles(p, "*.patch.bytes", SearchOption.AllDirectories).Select(Path.GetFullPath) : Array.Empty<string>())
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(p => p, StringComparer.Ordinal).ToList();

        /// <summary>Loads the managed model once and decodes every patch against it.</summary>
        public static IReadOnlyList<IFixPatchDecoder.Result> Decode(Il2CppInputs inputs, IReadOnlyList<string> files, string output, Action<string> log)
        {
            var results = ManagedDumper.WithModel(inputs, null, _ => { }, (context, info) =>
            {
                var symbols = new IFixModelSymbols(context);
                if (!symbols.HasOpcodes)
                    throw new InvalidDataException("The game's managed code has no IFix.Core.Code enum; it does not use InjectFix.");
                var decoded = files.Select(f => IFixPatchDecoder.Decode(File.ReadAllBytes(f), Path.GetFileName(f), symbols)).ToList();
                IFixPatchDecoder.Save(decoded, output, new { native_sha256 = info.BinarySha256, metadata_sha256 = info.MetadataSha256 });
                return decoded;
            });
            foreach (var result in results)
            {
                log(result.Complete
                    ? $"{result.File}: {result.VmMethods.Count} VM methods, {result.Targets.Count} patched methods ({result.Targets.Count(t => t.NativeMatch != null)} matched to native code)."
                    : $"{result.File}: not decoded at offset {result.ErrorOffset}: {result.Error}");
                foreach (var target in result.Targets)
                    log($"  {IFixPatchDecoder.TypeName(target.Owner)}.{target.Name} -> VM method {target.VmMethodId}{(target.NativeMatch is { } m ? $" (replaces RVA 0x{m.Rva:x})" : "")}");
            }
            return results;
        }

        private static string Next(string[] args, ref int i) =>
            ++i < args.Length ? args[i] : throw new ArgumentException($"{args[i - 1]} needs a value.");
    }
}

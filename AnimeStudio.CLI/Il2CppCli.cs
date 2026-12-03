#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnimeStudio.Il2Cpp;
using AssetRipper.Primitives;

namespace AnimeStudio.CLI
{
    /// <summary>The il2cpp-dump and memorypack-decode commands.</summary>
    internal static class Il2CppCli
    {
        public static bool TryRun(string[] args, out int exitCode)
        {
            exitCode = 0;
            if (args.Length == 0)
                return false;

            var command = args[0].ToLowerInvariant();
            if (command is not ("il2cpp-dump" or "memorypack-decode" or EndfieldDecompileGame.Command or EndfieldResourceExport.Command or EndfieldServerAssets.Command or EndfieldVideoExport.Command or EndfieldInspectExtraction.Command or EndfieldGameVersionCli.Command or EndfieldReleaseInfo.Command or EndfieldMissingFiles.Command or EndfieldFlatBuffersCli.Command or EndfieldTerrainCli.Command or IFixCli.Command or EndfieldIrradianceVolumeCli.Command))
                return false;

            try
            {
                if (args.Skip(1).Any(a => a is "-h" or "--help" or "-?"))
                {
                    Console.WriteLine(command switch
                    {
                        "il2cpp-dump" => DumpHelp,
                        "memorypack-decode" => DecodeHelp,
                        EndfieldResourceExport.Command => EndfieldResourceExport.Help,
                        EndfieldServerAssets.Command => EndfieldServerAssets.Help,
                        EndfieldVideoExport.Command => EndfieldVideoExport.Help,
                        EndfieldInspectExtraction.Command => EndfieldInspectExtraction.Help,
                        EndfieldGameVersionCli.Command => EndfieldGameVersionCli.Help,
                        EndfieldReleaseInfo.Command => EndfieldReleaseInfo.Help,
                        EndfieldMissingFiles.Command => EndfieldMissingFiles.Help,
                        EndfieldFlatBuffersCli.Command => EndfieldFlatBuffersCli.Help,
                        EndfieldTerrainCli.Command => EndfieldTerrainCli.Help,
                        IFixCli.Command => IFixCli.Help,
                        EndfieldIrradianceVolumeCli.Command => EndfieldIrradianceVolumeCli.Help,
                        _ => EndfieldDecompileGame.Help,
                    });
                    return true;
                }
                exitCode = command switch
                {
                    "il2cpp-dump" => RunDump(args),
                    "memorypack-decode" => RunDecode(args),
                    EndfieldResourceExport.Command => EndfieldResourceExport.Run(args),
                    EndfieldServerAssets.Command => EndfieldServerAssets.Run(args),
                    EndfieldVideoExport.Command => EndfieldVideoExport.Run(args),
                    EndfieldInspectExtraction.Command => EndfieldInspectExtraction.Run(args),
                    EndfieldGameVersionCli.Command => EndfieldGameVersionCli.Run(args),
                    EndfieldReleaseInfo.Command => EndfieldReleaseInfo.Run(args),
                    EndfieldMissingFiles.Command => EndfieldMissingFiles.Run(args),
                    EndfieldFlatBuffersCli.Command => EndfieldFlatBuffersCli.Run(args),
                    EndfieldTerrainCli.Command => EndfieldTerrainCli.Run(args),
                    IFixCli.Command => IFixCli.Run(args),
                    EndfieldIrradianceVolumeCli.Command => EndfieldIrradianceVolumeCli.Run(args),
                    _ => EndfieldDecompileGame.Run(args),
                };
            }
            catch (Exception e) when (e is ArgumentException or FileNotFoundException or IOException or InvalidDataException or FormatException or InvalidOperationException or UnauthorizedAccessException or Newtonsoft.Json.JsonException or Cpp2IL.Core.Exceptions.LibCpp2ILInitializationException or AnimeStudio.Endfield.EndfieldVfsException)
            {
                Console.Error.WriteLine($"Error: {e.Message}{(e.InnerException != null ? " " + e.InnerException.GetType().Name + ": " + e.InnerException.Message : "")}");
                Console.Error.WriteLine($"Run 'AnimeStudio.CLI.exe {command} --help' for usage.");
                exitCode = 1;
            }
            return true;
        }

        internal const string DumpHelp = """
            Usage: AnimeStudio.CLI.exe il2cpp-dump <GAME_FOLDER | GameAssembly.dll | libil2cpp.so> -o <OUTPUT> [OPTIONS]

            Dump the managed side of an IL2CPP game with Cpp2IL. A game folder is searched for GameAssembly.dll and
            *_Data/il2cpp_data/Metadata/global-metadata.dat, or for libil2cpp.so and global-metadata.dat (Android,
            including the Endfield metadata wrapping).

            Options:
              -o, --output <OUTPUT>          Output folder (required).
                  --metadata <PATH>          global-metadata.dat, when it is not next to the binary.
                  --unity-version <VERSION>  e.g. 2021.3.34f1; read from globalgamemanagers when omitted.
                  --outputs <LIST>           Comma list of dummydll, map, memorypack, protocol, constants, codeindex, cs, isil, or default / all.
                                             [default: dummydll,map,memorypack,protocol,constants,codeindex]

            Output:
              DummyDll/               Stub assemblies (types, fields, attributes). Load them as the Assembly
                                      Folder to read MonoBehaviour fields.
              il2cpp-map.json         Every type with fields (offsets) and methods (RVA, VA, token, signature).
              memorypack-schema.json  MemoryPack mirrors, unions, enums and struct layouts for memorypack-decode.
              protocol/               Protobuf messages, enums, packet ids and the message id registry.
              code-index.sqlite       Types, methods, fields, constants (source-map.sqlite columns) and every
                                      compiled body's metadata references and direct calls; views send_sites,
                                      handlers, method_refs, method_calls; FTS5 table search.
              constants.jsonl         Every const field and enum member value with its metadata location
                                      (constant-summary.json has the counts).
              cs/, isil/              Diffable C# and per-type ISIL (large: isil takes tens of minutes).
              dump-manifest.json      Input hashes, Cpp2IL commit, counts, registration addresses, timings.
            """;

        internal const string DecodeHelp = """
            Usage: AnimeStudio.CLI.exe memorypack-decode <DATA_JSON_FOLDER> --schema <memorypack-schema.json> -o <OUTPUT>

            Decode Endfield JsonData MemoryPack binaries (the Data/Json folder written by vfs-extract) to JSON.
            Text JSON files are skipped. Strings resolve through Data/Json/StringPool.

            Options:
                  --schema <PATH>        memorypack-schema.json from il2cpp-dump (required).
              -o, --output <OUTPUT>      Output folder (required): <path>.json per file, decode-results.jsonl,
                                         decode-summary.json.
                  --string-pool <DIR>    StringPool folder, when it is not under the input.

            Exit code 2 when any binary file did not decode exactly.
            """;

        private static int RunDump(string[] args)
        {
            string? input = null, output = null, metadata = null;
            UnityVersion? unityVersion = null;
            var outputs = ManagedDumpOutputs.Default;
            for (var i = 1; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "-o":
                    case "--output":
                        output = Value(args, ref i);
                        break;
                    case "--metadata":
                        metadata = Value(args, ref i);
                        break;
                    case "--unity-version":
                        unityVersion = UnityVersion.Parse(Value(args, ref i));
                        break;
                    case "--outputs":
                        outputs = ParseOutputs(Value(args, ref i));
                        break;
                    default:
                        if (args[i].StartsWith('-') || input != null)
                            throw new ArgumentException($"Unexpected argument '{args[i]}'.");
                        input = args[i];
                        break;
                }
            }
            if (input == null)
                throw new ArgumentException("Give the game folder or the IL2CPP binary.");
            if (output == null)
                throw new ArgumentException("Give the output folder with -o.");

            var inputs = Il2CppInputs.Locate(input, metadata);
            Console.WriteLine($"Binary:   {inputs.BinaryPath}");
            Console.WriteLine($"Metadata: {inputs.MetadataPath}");
            var result = ManagedDumper.Run(new ManagedDumpOptions(inputs, output) { Outputs = outputs, UnityVersion = unityVersion }, Console.WriteLine);
            Console.WriteLine($"Done: {result.TypeDefinitions} types, {result.MethodDefinitions} methods, {result.FieldDefinitions} fields, {result.MemoryPackMirrors} MemoryPack mirrors in {result.Seconds["total"]:F0} s -> {Path.GetFullPath(output)}");
            return 0;
        }

        internal static ManagedDumpOutputs ParseOutputs(string list)
        {
            var outputs = ManagedDumpOutputs.None;
            foreach (var item in list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                outputs |= item.ToLowerInvariant() switch
                {
                    "dummydll" or "dll" => ManagedDumpOutputs.DummyDll,
                    "map" or "addressmap" => ManagedDumpOutputs.AddressMap,
                    "memorypack" => ManagedDumpOutputs.MemoryPackSchema,
                    "cs" or "diffable-cs" => ManagedDumpOutputs.DiffableCs,
                    "isil" => ManagedDumpOutputs.Isil,
                    "protocol" or "proto" => ManagedDumpOutputs.Protocol,
                    "constants" => ManagedDumpOutputs.Constants,
                    "codeindex" or "code-index" => ManagedDumpOutputs.CodeIndex,
                    "default" => ManagedDumpOutputs.Default,
                    "all" => ManagedDumpOutputs.All,
                    _ => throw new ArgumentException($"Unknown output '{item}'; use dummydll, map, memorypack, protocol, constants, codeindex, cs, isil, default or all."),
                };
            }
            if (outputs == ManagedDumpOutputs.None)
                throw new ArgumentException("--outputs names no output.");
            return outputs;
        }

        private static int RunDecode(string[] args)
        {
            string? input = null, output = null, schemaPath = null, poolPath = null;
            for (var i = 1; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "-o":
                    case "--output":
                        output = Value(args, ref i);
                        break;
                    case "--schema":
                        schemaPath = Value(args, ref i);
                        break;
                    case "--string-pool":
                        poolPath = Value(args, ref i);
                        break;
                    default:
                        if (args[i].StartsWith('-') || input != null)
                            throw new ArgumentException($"Unexpected argument '{args[i]}'.");
                        input = args[i];
                        break;
                }
            }
            if (input == null || !Directory.Exists(input))
                throw new ArgumentException("Give the Data/Json folder to decode.");
            if (schemaPath == null)
                throw new ArgumentException("Give the schema with --schema (il2cpp-dump writes memorypack-schema.json).");
            if (output == null)
                throw new ArgumentException("Give the output folder with -o.");

            var poolDirectory = poolPath ?? MemoryPackStringPool.FindDirectory(input)
                ?? throw new FileNotFoundException($"No StringPool folder under {input}; pass it with --string-pool.");
            var decoder = new MemoryPackDataDecoder(new MemoryPackDecoder(MemoryPackSchema.Load(schemaPath), MemoryPackStringPool.Load(poolDirectory)));
            var summary = decoder.DecodeTree(input, output, Console.WriteLine);
            Console.WriteLine($"Done: {summary.Decoded} decoded, {summary.Failed} failed, {summary.TextJson} text JSON -> {Path.GetFullPath(output)}");
            return summary.Failed > 0 ? 2 : 0;
        }

        private static string Value(string[] args, ref int i)
        {
            if (i + 1 >= args.Length)
                throw new ArgumentException($"{args[i]} needs a value.");
            return args[++i];
        }
    }
}

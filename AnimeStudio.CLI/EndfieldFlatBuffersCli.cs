#nullable enable
using System;
using System.IO;
using AnimeStudio.Endfield;
using Newtonsoft.Json;

namespace AnimeStudio.CLI
{
    /// <summary>Decodes Endfield FlatBuffers files with the schemas recovered from an IL2CPP map.</summary>
    internal static class EndfieldFlatBuffersCli
    {
        internal const string Command = "flatbuffers-decode";

        internal const string Help = """
            Usage: AnimeStudio.CLI.exe flatbuffers-decode <SCHEMA> <INPUT> -o <OUTPUT>

            Decode Endfield FlatBuffers data (DynamicStreaming scene chunks, stream areas, factory chunks) to JSON.
            Plain buffers and LZ4Inv-compressed buffers (little-endian size header) are both accepted. A FlatBuffer
            whose schema exists only in the native engine (Streaming chunks, fb_init_*, fb_streaming_*) cannot be
            decoded by name: in a folder it is written decompressed as <path>.fb, and a single file is shown as its
            inferred structure (exact vtables and offsets, field types inferred and labelled).

              <SCHEMA>  il2cpp-map.json from il2cpp-dump, an export-resources il2cpp folder or its
                        il2cpp-map.header.json, or a flatbuffers-schema.json written by this command or decompile-game
              <INPUT>   one .bytes file (JSON goes to standard output unless -o is given) or a folder; every
                        *.bytes file in the folder is decoded to <OUTPUT>/<path>.json with decode-results.jsonl
                        and decode-summary.json

            Options:
              -o, --output <PATH>        Output file or folder.
                  --write-schema <FILE>  Also save the recovered schemas as flatbuffers-schema.json.
                  --infer-structure      Folders: also write <path>.structure.json for native-schema buffers
                                         (large: several times the data).

            Exit code 2 when a file matches none of the recovered schemas (native-schema files included).
            """;

        internal static int Run(string[] args)
        {
            string? schemaPath = null, input = null, output = null, writeSchema = null;
            var inferStructure = false;
            for (var i = 1; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "-o":
                    case "--output":
                        output = Next(args, ref i);
                        break;
                    case "--infer-structure":
                        inferStructure = true;
                        break;
                    case "--write-schema":
                        writeSchema = Next(args, ref i);
                        break;
                    default:
                        if (args[i].StartsWith('-'))
                            throw new ArgumentException($"Unexpected argument '{args[i]}'.");
                        if (schemaPath == null)
                            schemaPath = args[i];
                        else if (input == null)
                            input = args[i];
                        else
                            throw new ArgumentException($"Unexpected argument '{args[i]}'.");
                        break;
                }
            }
            if (schemaPath == null || input == null)
                throw new ArgumentException("Pass an IL2CPP map, exported il2cpp folder, or flatbuffers-schema.json, then an input file or folder.");
            var schema = LoadSchema(schemaPath);
            Console.Error.WriteLine($"[flatbuffers] {schema.Types.Count} types, {System.Linq.Enumerable.Count(schema.Roots)} root tables");
            if (writeSchema != null)
                schema.Save(writeSchema);
            var decoder = new EndfieldFlatBufferDecoder(schema);
            if (File.Exists(input))
            {
                var data = File.ReadAllBytes(input);
                var result = decoder.Decode(data, Path.GetFileName(input));
                var structure = result == null ? EndfieldFlatBufferStructure.Infer(data) : null;
                if (result == null && structure == null)
                {
                    Console.Error.WriteLine("Error: the file is not a FlatBuffer that a recovered schema matches.");
                    return 2;
                }
                if (structure != null)
                    Console.Error.WriteLine("[flatbuffers] No managed schema matches; writing the inferred structure.");
                var text = (result?.Json ?? structure!.Json).ToString(Formatting.Indented);
                if (output == null)
                    Console.WriteLine(text);
                else
                    File.WriteAllText(output, text);
                return result != null ? 0 : 2;
            }
            if (!Directory.Exists(input))
                throw new FileNotFoundException("The input does not exist.", input);
            if (output == null)
                throw new ArgumentException("Give the output folder with -o when decoding a folder.");
            var summary = decoder.DecodeTree(input, output, (done, total) => Console.WriteLine($"[flatbuffers] {done}/{total}"), inferStructure);
            Console.WriteLine(JsonConvert.SerializeObject(summary));
            return summary.Undecoded + summary.NativeSchema == 0 ? 0 : 2;
        }

        /// <summary>A saved flatbuffers-schema.json, or the schemas recovered from an il2cpp-map.json.</summary>
        internal static EndfieldFlatBufferSchema LoadSchema(string path)
        {
            if (Directory.Exists(path) ||
                string.Equals(Path.GetFileName(path), EndfieldFlatBufferSchema.SplitMapHeaderFile, StringComparison.OrdinalIgnoreCase))
                return EndfieldFlatBufferSchema.FromIl2CppMap(path);

            using (var reader = new JsonTextReader(File.OpenText(path)))
                while (reader.Read())
                    if (reader.TokenType == JsonToken.PropertyName)
                        return (string?)reader.Value == nameof(EndfieldFlatBufferSchema.SchemaFormat)
                            ? EndfieldFlatBufferSchema.Load(path) : EndfieldFlatBufferSchema.FromIl2CppMap(path);
            throw new InvalidDataException($"{path} is empty.");
        }

        private static string Next(string[] args, ref int i) =>
            ++i < args.Length ? args[i] : throw new ArgumentException($"{args[i - 1]} needs a value.");
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using AssetRipper.Primitives;
using Cpp2IL.Core;
using Cpp2IL.Core.Api;
using Cpp2IL.Core.Model.Contexts;
using Newtonsoft.Json;
using Cpp2IlLogger = Cpp2IL.Core.Logging.Logger;

namespace AnimeStudio.Il2Cpp
{
    /// <summary>Outputs a managed dump can contain.</summary>
    [Flags]
    public enum ManagedDumpOutputs
    {
        None = 0,

        /// <summary>Stub assemblies with types, fields, attributes and empty bodies (Cpp2IL dll_default) in DummyDll/.</summary>
        DummyDll = 1,

        /// <summary>Per-type ISIL listings (Cpp2IL isil) in isil/.</summary>
        Isil = 2,

        /// <summary>Diffable C# declarations (Cpp2IL diffable-cs) in cs/.</summary>
        DiffableCs = 4,

        /// <summary>Types, fields with offsets and methods with addresses in il2cpp-map.json.</summary>
        AddressMap = 8,

        /// <summary>Generated MemoryPack mirror schemas in memorypack-schema.json.</summary>
        MemoryPackSchema = 16,

        /// <summary>The protobuf protocol (messages, enums, packet ids, message id registry) in protocol/.</summary>
        Protocol = 32,

        /// <summary>Every field default value in the metadata (const fields, enum members) in constants.jsonl.</summary>
        Constants = 64,

        /// <summary>
        /// code-index.sqlite: types, methods, fields and constants (source-map.sqlite columns) plus each compiled body's
        /// metadata references and direct calls, from disassembling the binary.
        /// </summary>
        CodeIndex = 128,

        Default = DummyDll | AddressMap | MemoryPackSchema | Protocol | Constants | CodeIndex,
        All = DummyDll | Isil | DiffableCs | AddressMap | MemoryPackSchema | Protocol | Constants | CodeIndex,
    }

    public sealed class ManagedDumpOptions
    {
        public ManagedDumpOptions(Il2CppInputs inputs, string outputDirectory)
        {
            Inputs = inputs;
            OutputDirectory = outputDirectory;
        }

        public Il2CppInputs Inputs { get; }

        public string OutputDirectory { get; }

        public ManagedDumpOutputs Outputs { get; set; } = ManagedDumpOutputs.Default;

        /// <summary>Overrides the Unity version read from the game data.</summary>
        public UnityVersion? UnityVersion { get; set; }
    }

    /// <summary>What a dump produced, also written to dump-manifest.json.</summary>
    public sealed class ManagedDumpResult
    {
        public string Cpp2IlCommit { get; set; } = Cpp2IlInfo.Commit;
        public string BinaryPath { get; set; } = "";
        public string BinarySha256 { get; set; } = "";
        public string MetadataPath { get; set; } = "";
        public string MetadataSha256 { get; set; } = "";
        public string MetadataWrapping { get; set; } = "";
        public string Platform { get; set; } = "";
        public string UnityVersion { get; set; } = "";
        public float MetadataVersion { get; set; }
        public string TypeDefinitionLayout { get; set; } = "";
        public string CodeRegistration { get; set; } = "";
        public string MetadataRegistration { get; set; } = "";
        public int Assemblies { get; set; }
        public int TypeDefinitions { get; set; }
        public int MethodDefinitions { get; set; }
        public int FieldDefinitions { get; set; }
        public int MethodsWithBodies { get; set; }
        public int MemoryPackMirrors { get; set; }
        public List<string> Outputs { get; set; } = new();
        public Dictionary<string, double> Seconds { get; set; } = new();
    }

    /// <summary>The vendored Cpp2IL source pin (ThirdParty/Cpp2IL/UPSTREAM.json).</summary>
    public static class Cpp2IlInfo
    {
        public const string Commit = "e57e5d5f1ccf7e59ee8e6ef90c4d267a2ab84d5b";
    }

    /// <summary>
    /// Runs Cpp2IL over one IL2CPP build. Cpp2IL keeps its model in static state, so runs are serialized.
    /// </summary>
    public static class ManagedDumper
    {
        private static readonly object Gate = new();
        private static bool _pluginsInitialized;

        /// <summary>
        /// Loads the build into a Cpp2IL application model and calls <paramref name="use"/> with it while holding the
        /// Cpp2IL lock. The model is released afterwards.
        /// </summary>
        public static T WithModel<T>(Il2CppInputs inputs, UnityVersion? unityVersion, Action<string> log, Func<ApplicationAnalysisContext, Il2CppModelInfo, T> use)
        {
            lock (Gate)
            {
                Cpp2IlLogger.LogEvent forward = (message, source) => log($"[{source}] {message.TrimEnd()}");
                Cpp2IlLogger.InfoLog += forward;
                Cpp2IlLogger.WarningLog += forward;
                Cpp2IlLogger.ErrorLog += forward;
                try
                {
                    if (!_pluginsInitialized)
                    {
                        Cpp2IlApi.Init(Path.Combine(AppContext.BaseDirectory, "Cpp2IlPlugins"));
                        _pluginsInitialized = true;
                    }

                    var version = unityVersion ?? DetectUnityVersion(inputs);
                    var binary = File.ReadAllBytes(inputs.BinaryPath);
                    var rawMetadata = File.ReadAllBytes(inputs.MetadataPath);
                    var metadata = Il2CppMetadataFile.Unwrap(rawMetadata, out var wrapping);
                    var info = new Il2CppModelInfo(inputs, version, wrapping, Sha256(binary), Sha256(rawMetadata));
                    rawMetadata = null;

                    Cpp2IlApi.InitializeLibCpp2Il(binary, metadata, version);
                    binary = null;
                    metadata = null;
                    try
                    {
                        return use(Cpp2IlApi.CurrentAppContext!, info);
                    }
                    finally
                    {
                        Cpp2IlApi.ResetInternalState();
                        GC.Collect();
                    }
                }
                finally
                {
                    Cpp2IlLogger.InfoLog -= forward;
                    Cpp2IlLogger.WarningLog -= forward;
                    Cpp2IlLogger.ErrorLog -= forward;
                }
            }
        }

        public static ManagedDumpResult Run(ManagedDumpOptions options, Action<string> log, CancellationToken cancellationToken = default)
        {
            Directory.CreateDirectory(options.OutputDirectory);
            var total = Stopwatch.StartNew();
            return WithModel(options.Inputs, options.UnityVersion, log, (context, info) =>
            {
                var result = Describe(context, info);
                result.Seconds["load"] = total.Elapsed.TotalSeconds;
                log($"Loaded {result.TypeDefinitions} types, {result.MethodDefinitions} methods, {result.FieldDefinitions} fields from {result.Assemblies} assemblies (codereg {result.CodeRegistration}, metareg {result.MetadataRegistration}).");

                void Step(ManagedDumpOutputs output, string name, Action action)
                {
                    if (!options.Outputs.HasFlag(output))
                        return;
                    cancellationToken.ThrowIfCancellationRequested();
                    var sw = Stopwatch.StartNew();
                    log($"Writing {name}...");
                    action();
                    result.Outputs.Add(name);
                    result.Seconds[name] = sw.Elapsed.TotalSeconds;
                    log($"Wrote {name} in {sw.Elapsed.TotalSeconds:F1} s.");
                }

                Step(ManagedDumpOutputs.AddressMap, "il2cpp-map.json", () =>
                    result.MethodsWithBodies = AddressMapWriter.Write(context, info, Path.Combine(options.OutputDirectory, "il2cpp-map.json")));
                Step(ManagedDumpOutputs.MemoryPackSchema, "memorypack-schema.json", () =>
                {
                    var schema = MemoryPackSchemaExtractor.Extract(context);
                    result.MemoryPackMirrors = schema.Mirrors.Count;
                    schema.Save(Path.Combine(options.OutputDirectory, "memorypack-schema.json"));
                });
                Step(ManagedDumpOutputs.CodeIndex, "code-index.sqlite", () => CodeIndexWriter.Write(context, info, Path.Combine(options.OutputDirectory, "code-index.sqlite"), log));
                Step(ManagedDumpOutputs.Constants, "constants.jsonl", () => ConstantsWriter.Write(context, info, options.OutputDirectory));
                Step(ManagedDumpOutputs.Protocol, "protocol", () => ProtocolExtractor.Extract(context, log).Save(Path.Combine(options.OutputDirectory, "protocol")));
                Step(ManagedDumpOutputs.DummyDll, "DummyDll", () => RunFormat(context, "dll_default", options.OutputDirectory, "DummyDll"));
                Step(ManagedDumpOutputs.DiffableCs, "cs", () => RunFormat(context, "diffable-cs", options.OutputDirectory, "cs"));
                Step(ManagedDumpOutputs.Isil, "isil", () => RunFormat(context, "isil", options.OutputDirectory, "isil"));

                result.Seconds["total"] = total.Elapsed.TotalSeconds;
                File.WriteAllText(Path.Combine(options.OutputDirectory, "dump-manifest.json"), JsonConvert.SerializeObject(result, Formatting.Indented));
                return result;
            });
        }

        public static ManagedDumpResult Describe(ApplicationAnalysisContext context, Il2CppModelInfo info)
        {
            var metadata = context.Metadata;
            return new ManagedDumpResult
            {
                BinaryPath = info.Inputs.BinaryPath,
                BinarySha256 = info.BinarySha256,
                MetadataPath = info.Inputs.MetadataPath,
                MetadataSha256 = info.MetadataSha256,
                MetadataWrapping = info.Wrapping.ToString(),
                Platform = info.Inputs.Platform.ToString(),
                UnityVersion = info.UnityVersion.ToString(),
                MetadataVersion = metadata.MetadataVersion,
                TypeDefinitionLayout = metadata.TypeDefinitionLayout.ToString(),
                CodeRegistration = $"0x{context.Binary.CodeRegistrationAddress:x}",
                MetadataRegistration = $"0x{context.Binary.MetadataRegistrationAddress:x}",
                Assemblies = context.Assemblies.Count,
                TypeDefinitions = metadata.TypeDefinitionCount,
                MethodDefinitions = metadata.MethodDefinitionCount,
                FieldDefinitions = context.AllTypes.Sum(t => t.Fields.Count),
            };
        }

        private static void RunFormat(ApplicationAnalysisContext context, string formatId, string outputDirectory, string subdirectory)
        {
            var target = Path.Combine(outputDirectory, subdirectory);
            Directory.CreateDirectory(target);
            var format = OutputFormatRegistry.GetFormat(formatId);
            format.OnOutputFormatSelected();
            format.DoOutput(context, target);
        }

        public static UnityVersion DetectUnityVersion(Il2CppInputs inputs)
        {
            var version = Cpp2IlApi.DetermineUnityVersion(inputs.UnityPlayerPath, inputs.GameDataPath);
            if (version.Major == 0)
                throw new InvalidOperationException($"Could not read the Unity version for {inputs.BinaryPath}; pass it explicitly (for example --unity-version 2021.3.34f1).");
            return version;
        }

        private static string Sha256(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    }

    /// <summary>Facts about the loaded build that the Cpp2IL model does not keep.</summary>
    public sealed class Il2CppModelInfo
    {
        public Il2CppModelInfo(Il2CppInputs inputs, UnityVersion unityVersion, Il2CppMetadataWrapping wrapping, string binarySha256, string metadataSha256)
        {
            Inputs = inputs;
            UnityVersion = unityVersion;
            Wrapping = wrapping;
            BinarySha256 = binarySha256;
            MetadataSha256 = metadataSha256;
        }

        public Il2CppInputs Inputs { get; }
        public UnityVersion UnityVersion { get; }
        public Il2CppMetadataWrapping Wrapping { get; }
        public string BinarySha256 { get; }
        public string MetadataSha256 { get; }
    }
}

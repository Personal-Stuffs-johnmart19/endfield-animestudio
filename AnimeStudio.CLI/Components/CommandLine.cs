using System;
using System.IO;
using System.Linq;
using System.CommandLine;
using System.CommandLine.Parsing;
using System.Text.RegularExpressions;
using System.Collections.Generic;

namespace AnimeStudio.CLI
{
    public static class CommandLine
    {
        public static void Init(string[] args)
        {
            var rootCommand = RegisterOptions();
            var parseResult = CommandLineParser.Parse(rootCommand, args, new ParserConfiguration());
            var exitCode = parseResult.Invoke(new InvocationConfiguration());
            if (exitCode != 0)
            {
                Environment.ExitCode = exitCode;
            }
        }
        public static RootCommand RegisterOptions()
        {
            var optionsBinder = new OptionsBinder();
            var rootCommand = new RootCommand();

            rootCommand.Options.Add(optionsBinder.Silent);
            rootCommand.Options.Add(optionsBinder.StrictExport);
            rootCommand.Options.Add(optionsBinder.LoadDependenciesOnDemand);
            rootCommand.Options.Add(optionsBinder.ExportSlice);
            rootCommand.Options.Add(optionsBinder.ExportFrom);
            rootCommand.Options.Add(optionsBinder.MemoryCapMb);
            rootCommand.Options.Add(optionsBinder.BlockOffsets);
            rootCommand.Options.Add(optionsBinder.DiscardOutputs);
            rootCommand.Options.Add(optionsBinder.LoggerFlags);
            rootCommand.Options.Add(optionsBinder.TypeFilter);
            rootCommand.Options.Add(optionsBinder.NameFilter);
            rootCommand.Options.Add(optionsBinder.ContainerFilter);
            rootCommand.Options.Add(optionsBinder.GameName);
            rootCommand.Options.Add(optionsBinder.MapOp);
            rootCommand.Options.Add(optionsBinder.MapType);
            rootCommand.Options.Add(optionsBinder.MapName);
            rootCommand.Options.Add(optionsBinder.UnityVersion);
            rootCommand.Options.Add(optionsBinder.GroupAssetsType);
            rootCommand.Options.Add(optionsBinder.AssetExportType);
            rootCommand.Options.Add(optionsBinder.SecondaryAssetExportType);
            rootCommand.Options.Add(optionsBinder.SecondaryOutput);
            rootCommand.Options.Add(optionsBinder.SecondaryTypeFilter);
            rootCommand.Options.Add(optionsBinder.Key);
            rootCommand.Options.Add(optionsBinder.AIFile);
            rootCommand.Options.Add(optionsBinder.DummyDllFolder);
            rootCommand.Options.Add(optionsBinder.MonoBehaviourTypeTreePriorityOption);
            rootCommand.Options.Add(optionsBinder.ObjectIndexJsonl);
            rootCommand.Options.Add(optionsBinder.ManagedReferenceDiagnosticsJsonl);
            rootCommand.Options.Add(optionsBinder.ManagedReferenceDiagnosticTypes);
            rootCommand.Options.Add(optionsBinder.ManagedReferenceDiagnosticsIncludeExactMatches);
            rootCommand.Options.Add(optionsBinder.RendererIndexJsonl);
            rootCommand.Options.Add(optionsBinder.ExportManifestJsonl);
            rootCommand.Options.Add(optionsBinder.DocumentStore);
            rootCommand.Options.Add(optionsBinder.DocumentStoreRoot);
            rootCommand.Options.Add(optionsBinder.SpriteImages);
            rootCommand.Options.Add(optionsBinder.CabMapDir);
            rootCommand.Options.Add(optionsBinder.FallbackCabMap);
            rootCommand.Options.Add(optionsBinder.DependencyFiles);
            rootCommand.Options.Add(optionsBinder.SkipSourcesFile);
            rootCommand.Options.Add(optionsBinder.AllowPartialJson);
            rootCommand.Options.Add(optionsBinder.FilterDataFile);
            rootCommand.Options.Add(optionsBinder.Texture2DNativePayload);
            rootCommand.Options.Add(optionsBinder.NoModelTextures);
            rootCommand.Options.Add(optionsBinder.UnityProject);
            rootCommand.Options.Add(optionsBinder.UnityProjectFolder);
            rootCommand.Arguments.Add(optionsBinder.Input);
            rootCommand.Arguments.Add(optionsBinder.Output);

            rootCommand.SetAction(parseResult => Program.Run(optionsBinder.GetOptions(parseResult)));

            return rootCommand;
        }
    }
    public enum MonoBehaviourTypeTreePriority
    {
        SerializedFirst,
        ScriptFirst,
    }

    public class Options
    {
        public bool Silent { get; set; }
        public bool StrictExport { get; set; }
        public bool LoadDependenciesOnDemand { get; set; }
        public (int Index, int Count) ExportSlice { get; set; } = (0, 1);
        public int ExportFrom { get; set; }
        public int MemoryCapMb { get; set; }
        public FileInfo BlockOffsets { get; set; }
        public bool DiscardOutputs { get; set; }
        public LoggerEvent[] LoggerFlags { get; set; }
        public string[] TypeFilter { get; set; }
        public Regex[] NameFilter { get; set; }
        public Regex[] ContainerFilter { get; set; }
        public string GameName { get; set; }
        public MapOpType MapOp { get; set; }
        public ExportListType MapType { get; set; }
        public string MapName { get; set; }
        public string UnityVersion { get; set; }
        public AssetGroupOption GroupAssetsType { get; set; }
        public ExportType AssetExportType { get; set; }
        public ExportType? SecondaryAssetExportType { get; set; }
        public DirectoryInfo SecondaryOutput { get; set; }
        public string[] SecondaryTypeFilter { get; set; }
        public byte Key { get; set; }
        public FileInfo AIFile { get; set; }
        public DirectoryInfo DummyDllFolder { get; set; }
        public MonoBehaviourTypeTreePriority MonoBehaviourTypeTreePriority { get; set; }
        public FileInfo ObjectIndexJsonl { get; set; }
        public FileInfo ManagedReferenceDiagnosticsJsonl { get; set; }
        public Regex[] ManagedReferenceDiagnosticTypes { get; set; }
        public bool ManagedReferenceDiagnosticsIncludeExactMatches { get; set; }
        public FileInfo RendererIndexJsonl { get; set; }
        public FileInfo ExportManifestJsonl { get; set; }
        public FileInfo DocumentStore { get; set; }
        public DirectoryInfo DocumentStoreRoot { get; set; }
        public FileInfo SpriteImages { get; set; }
        public DirectoryInfo CabMapDir { get; set; }
        public FileInfo[] FallbackCabMap { get; set; }
        public FileInfo[] DependencyFiles { get; set; }
        public FileInfo SkipSourcesFile { get; set; }
        public bool AllowPartialJson { get; set; }
        public FileInfo FilterDataFile { get; set; }
        public bool Texture2DNativePayload { get; set; }
        public bool NoModelTextures { get; set; }
        public bool UnityProject { get; set; }
        public string UnityProjectFolder { get; set; }
        public FileInfo Input { get; set; }
        public DirectoryInfo Output { get; set; }
    }

    public class OptionsBinder
    {
        public readonly Option<bool> Silent;
        public readonly Option<bool> StrictExport;
        public readonly Option<bool> LoadDependenciesOnDemand;
        public readonly Option<string> ExportSlice;
        public readonly Option<int> ExportFrom;
        public readonly Option<int> MemoryCapMb;
        public readonly Option<FileInfo> BlockOffsets;
        public readonly Option<bool> DiscardOutputs;
        public readonly Option<LoggerEvent[]> LoggerFlags;
        public readonly Option<string[]> TypeFilter;
        public readonly Option<Regex[]> NameFilter;
        public readonly Option<Regex[]> ContainerFilter;
        public readonly Option<string> GameName;
        public readonly Option<MapOpType> MapOp;
        public readonly Option<ExportListType> MapType;
        public readonly Option<string> MapName;
        public readonly Option<string> UnityVersion;
        public readonly Option<AssetGroupOption> GroupAssetsType;
        public readonly Option<ExportType> AssetExportType;
        public readonly Option<ExportType?> SecondaryAssetExportType;
        public readonly Option<DirectoryInfo> SecondaryOutput;
        public readonly Option<string[]> SecondaryTypeFilter;
        public readonly Option<byte> Key;
        public readonly Option<FileInfo> AIFile;
        public readonly Option<DirectoryInfo> DummyDllFolder;
        public readonly Option<MonoBehaviourTypeTreePriority> MonoBehaviourTypeTreePriorityOption;
        public readonly Option<FileInfo> ObjectIndexJsonl;
        public readonly Option<FileInfo> ManagedReferenceDiagnosticsJsonl;
        public readonly Option<Regex[]> ManagedReferenceDiagnosticTypes;
        public readonly Option<bool> ManagedReferenceDiagnosticsIncludeExactMatches;
        public readonly Option<FileInfo> RendererIndexJsonl;
        public readonly Option<FileInfo> ExportManifestJsonl;
        public readonly Option<FileInfo> DocumentStore;
        public readonly Option<DirectoryInfo> DocumentStoreRoot;
        public readonly Option<FileInfo> SpriteImages;
        public readonly Option<DirectoryInfo> CabMapDir;
        public readonly Option<FileInfo[]> FallbackCabMap;
        public readonly Option<FileInfo[]> DependencyFiles;
        public readonly Option<FileInfo> SkipSourcesFile;
        public readonly Option<bool> AllowPartialJson;
        public readonly Option<FileInfo> FilterDataFile;
        public readonly Option<bool> Texture2DNativePayload;
        public readonly Option<bool> NoModelTextures;
        public readonly Option<bool> UnityProject;
        public readonly Option<string> UnityProjectFolder;
        public readonly Argument<FileInfo> Input;
        public readonly Argument<DirectoryInfo> Output;

        public OptionsBinder()
        {
            Silent = new Option<bool>("--silent")
            {
                Description = "Hide log messages."
            };
            LoadDependenciesOnDemand = new Option<bool>("--load_dependencies_on_demand")
            {
                Description = "With --map_op Load: load each dependency bundle when an asset first references it, instead of the whole dependency closure up front (much less memory)."
            };
            ExportSlice = new Option<string>("--export_slice")
            {
                Description = "Export only the i-th of n contiguous ranges (\"i/n\", 0-based) of the selected assets, so n processes can convert one input side by side."
            };
            ExportSlice.Validators.Add(result =>
            {
                if (!TryParseSlice(result.GetValueOrDefault<string>(), out _))
                    result.AddError("--export_slice must be \"i/n\" with 0 <= i < n.");
            });
            ExportFrom = new Option<int>("--export_from")
            {
                Description = "Start at this index of the selected assets (continuing a range that --memory_cap_mb stopped)."
            };
            ExportFrom.Validators.Add(result =>
            {
                if (result.GetValueOrDefault<int>() < 0)
                    result.AddError("--export_from must not be negative.");
            });
            MemoryCapMb = new Option<int>("--memory_cap_mb")
            {
                Description = "Stop exporting once the process holds more than this many MB; the export manifest summary records where to continue (resumeAt)."
            };
            MemoryCapMb.Validators.Add(result =>
            {
                if (result.GetValueOrDefault<int>() < 0)
                    result.AddError("--memory_cap_mb must not be negative.");
            });
            BlockOffsets = new Option<FileInfo>("--block_offsets")
            {
                Description = "A text file with every bundle offset of the input block file, one per line, so --export_slice loads only its share of the bundles."
            };
            DiscardOutputs = new Option<bool>("--discard_outputs")
            {
                Description = "Convert every selected asset and record it in the export manifest, but write no exported files (FBX writing is skipped)."
            };
            StrictExport = new Option<bool>("--strict_export")
            {
                Description = "Fail when the selected inputs do not load or requested assets cannot be exported."
            };
            LoggerFlags = new Option<LoggerEvent[]>("--logger_flags")
            {
                Description = "Flags to control toggle log events.",
                AllowMultipleArgumentsPerToken = true,
                HelpName = "Verbose|Debug|Info|etc.."
            };
            TypeFilter = new Option<string[]>("--types")
            {
                Description = "Specify unity class type(s)",
                AllowMultipleArgumentsPerToken = true,
                HelpName = "Texture2D|Shader:Parse|Sprite:Both|etc.."
            };
            NameFilter = new Option<Regex[]>("--names")
            {
                Description = "Specify name regex filter(s).",
                AllowMultipleArgumentsPerToken = true,
                CustomParser = ParseRegexFilters
            };
            ContainerFilter = new Option<Regex[]>("--containers")
            {
                Description = "Specify container regex filter(s).",
                AllowMultipleArgumentsPerToken = true,
                CustomParser = ParseRegexFilters
            };
            GameName = new Option<string>("--game")
            {
                Description = "Specify Game.",
                Required = true
            };
            MapOp = new Option<MapOpType>("--map_op")
            {
                Description = "Specify which map to build."
            };
            MapType = new Option<ExportListType>("--map_type")
            {
                Description = "AssetMap output type."
            };
            MapName = new Option<string>("--map_name")
            {
                Description = "Specify AssetMap file name.",
                DefaultValueFactory = _ => "assets_map"
            };
            UnityVersion = new Option<string>("--unity_version")
            {
                Description = "Specify Unity version."
            };
            GroupAssetsType = new Option<AssetGroupOption>("--group_assets")
            {
                Description = "Specify how exported assets should be grouped."
            };
            AssetExportType = new Option<ExportType>("--export_type")
            {
                Description = "Specify how assets should be exported."
            };
            SecondaryAssetExportType = new Option<ExportType?>("--secondary_export_type")
            {
                Description = "Specify an additional export type to run over the same loaded assets.",
            };
            SecondaryOutput = new Option<DirectoryInfo>("--secondary_export_path")
            {
                Description = "Output folder for the additional export.",
            };
            SecondaryTypeFilter = new Option<string[]>("--secondary_types")
            {
                AllowMultipleArgumentsPerToken = true,
                HelpName = "Texture2D|Shader:Parse|Sprite:Both|etc..",
                Description = "Specify unity class type(s) for the additional export.",
            };
            AIFile = new Option<FileInfo>("--ai_file")
            {
                Description = "Specify asset_index json file path (to recover GI containers)."
            };
            DummyDllFolder = new Option<DirectoryInfo>("--dummy_dlls")
            {
                Description = "Specify DummyDll path."
            };
            MonoBehaviourTypeTreePriorityOption = new Option<MonoBehaviourTypeTreePriority>("--mono_behaviour_type_tree_priority")
            {
                Description = "MonoBehaviour TypeTree priority: SerializedFirst or ScriptFirst.",
            };
            ObjectIndexJsonl = new Option<FileInfo>("--object_index_jsonl")
            {
                Description = "Write a compact original-data object/PPtr/MonoScript JSONL index while exporting JSON.",
            };
            ManagedReferenceDiagnosticsJsonl = new Option<FileInfo>("--managed_reference_diagnostics_jsonl")
            {
                Description = "Write opt-in exact partial managed-reference payload/cursor evidence as atomic JSONL.",
            };
            ManagedReferenceDiagnosticTypes = new Option<Regex[]>("--managed_reference_diagnostic_types")
            {
                AllowMultipleArgumentsPerToken = true,
                Description = "Limit managed-reference diagnostics to matching assembly::namespace.class identities.",
                CustomParser = ParseRegexFilters,
            };
            ManagedReferenceDiagnosticsIncludeExactMatches = new Option<bool>("--managed_reference_diagnostics_include_exact_matches")
            {
                Description = "Include exact decoded references matching --managed_reference_diagnostic_types; requires at least one type filter.",
            };
            RendererIndexJsonl = new Option<FileInfo>("--renderer_index_jsonl")
            {
                Description = "Write exact serialized GameObject renderer Mesh/Material PPtr relationships as JSONL.",
            };
            AllowPartialJson = new Option<bool>("--allow_partial_json")
            {
                Description = "Diagnostics only: also write partially decoded object JSON and keep $inferred/$partial content.",
            };
            SkipSourcesFile = new Option<FileInfo>("--skip_sources_file")
            {
                Description = "JSON array of {Source, Offset} bundle slots to load for reference resolution but not export.",
            };
            CabMapDir = new Option<DirectoryInfo>("--cab_map_dir")
            {
                Description = "Folder that holds CABMap *.bin files. Defaults to ./Maps under the working directory.",
            };
            FallbackCabMap = new Option<FileInfo[]>("--fallback_cab_map")
            {
                AllowMultipleArgumentsPerToken = true,
                Description = "CABMaps used only for CAB names absent from the primary map and earlier fallbacks, in order; each keeps its source root. Repeatable, e.g. InitBundle and Persistent maps for Endfield.",
            };
            DependencyFiles = new Option<FileInfo[]>("--dependency_files")
            {
                AllowMultipleArgumentsPerToken = true,
                Description = "Explicit serialized files loaded only as dependencies, including with filter_data; never select their objects for export.",
            };
            ExportManifestJsonl = new Option<FileInfo>("--export_manifest_jsonl")
            {
                Description = "Write one JSONL row per exported path with the serialized file, VFS chunk, and bundle offset that produced it.",
            };
            DocumentStoreRoot = new Option<DirectoryInfo>("--document_store_root")
            {
                Description = "Common output root for full relative JSON/raw row keys. Requires --document_store. No loose object files are created.",
            };
            DocumentStore = new Option<FileInfo>("--document_store")
            {
                Description = "Write JSON, Raw or Convert target .json/.dat/.anim documents as rows of this SQLite file (endfield.unity-object-store.v1, keyed by type folder and file name) instead of loose files; media stays on disk. The file is replaced when the export completes.",
            };
            SpriteImages = new Option<FileInfo>("--sprite_images")
            {
                Description = "Convert target: also write AnimeStudio's own image of every exported Sprite as a PNG row of this SQLite file (endfield.sprite-image-store.v1), and check that each Sprite crop document reproduces it; the counts and first mismatches are its meta row 'spriteCheck'.",
            };
            FilterDataFile = new Option<FileInfo>("--filter_data")
            {
                Description = "Path to a JSON file of {Source, Offset, Name, PathID, Type} items used to load only specific bundle offsets within input chk/blk files.",
            };
            Texture2DNativePayload = new Option<bool>("--texture2d_native_payload")
            {
                Description = "Write the exact native Texture2D image payload and a validated mip-layout manifest alongside converted textures.",
            };
            NoModelTextures = new Option<bool>("--no_model_textures")
            {
                Description = "Animator/model export: keep material texture references in the FBX but do not decode or write the textures beside it (export Texture2D for the images).",
            };
            UnityProject = new Option<bool>("--unity_project")
            {
                Description = "Write the input bundles into the Unity project at output_path instead of exporting files: YAML assets, prefabs and scenes read through their type trees, textures as PNG, meshes as Mesh assets, and .meta files with stable GUIDs so bundles written in separate runs reference each other. Creates ProjectSettings and Packages when missing and adds the --dummy_dlls assemblies as plugins.",
            };
            UnityProjectFolder = new Option<string>("--unity_project_folder")
            {
                Description = "Folder under Assets for --unity_project. [default: Endfield]",
                DefaultValueFactory = _ => "Endfield",
            };
            Input = new Argument<FileInfo>("input_path")
            {
                Description = "Input file/folder."
            }.AcceptLegalFilePathsOnly();
            Output = new Argument<DirectoryInfo>("output_path")
            {
                Description = "Output folder."
            }.AcceptLegalFilePathsOnly();

            Key = new Option<byte>("--key")
            {
                Description = "XOR key to decrypt MiHoYoBinData.",
                CustomParser = result => ParseKey(result.Tokens.Single().Value)
            };

            LoggerFlags.Validators.Add(FilterValidator);
            TypeFilter.Validators.Add(FilterValidator);
            SecondaryTypeFilter.Validators.Add(FilterValidator);
            NameFilter.Validators.Add(FilterValidator);
            ContainerFilter.Validators.Add(FilterValidator);
            ManagedReferenceDiagnosticTypes.Validators.Add(FilterValidator);
            SecondaryOutput.Validators.Add(LegalPathValidator);
            AIFile.Validators.Add(LegalPathValidator);
            DummyDllFolder.Validators.Add(LegalPathValidator);
            FallbackCabMap.Validators.Add(LegalPathValidator);
            FilterDataFile.Validators.Add(LegalPathValidator);
            Key.Validators.Add(result =>
            {
                if (result.Tokens.Count == 0)
                {
                    return;
                }

                var value = result.Tokens.Single().Value;
                try
                {
                    ParseKey(value);
                }
                catch (Exception e)
                {
                    result.AddError("Invalid byte value.\n" + e.Message);
                }
            });

            GameName.Validators.Add(result =>
            {
                var value = result.GetValueOrDefault<string>();
                if (!GameManager.GetGameNames().Contains(value))
                {
                    result.AddError($"Invalid game. Supported games: {GameManager.SupportedGames()}");
                }
            });

            GameName.CompletionSources.Add(GameManager.GetGameNames());

            LoggerFlags.DefaultValueFactory = _ => new LoggerEvent[] { LoggerEvent.Debug, LoggerEvent.Info, LoggerEvent.Warning, LoggerEvent.Error };
            GroupAssetsType.DefaultValueFactory = _ => AssetGroupOption.ByType;
            AssetExportType.DefaultValueFactory = _ => ExportType.Convert;
            MapOp.DefaultValueFactory = _ => MapOpType.None;
            MapType.DefaultValueFactory = _ => ExportListType.XML;
            MonoBehaviourTypeTreePriorityOption.DefaultValueFactory = _ => MonoBehaviourTypeTreePriority.SerializedFirst;
        }

        private static Regex[] ParseRegexFilters(ArgumentResult result)
        {
            var items = new List<Regex>();
            foreach (var token in result.Tokens.Select(x => x.Value))
            {
                if (File.Exists(token))
                {
                    foreach (var line in File.ReadLines(token))
                    {
                        AddRegex(items, line);
                    }
                }
                else
                {
                    AddRegex(items, token);
                }
            }

            return items.ToArray();
        }

        private static void AddRegex(List<Regex> items, string pattern)
        {
            if (string.IsNullOrWhiteSpace(pattern))
            {
                return;
            }

            try
            {
                items.Add(new Regex(pattern, RegexOptions.IgnoreCase));
            }
            catch (ArgumentException)
            {
            }
        }

        public byte ParseKey(string value)
        {
            if (value.StartsWith("0x"))
            {
                value = value[2..];
                return Convert.ToByte(value, 0x10);
            }
            else
            {
                return byte.Parse(value);
            }
        }

        public void FilterValidator(OptionResult result)
        {
            var values = result.Tokens.Select(x => x.Value).ToArray();
            foreach (var val in values)
            {
                if (string.IsNullOrWhiteSpace(val))
                {
                    result.AddError("Empty string.");
                    return;
                }

                if (File.Exists(val))
                {
                    var lineNumber = 0;
                    foreach (var line in File.ReadLines(val))
                    {
                        lineNumber++;
                        if (string.IsNullOrWhiteSpace(line))
                        {
                            continue;
                        }

                        try
                        {
                            Regex.Match("", line, RegexOptions.IgnoreCase);
                        }
                        catch (ArgumentException e)
                        {
                            result.AddError($"Invalid Regex in {val}:{lineNumber}.\n" + e.Message);
                            return;
                        }
                    }
                    continue;
                }

                try
                {
                    Regex.Match("", val, RegexOptions.IgnoreCase);
                }
                catch (ArgumentException e)
                {
                    result.AddError("Invalid Regex.\n" + e.Message);
                    return;
                }
            }
        }

        public void LegalPathValidator(OptionResult result)
        {
            foreach (var value in result.Tokens.Select(x => x.Value))
            {
                try
                {
                    Path.GetFullPath(value);
                }
                catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException)
                {
                    result.AddError("Invalid path.\n" + e.Message);
                    return;
                }
            }
        }

        /// <summary>Parses "i/n" (0 &lt;= i &lt; n); an absent value is the whole list (0/1).</summary>
        internal static bool TryParseSlice(string value, out (int Index, int Count) slice)
        {
            slice = (0, 1);
            if (value == null)
                return true;
            var parts = value.Split('/');
            if (parts.Length != 2 || !int.TryParse(parts[0], out var index) || !int.TryParse(parts[1], out var count) || count < 1 || index < 0 || index >= count)
                return false;
            slice = (index, count);
            return true;
        }

        public Options GetOptions(ParseResult parseResult) =>
        new()
        {
            Silent = parseResult.GetValue(Silent),
            StrictExport = parseResult.GetValue(StrictExport),
            LoadDependenciesOnDemand = parseResult.GetValue(LoadDependenciesOnDemand),
            ExportSlice = TryParseSlice(parseResult.GetValue(ExportSlice), out var slice) ? slice : (0, 1),
            ExportFrom = parseResult.GetValue(ExportFrom),
            MemoryCapMb = parseResult.GetValue(MemoryCapMb),
            BlockOffsets = parseResult.GetValue(BlockOffsets),
            DiscardOutputs = parseResult.GetValue(DiscardOutputs),
            LoggerFlags = parseResult.GetValue(LoggerFlags),
            TypeFilter = parseResult.GetValue(TypeFilter),
            NameFilter = parseResult.GetValue(NameFilter),
            ContainerFilter = parseResult.GetValue(ContainerFilter),
            GameName = parseResult.GetRequiredValue(GameName),
            MapOp = parseResult.GetValue(MapOp),
            MapType = parseResult.GetValue(MapType),
            MapName = parseResult.GetValue(MapName),
            UnityVersion = parseResult.GetValue(UnityVersion),
            GroupAssetsType = parseResult.GetValue(GroupAssetsType),
            AssetExportType = parseResult.GetValue(AssetExportType),
            SecondaryAssetExportType = parseResult.GetValue(SecondaryAssetExportType),
            SecondaryOutput = parseResult.GetValue(SecondaryOutput),
            SecondaryTypeFilter = parseResult.GetValue(SecondaryTypeFilter),
            Key = parseResult.GetValue(Key),
            AIFile = parseResult.GetValue(AIFile),
            DummyDllFolder = parseResult.GetValue(DummyDllFolder),
            MonoBehaviourTypeTreePriority = parseResult.GetValue(MonoBehaviourTypeTreePriorityOption),
            ObjectIndexJsonl = parseResult.GetValue(ObjectIndexJsonl),
            ManagedReferenceDiagnosticsJsonl = parseResult.GetValue(ManagedReferenceDiagnosticsJsonl),
            ManagedReferenceDiagnosticTypes = parseResult.GetValue(ManagedReferenceDiagnosticTypes),
            ManagedReferenceDiagnosticsIncludeExactMatches = parseResult.GetValue(ManagedReferenceDiagnosticsIncludeExactMatches),
            RendererIndexJsonl = parseResult.GetValue(RendererIndexJsonl),
            ExportManifestJsonl = parseResult.GetValue(ExportManifestJsonl),
            DocumentStore = parseResult.GetValue(DocumentStore),
            DocumentStoreRoot = parseResult.GetValue(DocumentStoreRoot),
            SpriteImages = parseResult.GetValue(SpriteImages),
            CabMapDir = parseResult.GetValue(CabMapDir),
            FallbackCabMap = parseResult.GetValue(FallbackCabMap),
            DependencyFiles = parseResult.GetValue(DependencyFiles),
            SkipSourcesFile = parseResult.GetValue(SkipSourcesFile),
            AllowPartialJson = parseResult.GetValue(AllowPartialJson),
            FilterDataFile = parseResult.GetValue(FilterDataFile),
            Texture2DNativePayload = parseResult.GetValue(Texture2DNativePayload),
            NoModelTextures = parseResult.GetValue(NoModelTextures),
            UnityProject = parseResult.GetValue(UnityProject),
            UnityProjectFolder = parseResult.GetValue(UnityProjectFolder),
            Input = parseResult.GetRequiredValue(Input),
            Output = parseResult.GetRequiredValue(Output)
        };
    }
}

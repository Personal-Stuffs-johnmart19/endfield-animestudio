#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace AnimeStudio.Endfield
{
    /// <summary>The options required to resume a job. Output paths are relative to the selected task folder.</summary>
    public sealed class EndfieldDecompileTask
    {
        public int Version { get; set; } = 1;
        public string GameFolder { get; set; } = "";
        public string[] Steps { get; set; } = Array.Empty<string>();
        public string? Metadata { get; set; }
        public string? ManagedOutputs { get; set; }
        public int? MaxChunks { get; set; }
        public bool RequireFullyDecoded { get; set; }
        /// <summary>Convert every bundle object but keep only each chunk's export manifest (decompile-game --verify-assets).</summary>
        public bool VerifyAssets { get; set; }
        /// <summary>Keep the intermediate files steps decode in memory (decompile-game --keep-raw).</summary>
        public bool KeepRaw { get; set; }
        /// <summary>Write inferred structures of native-schema FlatBuffers (decompile-game --flatbuffers-structure).</summary>
        public bool FlatBuffersStructure { get; set; }
        public bool ReleaseOnline { get; set; }
        /// <summary>VFS block types the vfs step writes (decompile-game --vfs-blocks, comma list); null for every non-bundle block.</summary>
        public string? VfsBlocks { get; set; }
        /// <summary>Bundle chunks converted at the same time (decompile-game --jobs); null for the default.</summary>
        public int? Jobs { get; set; }
        public string? ResourcesRepository { get; set; }
        public string? ResourcesPlatform { get; set; }
        public string? ResourcesLabel { get; set; }
        /// <summary>A base layer read under the game folder (decompile-game --fallback-assets).</summary>
        public string? FallbackAssets { get; set; }
        /// <summary>Android APK whose player built-in resources the bundle export reads (decompile-game --apk).</summary>
        public string? Apk { get; set; }
        public string? Tool { get; set; }
        /// <summary>Selected build: server (a launcher channel such as global or cn), platform (pc or android) and game version.</summary>
        public string? Server { get; set; }
        public string? Platform { get; set; }
        public string? GameVersion { get; set; }
        /// <summary>Cache root of files downloaded from the official CDN for chunks missing locally.</summary>
        public string? OnlineCache { get; set; }
        public bool DownloadMissing { get; set; }

        /// <summary>
        /// The VFS blocks the server profile's vfs step writes: what its steps and the local server read (tables, JSON data
        /// and its lip-sync tables, Lua, InjectFix patches, the bundle manifest, extend data); no audio, video or world
        /// streaming, which no server step decodes.
        /// </summary>
        public static readonly IReadOnlyList<string> ServerVfsBlocks = new[]
        {
            nameof(EndfieldVfsBlockType.Table), nameof(EndfieldVfsBlockType.JsonData), nameof(EndfieldVfsBlockType.Lua),
            nameof(EndfieldVfsBlockType.IFixPatch), nameof(EndfieldVfsBlockType.BundleManifest),
            nameof(EndfieldVfsBlockType.InitialExtendData), nameof(EndfieldVfsBlockType.ExtendData),
            nameof(EndfieldVfsBlockType.JsonLipChinese), nameof(EndfieldVfsBlockType.JsonLipEnglish),
            nameof(EndfieldVfsBlockType.JsonLipJapanese), nameof(EndfieldVfsBlockType.JsonLipKorean),
        };

        public static string ReceiptPath(string output) => Path.Combine(output, "_decompile", "task.json");

        public static EndfieldDecompileTask Load(string output)
        {
            var path = ReceiptPath(output);
            if (!File.Exists(path))
                throw new FileNotFoundException("This output has no saved extraction task. Run the original command to resume earlier jobs.", path);
            var task = JsonConvert.DeserializeObject<EndfieldDecompileTask>(File.ReadAllText(path));
            if (task?.Version != 1 || string.IsNullOrWhiteSpace(task.GameFolder) ||
                !Path.IsPathFullyQualified(task.GameFolder) || task.Steps is not { Length: > 0 })
                throw new InvalidDataException("The saved extraction task is invalid or uses an unsupported version.");
            return task;
        }

        public void Save(string output) => WriteAtomic(ReceiptPath(output), JsonConvert.SerializeObject(this, Formatting.Indented));

        public string[] Arguments(string output)
        {
            var args = new List<string> { "decompile-game", GameFolder, "-o", Path.GetFullPath(output), "--steps", string.Join(",", Steps) };
            Add("--metadata", Metadata);
            Add("--il2cpp-outputs", ManagedOutputs);
            Add("--max-chunks", MaxChunks?.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Add("--jobs", Jobs?.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Add("--vfs-blocks", VfsBlocks);
            Add("--resources-repo", ResourcesRepository);
            Add("--resources-platform", ResourcesPlatform);
            Add("--resources-label", ResourcesLabel);
            Add("--fallback-assets", FallbackAssets);
            Add("--apk", Apk);
            Add("--server", Server);
            Add("--platform", Platform);
            Add("--game-version", GameVersion);
            Add("--online-cache", OnlineCache);
            if (RequireFullyDecoded)
                args.Add("--require-fully-decoded");
            if (VerifyAssets)
                args.Add("--verify-assets");
            if (KeepRaw)
                args.Add("--keep-raw");
            if (FlatBuffersStructure)
                args.Add("--flatbuffers-structure");
            if (ReleaseOnline)
                args.Add("--release-online");
            if (DownloadMissing)
                args.Add("--download-missing");
            return args.ToArray();

            void Add(string flag, string? value)
            {
                if (value != null)
                    args.AddRange(new[] { flag, value });
            }
        }

        public static void WriteAtomic(string path, string contents)
        {
            var temp = path + ".tmp";
            using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                using (var writer = new StreamWriter(file, new UTF8Encoding(false), leaveOpen: true))
                    writer.Write(contents);
                file.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
        }
    }
}

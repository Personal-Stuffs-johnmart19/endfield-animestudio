#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AnimeStudio.Il2Cpp;
using Newtonsoft.Json;

namespace AnimeStudio.GUI
{
    /// <summary>
    /// The managed dump the GUI works with: DummyDll for MonoBehaviour type trees, the address map for the code
    /// browser and the MemoryPack schema for JsonData. Parsed parts load lazily, off the UI thread.
    /// </summary>
    internal sealed class Il2CppSession
    {
        public static Il2CppSession? Current { get; private set; }

        private Task<AddressMap>? _map;
        private Task<MemoryPackSchema>? _schema;

        private Il2CppSession(string folder, ManagedDumpResult manifest)
        {
            Folder = folder;
            Manifest = manifest;
        }

        public string Folder { get; }

        public ManagedDumpResult Manifest { get; }

        public string? DummyDllFolder => Existing(Path.Combine(Folder, "DummyDll"), Directory.Exists);

        public string? MapPath => Existing(Path.Combine(Folder, "il2cpp-map.json"), File.Exists);

        public string? SchemaPath => Existing(Path.Combine(Folder, "memorypack-schema.json"), File.Exists);

        public string? CsFolder => Existing(Path.Combine(Folder, "cs", "DiffableCs"), Directory.Exists);

        public string? IsilFolder => Existing(Path.Combine(Folder, "isil", "IsilDump"), Directory.Exists);

        private static string? Existing(string path, Func<string, bool> exists) => exists(path) ? path : null;

        /// <summary>Opens a folder written by il2cpp-dump (it must hold dump-manifest.json) and makes it current.</summary>
        public static Il2CppSession Open(string folder)
        {
            var manifestPath = Path.Combine(folder, "dump-manifest.json");
            if (!File.Exists(manifestPath))
                throw new FileNotFoundException($"{folder} is not a managed dump: dump-manifest.json is missing. Use Endfield > Dump managed code (Cpp2IL) first.");
            var manifest = JsonConvert.DeserializeObject<ManagedDumpResult>(File.ReadAllText(manifestPath))
                ?? throw new InvalidDataException($"{manifestPath} is empty.");
            var session = new Il2CppSession(Path.GetFullPath(folder), manifest);
            Current = session;
            Properties.Settings.Default.il2cppDumpFolder = session.Folder;
            Properties.Settings.Default.Save();

            // A new dump replaces the assemblies MonoBehaviour type trees come from.
            if (session.DummyDllFolder != null)
            {
                Studio.assemblyLoader.Clear();
                Studio.assemblyLoader.Load(session.DummyDllFolder);
            }
            return session;
        }

        /// <summary>Reopens the dump used last time, when it still exists.</summary>
        public static void RestoreLast()
        {
            var folder = Properties.Settings.Default.il2cppDumpFolder;
            if (!string.IsNullOrEmpty(folder) && File.Exists(Path.Combine(folder, "dump-manifest.json")))
            {
                try
                {
                    Open(folder);
                }
                catch (Exception e) when (e is IOException or InvalidDataException or JsonException)
                {
                    Logger.Warning($"Could not reopen the managed dump {folder}: {e.Message}");
                }
            }
        }

        public Task<AddressMap> MapAsync()
            => _map ??= MapPath is { } path
                ? Task.Run(() => AddressMap.Load(path))
                : Task.FromException<AddressMap>(new FileNotFoundException($"{Folder} has no il2cpp-map.json; dump again with the address map output."));

        public Task<MemoryPackSchema> SchemaAsync()
            => _schema ??= SchemaPath is { } path
                ? Task.Run(() => MemoryPackSchema.Load(path))
                : Task.FromException<MemoryPackSchema>(new FileNotFoundException($"{Folder} has no memorypack-schema.json; dump again with the MemoryPack output."));

        /// <summary>The diffable C# or ISIL file Cpp2IL wrote for the top-level type that contains <paramref name="type"/>.</summary>
        public string? FindTypeFile(AddressMapType type, bool isil)
        {
            var root = isil ? IsilFolder : CsFolder;
            if (root == null)
                return null;
            var assemblyDir = Path.Combine(root, Path.GetFileNameWithoutExtension(type.Assembly));
            if (!Directory.Exists(assemblyDir))
                return null;

            var topLevel = type.FullName.Split('+')[0];
            var name = topLevel.Contains('.') ? topLevel[(topLevel.LastIndexOf('.') + 1)..] : topLevel;
            var namespaceDir = string.IsNullOrEmpty(type.Namespace) ? assemblyDir : Path.Combine(new[] { assemblyDir }.Concat(type.Namespace.Split('.')).ToArray());
            var fileName = isil
                ? (type.FullName.Contains('+') ? string.Join("_NestedType_", type.FullName[(type.FullName.LastIndexOf('.') + 1)..].Split('+')) : name) + ".txt"
                : name + ".cs";
            var direct = Path.Combine(namespaceDir, fileName);
            if (File.Exists(direct))
                return direct;
            return Directory.Exists(namespaceDir)
                ? Directory.EnumerateFiles(namespaceDir, Path.GetFileNameWithoutExtension(fileName).Length > 80 ? Path.GetFileNameWithoutExtension(fileName)[..80] + "_*" : fileName).FirstOrDefault()
                : null;
        }

        public static IReadOnlyList<string> Describe(Il2CppSession session)
        {
            var m = session.Manifest;
            return new[]
            {
                $"Dump: {session.Folder}",
                $"Binary: {m.BinaryPath} (SHA-256 {m.BinarySha256})",
                $"Unity {m.UnityVersion}, metadata v{m.MetadataVersion} ({m.TypeDefinitionLayout}), Cpp2IL {m.Cpp2IlCommit[..Math.Min(10, m.Cpp2IlCommit.Length)]}",
                $"{m.TypeDefinitions:N0} types, {m.MethodDefinitions:N0} methods, {m.FieldDefinitions:N0} fields, {m.MemoryPackMirrors:N0} MemoryPack mirrors",
                $"Outputs: {string.Join(", ", m.Outputs)}",
            };
        }
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace AnimeStudio.CLI.UnityProject
{
    /// <summary>
    /// The project files outside the exported assets: the editor version, a package manifest with only Unity's built-in
    /// modules, and the game's managed assemblies (IL2CPP dummy DLLs) as plugins so MonoBehaviours resolve their scripts.
    /// </summary>
    internal static class UnityProjectSkeleton
    {
        public const string PluginsFolder = "Plugins/Endfield";

        private static readonly string[] Modules =
        {
            "ai", "androidjni", "animation", "assetbundle", "audio", "cloth", "director", "imageconversion", "imgui", "jsonserialize",
            "particlesystem", "physics", "physics2d", "screencapture", "terrain", "terrainphysics", "tilemap", "ui", "uielements", "umbra",
            "unityanalytics", "unitywebrequest", "unitywebrequestassetbundle", "unitywebrequestaudio", "unitywebrequesttexture",
            "unitywebrequestwww", "vehicles", "video", "vr", "wind", "xr",
        };

        /// <summary>The editor release to open the project with: the player's version with the public "f1" build suffix.</summary>
        public static string EditorVersion(string playerVersion)
        {
            var match = Regex.Match(playerVersion ?? "", @"^(\d+\.\d+\.\d+)");
            return match.Success ? match.Groups[1].Value + "f1" : "2021.3.34f1";
        }

        /// <summary>
        /// Assemblies the editor provides itself; a second copy as a plugin would clash with them. Engine modules count only
        /// when the editor ships them (<paramref name="editorModules"/>, from the matching install): Endfield's own
        /// HyperGryph modules (UnityEngine.HG*Module) hold base classes of game scripts and must be plugins. Without an
        /// install, every UnityEngine.*Module except the HG ones is treated as provided.
        /// </summary>
        internal static bool IsEditorProvided(string fileName, ISet<string>? editorModules = null)
        {
            var name = Path.GetFileNameWithoutExtension(fileName);
            if (name.StartsWith("UnityEngine.", StringComparison.Ordinal) && name.EndsWith("Module", StringComparison.Ordinal))
                return editorModules?.Contains(name) ?? !name.StartsWith("UnityEngine.HG", StringComparison.Ordinal);
            return name is "mscorlib" or "netstandard" or "UnityEngine" ||
                name.StartsWith("System", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Mono.", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("UnityEditor", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("__Generated", StringComparison.Ordinal);
        }

        /// <summary>The engine module names the installed editor of this release ships, or null when it is not installed.</summary>
        internal static HashSet<string>? EditorModules(string playerVersion)
        {
            if (UnityEditorLocator.Matching(playerVersion) is not { } editor)
                return null;
            var folder = Path.Combine(Path.GetDirectoryName(editor.Executable)!, "Data", "Managed", "UnityEngine");
            return Directory.Exists(folder)
                ? Directory.EnumerateFiles(folder, "*.dll").Select(Path.GetFileNameWithoutExtension).OfType<string>().ToHashSet(StringComparer.Ordinal)
                : null;
        }

        public static void Ensure(string projectRoot, string playerVersion, string? dummyDlls)
        {
            var settings = Path.Combine(projectRoot, "ProjectSettings");
            Directory.CreateDirectory(settings);
            var versionFile = Path.Combine(settings, "ProjectVersion.txt");
            if (!File.Exists(versionFile))
                File.WriteAllText(versionFile, $"m_EditorVersion: {EditorVersion(playerVersion)}\n", new UTF8Encoding(false));

            var packages = Path.Combine(projectRoot, "Packages");
            Directory.CreateDirectory(packages);
            var manifest = Path.Combine(packages, "manifest.json");
            if (!File.Exists(manifest))
            {
                var builder = new StringBuilder("{\n  \"dependencies\": {\n");
                builder.Append(string.Join(",\n", Modules.Select(m => $"    \"com.unity.modules.{m}\": \"1.0.0\"")));
                builder.Append("\n  }\n}\n");
                File.WriteAllText(manifest, builder.ToString(), new UTF8Encoding(false));
            }

            if (dummyDlls == null || !Directory.Exists(dummyDlls))
                return;
            var plugins = Path.Combine(projectRoot, "Assets", PluginsFolder);
            Directory.CreateDirectory(plugins);
            var editorModules = EditorModules(playerVersion);
            foreach (var dll in Directory.EnumerateFiles(dummyDlls, "*.dll").Where(d => !IsEditorProvided(d, editorModules)))
            {
                var target = Path.Combine(plugins, Path.GetFileName(dll));
                if (!File.Exists(target) || new FileInfo(target).Length != new FileInfo(dll).Length)
                    File.Copy(dll, target, overwrite: true);
                UnityProjectWriter.WriteMeta(target, UnityProjectIds.AssemblyGuid(Path.GetFileName(dll)), PluginImporter);
            }
        }

        /// <summary>A plugin for the editor and every platform, without reference validation (dummy DLLs reference engine modules).</summary>
        private const string PluginImporter =
            "PluginImporter:\n  externalObjects: {}\n  serializedVersion: 2\n  iconMap: {}\n  executionOrder: {}\n  defineConstraints: []\n" +
            "  isPreloaded: 0\n  isOverridable: 1\n  isExplicitlyReferenced: 0\n  validateReferences: 0\n  platformData:\n" +
            "  - first:\n      Any: \n    second:\n      enabled: 1\n      settings: {}\n" +
            "  - first:\n      Editor: Editor\n    second:\n      enabled: 1\n      settings:\n        DefaultValueInitialized: true\n" +
            "  userData: \n  assetBundleName: \n  assetBundleVariant: \n";
    }
}

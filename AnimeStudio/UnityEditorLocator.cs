#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace AnimeStudio
{
    /// <summary>Finds installed Unity editors, to open an exported project with the game's Unity release.</summary>
    public static class UnityEditorLocator
    {
        public sealed record Editor(string Version, string Executable);

        /// <summary>Editors under the Unity Hub default folder and the folders in UNITY_EDITORS (separated by ';'), newest first.</summary>
        public static IReadOnlyList<Editor> Installed()
        {
            var roots = (Environment.GetEnvironmentVariable("UNITY_EDITORS") ?? "")
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Unity", "Hub", "Editor"))
                .Where(Directory.Exists)
                .Distinct(StringComparer.OrdinalIgnoreCase);
            var editors = new List<Editor>();
            foreach (var root in roots)
                foreach (var folder in Directory.EnumerateDirectories(root))
                {
                    var executable = Path.Combine(folder, "Editor", "Unity.exe");
                    if (File.Exists(executable))
                        editors.Add(new Editor(Path.GetFileName(folder), executable));
                }
            return editors.OrderByDescending(e => e.Version, StringComparer.Ordinal).ToList();
        }

        /// <summary>The installed editor of the same release (major.minor.patch) as a player or project version, or null.</summary>
        public static Editor? Matching(string? version)
        {
            var release = Release(version);
            return release.Length == 0 ? null : Installed().FirstOrDefault(e => Release(e.Version) == release);
        }

        /// <summary>The m_EditorVersion of a project's ProjectSettings/ProjectVersion.txt, or null.</summary>
        public static string? ProjectVersion(string project)
        {
            var file = Path.Combine(project, "ProjectSettings", "ProjectVersion.txt");
            if (!File.Exists(file))
                return null;
            var match = Regex.Match(File.ReadAllText(file), @"m_EditorVersion:\s*(\S+)");
            return match.Success ? match.Groups[1].Value : null;
        }

        private static string Release(string? version) => Regex.Match(version ?? "", @"^\d+\.\d+\.\d+").Value;
    }
}

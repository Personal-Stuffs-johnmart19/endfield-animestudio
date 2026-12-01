#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using AnimeStudio.Endfield;

namespace AnimeStudio.GUI
{
    /// <summary>
    /// Finds Endfield installs from the launchers' own records, to suggest in folder pickers. A folder only counts
    /// when its contents are an Endfield install: Endfield_Data with a VFS folder, and GameAssembly.dll.
    /// </summary>
    internal static class EndfieldInstallLocator
    {
        private static readonly string[] LauncherNames = { "GRYPHLINK", "Hypergryph", "Endfield", "鹰角", "终末地" };

        public static bool IsInstall(string? folder)
            => !string.IsNullOrEmpty(folder)
               && File.Exists(Path.Combine(folder, "GameAssembly.dll"))
               && FindInput(folder) != null;

        public static EndfieldVfsInput? FindInput(string? folder)
        {
            try { return EndfieldVfsInput.Find(folder); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        /// <summary>
        /// Installs named by uninstall registry entries of the GRYPHLINK and Hypergryph launchers (or the game), and
        /// by the games folder under each launcher's install location.
        /// </summary>
        public static IReadOnlyList<string> Find()
        {
            var candidates = new List<string>();
            foreach (var location in LauncherLocations())
            {
                candidates.Add(location);
                var games = Path.Combine(location, "games");
                if (Directory.Exists(games))
                    candidates.AddRange(Directory.EnumerateDirectories(games));
            }
            return candidates
                .Select(c => Path.TrimEndingDirectorySeparator(c))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(IsInstall)
                .ToList();
        }

        private static IEnumerable<string> LauncherLocations()
        {
            if (!OperatingSystem.IsWindows())
                yield break;
            var roots = new[]
            {
                (Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
                (Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
                (Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
            };
            foreach (var (hive, path) in roots)
            {
                using var key = hive.OpenSubKey(path);
                if (key == null)
                    continue;
                foreach (var name in key.GetSubKeyNames())
                {
                    using var entry = key.OpenSubKey(name);
                    if (entry?.GetValue("DisplayName") is not string displayName
                        || !LauncherNames.Any(n => displayName.Contains(n, StringComparison.OrdinalIgnoreCase)))
                        continue;
                    if (entry.GetValue("InstallLocation") is string location && Directory.Exists(location))
                        yield return location;
                }
            }
        }
    }
}

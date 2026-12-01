#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace AnimeStudio.CLI
{
    /// <summary>
    /// The Unity player's built-in resources of an Android build (<c>unity default resources</c> and
    /// <c>unity_builtin_extra</c>), read from the APK. Renderers in the bundles can use the player's built-in meshes,
    /// which only the player data holds; on Android it stays inside the APK.
    /// </summary>
    internal static class EndfieldApkPlayerData
    {
        private static readonly string[] Members = { "assets/bin/Data/unity default resources", "assets/bin/Data/Resources/unity_builtin_extra" };

        /// <summary>Copies the built-in resources out of <paramref name="apk"/> into <paramref name="folder"/>; returns the files found.</summary>
        public static IReadOnlyList<string> Extract(string apk, string folder, TextWriter log)
        {
            if (!File.Exists(apk))
                throw new FileNotFoundException("The APK given with --apk does not exist.", apk);
            Directory.CreateDirectory(folder);
            var files = new List<string>();
            using var archive = ZipFile.OpenRead(apk);
            foreach (var member in Members)
            {
                var entry = archive.GetEntry(member);
                if (entry == null)
                {
                    log.WriteLine($"[apk] {member} is not in {Path.GetFileName(apk)}.");
                    continue;
                }
                var target = Path.Combine(folder, entry.Name);
                if (!File.Exists(target) || new FileInfo(target).Length != entry.Length)
                {
                    var temp = target + ".partial";
                    // The archive checks each member's CRC-32 while it is read.
                    using (var source = entry.Open())
                    using (var destination = File.Create(temp))
                        source.CopyTo(destination);
                    if (new FileInfo(temp).Length != entry.Length)
                        throw new InvalidDataException($"{member}: the copy has a different length than the APK lists.");
                    File.Move(temp, target, overwrite: true);
                }
                files.Add(target);
            }
            log.WriteLine($"[apk] Player built-in resources from {Path.GetFileName(apk)}: {string.Join(", ", files.Select(Path.GetFileName))}");
            return files;
        }
    }
}

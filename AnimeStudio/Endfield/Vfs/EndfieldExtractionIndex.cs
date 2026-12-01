#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.Endfield
{
    public static class EndfieldExtractionIndex
    {
        public sealed record Extraction(string Root, string? Label, string? LabelSource, int[] VfsVersions,
            string? BinarySha256, string? Tool, string Status);

        public static IReadOnlyList<Extraction> Discover(string folder)
        {
            var root = Path.GetFullPath(folder);
            if (!Directory.Exists(root))
                throw new DirectoryNotFoundException(root);
            if (Identify(root) is { } direct)
                return new[] { direct };

            // Recognize generated platform trees and the local unpacked versions beside them.
            var entries = new List<Extraction>();
            Scan(root, 1);
            var local = Path.Combine(root, ".local");
            if (Directory.Exists(local))
                Scan(local, 2);
            if (entries.Count == 0)
                Scan(root, 2);
            return entries.OrderByDescending(x => Version.TryParse(x.Label, out var version) ? version : null)
                .ThenBy(x => x.Root, StringComparer.OrdinalIgnoreCase).ToArray();

            void Scan(string directory, int remaining)
            {
                foreach (var child in Directory.EnumerateDirectories(directory, "*",
                    new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true }))
                {
                    var name = Path.GetFileName(child);
                    if (name.StartsWith('.'))
                        continue;
                    if (Identify(child) is { } entry)
                        entries.Add(entry);
                    else if (remaining > 1)
                        Scan(child, remaining - 1);
                }
            }
        }

        private static Extraction? Identify(string root)
        {
            var export = ReadJson(Path.Combine(root, "export-manifest.json"));
            if (export != null && ((string?)export["platform"] == null || !Directory.Exists(Path.Combine(root, "coverage"))))
                export = null;
            var report = ReadJson(Path.Combine(root, export == null ? "decompile-report.json" : "coverage/decompile-report.json"));
            var state = File.Exists(Path.Combine(root, "_decompile", "state.json"));
            var vfs = ReadJson(Path.Combine(root, "vfs", "_extract", "summary.json"))
                ?? ReadJson(Path.Combine(root, "_extract", "summary.json"));
            if (export == null && report == null && !state && vfs == null)
                return null;
            var dump = ReadJson(Path.Combine(root, "il2cpp", "dump-manifest.json"));
            var label = (string?)export?["label"] ?? (string?)report?["gameVersion"];
            var labelSource = label != null ? "manifest" : null;
            if (label == null && EndfieldGameVersion.Detect(root) is { } detected)
            {
                label = detected.Version;
                labelSource = detected.Source;
            }
            if (label == null && Regex.Match(Path.GetFileName(root), @"^\d+\.\d+\.\d+(?=$|[-_])") is { Success: true } match)
            {
                label = match.Value;
                labelSource = "folder";
            }
            var versions = (report?["blocks"] as JArray)?.OfType<JObject>().Select(x => (int?)x["vfsVersion"]).OfType<int>()
                .Distinct().Order().ToArray() ?? Array.Empty<int>();
            var status = (bool?)report?["fullyDecoded"] == true ? "decoded"
                : (bool?)report?["fullRunComplete"] == true ? "raw formats remain"
                : report != null || export != null ? "partial coverage"
                : vfs != null && !state ? "VFS extraction"
                : "extraction in progress or interrupted";
            return new Extraction(root, label, labelSource, versions,
                (string?)dump?["BinarySha256"] ?? (string?)(report?["il2cpp"] as JObject)?["BinarySha256"],
                (string?)export?["tool"], status);
        }

        public static IEnumerable<string> FindFiles(Extraction extraction, string query, CancellationToken cancellationToken = default)
        {
            foreach (var path in Directory.EnumerateFiles(extraction.Root, "*", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
            }))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var relative = Path.GetRelativePath(extraction.Root, path).Replace('\\', '/');
                if (relative.Contains(query, StringComparison.OrdinalIgnoreCase))
                    yield return relative;
            }
        }

        private static JObject? ReadJson(string path) =>
            File.Exists(path) ? JObject.Parse(File.ReadAllText(path)) : null;
    }
}

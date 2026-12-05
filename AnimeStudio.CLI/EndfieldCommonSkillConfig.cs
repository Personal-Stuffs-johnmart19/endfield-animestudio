#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnimeStudio.Endfield;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    internal static class EndfieldCommonSkillConfig
    {
        internal const string Folder = "server-configs";
        internal const string FileName = "CommonSkillConfig.json";
        private const string AssetPath = "assets/beyond/dynamicassets/gamedata/gameplayconfig/commonskillconfig.asset";
        private const string AssetName = "CommonSkillConfig";
        // Beyond.Gameplay.Core.ObjectType.Character.
        private const int Character = 8;

        internal static void Extract(EndfieldVfsLoader loader, IReadOnlyList<EndfieldVfsCatalogEntry> catalog,
            IEnumerable<EndfieldVfsCatalogEntry> bundleBlocks, string scratch, string output, bool verify, Action<string[]> runChild)
        {
            var paths = EndfieldVfsExtract.ResolveBundlePaths(loader, catalog,
                path => string.Equals(path, AssetPath, StringComparison.OrdinalIgnoreCase), verify, Console.Out);
            var (entry, chunk, file) = bundleBlocks.SelectMany(entry => entry.CanonicalInfo!.Chunks
                .SelectMany(chunk => chunk.Files.Where(file => paths.Contains(file.FileName.Replace('\\', '/')))
                    .Select(file => (entry, chunk, file)))).Single();
            var bundle = Path.Combine(scratch, Path.GetFileName(file.FileName));
            using (var stream = File.Create(bundle))
                loader.ExtractFileFromPath(loader.ResolveChunkPath(entry, chunk), chunk, file, stream, verify);

            var export = Path.Combine(scratch, "export");
            var manifest = Path.Combine(scratch, "export.jsonl");
            runChild(new[] { bundle, export, "--game", "ArknightsEndfield", "--types", "MonoBehaviour", "--names", "^" + AssetName + "$",
                "--export_type", "Convert", "--strict_export", "--silent", "--export_manifest_jsonl", manifest });
            if (EndfieldDecompileGame.ReadBundleExportIssue(manifest) is { } issue)
                throw new InvalidDataException(issue);
            var record = File.ReadLines(manifest).Select(JObject.Parse).Single(row =>
                (string?)row["kind"] == "output" && (string?)row["type"] == "MonoBehaviour" && (string?)row["name"] == AssetName);
            var convertedPath = EndfieldDumpProcessors.ResolveContainedPath(export, (string)record["output"]!, rejectReparsePoints: true);
            var converted = JObject.Parse(File.ReadAllText(convertedPath));
            var objectInfo = converted["$animestudio"];
            if ((string?)converted["m_Name"] != AssetName || (string?)objectInfo?["typeTreeSource"] != "serializedType" ||
                objectInfo?["rawDataSha256"] is not { Type: JTokenType.String } rawHash ||
                converted["config"] is not JObject config)
                throw new InvalidDataException("CommonSkillConfig did not decode with its serialized type tree.");

            var skills = Project(config);
            var proof = new JObject
            {
                ["assetPath"] = AssetPath,
                ["bundle"] = file.FileName.Replace('\\', '/'),
                ["bundleMd5"] = file.FileDataMd5.ToString("X32"),
                ["serializedFile"] = record["serializedFile"],
                ["pathId"] = record["pathId"],
                ["rawDataSha256"] = rawHash,
                ["config"] = config,
            };
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            EndfieldDecompileTask.WriteAtomic(output, proof.ToString(Formatting.Indented) + "\n");
            Console.WriteLine($"[server-configs] Exported {skills.Count} Character skills from {file.FileName}.");
        }

        internal static JToken Runtime(string platform)
        {
            var input = Path.Combine(platform, Folder, FileName);
            if (!File.Exists(input))
                throw new FileNotFoundException("Extract server-configs with AnimeStudio and include it in export-resources before exporting the server assets.", input);
            var proof = JObject.Parse(File.ReadAllText(input));
            if ((string?)proof["assetPath"] != AssetPath || proof["config"] is not JObject config)
                throw new InvalidDataException("The CommonSkillConfig export is missing its authored asset or dictionary.");
            return new JObject
            {
                ["config"] = new JObject
                {
                    ["Character"] = new JObject { ["skillConfigs"] = Project(config) },
                },
            };
        }

        internal static JArray Project(JObject config)
        {
            if (config["_keyData"] is not JArray keys || config["_valueData"] is not JArray values || keys.Count != values.Count ||
                keys.Any(key => key.Type != JTokenType.Integer))
                throw new InvalidDataException("CommonSkillConfig has inconsistent serialized dictionary keys and values.");
            var indexes = keys.Select((key, index) => (Key: (int)key, Index: index)).Where(key => key.Key == Character).ToArray();
            if (indexes.Length != 1 || values[indexes[0].Index] is not JObject character ||
                character["skillConfigs"] is not JArray { Count: > 0 } skills)
                throw new InvalidDataException("CommonSkillConfig has no unique Character skill list.");

            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var skill in skills)
            {
                if (skill is not JObject row || (string?)row["skillId"] is not { Length: > 0 } id || !ids.Add(id) ||
                    row["skillType"]?.Type != JTokenType.Integer || (int)row["skillType"]! < 0)
                    throw new InvalidDataException("CommonSkillConfig contains a malformed or duplicate Character skill.");
            }
            return new JArray(skills.Select(skill => new JObject { ["skillId"] = skill["skillId"], ["skillType"] = skill["skillType"] }));
        }
    }
}

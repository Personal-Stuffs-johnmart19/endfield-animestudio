#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    /// <summary>
    /// The client's network mask: <c>Beyond.Network.NetConsts.NETMASK_CONFIG_JSON_PATH</c>
    /// (Assets/Beyond/InitialAssets/Network/NetworkMaskConfig.json) is a JSON TextAsset of the InitBundle layer whose
    /// <c>configs</c> map a key (v1d0, v1d1, ...) to <c>messages</c>, a CSMessageID → SCMessageID dictionary. This writes it
    /// with the message names of the protocol schema's packet ids, for a server to answer each masked request.
    /// </summary>
    internal static class EndfieldNetworkMask
    {
        internal const string AssetName = "NetworkMaskConfig";
        internal const string NativePath = "Assets/Beyond/InitialAssets/Network/NetworkMaskConfig.json";
        internal const string OutputFile = "network-mask.json";

        /// <summary>
        /// Writes <paramref name="outputPath"/> from the mask JSON (<paramref name="mask"/>) and, when present, the
        /// protocol schema's <c>packet_ids</c> (name → id; CS_ and SC_ names share one map). Returns the pair count.
        /// </summary>
        internal static int Write(byte[] mask, JObject? source, string? schemaPath, string outputPath)
        {
            var root = JObject.Parse(Encoding.UTF8.GetString(mask));
            if (root["configs"] is not JObject configs)
                throw new InvalidDataException($"{AssetName} has no configs object.");
            var cs = new Dictionary<long, string>();
            var sc = new Dictionary<long, string>();
            if (schemaPath != null && File.Exists(schemaPath) && JObject.Parse(File.ReadAllText(schemaPath))["packet_ids"] is JObject ids)
                foreach (var id in ids.Properties())
                {
                    var target = id.Name.StartsWith("CS_", StringComparison.Ordinal) ? cs : id.Name.StartsWith("SC_", StringComparison.Ordinal) ? sc : null;
                    if (target != null && id.Value.Type == JTokenType.Integer)
                        target.TryAdd((long)id.Value, id.Name);
                }
            var named = cs.Count > 0;
            var unnamed = new SortedSet<string>(StringComparer.Ordinal);
            var pairs = 0;
            var written = new JArray();
            foreach (var config in configs.Properties())
            {
                if (config.Value["messages"] is not JObject messages)
                    throw new InvalidDataException($"{AssetName} config {config.Name} has no messages object.");
                var rows = new JArray();
                foreach (var message in messages.Properties())
                {
                    if (!long.TryParse(message.Name, out var request) || message.Value.Type != JTokenType.Integer)
                        throw new InvalidDataException($"{AssetName} config {config.Name} has a non-integer pair {message.Name}: {message.Value}.");
                    var reply = (long)message.Value;
                    var row = new JObject { ["cs_id"] = request, ["sc_id"] = reply };
                    if (named)
                    {
                        row["cs"] = cs.TryGetValue(request, out var csName) ? csName : null;
                        row["sc"] = sc.TryGetValue(reply, out var scName) ? scName : null;
                        if (csName == null)
                            unnamed.Add("CS " + request);
                        if (scName == null)
                            unnamed.Add("SC " + reply);
                    }
                    rows.Add(row);
                    pairs++;
                }
                written.Add(new JObject { ["key"] = config.Name, ["messages"] = rows });
            }
            var document = new JObject
            {
                ["schema_version"] = 1,
                ["native_path"] = NativePath,
                ["source"] = source,
                ["named"] = named,
                ["pair_count"] = pairs,
                ["configs"] = written,
                ["unnamed_ids"] = new JArray(unnamed),
            };
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
            var temporary = outputPath + ".tmp";
            File.WriteAllText(temporary, document.ToString(Formatting.Indented), new UTF8Encoding(false));
            File.Move(temporary, outputPath, overwrite: true);
            return pairs;
        }
    }
}

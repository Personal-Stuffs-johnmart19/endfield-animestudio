using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AnimeStudio.Packages.Crypto;

namespace AnimeStudio.Packages.Manifests;

/// <summary>One file in a manifest.</summary>
/// <param name="Path">Slash separated path relative to the install (or bundle) root.</param>
/// <param name="Size">Size in bytes.</param>
/// <param name="Md5">Lower-case MD5.</param>
public sealed record FileEntry(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("size")] long Size,
    [property: JsonPropertyName("md5")] string Md5,
    [property: JsonPropertyName("type"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Type = null)
{
    /// <summary>VFS block category for resource entries (see <see cref="VfsCategories"/>).</summary>
    [JsonIgnore] public string? Category => Type is { } t ? VfsCategories.Name(t) : null;

    /// <summary>Extension including the dot, lower case, or empty.</summary>
    [JsonIgnore] public string Extension
    {
        get
        {
            var name = Name;
            var dot = name.LastIndexOf('.');
            return dot > 0 ? name[dot..].ToLowerInvariant() : "";
        }
    }

    /// <summary>File name.</summary>
    [JsonIgnore] public string Name => Path[(Path.LastIndexOf('/') + 1)..];
}

/// <summary>What a manifest describes.</summary>
public enum ManifestKind
{
    /// <summary>Full install file list (<c>game_files</c>).</summary>
    GameFiles,
    /// <summary>Resource bundle index (<c>index_main.json</c> or <c>index_initial.json</c>).</summary>
    ResourceIndex,
}

/// <summary>A file manifest with the base URL its files are served from.</summary>
public sealed class FileManifest
{
    /// <summary>Creates a manifest.</summary>
    public FileManifest(ManifestKind kind, string version, string baseUrl, IEnumerable<FileEntry> files)
    {
        Kind = kind;
        Version = version;
        BaseUrl = baseUrl;
        Files = files.OrderBy(f => f.Path, StringComparer.Ordinal).ToList();
    }

    /// <summary>Bundle name for resource indexes (main, initial); empty for game_files.</summary>
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    /// <summary>Manifest kind.</summary>
    [JsonPropertyName("kind")] public ManifestKind Kind { get; }
    /// <summary>Package or resource version.</summary>
    [JsonPropertyName("version")] public string Version { get; }
    /// <summary>Base URL; a file is served at <c>{BaseUrl}/{Path}</c>.</summary>
    [JsonPropertyName("base_url")] public string BaseUrl { get; }
    /// <summary>Files sorted by path.</summary>
    [JsonPropertyName("files")] public IReadOnlyList<FileEntry> Files { get; }
    /// <summary>Total size.</summary>
    [JsonPropertyName("total_size")] public long TotalSize => Files.Sum(f => f.Size);

    /// <summary>Direct download URL of one file.</summary>
    public string UrlOf(FileEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return UrlTools.Combine(BaseUrl, entry.Path);
    }

    /// <summary>Writes the manifest as indented JSON.</summary>
    public string ToJson() => JsonSerializer.Serialize(this, ExportOptions);

    /// <summary>Saves the manifest as JSON.</summary>
    public async Task ExportAsync(string path, CancellationToken cancellationToken = default)
    {
        var dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(path, ToJson(), new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
    }

    private static readonly JsonSerializerOptions ExportOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };
}

/// <summary>Parsers for the manifest formats served by the CDN.</summary>
public static class ManifestParser
{
    /// <summary>Parses decrypted <c>game_files</c>: one JSON object per line with path, md5 and size.</summary>
    public static List<FileEntry> ParseGameFilesText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var list = new List<FileEntry>();
        var lineNo = 0;
        foreach (var raw in text.Split('\n'))
        {
            lineNo++;
            var line = raw.Trim().TrimEnd('\t', '\r');
            if (line.Length == 0) continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                list.Add(new FileEntry(
                    NormalizePath(root.GetProperty("path").GetString() ?? ""),
                    root.GetProperty("size").GetInt64(),
                    (root.GetProperty("md5").GetString() ?? "").ToLowerInvariant()));
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                throw new InvalidDataException($"game_files line {lineNo} is not a valid entry: {ex.Message}", ex);
            }
        }
        return list;
    }

    /// <summary>Decrypts and parses an encrypted <c>game_files</c> download.</summary>
    public static List<FileEntry> ParseEncryptedGameFiles(byte[] encrypted) =>
        ParseGameFilesText(Encoding.UTF8.GetString(ManifestCodecs.DecryptLauncherManifest(encrypted)));

    /// <summary>Parses a decoded resource index (<c>{"files":[{"name","size","md5"}...]}</c>).</summary>
    public static List<FileEntry> ParseResourceIndexJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Resource index has no files array.");
        var list = new List<FileEntry>();
        foreach (var f in files.EnumerateArray())
        {
            var name = f.GetProperty("name").GetString() ?? throw new InvalidDataException("Resource entry without name.");
            var md5 = f.TryGetProperty("md5", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString()! : "";
            int? type = f.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.Number ? t.GetInt32() : null;
            list.Add(new FileEntry(NormalizePath(name), f.GetProperty("size").GetInt64(), md5.ToLowerInvariant(), type));
        }
        return list;
    }

    /// <summary>Decodes and parses a downloaded resource index.</summary>
    public static List<FileEntry> ParseEncodedResourceIndex(byte[] encoded) =>
        ParseResourceIndexJson(Encoding.UTF8.GetString(ManifestCodecs.DecodeResourceIndex(encoded)));

    /// <summary>Decrypts and parses <c>verify_files</c>: an object mapping category to file entries.</summary>
    public static Dictionary<string, List<FileEntry>> ParseEncryptedVerifyFiles(byte[] encrypted) =>
        ParseVerifyFilesJson(Encoding.UTF8.GetString(ManifestCodecs.DecryptLauncherManifest(encrypted)));

    /// <summary>Parses decrypted <c>verify_files</c>.</summary>
    public static Dictionary<string, List<FileEntry>> ParseVerifyFilesJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        using var doc = JsonDocument.Parse(json.TrimEnd('\0', '\t', ' ', '\r', '\n'));
        var result = new Dictionary<string, List<FileEntry>>(StringComparer.Ordinal);
        foreach (var category in doc.RootElement.EnumerateObject())
        {
            if (category.Value.ValueKind != JsonValueKind.Array) continue;
            result[category.Name] = category.Value.EnumerateArray()
                .Select(e => new FileEntry(NormalizePath(e.GetProperty("path").GetString() ?? ""), e.GetProperty("size").GetInt64(),
                    (e.GetProperty("md5").GetString() ?? "").ToLowerInvariant()))
                .ToList();
        }
        return result;
    }

    /// <summary>Uses forward slashes and strips leading separators.</summary>
    public static string NormalizePath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path.Replace('\\', '/').TrimStart('/');
    }
}

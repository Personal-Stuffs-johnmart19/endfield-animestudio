using System.Text.Json;
using System.Text.Json.Serialization;

namespace AnimeStudio.Packages.Manifests;

/// <summary>Plain <c>patch.json</c> served next to a v2 patch: how each target file is produced.</summary>
public sealed class PatchInfoDocument
{
    /// <summary>Target version.</summary>
    [JsonPropertyName("version")] public string Version { get; set; } = "";
    /// <summary>Base path prefix for <see cref="PatchFile.Name"/> (empty in recent patches).</summary>
    [JsonPropertyName("vfs_base_path")] public string VfsBasePath { get; set; } = "";
    /// <summary>Schema version.</summary>
    [JsonPropertyName("schema_version")] public int? SchemaVersion { get; set; }
    /// <summary>Changed files.</summary>
    [JsonPropertyName("files")] public List<PatchFile> Files { get; set; } = [];

    /// <summary>Parses <c>patch.json</c>.</summary>
    public static PatchInfoDocument Parse(string json) =>
        JsonSerializer.Deserialize<PatchInfoDocument>(json, Api.ApiJson.Options) ?? throw new InvalidDataException("Empty patch.json");
}

/// <summary>How a file reaches its new content.</summary>
public enum PatchAction
{
    /// <summary>Nothing to do.</summary>
    None,
    /// <summary>New file copied from the patch archive (<c>local_path</c>).</summary>
    Add,
    /// <summary>Binary diff applied to a base file (<c>patch</c>).</summary>
    Diff,
}

/// <summary>A target file in <c>patch.json</c>.</summary>
public sealed class PatchFile
{
    /// <summary>Target path.</summary>
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    /// <summary>Target MD5.</summary>
    [JsonPropertyName("md5")] public string Md5 { get; set; } = "";
    /// <summary>Target size.</summary>
    [JsonPropertyName("size")] public long Size { get; set; }
    /// <summary>Diff type reported by the server (1 or 2).</summary>
    [JsonPropertyName("diffType")] public int DiffType { get; set; }
    /// <summary>Path of the new file inside the patch archive.</summary>
    [JsonPropertyName("local_path")] public string? LocalPath { get; set; }
    /// <summary>Binary diffs that produce the file.</summary>
    [JsonPropertyName("patch")] public List<PatchDelta>? Deltas { get; set; }

    /// <summary>Classification of this entry.</summary>
    [JsonIgnore] public PatchAction Action => Deltas is { Count: > 0 } ? PatchAction.Diff : LocalPath is { Length: > 0 } ? PatchAction.Add : PatchAction.None;
}

/// <summary>A binary diff from a base file.</summary>
public sealed class PatchDelta
{
    /// <summary>Base file path.</summary>
    [JsonPropertyName("base_file")] public string BaseFile { get; set; } = "";
    /// <summary>Base MD5.</summary>
    [JsonPropertyName("base_md5")] public string BaseMd5 { get; set; } = "";
    /// <summary>Base size.</summary>
    [JsonPropertyName("base_size")] public long BaseSize { get; set; }
    /// <summary>Diff path inside the patch archive.</summary>
    [JsonPropertyName("patch")] public string Patch { get; set; } = "";
    /// <summary>Diff size.</summary>
    [JsonPropertyName("patch_size")] public long PatchSize { get; set; }
}

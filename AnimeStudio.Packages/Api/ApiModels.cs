using System.Text.Json;
using System.Text.Json.Serialization;

namespace AnimeStudio.Packages.Api;

/// <summary>Response of <c>GET /api/game/get_latest</c>.</summary>
public sealed class GameLatestResponse
{
    /// <summary>Update action reported by the server (1 = install or update offered).</summary>
    [JsonPropertyName("action")] public int Action { get; set; }
    /// <summary>Latest version served.</summary>
    [JsonPropertyName("version")] public string Version { get; set; } = "";
    /// <summary>Echo of the <c>version</c> query parameter.</summary>
    [JsonPropertyName("request_version")] public string RequestVersion { get; set; } = "";
    /// <summary>Full package.</summary>
    [JsonPropertyName("pkg")] public PackageInfo? Package { get; set; }
    /// <summary>Additional packages (empty so far).</summary>
    [JsonPropertyName("other_pkgs")] public List<PackageInfo>? OtherPackages { get; set; }
    /// <summary>Patch from <see cref="RequestVersion"/> to <see cref="Version"/>, when served.</summary>
    [JsonPropertyName("patch")] public PatchPackage? Patch { get; set; }
    /// <summary>Pre-download patch, when served.</summary>
    [JsonPropertyName("pre_patch")] public JsonElement? PrePatch { get; set; }
    /// <summary>Server state flag.</summary>
    [JsonPropertyName("state")] public int State { get; set; }
    /// <summary>Launcher self-update action.</summary>
    [JsonPropertyName("launcher_action")] public int LauncherAction { get; set; }
    /// <summary>Client version string.</summary>
    [JsonPropertyName("client_version")] public string? ClientVersion { get; set; }
    /// <summary>Package splitting mode (-1 observed).</summary>
    [JsonPropertyName("package_splitting")] public int? PackageSplitting { get; set; }
}

/// <summary>One volume of a split archive.</summary>
public sealed class PackPart
{
    /// <summary>Download URL.</summary>
    [JsonPropertyName("url")] public string Url { get; set; } = "";
    /// <summary>MD5 of the volume.</summary>
    [JsonPropertyName("md5")] public string Md5 { get; set; } = "";
    /// <summary>Volume size in bytes.</summary>
    [JsonPropertyName("package_size")] public long Size { get; set; }

    /// <summary>File name taken from the URL path.</summary>
    [JsonIgnore] public string FileName => UrlTools.FileNameOf(Url);
}

/// <summary>Full game package (<c>pkg</c>).</summary>
public sealed class PackageInfo
{
    /// <summary>Split zip volumes (<c>.zip.001</c> and so on).</summary>
    [JsonPropertyName("packs")] public List<PackPart> Packs { get; set; } = [];
    /// <summary>Installed size in bytes.</summary>
    [JsonPropertyName("total_size")] public long TotalSize { get; set; }
    /// <summary>Base URL of the loose file tree; <c>{file_path}/game_files</c> is the encrypted manifest.</summary>
    [JsonPropertyName("file_path")] public string FilePath { get; set; } = "";
    /// <summary>Single-archive URL (empty for split packages).</summary>
    [JsonPropertyName("url")] public string Url { get; set; } = "";
    /// <summary>Single-archive MD5.</summary>
    [JsonPropertyName("md5")] public string Md5 { get; set; } = "";
    /// <summary>Single-archive size.</summary>
    [JsonPropertyName("package_size")] public long PackageSize { get; set; }
    /// <summary>File id.</summary>
    [JsonPropertyName("file_id")] public string? FileId { get; set; }
    /// <summary>Sub-channel echo.</summary>
    [JsonPropertyName("sub_channel")] public string? SubChannel { get; set; }
    /// <summary>MD5 of the encrypted <c>game_files</c> manifest.</summary>
    [JsonPropertyName("game_files_md5")] public string GameFilesMd5 { get; set; } = "";
    /// <summary>MD5 of a newer manifest, when present.</summary>
    [JsonPropertyName("new_game_files_md5")] public string? NewGameFilesMd5 { get; set; }
    /// <summary>Package type, e.g. <c>ALL_PACKAGE</c>.</summary>
    [JsonPropertyName("package_type")] public string? PackageType { get; set; }

    /// <summary>Sum of volume sizes.</summary>
    [JsonIgnore] public long DownloadSize => Packs.Count > 0 ? Packs.Sum(p => p.Size) : PackageSize;

    /// <summary>URL of the encrypted file manifest.</summary>
    [JsonIgnore] public string GameFilesUrl => UrlTools.Combine(UrlTools.WithoutQuery(FilePath), "game_files");
}

/// <summary>Patch package (<c>patch</c>).</summary>
public sealed class PatchPackage
{
    /// <summary>Base URL (host only for v2 patches).</summary>
    [JsonPropertyName("url")] public string Url { get; set; } = "";
    /// <summary>Single archive MD5 (empty for split patches).</summary>
    [JsonPropertyName("md5")] public string Md5 { get; set; } = "";
    /// <summary>Download size in bytes.</summary>
    [JsonPropertyName("package_size")] public long PackageSize { get; set; }
    /// <summary>Unpacked size in bytes.</summary>
    [JsonPropertyName("total_size")] public long TotalSize { get; set; }
    /// <summary>File id.</summary>
    [JsonPropertyName("file_id")] public string? FileId { get; set; }
    /// <summary>Split zip volumes.</summary>
    [JsonPropertyName("patches")] public List<PackPart> Parts { get; set; } = [];
    /// <summary>Plain JSON describing every patched or added file (<c>patch.json</c>).</summary>
    [JsonPropertyName("v2_patch_info_url")] public string? PatchInfoUrl { get; set; }
    /// <summary>Size of <c>patch.json</c>.</summary>
    [JsonPropertyName("v2_patch_info_size")] public long PatchInfoSize { get; set; }
    /// <summary>MD5 of <c>patch.json</c>.</summary>
    [JsonPropertyName("v2_patch_info_md5")] public string? PatchInfoMd5 { get; set; }
    /// <summary>Archive key served by the API alongside the patch volumes.</summary>
    [JsonPropertyName("cd_key")] public string? CdKey { get; set; }
    /// <summary>Encrypted per-category file list (<c>verify_files</c>).</summary>
    [JsonPropertyName("v2_verify_files_url")] public string? VerifyFilesUrl { get; set; }
    /// <summary>Size of <c>verify_files</c>.</summary>
    [JsonPropertyName("v2_verify_files_size")] public long VerifyFilesSize { get; set; }
    /// <summary>MD5 of <c>verify_files</c>.</summary>
    [JsonPropertyName("v2_verify_files_md5")] public string? VerifyFilesMd5 { get; set; }
    /// <summary>Categories in <c>verify_files</c> (move, patch).</summary>
    [JsonPropertyName("v2_verify_category_list")] public List<string>? VerifyCategories { get; set; }

    /// <summary>Total download size.</summary>
    [JsonIgnore] public long DownloadSize => Parts.Count > 0 ? Parts.Sum(p => p.Size) : PackageSize;
}

/// <summary>Response of <c>GET /api/game/get_latest_resources</c>.</summary>
public sealed class GameResourcesResponse
{
    /// <summary>Resource bundles (main, initial).</summary>
    [JsonPropertyName("resources")] public List<ResourceBundle> Resources { get; set; } = [];
    /// <summary>Opaque JSON config string.</summary>
    [JsonPropertyName("configs")] public string? Configs { get; set; }
    /// <summary>Combined resource version.</summary>
    [JsonPropertyName("res_version")] public string? ResVersion { get; set; }
    /// <summary>Patch index path (empty so far).</summary>
    [JsonPropertyName("patch_index_path")] public string? PatchIndexPath { get; set; }
    /// <summary>CDN domain.</summary>
    [JsonPropertyName("domain")] public string? Domain { get; set; }
}

/// <summary>One resource bundle root.</summary>
public sealed class ResourceBundle
{
    /// <summary>Bundle name (main or initial).</summary>
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    /// <summary>Resource version.</summary>
    [JsonPropertyName("version")] public string Version { get; set; } = "";
    /// <summary>Base URL; <c>{path}/index_{name}.json</c> is the obfuscated index.</summary>
    [JsonPropertyName("path")] public string Path { get; set; } = "";

    /// <summary>URL of the bundle index.</summary>
    [JsonIgnore] public string IndexUrl => UrlTools.Combine(Path, $"index_{Name}.json");
}

/// <summary>Shared serializer options.</summary>
public static class ApiJson
{
    /// <summary>Options that accept numbers written as strings, as the API does.</summary>
    public static JsonSerializerOptions Options { get; } = new()
    {
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
}

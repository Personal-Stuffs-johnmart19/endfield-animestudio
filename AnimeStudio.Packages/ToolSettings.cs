using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AnimeStudio.Packages;

/// <summary>
/// Per-user settings shared by the CLI and GUI, stored as JSON in the user's application data folder.
/// Nothing machine specific is compiled in: the download root, the game folder and extra protected folders
/// all come from here, from command-line options or from the <c>ENDFIELD_PACKAGES_ROOT</c> variable.
/// </summary>
public sealed class ToolSettings
{
    /// <summary>Download root, or null for the default.</summary>
    [JsonPropertyName("root")] public string? Root { get; set; }

    /// <summary>Last game folder used for install checks (read only; never written to).</summary>
    [JsonPropertyName("game")] public string? GameFolder { get; set; }

    /// <summary>Extra folders that downloads must never write into (for example the launcher folder).</summary>
    [JsonPropertyName("protected")] public List<string> ProtectedFolders { get; set; } = [];

    /// <summary>Preferred download concurrency (default 16).</summary>
    [JsonPropertyName("concurrency")] public int Concurrency { get; set; } = 16;

    /// <summary>Whether to verify MD5 checksums on downloads (default true).</summary>
    [JsonPropertyName("verify_md5")] public bool VerifyMd5 { get; set; } = true;

    /// <summary>Last selected channel key in the GUI.</summary>
    [JsonPropertyName("last_channel")] public string? LastChannel { get; set; }

    /// <summary>Last selected tab index in the GUI.</summary>
    [JsonPropertyName("last_tab")] public int LastTab { get; set; }

    /// <summary>Settings file location.</summary>
    public static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AnimeStudio", "packages.json");

    /// <summary>Settings file of the standalone Endfield Package Browser; read once when <see cref="FilePath"/> does not exist yet.</summary>
    private static string LegacyFilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EndfieldPackageBrowser", "settings.json");

    /// <summary>Effective download root: settings, then <c>ENDFIELD_PACKAGES_ROOT</c>, then a folder under local application data.</summary>
    public string EffectiveRoot =>
        !string.IsNullOrWhiteSpace(Root) ? Root
        : Environment.GetEnvironmentVariable("ENDFIELD_PACKAGES_ROOT") is { Length: > 0 } env ? env
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EndfieldPackages");

    /// <summary>Folders downloads must not write into: the configured game folder plus the extra list.</summary>
    public IReadOnlyList<string> EffectiveProtectedFolders =>
        ProtectedFolders.Concat(string.IsNullOrWhiteSpace(GameFolder) ? [] : [GameFolder]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Loads the settings, or defaults when the file is missing or unreadable.</summary>
    public static ToolSettings Load()
    {
        try
        {
            var path = File.Exists(FilePath) ? FilePath : LegacyFilePath;
            return File.Exists(path) ? JsonSerializer.Deserialize<ToolSettings>(File.ReadAllText(path)) ?? new ToolSettings() : new ToolSettings();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new ToolSettings();
        }
    }

    /// <summary>Saves the settings.</summary>
    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
    }

    /// <summary>True when a folder looks like an Endfield install (has a <c>*_Data</c> folder with StreamingAssets).</summary>
    public static bool LooksLikeGameFolder(string? folder) =>
        !string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder) &&
        Directory.EnumerateDirectories(folder, "*_Data").Any(d => Directory.Exists(Path.Combine(d, "StreamingAssets")));
}

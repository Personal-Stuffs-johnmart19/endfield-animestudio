using AnimeStudio.Packages.Download;

namespace AnimeStudio.Packages.Online;

/// <summary>
/// The game build being extracted: server (<c>global</c> or <c>cn</c>), platform (<c>pc</c> or <c>android</c>) and
/// game version (for example <c>1.7.2</c>). It selects the public launcher channel and CDN files of that exact build.
/// </summary>
public sealed record GameSource
{
    /// <summary>
    /// Server keys: every public launcher channel (<see cref="KnownChannels"/>): global, global-epic, global-gpg, cn and
    /// cn-bilibili. Their package and resource endpoints are public and unauthenticated.
    /// </summary>
    public static IReadOnlyList<string> Servers { get; } = KnownChannels.All.Select(c => c.Key).ToList();

    /// <summary>Platform keys.</summary>
    public static IReadOnlyList<string> Platforms { get; } = ["pc", "android"];

    /// <summary>Creates a validated source; keys are case-insensitive.</summary>
    public GameSource(string server, string platform, string version)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(platform);
        ArgumentNullException.ThrowIfNull(version);
        Server = Servers.FirstOrDefault(s => s.Equals(server.Trim(), StringComparison.OrdinalIgnoreCase))
                 ?? throw new ArgumentException($"Unknown server '{server}'. Use {string.Join(" or ", Servers)}.", nameof(server));
        Platform = Platforms.FirstOrDefault(p => p.Equals(platform.Trim(), StringComparison.OrdinalIgnoreCase))
                   ?? throw new ArgumentException($"Unknown platform '{platform}'. Use {string.Join(" or ", Platforms)}.", nameof(platform));
        Version = version.Trim();
        if (!IsVersion(Version))
            throw new ArgumentException($"'{version}' is not a game version such as 1.7.2.", nameof(version));
    }

    /// <summary>Server key.</summary>
    public string Server { get; }

    /// <summary>Platform key.</summary>
    public string Platform { get; }

    /// <summary>Game version.</summary>
    public string Version { get; }

    /// <summary>The official launcher channel of the server.</summary>
    public ChannelProfile Channel => KnownChannels.Get(Server);

    /// <summary>The platform name the resource endpoint expects.</summary>
    public string ResourcePlatform => Platform == "android" ? "Android" : "Windows";

    /// <summary>Whether the launcher serves the full install file list (only the PC build is distributed by the launcher).</summary>
    public bool HasPackageFiles => Platform == "pc";

    /// <summary>Display text, for example <c>global · pc · 1.7.2</c>.</summary>
    public override string ToString() => $"{Server} · {Platform} · {Version}";

    /// <summary>Default cache root for downloaded missing files: <c>{packages root}/missing-files</c>, outside any repository.</summary>
    public static string DefaultCacheRoot => Path.Combine(DownloadLayout.DefaultRoot, "missing-files");

    /// <summary>The cache folder of this source below <paramref name="cacheRoot"/>: <c>{root}/{server}/{platform}/{version}</c>.</summary>
    public string CacheFolder(string? cacheRoot = null) =>
        Path.Combine(Path.GetFullPath(cacheRoot ?? DefaultCacheRoot), DownloadLayout.Safe(Server), DownloadLayout.Safe(Platform), DownloadLayout.Safe(Version));

    /// <summary>Whether <paramref name="text"/> looks like a game version (two to four dot separated numbers).</summary>
    public static bool IsVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Split('.');
        return parts.Length is >= 2 and <= 4 && parts.All(p => p.Length is > 0 and <= 6 && p.All(char.IsAsciiDigit));
    }
}

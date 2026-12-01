namespace AnimeStudio.Packages;

/// <summary>Which launcher backend a channel belongs to.</summary>
public enum LauncherRegion
{
    /// <summary>Global (GRYPHLINK, launcher.gryphline.com).</summary>
    Global,
    /// <summary>Mainland China (Hypergryph, launcher.hypergryph.com).</summary>
    China,
}

/// <summary>
/// The public, unauthenticated identifiers the official launcher sends with
/// <c>/api/game/get_latest</c>. None of these values identify a user.
/// </summary>
/// <param name="Key">Stable short key used for folders and CLI arguments.</param>
/// <param name="DisplayName">Human readable name.</param>
/// <param name="Region">Launcher backend.</param>
/// <param name="GameAppCode">Game application code.</param>
/// <param name="LauncherAppCode">Launcher application code.</param>
/// <param name="Channel">Distribution channel.</param>
/// <param name="SubChannel">Distribution sub-channel.</param>
/// <param name="LauncherSubChannel">Launcher sub-channel.</param>
/// <param name="ArchiveDirectory">Folder name used by the public community API archive for this channel.</param>
public sealed record ChannelProfile(
    string Key,
    string DisplayName,
    LauncherRegion Region,
    string GameAppCode,
    string LauncherAppCode,
    int Channel,
    int SubChannel,
    int LauncherSubChannel,
    string ArchiveDirectory)
{
    /// <summary>API base for this channel's region.</summary>
    public Uri ApiBase => Region == LauncherRegion.China ? KnownChannels.ChinaApiBase : KnownChannels.GlobalApiBase;
}

/// <summary>Channels the launcher API is known to serve.</summary>
public static class KnownChannels
{
    /// <summary>Global launcher API root.</summary>
    public static readonly Uri GlobalApiBase = new("https://launcher.gryphline.com/api/");

    /// <summary>China launcher API root.</summary>
    public static readonly Uri ChinaApiBase = new("https://launcher.hypergryph.com/api/");

    private const string GlobalGame = "YDUTE5gscDZ229CW";
    private const string ChinaGame = "6LL0KJuqHBVz33WK";

    /// <summary>Global, official GRYPHLINK launcher.</summary>
    public static readonly ChannelProfile GlobalOfficial = new("global", "Global (official launcher)", LauncherRegion.Global, GlobalGame, "TiaytKBUIEdoEwRT", 6, 6, 6, "6");

    /// <summary>Global, Epic Games Store build.</summary>
    public static readonly ChannelProfile GlobalEpic = new("global-epic", "Global (Epic Games Store)", LauncherRegion.Global, GlobalGame, "BBWoqCzuZ2bZ1Dro", 6, 801, 801, "801");

    /// <summary>Global, Google Play Games for PC build.</summary>
    public static readonly ChannelProfile GlobalGooglePlay = new("global-gpg", "Global (Google Play Games PC)", LauncherRegion.Global, GlobalGame, "TiaytKBUIEdoEwRT", 6, 802, 802, "802");

    /// <summary>China, official Hypergryph launcher.</summary>
    public static readonly ChannelProfile ChinaOfficial = new("cn", "China (official launcher)", LauncherRegion.China, ChinaGame, "abYeZZ16BPluCFyT", 1, 1, 1, "1");

    /// <summary>China, Bilibili channel.</summary>
    public static readonly ChannelProfile ChinaBilibili = new("cn-bilibili", "China (Bilibili)", LauncherRegion.China, ChinaGame, "abYeZZ16BPluCFyT", 2, 2, 2, "2");

    /// <summary>All known channels.</summary>
    public static IReadOnlyList<ChannelProfile> All { get; } = [GlobalOfficial, GlobalEpic, GlobalGooglePlay, ChinaOfficial, ChinaBilibili];

    /// <summary>Find a channel by its key (case-insensitive).</summary>
    public static ChannelProfile Get(string key) =>
        All.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException($"Unknown channel '{key}'. Known: {string.Join(", ", All.Select(c => c.Key))}", nameof(key));
}

/// <summary>Resource platforms served by <c>/api/game/get_latest_resources</c>.</summary>
public static class ResourcePlatforms
{
    /// <summary>Platforms observed to return resource lists.</summary>
    public static IReadOnlyList<string> All { get; } = ["Windows", "Android", "iOS", "PlayStation"];
}

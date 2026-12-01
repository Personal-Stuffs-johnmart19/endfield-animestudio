using System.Globalization;

namespace AnimeStudio.Packages.Manifests;

/// <summary>Broad grouping of VFS block types.</summary>
public enum VfsGroup
{
    /// <summary>Required base content.</summary>
    Core,
    /// <summary>Voice-over audio of one language.</summary>
    Voice,
    /// <summary>Lip-sync data of one language.</summary>
    Lipsync,
    /// <summary>Video (CG, cutscenes).</summary>
    Video,
    /// <summary>Audit (review-build) content.</summary>
    Audit,
    /// <summary>Hotfix payloads (iFix, hotfix audio, Lua).</summary>
    Hotfix,
    /// <summary>Type not known to this tool.</summary>
    Unknown,
}

/// <summary>
/// Names of the VFS block types carried in the <c>type</c> field of resource indexes. The numbers are the
/// game's own block type ids, cross-checked against the block folders seen in live indexes.
/// </summary>
public static class VfsCategories
{
    private static readonly Dictionary<int, (string Name, VfsGroup Group, string? Language)> Types = new()
    {
        [1] = ("initial-audio", VfsGroup.Core, null),
        [2] = ("initial-bundle", VfsGroup.Core, null),
        [3] = ("initial-extend-data", VfsGroup.Core, null),
        [4] = ("bundle-manifest", VfsGroup.Core, null),
        [5] = ("ifix-patch", VfsGroup.Hotfix, null),
        [6] = ("audit-streaming", VfsGroup.Audit, null),
        [7] = ("audit-dynamic-streaming", VfsGroup.Audit, null),
        [8] = ("audit-iv", VfsGroup.Audit, null),
        [9] = ("audit-audio", VfsGroup.Audit, null),
        [10] = ("audit-video", VfsGroup.Audit, null),
        [11] = ("bundle", VfsGroup.Core, null),
        [12] = ("audio", VfsGroup.Core, null),
        [13] = ("video", VfsGroup.Video, null),
        [14] = ("iv", VfsGroup.Core, null),
        [15] = ("streaming", VfsGroup.Core, null),
        [16] = ("dynamic-streaming", VfsGroup.Core, null),
        [17] = ("lua", VfsGroup.Hotfix, null),
        [18] = ("table", VfsGroup.Core, null),
        [19] = ("json-data", VfsGroup.Core, null),
        [20] = ("extend-data", VfsGroup.Core, null),
        [21] = ("hotfix-audio", VfsGroup.Hotfix, null),
        [22] = ("terrain", VfsGroup.Core, null),
        [101] = ("voice-chinese", VfsGroup.Voice, "Chinese"),
        [102] = ("voice-english", VfsGroup.Voice, "English"),
        [103] = ("voice-japanese", VfsGroup.Voice, "Japanese"),
        [104] = ("voice-korean", VfsGroup.Voice, "Korean"),
        [105] = ("lipsync-chinese", VfsGroup.Lipsync, "Chinese"),
        [106] = ("lipsync-english", VfsGroup.Lipsync, "English"),
        [107] = ("lipsync-japanese", VfsGroup.Lipsync, "Japanese"),
        [108] = ("lipsync-korean", VfsGroup.Lipsync, "Korean"),
    };

    /// <summary>Category name of a block type, e.g. <c>voice-japanese</c>; unknown types become <c>type-N</c>.</summary>
    public static string Name(int type) => Types.TryGetValue(type, out var t) ? t.Name : "type-" + type.ToString(CultureInfo.InvariantCulture);

    /// <summary>Group of a block type.</summary>
    public static VfsGroup Group(int type) => Types.TryGetValue(type, out var t) ? t.Group : VfsGroup.Unknown;

    /// <summary>Voice or lip-sync language, when the type is language specific.</summary>
    public static string? Language(int type) => Types.TryGetValue(type, out var t) ? t.Language : null;

    /// <summary>Category of a resource entry, or "untyped" when the index has no type.</summary>
    public static string Of(FileEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Type is { } t ? Name(t) : "untyped";
    }
}

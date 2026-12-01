namespace AnimeStudio.Packages;

/// <summary>Small URL helpers.</summary>
public static class UrlTools
{
    /// <summary>Joins a base URL and a relative, slash separated path, escaping each segment.</summary>
    public static string Combine(string baseUrl, string relativePath)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        ArgumentNullException.ThrowIfNull(relativePath);
        var segments = relativePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.EscapeDataString);
        return baseUrl.TrimEnd('/') + "/" + string.Join('/', segments);
    }

    /// <summary>Last path segment of a URL, without query.</summary>
    public static string FileNameOf(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        var path = WithoutQuery(url);
        var slash = path.LastIndexOf('/');
        return Uri.UnescapeDataString(slash >= 0 ? path[(slash + 1)..] : path);
    }

    /// <summary>Removes query strings (signed auth keys) so URLs can be compared and stored.</summary>
    public static string WithoutQuery(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        var q = url.IndexOfAny(['?', '#']);
        return q >= 0 ? url[..q] : url;
    }

    /// <summary>Extracts the random suffix of a versioned folder such as <c>1.7.2_XXXX</c> in a file_path.</summary>
    public static string? VersionFolderSuffix(string filePath, string version)
    {
        ArgumentNullException.ThrowIfNull(filePath);
        ArgumentNullException.ThrowIfNull(version);
        foreach (var seg in WithoutQuery(filePath).Split('/'))
        {
            if (seg.StartsWith(version + "_", StringComparison.Ordinal)) return seg[(version.Length + 1)..];
        }
        return null;
    }

    /// <summary>Major.minor of a version string (1.7 for 1.7.2).</summary>
    public static string MajorMinor(string version)
    {
        ArgumentNullException.ThrowIfNull(version);
        var parts = version.Split('.');
        return parts.Length >= 2 ? parts[0] + "." + parts[1] : version;
    }

    /// <summary>Platform folder in a CDN package path (Windows, Android ...), if present.</summary>
    public static string PlatformOf(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        foreach (var p in ResourcePlatforms.All)
        {
            if (url.Contains("/" + p + "/", StringComparison.Ordinal)) return p;
        }
        return "Windows";
    }
}

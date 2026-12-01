using AnimeStudio.Packages.Api;

namespace AnimeStudio.Packages.History;

/// <summary>Checks with HEAD requests (no body download) whether the CDN still serves an entry.</summary>
public sealed class AvailabilityChecker(LauncherApiClient api, int maxConcurrency = 4)
{
    /// <summary>Checks every volume and the per-file manifest of one entry.</summary>
    public async Task<AvailabilityStatus> CheckAsync(VersionIndexEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        using var gate = new SemaphoreSlim(Math.Max(1, maxConcurrency));
        var tasks = entry.Parts.Select(async p =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try { return (Part: p, Head: await api.HeadAsync(p.Url, cancellationToken).ConfigureAwait(false)); }
            finally { gate.Release(); }
        }).ToList();
        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        var status = new AvailabilityStatus { CheckedAt = DateTimeOffset.UtcNow, PartsChecked = results.Length };
        foreach (var (part, head) in results)
        {
            var sizeOk = head.ContentLength is null || part.Size <= 0 || head.ContentLength == part.Size;
            if (head.Ok && sizeOk) status.PartsOk++;
            else status.Note ??= head.Ok
                ? $"size {head.ContentLength} != {part.Size} on {part.FileName}"
                : $"{(head.Status is { } s ? ((int)s).ToString(System.Globalization.CultureInfo.InvariantCulture) : head.Error)} on {part.FileName}";
        }
        var manifestUrl = entry.Kind == PackageKind.Full && entry.FilePath is { Length: > 0 } fp
            ? UrlTools.Combine(UrlTools.WithoutQuery(fp), "game_files")
            : entry.PatchInfoUrl;
        if (!string.IsNullOrEmpty(manifestUrl))
            status.ManifestOk = (await api.HeadAsync(manifestUrl, cancellationToken).ConfigureAwait(false)).Ok;
        status.Available = status.PartsChecked > 0 && status.PartsOk == status.PartsChecked;
        if (entry.SignedUrls && !status.Available) status.Note = (status.Note ?? "") + " (signed URL; only a fresh API response can renew it)";
        entry.Availability = status;
        return status;
    }

    /// <summary>Checks many entries one after another (each with bounded parallel HEADs).</summary>
    public async Task CheckAllAsync(IEnumerable<VersionIndexEntry> entries, IProgress<VersionIndexEntry>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        foreach (var e in entries)
        {
            await CheckAsync(e, cancellationToken).ConfigureAwait(false);
            progress?.Report(e);
        }
    }
}

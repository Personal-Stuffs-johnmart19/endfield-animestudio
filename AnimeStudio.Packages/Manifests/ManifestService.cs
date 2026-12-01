using System.Text;
using System.Text.Json;
using AnimeStudio.Packages.Api;
using AnimeStudio.Packages.Cache;

namespace AnimeStudio.Packages.Manifests;

/// <summary>Fetches and decodes the manifests referenced by API responses, with optional SQLite caching.</summary>
public sealed class ManifestService(LauncherApiClient api, CacheStore? cache = null)
{
    /// <summary>Loads the per-file manifest of a full package (<c>{file_path}/game_files</c>), checking its MD5.</summary>
    public async Task<FileManifest> LoadGameFilesAsync(string version, string filePath, string? gameFilesMd5, CancellationToken cancellationToken = default, bool forceRefresh = false)
    {
        ArgumentNullException.ThrowIfNull(filePath);
        var basePath = UrlTools.WithoutQuery(filePath);
        var cacheKey = $"game_files|{basePath}|{gameFilesMd5 ?? ""}";
        if (!forceRefresh && cache?.TryGetManifest(cacheKey) is { } hit) return hit;

        var bytes = await api.GetBytesAsync(new Uri(UrlTools.Combine(basePath, "game_files")), gameFilesMd5, cancellationToken).ConfigureAwait(false);
        var manifest = new FileManifest(ManifestKind.GameFiles, version, basePath, ManifestParser.ParseEncryptedGameFiles(bytes));
        cache?.PutManifest(cacheKey, manifest, gameFilesMd5);
        return manifest;
    }

    /// <summary>Loads the per-file manifest of a package from an API response.</summary>
    public Task<FileManifest> LoadGameFilesAsync(GameLatestResponse latest, CancellationToken cancellationToken = default, bool forceRefresh = false)
    {
        ArgumentNullException.ThrowIfNull(latest);
        var pkg = latest.Package ?? throw new LauncherApiException("Response has no package");
        return LoadGameFilesAsync(latest.Version, pkg.FilePath, pkg.GameFilesMd5, cancellationToken, forceRefresh);
    }

    /// <summary>Loads a resource bundle index.</summary>
    public async Task<FileManifest> LoadResourceIndexAsync(ResourceBundle bundle, CancellationToken cancellationToken = default, bool forceRefresh = false)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        var cacheKey = $"resource_index|{UrlTools.WithoutQuery(bundle.IndexUrl)}|{bundle.Version}";
        if (!forceRefresh && cache?.TryGetManifest(cacheKey) is { } hit) return hit;

        var bytes = await api.GetBytesAsync(new Uri(bundle.IndexUrl), null, cancellationToken).ConfigureAwait(false);
        var manifest = new FileManifest(ManifestKind.ResourceIndex, bundle.Version, bundle.Path, ManifestParser.ParseEncodedResourceIndex(bytes)) { Name = bundle.Name };
        cache?.PutManifest(cacheKey, manifest);
        return manifest;
    }

    /// <summary>Loads the plain <c>patch.json</c> of a v2 patch.</summary>
    public async Task<PatchInfoDocument> LoadPatchInfoAsync(PatchPackage patch, CancellationToken cancellationToken = default, bool forceRefresh = false)
    {
        ArgumentNullException.ThrowIfNull(patch);
        if (string.IsNullOrEmpty(patch.PatchInfoUrl)) throw new LauncherApiException("Patch has no v2_patch_info_url");
        var baseUrl = UrlTools.WithoutQuery(patch.PatchInfoUrl);
        var cacheKey = $"patch_info|{baseUrl}|{patch.PatchInfoMd5 ?? ""}";
        if (!forceRefresh && cache?.TryGetJsonPayload(cacheKey) is { } cachedJson)
            return PatchInfoDocument.Parse(cachedJson);

        var bytes = await api.GetBytesAsync(new Uri(patch.PatchInfoUrl), patch.PatchInfoMd5, cancellationToken).ConfigureAwait(false);
        var json = Encoding.UTF8.GetString(bytes);
        cache?.PutJsonPayload(cacheKey, "PatchInfo", "", baseUrl, patch.PatchInfoMd5, json);
        return PatchInfoDocument.Parse(json);
    }

    /// <summary>Loads and decrypts <c>verify_files</c> of a v2 patch.</summary>
    public async Task<Dictionary<string, List<FileEntry>>> LoadVerifyFilesAsync(PatchPackage patch, CancellationToken cancellationToken = default, bool forceRefresh = false)
    {
        ArgumentNullException.ThrowIfNull(patch);
        if (string.IsNullOrEmpty(patch.VerifyFilesUrl)) throw new LauncherApiException("Patch has no v2_verify_files_url");
        var baseUrl = UrlTools.WithoutQuery(patch.VerifyFilesUrl);
        var cacheKey = $"verify_files|{baseUrl}|{patch.VerifyFilesMd5 ?? ""}";
        if (!forceRefresh && cache?.TryGetJsonPayload(cacheKey) is { } cachedJson)
        {
            var cached = JsonSerializer.Deserialize<Dictionary<string, List<FileEntry>>>(cachedJson, ApiJson.Options);
            if (cached is not null) return cached;
        }

        var bytes = await api.GetBytesAsync(new Uri(patch.VerifyFilesUrl), patch.VerifyFilesMd5, cancellationToken).ConfigureAwait(false);
        var parsed = ManifestParser.ParseEncryptedVerifyFiles(bytes);
        cache?.PutJsonPayload(cacheKey, "VerifyFiles", "", baseUrl, patch.VerifyFilesMd5, JsonSerializer.Serialize(parsed, ApiJson.Options));
        return parsed;
    }
}

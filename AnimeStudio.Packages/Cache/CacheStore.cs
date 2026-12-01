using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using AnimeStudio.Packages.Api;
using AnimeStudio.Packages.Catalogue;
using AnimeStudio.Packages.History;
using AnimeStudio.Packages.Manifests;
using Microsoft.Data.Sqlite;

namespace AnimeStudio.Packages.Cache;

/// <summary>Filter for querying catalogue items from <see cref="CacheStore"/>.</summary>
public sealed class CatalogueQuery
{
    /// <summary>Optional source filter (exact match).</summary>
    public string? Source { get; init; }
    /// <summary>Optional local state filter.</summary>
    public LocalState? LocalState { get; init; }
    /// <summary>Only items whose remote check failed.</summary>
    public bool UnavailableOnly { get; init; }
    /// <summary>Case-insensitive substring match against source/path.</summary>
    public string? Search { get; init; }
    /// <summary>Extensions (with or without leading dot).</summary>
    public IReadOnlyList<string> Extensions { get; init; } = [];
    /// <summary>Optional folder prefix (source/folder/...) to filter by.</summary>
    public string? PathPrefix { get; init; }
    /// <summary>Maximum number of rows to return (0 or negative means no limit).</summary>
    public int Limit { get; init; }
}

/// <summary>Result of a catalogue query.</summary>
public sealed record CatalogueQueryResult(
    List<CatalogueItem> Items,
    int TotalMatched,
    long TotalMatchedBytes,
    int TotalInCatalogue,
    string? RunId,
    DateTimeOffset? CrawledAt);

/// <summary>Metadata for a stored API/server JSON snapshot.</summary>
public sealed record SnapshotSummary(string Key, string Source, string Path, string Url, long Size, DateTimeOffset CapturedAt);

/// <summary>Summary counts for the local cache database.</summary>
public sealed record CacheStats(
    int CatalogueItems,
    int VersionEntries,
    int CachedManifests,
    long DatabaseBytes,
    string? CatalogueRunId,
    DateTimeOffset? CatalogueCrawledAt,
    int Snapshots = 0);

/// <summary>
/// Local SQLite database caching the catalogue, version index, decoded manifests and install scans
/// so the CLI and GUI load instantly on relaunch and filter large catalogues without re-parsing JSON.
/// </summary>
public sealed class CacheStore : IDisposable
{
    private const int SchemaVersion = 1;
    private readonly string _dbPath;
    private readonly string _connectionString;
    private readonly object _writeLock = new();

    /// <summary>Default database path under a download root.</summary>
    public static string DefaultPath(string root)
    {
        ArgumentNullException.ThrowIfNull(root);
        return Path.Combine(root, "cache", "endfield-cache.db");
    }

    /// <summary>Opens or creates the SQLite cache database at <paramref name="dbPath"/>.</summary>
    public CacheStore(string dbPath)
    {
        ArgumentNullException.ThrowIfNull(dbPath);
        _dbPath = Path.GetFullPath(dbPath);
        Directory.CreateDirectory(Path.GetDirectoryName(_dbPath)!);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = true,
            DefaultTimeout = 15,
        }.ToString();
        EnsureSchema();
    }

    /// <summary>Database file path.</summary>
    public string DatabasePath => _dbPath;

    private SqliteConnection OpenConnection()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA temp_store=MEMORY; PRAGMA busy_timeout=5000;";
        pragma.ExecuteNonQuery();
        return conn;
    }

    private void EnsureSchema()
    {
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS meta (
                    key TEXT PRIMARY KEY,
                    value TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS catalogue_sources (
                    source TEXT PRIMARY KEY,
                    items INTEGER NOT NULL,
                    bytes INTEGER NOT NULL,
                    available INTEGER NOT NULL,
                    checked INTEGER NOT NULL,
                    available_bytes INTEGER NOT NULL,
                    notes_json TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS catalogue_items (
                    key TEXT PRIMARY KEY,
                    source TEXT NOT NULL,
                    path TEXT NOT NULL,
                    full_path TEXT NOT NULL,
                    url TEXT NOT NULL,
                    kind INTEGER NOT NULL,
                    size INTEGER,
                    md5 TEXT,
                    note TEXT,
                    check_status INTEGER,
                    check_size INTEGER,
                    check_etag TEXT,
                    check_ok INTEGER,
                    check_md5_matches INTEGER,
                    check_error TEXT,
                    check_at TEXT,
                    local_state INTEGER,
                    ext TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_cat_source_path ON catalogue_items (source, path);
                CREATE INDEX IF NOT EXISTS idx_cat_full_path ON catalogue_items (full_path);
                CREATE INDEX IF NOT EXISTS idx_cat_local ON catalogue_items (local_state);
                CREATE INDEX IF NOT EXISTS idx_cat_ext ON catalogue_items (ext);
                CREATE INDEX IF NOT EXISTS idx_cat_check_ok ON catalogue_items (check_ok);

                CREATE TABLE IF NOT EXISTS version_entries (
                    id TEXT PRIMARY KEY,
                    channel TEXT NOT NULL,
                    kind INTEGER NOT NULL,
                    version TEXT NOT NULL,
                    from_version TEXT,
                    platform TEXT NOT NULL,
                    json TEXT NOT NULL,
                    updated_at TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_ver_channel ON version_entries (channel);

                CREATE TABLE IF NOT EXISTS manifest_cache (
                    cache_key TEXT PRIMARY KEY,
                    kind TEXT NOT NULL,
                    version TEXT NOT NULL,
                    name TEXT,
                    base_url TEXT NOT NULL,
                    md5 TEXT,
                    payload BLOB NOT NULL,
                    file_count INTEGER NOT NULL,
                    total_size INTEGER NOT NULL,
                    cached_at TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS install_scans (
                    scan_key TEXT PRIMARY KEY,
                    payload_json TEXT NOT NULL,
                    scanned_at TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS api_snapshots (
                    key TEXT PRIMARY KEY,
                    source TEXT NOT NULL,
                    path TEXT NOT NULL,
                    url TEXT NOT NULL,
                    size INTEGER NOT NULL,
                    payload BLOB NOT NULL,
                    captured_at TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_snap_source_path ON api_snapshots (source, path);
                """;
            cmd.ExecuteNonQuery();
            SetMeta(conn, "schema_version", SchemaVersion.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static string? GetMeta(SqliteConnection conn, string key)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value FROM meta WHERE key = $k;";
        cmd.Parameters.AddWithValue("$k", key);
        return cmd.ExecuteScalar() as string;
    }

    private static void SetMeta(SqliteConnection conn, string key, string value, SqliteTransaction? tx = null)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO meta (key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value;";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    }

    // ---------------- catalogue ----------------

    /// <summary>Replaces the stored catalogue with <paramref name="doc"/> in a single transaction.</summary>
    public void SaveCatalogue(CatalogueDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();

            using (var clear = conn.CreateCommand())
            {
                clear.Transaction = tx;
                clear.CommandText = "DELETE FROM catalogue_items; DELETE FROM catalogue_sources;";
                clear.ExecuteNonQuery();
            }

            using (var srcCmd = conn.CreateCommand())
            {
                srcCmd.Transaction = tx;
                srcCmd.CommandText = """
                    INSERT INTO catalogue_sources (source, items, bytes, available, checked, available_bytes, notes_json)
                    VALUES ($source, $items, $bytes, $available, $checked, $available_bytes, $notes);
                    """;
                var pSource = srcCmd.Parameters.Add("$source", SqliteType.Text);
                var pItems = srcCmd.Parameters.Add("$items", SqliteType.Integer);
                var pBytes = srcCmd.Parameters.Add("$bytes", SqliteType.Integer);
                var pAvail = srcCmd.Parameters.Add("$available", SqliteType.Integer);
                var pChecked = srcCmd.Parameters.Add("$checked", SqliteType.Integer);
                var pAvailBytes = srcCmd.Parameters.Add("$available_bytes", SqliteType.Integer);
                var pNotes = srcCmd.Parameters.Add("$notes", SqliteType.Text);
                srcCmd.Prepare();

                foreach (var s in doc.Sources)
                {
                    pSource.Value = s.Source;
                    pItems.Value = s.Items;
                    pBytes.Value = s.Bytes;
                    pAvail.Value = s.Available;
                    pChecked.Value = s.Checked;
                    pAvailBytes.Value = s.AvailableBytes;
                    pNotes.Value = JsonSerializer.Serialize(s.Notes);
                    srcCmd.ExecuteNonQuery();
                }
            }

            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT OR REPLACE INTO catalogue_items
                    (key, source, path, full_path, url, kind, size, md5, note,
                     check_status, check_size, check_etag, check_ok, check_md5_matches, check_error, check_at,
                     local_state, ext)
                    VALUES
                    ($key, $source, $path, $full_path, $url, $kind, $size, $md5, $note,
                     $c_status, $c_size, $c_etag, $c_ok, $c_md5, $c_err, $c_at,
                     $local, $ext);
                    """;
                var pKey = cmd.Parameters.Add("$key", SqliteType.Text);
                var pSource = cmd.Parameters.Add("$source", SqliteType.Text);
                var pPath = cmd.Parameters.Add("$path", SqliteType.Text);
                var pFullPath = cmd.Parameters.Add("$full_path", SqliteType.Text);
                var pUrl = cmd.Parameters.Add("$url", SqliteType.Text);
                var pKind = cmd.Parameters.Add("$kind", SqliteType.Integer);
                var pSize = cmd.Parameters.Add("$size", SqliteType.Integer);
                var pMd5 = cmd.Parameters.Add("$md5", SqliteType.Text);
                var pNote = cmd.Parameters.Add("$note", SqliteType.Text);
                var pCStatus = cmd.Parameters.Add("$c_status", SqliteType.Integer);
                var pCSize = cmd.Parameters.Add("$c_size", SqliteType.Integer);
                var pCEtag = cmd.Parameters.Add("$c_etag", SqliteType.Text);
                var pCOk = cmd.Parameters.Add("$c_ok", SqliteType.Integer);
                var pCMd5 = cmd.Parameters.Add("$c_md5", SqliteType.Integer);
                var pCErr = cmd.Parameters.Add("$c_err", SqliteType.Text);
                var pCAt = cmd.Parameters.Add("$c_at", SqliteType.Text);
                var pLocal = cmd.Parameters.Add("$local", SqliteType.Integer);
                var pExt = cmd.Parameters.Add("$ext", SqliteType.Text);
                cmd.Prepare();

                foreach (var i in doc.Items)
                {
                    var fullPath = i.Source + "/" + i.Path;
                    pKey.Value = i.Key;
                    pSource.Value = i.Source;
                    pPath.Value = i.Path;
                    pFullPath.Value = fullPath;
                    pUrl.Value = i.Url;
                    pKind.Value = (int)i.Kind;
                    pSize.Value = (object?)i.Size ?? DBNull.Value;
                    pMd5.Value = (object?)i.Md5 ?? DBNull.Value;
                    pNote.Value = (object?)i.Note ?? DBNull.Value;
                    if (i.Check is { } c)
                    {
                        pCStatus.Value = (object?)c.Status ?? DBNull.Value;
                        pCSize.Value = (object?)c.Size ?? DBNull.Value;
                        pCEtag.Value = (object?)c.ETag ?? DBNull.Value;
                        pCOk.Value = c.Ok ? 1 : 0;
                        pCMd5.Value = c.Md5MatchesETag is { } m ? (m ? 1 : 0) : DBNull.Value;
                        pCErr.Value = (object?)c.Error ?? DBNull.Value;
                        pCAt.Value = c.At.ToString("O", CultureInfo.InvariantCulture);
                    }
                    else
                    {
                        pCStatus.Value = DBNull.Value;
                        pCSize.Value = DBNull.Value;
                        pCEtag.Value = DBNull.Value;
                        pCOk.Value = DBNull.Value;
                        pCMd5.Value = DBNull.Value;
                        pCErr.Value = DBNull.Value;
                        pCAt.Value = DBNull.Value;
                    }
                    pLocal.Value = i.Local is { } l ? (int)l : DBNull.Value;
                    pExt.Value = ExtractExtension(i.Path);
                    cmd.ExecuteNonQuery();
                }
            }

            SetMeta(conn, "catalogue_run_id", doc.RunId, tx);
            SetMeta(conn, "catalogue_crawled_at", doc.CrawledAt.ToString("O", CultureInfo.InvariantCulture), tx);
            SetMeta(conn, "catalogue_complete", doc.Complete ? "1" : "0", tx);
            tx.Commit();
        }
    }

    /// <summary>Imports <paramref name="jsonPath"/> into SQLite if it exists and is newer than what is cached.</summary>
    public async Task<bool> ImportCatalogueJsonIfNewerAsync(string jsonPath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(jsonPath)) return false;
        var fileWriteUtc = File.GetLastWriteTimeUtc(jsonPath).ToString("O", CultureInfo.InvariantCulture);
        using (var conn = OpenConnection())
        {
            var cachedMtime = GetMeta(conn, "catalogue_json_mtime");
            var hasItems = ScalarInt(conn, "SELECT COUNT(1) FROM catalogue_items;") > 0;
            if (hasItems && string.Equals(cachedMtime, fileWriteUtc, StringComparison.Ordinal)) return false;
        }
        var doc = await CatalogueDocument.LoadAsync(jsonPath, cancellationToken).ConfigureAwait(false);
        if (doc is null) return false;
        SaveCatalogue(doc);
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            SetMeta(conn, "catalogue_json_mtime", fileWriteUtc);
        }
        return true;
    }

    /// <summary>Queries catalogue items using indexed SQL filters.</summary>
    public CatalogueQueryResult QueryCatalogue(CatalogueQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        using var conn = OpenConnection();
        var runId = GetMeta(conn, "catalogue_run_id");
        DateTimeOffset? crawledAt = DateTimeOffset.TryParse(GetMeta(conn, "catalogue_crawled_at"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt) ? dt : null;
        var totalInCat = ScalarInt(conn, "SELECT COUNT(1) FROM catalogue_items;");
        if (totalInCat == 0)
            return new CatalogueQueryResult([], 0, 0, 0, runId, crawledAt);

        var where = new List<string>();
        var parameters = new List<(string Name, object Value)>();
        if (!string.IsNullOrWhiteSpace(query.Source))
        {
            where.Add("source = $source");
            parameters.Add(("$source", query.Source));
        }
        if (query.LocalState is { } ls)
        {
            where.Add("local_state = $local");
            parameters.Add(("$local", (int)ls));
        }
        if (query.UnavailableOnly)
            where.Add("check_ok = 0");
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            where.Add("instr(lower(full_path), lower($search)) > 0");
            parameters.Add(("$search", query.Search.Trim()));
        }
        if (!string.IsNullOrWhiteSpace(query.PathPrefix))
        {
            var prefix = query.PathPrefix.TrimEnd('/') + "/";
            where.Add("full_path >= $p_lo AND full_path < $p_hi");
            parameters.Add(("$p_lo", prefix));
            parameters.Add(("$p_hi", prefix[..^1] + (char)('/' + 1)));
        }
        if (query.Extensions.Count > 0)
        {
            var exts = query.Extensions.Select(e => e.StartsWith('.') ? e.ToLowerInvariant() : "." + e.ToLowerInvariant()).Distinct(StringComparer.Ordinal).ToList();
            var placeholders = new List<string>(exts.Count);
            for (var i = 0; i < exts.Count; i++)
            {
                var pName = "$ext" + i.ToString(CultureInfo.InvariantCulture);
                placeholders.Add(pName);
                parameters.Add((pName, exts[i]));
            }
            where.Add($"ext IN ({string.Join(',', placeholders)})");
        }

        var whereSql = where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "";

        int totalMatched;
        long totalMatchedBytes;
        using (var agg = conn.CreateCommand())
        {
            agg.CommandText = "SELECT COUNT(1), COALESCE(SUM(COALESCE(size, check_size, 0)), 0) FROM catalogue_items" + whereSql + ";";
            foreach (var (name, value) in parameters) agg.Parameters.AddWithValue(name, value);
            using var r = agg.ExecuteReader();
            r.Read();
            totalMatched = r.GetInt32(0);
            totalMatchedBytes = r.GetInt64(1);
        }

        var items = new List<CatalogueItem>(query.Limit > 0 ? Math.Min(query.Limit, totalMatched) : totalMatched);
        using (var sel = conn.CreateCommand())
        {
            var limitSql = query.Limit > 0 ? $" LIMIT {query.Limit.ToString(CultureInfo.InvariantCulture)}" : "";
            sel.CommandText = """
                SELECT source, path, url, kind, size, md5, note,
                       check_status, check_size, check_etag, check_ok, check_md5_matches, check_error, check_at,
                       local_state
                FROM catalogue_items
                """ + whereSql + " ORDER BY source, path" + limitSql + ";";
            foreach (var (name, value) in parameters) sel.Parameters.AddWithValue(name, value);
            using var r = sel.ExecuteReader();
            while (r.Read())
            {
                ItemCheck? check = null;
                if (!r.IsDBNull(10))
                {
                    check = new ItemCheck
                    {
                        Status = r.IsDBNull(7) ? null : r.GetInt32(7),
                        Size = r.IsDBNull(8) ? null : r.GetInt64(8),
                        ETag = r.IsDBNull(9) ? null : r.GetString(9),
                        Ok = r.GetInt32(10) != 0,
                        Md5MatchesETag = r.IsDBNull(11) ? null : r.GetInt32(11) != 0,
                        Error = r.IsDBNull(12) ? null : r.GetString(12),
                        At = !r.IsDBNull(13) && DateTimeOffset.TryParse(r.GetString(13), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at) ? at : DateTimeOffset.MinValue,
                    };
                }
                items.Add(new CatalogueItem
                {
                    Source = r.GetString(0),
                    Path = r.GetString(1),
                    Url = r.GetString(2),
                    Kind = (ItemKind)r.GetInt32(3),
                    Size = r.IsDBNull(4) ? null : r.GetInt64(4),
                    Md5 = r.IsDBNull(5) ? null : r.GetString(5),
                    Note = r.IsDBNull(6) ? null : r.GetString(6),
                    Check = check,
                    Local = r.IsDBNull(14) ? null : (LocalState)r.GetInt32(14),
                });
            }
        }

        return new CatalogueQueryResult(items, totalMatched, totalMatchedBytes, totalInCat, runId, crawledAt);
    }

    /// <summary>Updates local states for specific catalogue keys (for example right after downloads finish).</summary>
    public void UpdateCatalogueLocalStates(IEnumerable<(string Key, LocalState State)> updates)
    {
        ArgumentNullException.ThrowIfNull(updates);
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE catalogue_items SET local_state = $local WHERE key = $key;";
            var pLocal = cmd.Parameters.Add("$local", SqliteType.Integer);
            var pKey = cmd.Parameters.Add("$key", SqliteType.Text);
            cmd.Prepare();
            foreach (var (key, state) in updates)
            {
                pLocal.Value = (int)state;
                pKey.Value = key;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    // ---------------- version index ----------------

    /// <summary>Saves the version index into SQLite.</summary>
    public void SaveVersionIndex(VersionIndex index)
    {
        ArgumentNullException.ThrowIfNull(index);
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            using (var clear = conn.CreateCommand())
            {
                clear.Transaction = tx;
                clear.CommandText = "DELETE FROM version_entries;";
                clear.ExecuteNonQuery();
            }
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT OR REPLACE INTO version_entries (id, channel, kind, version, from_version, platform, json, updated_at)
                    VALUES ($id, $channel, $kind, $version, $from_ver, $platform, $json, $updated_at);
                    """;
                var pId = cmd.Parameters.Add("$id", SqliteType.Text);
                var pCh = cmd.Parameters.Add("$channel", SqliteType.Text);
                var pKind = cmd.Parameters.Add("$kind", SqliteType.Integer);
                var pVer = cmd.Parameters.Add("$version", SqliteType.Text);
                var pFrom = cmd.Parameters.Add("$from_ver", SqliteType.Text);
                var pPlat = cmd.Parameters.Add("$platform", SqliteType.Text);
                var pJson = cmd.Parameters.Add("$json", SqliteType.Text);
                var pUpd = cmd.Parameters.Add("$updated_at", SqliteType.Text);
                cmd.Prepare();
                var now = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
                foreach (var e in index.Entries)
                {
                    pId.Value = e.Id;
                    pCh.Value = e.Channel;
                    pKind.Value = (int)e.Kind;
                    pVer.Value = e.Version;
                    pFrom.Value = (object?)e.FromVersion ?? DBNull.Value;
                    pPlat.Value = e.Platform;
                    pJson.Value = JsonSerializer.Serialize(e, VersionIndex.JsonOptions);
                    pUpd.Value = now;
                    cmd.ExecuteNonQuery();
                }
            }
            SetMeta(conn, "version_source_runs", JsonSerializer.Serialize(index.SourceRuns, VersionIndex.JsonOptions), tx);
            SetMeta(conn, "version_updated_at", index.UpdatedAt.ToString("O", CultureInfo.InvariantCulture), tx);
            tx.Commit();
        }
    }

    /// <summary>Loads the version index from SQLite.</summary>
    public VersionIndex LoadVersionIndex()
    {
        using var conn = OpenConnection();
        var index = new VersionIndex();
        if (DateTimeOffset.TryParse(GetMeta(conn, "version_updated_at"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var upd))
            index.UpdatedAt = upd;
        if (GetMeta(conn, "version_source_runs") is { Length: > 0 } runsJson)
        {
            try { index.SourceRuns = JsonSerializer.Deserialize<List<SourceRun>>(runsJson, VersionIndex.JsonOptions) ?? []; }
            catch (JsonException) { }
        }
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT json FROM version_entries;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            try
            {
                var entry = JsonSerializer.Deserialize<VersionIndexEntry>(r.GetString(0), VersionIndex.JsonOptions);
                if (entry is not null) index.Entries.Add(entry);
            }
            catch (JsonException) { }
        }
        return index;
    }

    /// <summary>Imports <paramref name="jsonPath"/> into SQLite if it exists and changed since last import.</summary>
    public async Task<bool> ImportVersionIndexJsonIfNewerAsync(string jsonPath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(jsonPath)) return false;
        var mtime = File.GetLastWriteTimeUtc(jsonPath).ToString("O", CultureInfo.InvariantCulture);
        using (var conn = OpenConnection())
        {
            var cachedMtime = GetMeta(conn, "version_json_mtime");
            var hasRows = ScalarInt(conn, "SELECT COUNT(1) FROM version_entries;") > 0;
            if (hasRows && string.Equals(cachedMtime, mtime, StringComparison.Ordinal)) return false;
        }
        var index = await VersionIndex.LoadAsync(jsonPath, cancellationToken).ConfigureAwait(false);
        if (index.Entries.Count == 0) return false;
        SaveVersionIndex(index);
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            SetMeta(conn, "version_json_mtime", mtime);
        }
        return true;
    }

    // ---------------- manifest cache ----------------

    private sealed class CachedManifestDto
    {
        public ManifestKind Kind { get; set; }
        public string Version { get; set; } = "";
        public string Name { get; set; } = "";
        public string BaseUrl { get; set; } = "";
        public List<FileEntry> Files { get; set; } = [];
    }

    /// <summary>Looks up a cached <see cref="FileManifest"/> by key.</summary>
    public FileManifest? TryGetManifest(string cacheKey)
    {
        ArgumentNullException.ThrowIfNull(cacheKey);
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT payload FROM manifest_cache WHERE cache_key = $k;";
        cmd.Parameters.AddWithValue("$k", cacheKey);
        if (cmd.ExecuteScalar() is not byte[] blob) return null;
        try
        {
            var json = DecompressUtf8(blob);
            var dto = JsonSerializer.Deserialize<CachedManifestDto>(json, ApiJson.Options);
            if (dto is null) return null;
            return new FileManifest(dto.Kind, dto.Version, dto.BaseUrl, dto.Files) { Name = dto.Name };
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Stores a <see cref="FileManifest"/> (GZip-compressed) in SQLite.</summary>
    public void PutManifest(string cacheKey, FileManifest manifest, string? md5 = null)
    {
        ArgumentNullException.ThrowIfNull(cacheKey);
        ArgumentNullException.ThrowIfNull(manifest);
        var dto = new CachedManifestDto
        {
            Kind = manifest.Kind,
            Version = manifest.Version,
            Name = manifest.Name,
            BaseUrl = manifest.BaseUrl,
            Files = manifest.Files.ToList(),
        };
        var blob = CompressUtf8(JsonSerializer.Serialize(dto, ApiJson.Options));
        PutBlob(cacheKey, manifest.Kind.ToString(), manifest.Version, manifest.Name, manifest.BaseUrl, md5, blob, manifest.Files.Count, manifest.TotalSize);
    }

    /// <summary>Looks up a cached UTF-8 JSON payload (such as patch.json or verify_files).</summary>
    public string? TryGetJsonPayload(string cacheKey)
    {
        ArgumentNullException.ThrowIfNull(cacheKey);
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT payload FROM manifest_cache WHERE cache_key = $k;";
        cmd.Parameters.AddWithValue("$k", cacheKey);
        if (cmd.ExecuteScalar() is not byte[] blob) return null;
        try { return DecompressUtf8(blob); }
        catch (InvalidDataException) { return null; }
    }

    /// <summary>Stores a UTF-8 JSON payload (GZip-compressed) in SQLite.</summary>
    public void PutJsonPayload(string cacheKey, string kind, string version, string baseUrl, string? md5, string json)
    {
        ArgumentNullException.ThrowIfNull(cacheKey);
        ArgumentNullException.ThrowIfNull(json);
        PutBlob(cacheKey, kind, version, null, baseUrl, md5, CompressUtf8(json), 0, json.Length);
    }

    private void PutBlob(string cacheKey, string kind, string version, string? name, string baseUrl, string? md5, byte[] blob, int fileCount, long totalSize)
    {
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO manifest_cache (cache_key, kind, version, name, base_url, md5, payload, file_count, total_size, cached_at)
                VALUES ($k, $kind, $ver, $name, $base, $md5, $payload, $cnt, $sz, $at)
                ON CONFLICT(cache_key) DO UPDATE SET
                    payload = excluded.payload,
                    file_count = excluded.file_count,
                    total_size = excluded.total_size,
                    cached_at = excluded.cached_at;
                """;
            cmd.Parameters.AddWithValue("$k", cacheKey);
            cmd.Parameters.AddWithValue("$kind", kind);
            cmd.Parameters.AddWithValue("$ver", version);
            cmd.Parameters.AddWithValue("$name", (object?)name ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$base", baseUrl);
            cmd.Parameters.AddWithValue("$md5", (object?)md5 ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$payload", blob);
            cmd.Parameters.AddWithValue("$cnt", fileCount);
            cmd.Parameters.AddWithValue("$sz", totalSize);
            cmd.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Removes all cached manifests and install scans (does not touch catalogue or downloads).</summary>
    public void ClearManifestCache()
    {
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM manifest_cache; DELETE FROM install_scans;";
            cmd.ExecuteNonQuery();
        }
    }

    // ---------------- install scans ----------------

    /// <summary>Gets a cached install scan JSON payload, if present.</summary>
    public (string PayloadJson, DateTimeOffset ScannedAt)? TryGetInstallScan(string scanKey)
    {
        ArgumentNullException.ThrowIfNull(scanKey);
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT payload_json, scanned_at FROM install_scans WHERE scan_key = $k;";
        cmd.Parameters.AddWithValue("$k", scanKey);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        var json = r.GetString(0);
        var at = DateTimeOffset.TryParse(r.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt) ? dt : DateTimeOffset.MinValue;
        return (json, at);
    }

    /// <summary>Saves an install scan JSON payload.</summary>
    public void PutInstallScan(string scanKey, string payloadJson)
    {
        ArgumentNullException.ThrowIfNull(scanKey);
        ArgumentNullException.ThrowIfNull(payloadJson);
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO install_scans (scan_key, payload_json, scanned_at)
                VALUES ($k, $json, $at)
                ON CONFLICT(scan_key) DO UPDATE SET payload_json = excluded.payload_json, scanned_at = excluded.scanned_at;
                """;
            cmd.Parameters.AddWithValue("$k", scanKey);
            cmd.Parameters.AddWithValue("$json", payloadJson);
            cmd.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            cmd.ExecuteNonQuery();
        }
    }

    // ---------------- api snapshots ----------------

    /// <summary>Stores a raw or normalized JSON snapshot (GZip-compressed) in SQLite.</summary>
    public void PutSnapshot(string source, string path, string url, byte[] utf8Bytes)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(utf8Bytes);
        var normPath = path.Replace('\\', '/').TrimStart('/');
        var key = source + "|" + normPath;
        var blob = CompressBytes(utf8Bytes);
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO api_snapshots (key, source, path, url, size, payload, captured_at)
                VALUES ($k, $src, $path, $url, $sz, $payload, $at)
                ON CONFLICT(key) DO UPDATE SET
                    url = excluded.url,
                    size = excluded.size,
                    payload = excluded.payload,
                    captured_at = excluded.captured_at;
                """;
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$src", source);
            cmd.Parameters.AddWithValue("$path", normPath);
            cmd.Parameters.AddWithValue("$url", url);
            cmd.Parameters.AddWithValue("$sz", utf8Bytes.Length);
            cmd.Parameters.AddWithValue("$payload", blob);
            cmd.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Lists stored snapshot metadata without decompressing payloads.</summary>
    public List<SnapshotSummary> ListSnapshots(string? source = null, string? search = null)
    {
        using var conn = OpenConnection();
        var where = new List<string>();
        var parms = new List<(string Name, object Value)>();
        if (!string.IsNullOrWhiteSpace(source))
        {
            where.Add("source = $src");
            parms.Add(("$src", source));
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            where.Add("(instr(lower(path), lower($q)) > 0 OR instr(lower(source), lower($q)) > 0 OR instr(lower(url), lower($q)) > 0)");
            parms.Add(("$q", search.Trim()));
        }
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT key, source, path, url, size, captured_at FROM api_snapshots"
                          + (where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "")
                          + " ORDER BY source, path;";
        foreach (var (n, v) in parms) cmd.Parameters.AddWithValue(n, v);
        var list = new List<SnapshotSummary>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var at = DateTimeOffset.TryParse(r.GetString(5), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt) ? dt : DateTimeOffset.MinValue;
            list.Add(new SnapshotSummary(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt64(4), at));
        }
        return list;
    }

    /// <summary>Decompresses and returns the UTF-8 text of one snapshot, or null if missing.</summary>
    public string? GetSnapshotText(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT payload FROM api_snapshots WHERE key = $k;";
        cmd.Parameters.AddWithValue("$k", key);
        if (cmd.ExecuteScalar() is not byte[] blob) return null;
        try { return DecompressUtf8(blob); }
        catch (InvalidDataException) { return null; }
    }

    /// <summary>
    /// Scans known snapshot folders under <paramref name="root"/> and imports any JSON files not yet in SQLite.
    /// Returns the number of newly imported snapshots.
    /// </summary>
    public int ImportDiskSnapshots(string root)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (!Directory.Exists(root)) return 0;
        var existing = new HashSet<string>(ListSnapshots().Select(s => s.Key), StringComparer.Ordinal);
        string[] sources = ["game-api", CatalogueSources.LauncherContent, CatalogueSources.SkportMap, CatalogueSources.News, CatalogueSources.Resources];
        var imported = 0;
        foreach (var src in sources)
        {
            var dir = Path.Combine(root, src);
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.EnumerateFiles(dir, "*.json", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(dir, file).Replace('\\', '/');
                var key = src + "|" + rel;
                if (existing.Contains(key)) continue;
                try
                {
                    var bytes = File.ReadAllBytes(file);
                    PutSnapshot(src, rel, "local:" + src + "/" + rel, bytes);
                    existing.Add(key);
                    imported++;
                }
                catch (IOException) { }
            }
        }
        return imported;
    }

    // ---------------- stats ----------------

    /// <summary>Returns summary statistics about what is cached in SQLite.</summary>
    public CacheStats GetStats()
    {
        using var conn = OpenConnection();
        var catItems = ScalarInt(conn, "SELECT COUNT(1) FROM catalogue_items;");
        var verEntries = ScalarInt(conn, "SELECT COUNT(1) FROM version_entries;");
        var manifests = ScalarInt(conn, "SELECT COUNT(1) FROM manifest_cache;");
        var snapshots = ScalarInt(conn, "SELECT COUNT(1) FROM api_snapshots;");
        var runId = GetMeta(conn, "catalogue_run_id");
        DateTimeOffset? crawledAt = DateTimeOffset.TryParse(GetMeta(conn, "catalogue_crawled_at"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt) ? dt : null;
        var dbBytes = File.Exists(_dbPath) ? new FileInfo(_dbPath).Length : 0L;
        var wal = _dbPath + "-wal";
        if (File.Exists(wal)) dbBytes += new FileInfo(wal).Length;
        return new CacheStats(catItems, verEntries, manifests, dbBytes, runId, crawledAt, snapshots);
    }

    private static int ScalarInt(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static string ExtractExtension(string path)
    {
        var slash = path.LastIndexOf('/');
        var name = slash >= 0 ? path[(slash + 1)..] : path;
        var dot = name.LastIndexOf('.');
        return dot >= 0 ? name[dot..].ToLowerInvariant() : "";
    }

    private static byte[] CompressBytes(byte[] raw)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true))
            gz.Write(raw, 0, raw.Length);
        return ms.ToArray();
    }

    private static byte[] CompressUtf8(string text) => CompressBytes(new UTF8Encoding(false).GetBytes(text));

    private static string DecompressUtf8(byte[] data)
    {
        using var ms = new MemoryStream(data);
        using var gz = new GZipStream(ms, CompressionMode.Decompress);
        using var sr = new StreamReader(gz, Encoding.UTF8);
        return sr.ReadToEnd();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        using var conn = new SqliteConnection(_connectionString);
        SqliteConnection.ClearPool(conn);
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using AnimeStudio.Packages;
using AnimeStudio.Packages.Api;
using AnimeStudio.Packages.Cache;
using AnimeStudio.Packages.Catalogue;
using AnimeStudio.Packages.Download;
using AnimeStudio.Packages.History;
using AnimeStudio.Packages.Http;
using AnimeStudio.Packages.Install;
using AnimeStudio.Packages.Manifests;

namespace AnimeStudio.GUI.PackageBrowser
{
    /// <summary>
    /// Endfield packages: lists, browses, diffs and downloads the public launcher packages, per-file manifests,
    /// resource CDN content, launcher content, SKPORT map data and news. All network, SQLite caching and file work
    /// lives in AnimeStudio.Packages; the same functions are on the command line as <c>AnimeStudio.CLI packages</c>.
    /// </summary>
    internal sealed class PackageBrowserForm : Form, IDiscoveryLog
    {
        private static readonly string[] TabNames = { "Catalogue", "Versions, manifests & diffs", "Install check", "Responses & snapshots", "VFS viewer" };

        private readonly Action<string>? _openInAnimeStudio;
        private readonly StringBuilder _logBuffer = new();
        private readonly object _cacheGate = new();
        private CancellationTokenSource? _cts;
        private DownloadEngine? _activeEngine;
        private CacheStore? _cache;
        private string _cacheRoot = "";
        private bool _initializing = true;

        // shared toolbar and status
        private readonly TextBox _rootBox = new() { Width = 320 };
        private readonly TextBox _concurrencyBox = new() { Width = 40, Text = "16" };
        private readonly CheckBox _verifyMd5Check = new() { Text = "Verify MD5", Checked = true, AutoSize = true };
        private readonly CheckBox _forceManifestRefresh = new() { Text = "Force manifest refresh", AutoSize = true };
        private readonly Button _quickCrawlButton = new() { Text = "Quick crawl", AutoSize = true };
        private readonly Button _recheckButton = new() { Text = "Recheck all", AutoSize = true };
        private readonly Button _clearCacheButton = new() { Text = "Clear cache", AutoSize = true };
        private readonly Button _pauseButton = new() { Text = "Pause", AutoSize = true, Enabled = false };
        private readonly Button _cancel = new() { Text = "Cancel", AutoSize = true, Enabled = false };
        private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
        private readonly ProgressBar _progress = new() { Dock = DockStyle.Fill, Maximum = 1000, Height = 14 };
        private readonly Label _statusText = new() { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        private readonly Label _cacheInfoText = new() { Dock = DockStyle.Fill, AutoSize = true, TextAlign = ContentAlignment.MiddleRight };
        private readonly TextBox _logBox = new()
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
            Font = new System.Drawing.Font(FontFamily.GenericMonospace, 8.5f),
        };

        // catalogue
        private readonly ComboBox _sourceCombo = Combo(150);
        private readonly TextBox _catSearch = new() { Width = 200, PlaceholderText = "Search path..." };
        private readonly TextBox _catExt = new() { Width = 110, PlaceholderText = "Ext (.png,.json)" };
        private readonly ComboBox _stateCombo = Combo(110);
        private readonly CheckBox _unavailableOnly = new() { Text = "Unavailable", AutoSize = true };
        private readonly TreeView _catTree;
        private readonly RowList<CatRow> _catList = new(("Remote", 55, r => r.Remote), ("Local", 75, r => r.Local), ("Kind", 90, r => r.Kind), ("Size", 80, r => r.SizeText), ("Path", 620, r => r.Path), ("Note", 240, r => r.Note));
        private List<CatalogueItem> _catFiltered = new();
        private ManifestTreeNode? _selectedCatNode;

        // versions
        private readonly ComboBox _channelCombo = Combo(205);
        private readonly ComboBox _diffFrom = Combo(90);
        private readonly ComboBox _diffTo = Combo(90);
        private readonly RowList<VersionRow> _versionList = new(("Kind", 80, r => r.Kind), ("Version", 150, r => r.Label), ("Platform", 80, r => r.Platform), ("First seen", 85, r => r.FirstSeen), ("Size", 80, r => r.Size), ("Parts", 45, r => r.Parts.ToString(CultureInfo.InvariantCulture)), ("Available", 65, r => r.Available), ("Sources", 420, r => r.Sources));
        private readonly Label _filesTitle = new() { Text = "Files", AutoSize = true, Font = new System.Drawing.Font(SystemFonts.DefaultFont, FontStyle.Bold), Padding = new Padding(0, 6, 8, 0) };
        private readonly TextBox _fileSearch = new() { Width = 180, PlaceholderText = "Search files..." };
        private readonly TextBox _fileExt = new() { Width = 90, PlaceholderText = "Ext (.dll)" };
        private readonly TextBox _fileGlob = new() { Width = 150, PlaceholderText = "Glob (**/*.json)" };
        private readonly TreeView _fileTree;
        private readonly RowList<FileRow> _fileList = new(("Change", 70, r => r.Change), ("Size", 80, r => r.SizeText), ("MD5", 230, r => r.Md5), ("Path", 620, r => r.Path));
        private VersionIndex _index = new();
        private FileManifest? _manifest;
        private ManifestDiffResult? _diff;
        private List<FileEntry> _fileFiltered = new();

        // install check
        private readonly TextBox _gameBox = new() { Width = 300, PlaceholderText = "Game folder (has *_Data\\StreamingAssets)" };
        private readonly ComboBox _installChannel = Combo(185);
        private readonly ComboBox _installPlatform = Combo(100);
        private readonly CheckBox _installGameFiles = new() { Text = "game_files", AutoSize = true };
        private readonly CheckBox _installHash = new() { Text = "Hash", AutoSize = true };
        private readonly RowList<InstallRow> _installList = new(("Category", 280, r => r.Category), ("Files", 60, r => r.Files.ToString("N0", CultureInfo.InvariantCulture)), ("Listed", 80, r => r.Listed), ("Present", 60, r => r.Present.ToString("N0", CultureInfo.InvariantCulture)), ("Missing", 60, r => r.Missing.ToString("N0", CultureInfo.InvariantCulture)), ("Different", 65, r => r.Different.ToString("N0", CultureInfo.InvariantCulture)), ("Fetched", 75, r => r.FetchedText), ("To fetch", 80, r => r.ToFetch));
        private InstallScanContext? _installScan;

        // responses and snapshots
        private readonly ComboBox _snapSourceCombo = Combo(150);
        private readonly TextBox _snapSearch = new() { Width = 190, PlaceholderText = "Search snapshots..." };
        private readonly ComboBox _snapChannelCombo = Combo(185);
        private readonly ComboBox _snapPlatformCombo = Combo(100);
        private readonly RowList<SnapshotRow> _snapList = new(("Source", 110, r => r.Source), ("Size", 70, r => r.SizeText), ("Path", 240, r => r.Path)) { MultiSelect = false };
        private readonly Label _snapMetaText = new() { Dock = DockStyle.Top, Height = 22, AutoEllipsis = true };
        private readonly TextBox _snapViewerBox = new()
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
            Font = new System.Drawing.Font(FontFamily.GenericMonospace, 9f),
        };
        private int _snapshotListRequest;
        private int _snapshotSelectionRequest;
        private LoadedSnapshot? _loadedSnapshot;

        // vfs viewer
        private readonly ComboBox _vfsSourceCombo = Combo(150);
        private readonly ComboBox _vfsChannelCombo = Combo(185);
        private readonly ComboBox _vfsPlatformCombo = Combo(100);
        private readonly ComboBox _vfsCategoryCombo = Combo(150);
        private readonly TextBox _vfsSearch = new() { Width = 170, PlaceholderText = "Search VFS / block / MD5..." };
        private readonly CheckBox _vfsAnimeStudioLayout = new() { Text = "For AnimeStudio", AutoSize = true };
        private readonly Label _vfsSummaryText = new() { Dock = DockStyle.Top, Height = 20, AutoEllipsis = true };
        private readonly TreeView _vfsTree;
        private readonly RowList<VfsRow> _vfsList = new(("Category", 130, r => r.Category), ("Type", 45, r => r.TypeText), ("Size", 80, r => r.SizeText), ("MD5", 230, r => r.Md5), ("Local", 75, r => r.LocalStatus), ("Path", 560, r => r.Path));
        private FileManifest? _vfsManifest;
        private List<VfsRow> _vfsAllRows = new();
        private List<VfsRow> _vfsFiltered = new();
        private string _vfsChannelKey = "global";
        private string _vfsPlatform = "Windows";

        private sealed record InstallScanContext(string Game, string Root, ChannelProfile Channel, string Platform, bool GameFiles, bool Hash)
        {
            public string CacheKey => $"v2|{Game.ToUpperInvariant()}|{Channel.Key}|{Platform}|{GameFiles}|{Hash}";
        }

        private sealed record LoadedSnapshot(SnapshotRow Row, string Root, string Text);

        /// <param name="gameFolder">Suggested game folder when none is saved in the package settings.</param>
        /// <param name="openInAnimeStudio">Opens a downloaded package or resource version in AnimeStudio's VFS browser.</param>
        public PackageBrowserForm(string? gameFolder, Action<string>? openInAnimeStudio)
        {
            _openInAnimeStudio = openInAnimeStudio;
            Text = "Endfield packages";
            Size = new Size(1340, 860);
            MinimumSize = new Size(900, 600);
            StartPosition = FormStartPosition.CenterParent;
            _catTree = FolderTree.Create(OnCatTreeSelected);
            _fileTree = FolderTree.Create(OnFileTreeSelected);
            _vfsTree = FolderTree.Create(OnVfsTreeSelected);
            BuildLayout();

            var settings = ToolSettings.Load();
            _rootBox.Text = settings.EffectiveRoot;
            _concurrencyBox.Text = Math.Clamp(settings.Concurrency, 1, 64).ToString(CultureInfo.InvariantCulture);
            _verifyMd5Check.Checked = settings.VerifyMd5;
            _gameBox.Text = settings.GameFolder ?? gameFolder ?? "";

            Fill(_sourceCombo, new[] { "(all sources)" }.Concat(CatalogueSources.All));
            Fill(_stateCombo, new[] { "(any local)", "Missing", "Partial", "UpToDate", "Corrupt" });
            var channelIndex = string.IsNullOrEmpty(settings.LastChannel) ? 0 : Math.Max(0, KnownChannels.All.ToList().FindIndex(c => c.Key == settings.LastChannel));
            foreach (var combo in new[] { _channelCombo, _installChannel, _snapChannelCombo, _vfsChannelCombo })
                Fill(combo, KnownChannels.All, nameof(ChannelProfile.DisplayName), channelIndex);
            foreach (var combo in new[] { _installPlatform, _snapPlatformCombo, _vfsPlatformCombo })
                Fill(combo, ResourcePlatforms.All);
            Fill(_snapSourceCombo, new[] { "(all sources)", "game-api", CatalogueSources.Resources, CatalogueSources.SkportMap, CatalogueSources.LauncherContent, CatalogueSources.News });
            Fill(_vfsSourceCombo, new[] { "Local game (main)", "Local game (initial)", "Server (main)", "Server (initial)" });
            Fill(_vfsCategoryCombo, new[] { "(all categories)" });
            if (settings.LastTab >= 0 && settings.LastTab < _tabs.TabCount)
                _tabs.SelectedIndex = settings.LastTab;
            WireEvents();

            Shown += async (_, _) =>
            {
                _initializing = false;
                await InitializeFromCacheAsync();
            };
            FormClosed += (_, _) =>
            {
                SaveUiSettings();
                _cts?.Cancel();
                lock (_cacheGate)
                {
                    _cache?.Dispose();
                    _cache = null;
                }
            };
        }

        // ---------------- layout ----------------

        private static ComboBox Combo(int width) => new() { Width = width, DropDownStyle = ComboBoxStyle.DropDownList };

        private static void Fill<T>(ComboBox combo, IEnumerable<T> items, string? display = null, int selected = 0)
        {
            // A list per combo box: combo boxes sharing one data source would share one selection.
            var list = items.Cast<object>().ToList();
            combo.DataSource = list;
            if (display != null) combo.DisplayMember = display;
            if (list.Count > 0) combo.SelectedIndex = Math.Clamp(selected, 0, list.Count - 1);
        }

        private static Button Action(string text, Func<Task> click, string? tip = null, ToolTip? tips = null)
        {
            var button = new Button { Text = text, AutoSize = true };
            button.Click += async (_, _) => await click();
            if (tip != null) tips?.SetToolTip(button, tip);
            return button;
        }

        private static FlowLayoutPanel Bar(params Control[] controls)
        {
            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new Padding(0, 2, 0, 2) };
            foreach (var control in controls)
            {
                control.Margin = new Padding(2, 3, 4, 3);
                bar.Controls.Add(control);
            }
            return bar;
        }

        private static Label Caption(string text) => new() { Text = text, AutoSize = true, Padding = new Padding(0, 4, 0, 0) };

        private static SplitContainer Split(Control left, Control right, int distance, Orientation orientation = Orientation.Vertical)
        {
            var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = orientation };
            split.Panel1.Controls.Add(left);
            split.Panel2.Controls.Add(right);
            split.HandleCreated += (_, _) => split.SplitterDistance = Math.Max(split.Panel1MinSize, distance);
            return split;
        }

        private void BuildLayout()
        {
            var tips = new ToolTip();
            var browseRoot = Action("...", OnBrowseRootAsync, "Choose download root folder", tips);
            _quickCrawlButton.Click += async (_, _) => await RunRecheckCoreAsync(skipRemoteCheck: true, "Quick crawl");
            _recheckButton.Click += async (_, _) => await RunRecheckCoreAsync(skipRemoteCheck: false, "Recheck all");
            _clearCacheButton.Click += (_, _) => OnClearCache();
            _pauseButton.Click += (_, _) => OnPause();
            _cancel.Click += (_, _) => _cts?.Cancel();
            tips.SetToolTip(_quickCrawlButton, "Crawl every source without HEAD-checking each item");
            tips.SetToolTip(_recheckButton, "Crawl every source and HEAD-check every item (size and MD5)");
            tips.SetToolTip(_clearCacheButton, "Clear cached manifests and install scans");
            var commandLine = new Button { Text = "Command line…", AutoSize = true };
            commandLine.Click += (_, _) => new ToolRunnerForm("packages").Show(this);
            tips.SetToolTip(commandLine, "Every package command with all of its options (patch info, chunk size, free space, recheck sources, ...)");
            var toolbar = Bar(Caption("Download root"), _rootBox, browseRoot, Caption("Concurrency"), _concurrencyBox, _verifyMd5Check, _forceManifestRefresh,
                _quickCrawlButton, _recheckButton, _clearCacheButton, _pauseButton, _cancel, commandLine);

            // Catalogue
            var catalogue = new Panel { Dock = DockStyle.Fill };
            catalogue.Controls.Add(Split(_catTree, _catList, 300));
            catalogue.Controls.Add(Bar(_sourceCombo, _catSearch, _catExt, _stateCombo, _unavailableOnly,
                Action("Filter", LoadCatalogueAsync),
                Action("Preview", OnPreviewCatalogueAsync, "Preview the selected local file or snapshot (image, JSON, text or hex header)", tips),
                Action("Download selection", OnDownloadCatalogueAsync),
                Action("Export JSON", OnExportCatalogueAsync),
                Action("Open report", () => { OnOpenReport(); return Task.CompletedTask; })));

            // Versions, manifests and diffs
            var versionsTop = new Panel { Dock = DockStyle.Fill };
            versionsTop.Controls.Add(_versionList);
            versionsTop.Controls.Add(Bar(_channelCombo,
                Action("Refresh history", OnRefreshVersionsAsync, "Community archive, live API and archive.org", tips),
                Action("Verify availability", OnVerifyVersionsAsync),
                Action("Download package", OnDownloadPackageAsync),
                Action("Download for AnimeStudio", OnDownloadForAnimeStudioAsync, "Download the selected Windows version's IL2CPP inputs and StreamingAssets VFS, verified, and open them in AnimeStudio", tips),
                Action("Browse files", OnBrowseFilesAsync),
                Caption("Diff"), _diffFrom, Caption("->"), _diffTo, Action("Compare", OnDiffAsync)));
            var filesBottom = new Panel { Dock = DockStyle.Fill };
            filesBottom.Controls.Add(Split(_fileTree, _fileList, 300));
            filesBottom.Controls.Add(Bar(_filesTitle, _fileSearch, _fileExt, _fileGlob, Action("Filter", ApplyFileFilterAsync),
                Action("Download selected files", OnDownloadFilesAsync), Action("Export JSON", OnExportFilesAsync)));
            var versions = Split(versionsTop, filesBottom, 260, Orientation.Horizontal);

            // Install check
            var install = new Panel { Dock = DockStyle.Fill };
            install.Controls.Add(_installList);
            install.Controls.Add(Bar(_gameBox, Action("...", OnBrowseGameAsync, "Choose the Endfield game folder", tips), _installChannel, _installPlatform, _installGameFiles, _installHash,
                Action("Scan", ScanInstallAsync),
                Action("Download gaps", OnDownloadGapsAsync, "Download the selected gaps into the packages folder only (the game folder stays untouched)", tips),
                Action("Download && install...", OnDownloadAndInstallAsync, "Download the gaps, verify them and install them into the game folder with backups", tips)));

            // Responses and snapshots
            var viewer = new Panel { Dock = DockStyle.Fill };
            viewer.Controls.Add(_snapViewerBox);
            viewer.Controls.Add(_snapMetaText);
            var responses = new Panel { Dock = DockStyle.Fill };
            responses.Controls.Add(Split(_snapList, viewer, 430));
            responses.Controls.Add(Bar(_snapSourceCombo, _snapSearch,
                Action("Refresh", OnRefreshSnapshotsAsync, "Reload the list and import JSON snapshots from disk", tips),
                _snapChannelCombo, _snapPlatformCombo, Action("Fetch live responses", OnFetchLiveResponsesAsync),
                Action("Copy JSON", () => { OnCopySnapshot(); return Task.CompletedTask; }), Action("Export JSON", OnExportSnapshotAsync)));

            // VFS viewer
            var vfs = new Panel { Dock = DockStyle.Fill };
            vfs.Controls.Add(Split(_vfsTree, _vfsList, 300));
            vfs.Controls.Add(_vfsSummaryText);
            tips.SetToolTip(_vfsAnimeStudioLayout, "Keep the version's VFS hierarchy and include matching block metadata so AnimeStudio can open it");
            vfs.Controls.Add(Bar(_vfsSourceCombo, _vfsChannelCombo, _vfsPlatformCombo, Action("Load VFS", OnLoadVfsAsync), _vfsCategoryCombo, _vfsSearch,
                Action("Inspect", OnInspectVfsAsync, "Path, size, MD5 and a preview of the selected VFS file", tips),
                Action("Download selected", OnDownloadVfsSelectedAsync), _vfsAnimeStudioLayout, Action("Export JSON", OnExportVfsAsync)));

            foreach (var (name, content) in TabNames.Zip(new Control[] { catalogue, versions, install, responses, vfs }))
            {
                var page = new TabPage(name) { Padding = new Padding(4) };
                page.Controls.Add(content);
                _tabs.TabPages.Add(page);
            }

            var status = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Height = 22 };
            status.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            status.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            status.Controls.Add(_statusText, 0, 0);
            status.Controls.Add(_cacheInfoText, 1, 0);

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(6) };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 16));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 130));
            root.Controls.Add(toolbar, 0, 0);
            root.Controls.Add(_tabs, 0, 1);
            root.Controls.Add(_progress, 0, 2);
            root.Controls.Add(status, 0, 3);
            root.Controls.Add(_logBox, 0, 4);
            Controls.Add(root);
        }

        private void WireEvents()
        {
            _rootBox.TextChanged += (_, _) => OnRootTextChanged();
            _rootBox.Leave += async (_, _) => await OnRootChangedAsync();
            _sourceCombo.SelectedIndexChanged += async (_, _) => { if (!_initializing) await LoadCatalogueAsync(); };
            _stateCombo.SelectedIndexChanged += async (_, _) => { if (!_initializing) await LoadCatalogueAsync(); };
            _unavailableOnly.Click += async (_, _) => { if (!_initializing) await LoadCatalogueAsync(); };
            OnEnter(_catSearch, LoadCatalogueAsync);
            OnEnter(_catExt, LoadCatalogueAsync);
            _channelCombo.SelectedIndexChanged += (_, _) => { if (!_initializing) ShowVersions(); };
            OnEnter(_fileSearch, ApplyFileFilterAsync);
            OnEnter(_fileExt, ApplyFileFilterAsync);
            OnEnter(_fileGlob, ApplyFileFilterAsync);
            _gameBox.TextChanged += (_, _) => OnInstallInputChanged();
            _installChannel.SelectedIndexChanged += (_, _) => OnInstallInputChanged();
            _installPlatform.SelectedIndexChanged += (_, _) => OnInstallInputChanged();
            _installGameFiles.CheckedChanged += (_, _) => OnInstallInputChanged();
            _installHash.CheckedChanged += (_, _) => OnInstallInputChanged();
            _snapSourceCombo.SelectedIndexChanged += async (_, _) => { if (!_initializing) await LoadSnapshotsAsync(); };
            OnEnter(_snapSearch, LoadSnapshotsAsync);
            _snapList.SelectedIndexChanged += async (_, _) => await OnSnapSelectedAsync();
            _vfsCategoryCombo.SelectedIndexChanged += async (_, _) => { if (!_initializing) await ApplyVfsFilterAsync(); };
            OnEnter(_vfsSearch, ApplyVfsFilterAsync);
        }

        private static void OnEnter(TextBox box, Func<Task> action)
        {
            box.KeyDown += async (_, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                await action();
            };
        }

        // ---------------- shared state ----------------

        private string Root => _rootBox.Text.Trim();
        private string IndexPath => Path.Combine(Root, "version-index.json");
        private ChannelProfile Channel => _channelCombo.SelectedItem as ChannelProfile ?? KnownChannels.All[0];
        private int Concurrency => int.TryParse(_concurrencyBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var c) && c > 0 ? Math.Min(c, 64) : 16;

        private CacheStore EnsureCache(string root)
        {
            var full = Path.GetFullPath(root);
            lock (_cacheGate)
            {
                if (_cache is not null && string.Equals(_cacheRoot, full, StringComparison.OrdinalIgnoreCase))
                    return _cache;
                var cache = new CacheStore(CacheStore.DefaultPath(full));
                _cache?.Dispose();
                _cache = cache;
                _cacheRoot = full;
                return cache;
            }
        }

        private void SaveUiSettings()
        {
            try
            {
                var settings = ToolSettings.Load();
                if (!string.IsNullOrWhiteSpace(Root)) settings.Root = Root;
                if (!string.IsNullOrWhiteSpace(_gameBox.Text)) settings.GameFolder = _gameBox.Text.Trim();
                settings.Concurrency = Concurrency;
                settings.VerifyMd5 = _verifyMd5Check.Checked;
                if (_channelCombo.SelectedItem is ChannelProfile channel) settings.LastChannel = channel.Key;
                settings.LastTab = _tabs.SelectedIndex;
                settings.Save();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log("could not save package settings: " + ex.Message);
            }
        }

        private async Task InitializeFromCacheAsync()
        {
            var root = Root;
            if (string.IsNullOrWhiteSpace(root)) return;
            var sw = Stopwatch.StartNew();
            _statusText.Text = "Loading local cache...";
            try
            {
                var cache = await Task.Run(() => EnsureCache(root));
                await Task.Run(async () =>
                {
                    await cache.ImportVersionIndexJsonIfNewerAsync(Path.Combine(root, "version-index.json"));
                    await cache.ImportCatalogueJsonIfNewerAsync(Path.Combine(root, "catalogue", "catalogue.json"));
                    cache.ImportDiskSnapshots(root);
                });
                await LoadIndexAsync();
                await LoadCatalogueAsync();
                await TryRestoreInstallScanAsync();
                await LoadSnapshotsAsync();
                UpdateCacheStats(cache);
                Log($"loaded cached data in {sw.ElapsedMilliseconds} ms");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or System.Data.Common.DbException)
            {
                _statusText.Text = "Cache load error: " + ex.Message;
                Log("cache error: " + ex.Message);
            }
        }

        private void UpdateCacheStats(CacheStore? cache = null)
        {
            try
            {
                var s = (cache ?? EnsureCache(Root)).GetStats();
                _cacheInfoText.Text = $"Cache: {s.CatalogueItems:N0} items, {s.VersionEntries} versions, {s.CachedManifests} manifests, {s.Snapshots} snapshots ({Format.Bytes(s.DatabaseBytes)})";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Data.Common.DbException)
            {
                _cacheInfoText.Text = "";
            }
        }

        /// <inheritdoc />
        public void Info(string message)
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(() => Log(message));
        }

        private void Log(string message)
        {
            _logBuffer.Append(DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture)).Append("  ").Append(message).Append("\r\n");
            if (_logBuffer.Length > 64_000)
                _logBuffer.Remove(0, _logBuffer.Length - 48_000);
            _logBox.Text = _logBuffer.ToString();
            _logBox.SelectionStart = _logBox.TextLength;
            _logBox.ScrollToCaret();
        }

        /// <summary>
        /// Failures a task reports and the user can act on (network, disk, permissions, bad or changed data).
        /// Anything else is a defect and reaches AnimeStudio's unhandled-exception handler.
        /// </summary>
        private static bool IsOperationalFailure(Exception ex) => ex is LauncherApiException or HttpRequestException or IOException
            or UnauthorizedAccessException or InvalidDataException or JsonException or System.Data.Common.DbException
            or InsufficientDiskSpaceException or ProtectedPathException;

        private void SetProgress(double fraction, bool indeterminate = false)
        {
            _progress.Style = indeterminate ? ProgressBarStyle.Marquee : ProgressBarStyle.Continuous;
            if (!indeterminate)
                _progress.Value = (int)Math.Round(Math.Clamp(fraction, 0, 1) * _progress.Maximum);
        }

        private async Task RunBusyAsync(string what, Func<CancellationToken, Task> work)
        {
            if (_cts is not null)
            {
                _statusText.Text = $"Busy: wait for the current task or click Cancel before running '{what}'";
                Log($"busy: cannot start '{what}' while another task is running (click Cancel first)");
                return;
            }
            _cts = new CancellationTokenSource();
            _cancel.Enabled = true;
            _recheckButton.Enabled = _quickCrawlButton.Enabled = _clearCacheButton.Enabled = false;
            SetProgress(0, indeterminate: true);
            _statusText.Text = what + "...";
            try
            {
                await work(_cts.Token);
                _statusText.Text = what + ": done";
            }
            catch (OperationCanceledException)
            {
                _statusText.Text = what + ": cancelled";
            }
            catch (Exception ex) when (IsOperationalFailure(ex))
            {
                _statusText.Text = what + ": " + ex.Message;
                Log($"error ({ex.GetType().Name}): {ex.Message}");
            }
            finally
            {
                _cts.Dispose();
                _cts = null;
                _activeEngine = null;
                _cancel.Enabled = false;
                _pauseButton.Enabled = false;
                _pauseButton.Text = "Pause";
                _recheckButton.Enabled = _quickCrawlButton.Enabled = _clearCacheButton.Enabled = true;
                SetProgress(0);
                UpdateCacheStats();
            }
        }

        private void OnPause()
        {
            if (_activeEngine is null) return;
            _activeEngine.Pause.Toggle();
            _pauseButton.Text = _activeEngine.Pause.IsPaused ? "Resume" : "Pause";
        }

        private string? PickFolder(string description, string? start)
        {
            using var dialog = new FolderBrowserDialog { Description = description, UseDescriptionForTitle = true, SelectedPath = Directory.Exists(start) ? start! : "" };
            return dialog.ShowDialog(this) == DialogResult.OK ? dialog.SelectedPath : null;
        }

        private string? PickSaveJson(string suggestedName)
        {
            using var dialog = new SaveFileDialog { FileName = suggestedName + ".json", Filter = "JSON (*.json)|*.json|All files (*.*)|*.*", OverwritePrompt = true };
            return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
        }

        private async Task OnBrowseRootAsync()
        {
            var folder = PickFolder("Choose the download root folder", Root);
            if (string.IsNullOrEmpty(folder)) return;
            _rootBox.Text = folder;
            SaveUiSettings();
            await InitializeFromCacheAsync();
        }

        private void OnRootTextChanged()
        {
            if (_initializing) return;
            OnInstallInputChanged();
            _snapshotListRequest++;
            ClearSnapshotPreview();
            _snapList.ItemsSource = null;
            _snapMetaText.Text = "";
        }

        private async Task OnRootChangedAsync()
        {
            if (_initializing || string.IsNullOrWhiteSpace(Root)) return;
            string full;
            try { full = Path.GetFullPath(Root); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                Log("invalid download root: " + ex.Message);
                return;
            }
            if (!string.Equals(_cacheRoot, full, StringComparison.OrdinalIgnoreCase))
            {
                SaveUiSettings();
                await InitializeFromCacheAsync();
            }
        }

        private Task OnBrowseGameAsync()
        {
            var folder = PickFolder("Choose the Endfield game folder (it has *_Data\\StreamingAssets)", _gameBox.Text);
            if (!string.IsNullOrEmpty(folder))
            {
                _gameBox.Text = folder;
                SaveUiSettings();
            }
            return Task.CompletedTask;
        }

        private void OnClearCache()
        {
            var cache = EnsureCache(Root);
            cache.ClearManifestCache();
            UpdateCacheStats(cache);
            Log("cleared cached manifests and install scans");
        }

        // ---------------- recheck and catalogue ----------------

        private Task RunRecheckCoreAsync(bool skipRemoteCheck, string label) => RunBusyAsync(label, async ct =>
        {
            var root = Root;
            var options = new RecheckOptions
            {
                Root = root,
                Concurrency = Concurrency,
                Crawl = RecheckRunner.DefaultCrawl(root),
                SkipRemoteCheck = skipRemoteCheck,
            };
            var progress = new Progress<RecheckProgress>(p =>
            {
                SetProgress(p.Total > 0 ? (double)p.Done / p.Total : 0, indeterminate: p.Total <= 1);
                _statusText.Text = $"{label}: {p.Stage} {p.Done}/{p.Total}";
            });
            var result = await Task.Run(() => new RecheckRunner(options, this).RunAsync(progress, ct), ct);
            Log($"{label.ToLowerInvariant()} done: {result.Catalogue.Items.Count:N0} items; added {result.Diff.Added.Count}, removed {result.Diff.Removed.Count}, changed {result.Diff.Changed.Count}; report {result.ReportPath}");
            await LoadCatalogueAsync();
            await LoadIndexAsync();
        });

        private CatalogueQuery CurrentCatalogueQuery()
        {
            var source = _sourceCombo.SelectedIndex > 0 ? (string)_sourceCombo.SelectedItem! : null;
            LocalState? state = _stateCombo.SelectedIndex > 0 ? Enum.Parse<LocalState>((string)_stateCombo.SelectedItem!) : null;
            return new CatalogueQuery
            {
                Source = source,
                LocalState = state,
                UnavailableOnly = _unavailableOnly.Checked,
                Search = NullIfBlank(_catSearch.Text),
                Extensions = SplitList(_catExt.Text),
            };
        }

        private async Task LoadCatalogueAsync()
        {
            var root = Root;
            if (root.Length == 0) return;
            var query = CurrentCatalogueQuery();
            var (result, tree) = await Task.Run(() =>
            {
                var q = EnsureCache(root).QueryCatalogue(query);
                return (q, ManifestTreeNode.Build(q.Items.Select(i => i.ToEntry())));
            });
            _selectedCatNode = null;
            if (result.TotalInCatalogue == 0)
            {
                _catFiltered = new();
                _catTree.Nodes.Clear();
                _catList.ItemsSource = null;
                _statusText.Text = "No catalogue yet: use Quick crawl or Recheck all.";
                return;
            }
            _catFiltered = result.Items;
            FolderTree.Fill(_catTree, tree);
            ShowCatRows(_catFiltered);
            _statusText.Text = $"Catalogue {result.RunId}: {result.TotalMatched:N0} of {result.TotalInCatalogue:N0} items, {Format.Bytes(result.TotalMatchedBytes)}";
        }

        private void ShowCatRows(IEnumerable<CatalogueItem> items) => _catList.ItemsSource = items.Select(i => new CatRow(i)).ToList();

        private IEnumerable<CatalogueItem> UnderNode(ManifestTreeNode node)
        {
            var prefix = node.FullPath + "/";
            return _catFiltered.Where(i => (i.Source + "/" + i.Path).StartsWith(prefix, StringComparison.Ordinal));
        }

        private async void OnCatTreeSelected(ManifestTreeNode node)
        {
            _selectedCatNode = node;
            var rows = await Task.Run(() => UnderNode(node).Select(i => new CatRow(i)).ToList());
            if (ReferenceEquals(_selectedCatNode, node))
                _catList.ItemsSource = rows;
        }

        private List<CatalogueItem> SelectedCatalogueItems()
        {
            var rows = _catList.SelectedRows.OfType<CatRow>().Select(r => r.Item).ToList();
            if (rows.Count > 0) return rows;
            return _selectedCatNode is { } node ? UnderNode(node).ToList() : new List<CatalogueItem>();
        }

        private async Task OnDownloadCatalogueAsync()
        {
            var items = SelectedCatalogueItems().Where(i => i.Check?.Ok != false).ToList();
            if (items.Count == 0)
            {
                Log("select rows or a folder first");
                return;
            }
            var root = Root;
            var byDest = new Dictionary<string, CatalogueItem>(StringComparer.OrdinalIgnoreCase);
            var requests = new List<DownloadRequest>(items.Count);
            foreach (var item in items)
            {
                if (item.Kind == ItemKind.ApiSnapshot) continue;
                var dest = CatalogueLocal.PathOf(root, item);
                byDest[Path.GetFullPath(dest)] = item;
                requests.Add(new DownloadRequest(item.Url, dest, item.Size ?? item.Check?.Size, item.Md5, item.Source + "/" + item.Path));
            }
            if (requests.Count == 0)
            {
                Log("nothing to download (API snapshots are already saved locally)");
                return;
            }
            var results = await DownloadAsync(requests);
            if (results is null) return;
            var updates = new List<(string Key, LocalState State)>();
            foreach (var r in results)
            {
                if (!byDest.TryGetValue(Path.GetFullPath(r.Request.DestinationPath), out var item)) continue;
                LocalState? state = r.Outcome switch
                {
                    DownloadOutcome.Completed or DownloadOutcome.AlreadyPresent => LocalState.UpToDate,
                    DownloadOutcome.Canceled => LocalState.Partial,
                    _ => null,
                };
                if (state is { } s)
                {
                    item.Local = s;
                    updates.Add((item.Key, s));
                }
            }
            if (updates.Count > 0)
            {
                await Task.Run(() => EnsureCache(root).UpdateCatalogueLocalStates(updates));
                ShowCatRows(_selectedCatNode is { } node ? UnderNode(node) : _catFiltered);
            }
        }

        private async Task OnExportCatalogueAsync()
        {
            var path = PickSaveJson("catalogue-selection");
            if (string.IsNullOrEmpty(path)) return;
            var items = SelectedCatalogueItems();
            if (items.Count == 0) items = _catFiltered;
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(items, new JsonSerializerOptions(CatalogueDocument.JsonOptions) { WriteIndented = true }));
            Log($"exported {items.Count:N0} items to {path}");
        }

        private void OnOpenReport()
        {
            var report = Path.Combine(Root, "catalogue", "report.md");
            if (File.Exists(report)) Process.Start(new ProcessStartInfo(report) { UseShellExecute = true });
            else Log("no report yet: run Quick crawl or Recheck all");
        }

        private async Task OnPreviewCatalogueAsync()
        {
            if (_catList.SelectedItem is not CatRow row)
            {
                Log("select a catalogue row to preview");
                return;
            }
            var localPath = CatalogueLocal.PathOf(Root, row.Item);
            if (File.Exists(localPath))
            {
                PreviewDialogs.ShowFile(this, row.Path, localPath, row.Item.Url, row.Item.Md5);
                return;
            }
            var root = Root;
            var snapshot = await Task.Run(() => EnsureCache(root).GetSnapshotText(row.Item.Key));
            if (snapshot is not null)
                PreviewDialogs.ShowText(this, row.Path, Json.Pretty(snapshot), row.Item.Url);
            else
                Log($"not downloaded yet: {row.Path} (download it first to preview it)");
        }

        // ---------------- versions ----------------

        private async Task LoadIndexAsync()
        {
            var root = Root;
            _index = await Task.Run(() => EnsureCache(root).LoadVersionIndex());
            ShowVersions();
        }

        private void ShowVersions()
        {
            if (_channelCombo.SelectedItem is not ChannelProfile channel) return;
            var rows = _index.Sorted().Where(x => x.Channel == channel.Key).Select(x => new VersionRow(x)).ToList();
            _versionList.ItemsSource = rows;
            var fulls = rows.Where(r => r.Entry.Kind == PackageKind.Full).Select(r => r.Entry.Version).Distinct().ToList();
            Fill(_diffFrom, fulls, selected: 1);
            Fill(_diffTo, fulls, selected: 0);
        }

        private Task OnRefreshVersionsAsync() => RunBusyAsync("Refresh history", async ct =>
        {
            var root = Root;
            var indexPath = IndexPath;
            using var api = new LauncherApiClient();
            var discovery = new VersionDiscovery(api, this);
            var index = await VersionIndex.LoadAsync(indexPath, ct);
            await Task.Run(async () =>
            {
                await discovery.AddCommunityArchiveAsync(index, KnownChannels.All, ct);
                await discovery.AddLiveAsync(index, KnownChannels.All, ct);
                await discovery.AddWaybackAsync(index, ct);
                await index.SaveAsync(indexPath, ct);
                EnsureCache(root).SaveVersionIndex(index);
            }, ct);
            await LoadIndexAsync();
        });

        private Task OnVerifyVersionsAsync() => RunBusyAsync("Verify availability", async ct =>
        {
            var root = Root;
            var indexPath = IndexPath;
            var channelKey = Channel.Key;
            var concurrency = Concurrency;
            using var api = new LauncherApiClient(PoliteHttp.CreateClient(concurrency));
            var entries = _index.Sorted().Where(x => x.Channel == channelKey).ToList();
            var done = 0;
            var progress = new Progress<VersionIndexEntry>(_ => SetProgress(entries.Count > 0 ? (double)++done / entries.Count : 0));
            await Task.Run(() => new AvailabilityChecker(api, concurrency).CheckAllAsync(entries, progress, ct), ct);
            await _index.SaveAsync(indexPath, ct);
            await Task.Run(() => EnsureCache(root).SaveVersionIndex(_index), ct);
            ShowVersions();
        });

        private async Task OnDownloadPackageAsync()
        {
            if (_versionList.SelectedItem is not VersionRow row)
            {
                Log("select a package first");
                return;
            }
            await DownloadAsync(DownloadLayout.ForEntry(Root, row.Entry));
        }

        private async Task OnBrowseFilesAsync()
        {
            if (_versionList.SelectedItem is not VersionRow { Entry: { Kind: PackageKind.Full, FilePath: { Length: > 0 } } entry })
            {
                Log("select a full package to browse its files");
                return;
            }
            var root = Root;
            var force = _forceManifestRefresh.Checked;
            await RunBusyAsync("Load manifest", async ct =>
            {
                var sw = Stopwatch.StartNew();
                _manifest = await Task.Run(async () =>
                {
                    using var api = new LauncherApiClient();
                    return await new ManifestService(api, EnsureCache(root)).LoadGameFilesAsync(entry.Version, entry.FilePath!, entry.GameFilesMd5, ct, force);
                }, ct);
                _diff = null;
                _filesTitle.Text = $"Files of {entry.Channel} {entry.Version}";
                await ApplyFileFilterAsync();
                Log($"loaded {_manifest.Files.Count:N0} files ({Format.Bytes(_manifest.TotalSize)}) for {entry.Version} in {sw.ElapsedMilliseconds} ms{(force ? " (refreshed)" : "")}");
            });
        }

        private async Task OnDownloadForAnimeStudioAsync()
        {
            if (_versionList.SelectedItem is not VersionRow { Entry: { Kind: PackageKind.Full, FilePath: { Length: > 0 } } entry } ||
                !entry.Platform.Equals("Windows", StringComparison.OrdinalIgnoreCase))
            {
                Log("select a Windows full package in the version list");
                return;
            }
            var root = Root;
            List<DownloadRequest>? requests = null;
            await RunBusyAsync("Prepare AnimeStudio download", async ct =>
            {
                using var api = new LauncherApiClient();
                var manifest = await new ManifestService(api, EnsureCache(root)).LoadGameFilesAsync(entry.Version, entry.FilePath!, entry.GameFilesMd5, ct);
                requests = DownloadLayout.ForFiles(root, entry.Channel, entry.Platform, manifest, AnimeStudioLayout.SelectWindowsFiles(manifest));
            });
            if (requests != null && await DownloadAsync(requests, requireVerification: true) is { } results &&
                results.All(result => result.Outcome is DownloadOutcome.Completed or DownloadOutcome.AlreadyPresent))
                OfferOpen(DownloadLayout.VersionFolder(root, entry.Channel, entry.Platform, entry.Version));
        }

        private void OfferOpen(string folder)
        {
            Log($"ready for AnimeStudio: {folder}");
            if (_openInAnimeStudio != null &&
                MessageBox.Show(this, $"Downloaded and verified.\n\n{folder}\n\nOpen it in AnimeStudio now?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                _openInAnimeStudio(folder);
        }

        private Task OnDiffAsync()
        {
            if (_diffFrom.SelectedItem is not string from || _diffTo.SelectedItem is not string to) return Task.CompletedTask;
            var root = Root;
            var channelKey = Channel.Key;
            var force = _forceManifestRefresh.Checked;
            return RunBusyAsync("Diff", async ct =>
            {
                var sw = Stopwatch.StartNew();
                var index = _index;
                var (manifest, diff) = await Task.Run(async () =>
                {
                    using var api = new LauncherApiClient();
                    var service = new ManifestService(api, EnsureCache(root));
                    var a = index.Find(channelKey, from) ?? throw new InvalidDataException($"{channelKey} {from} is not in the version history");
                    var b = index.Find(channelKey, to) ?? throw new InvalidDataException($"{channelKey} {to} is not in the version history");
                    var older = await service.LoadGameFilesAsync(a.Version, a.FilePath!, a.GameFilesMd5, ct, force);
                    var newer = await service.LoadGameFilesAsync(b.Version, b.FilePath!, b.GameFilesMd5, ct, force);
                    return (newer, ManifestDiff.Compare(older.Files, newer.Files));
                }, ct);
                _manifest = manifest;
                _diff = diff;
                _filesTitle.Text = $"Diff {from} -> {to}: +{diff.Count(ChangeKind.Added)} -{diff.Count(ChangeKind.Removed)} ~{diff.Count(ChangeKind.Modified)} moved {diff.Count(ChangeKind.Moved)}, unchanged {diff.Unchanged}, fetch {Format.Bytes(diff.BytesToFetch)}";
                await ApplyFileFilterAsync();
                Log($"diff {from} -> {to} computed in {sw.ElapsedMilliseconds} ms");
            });
        }

        private async Task ApplyFileFilterAsync()
        {
            if (_manifest is null) return;
            var filter = new ManifestFilter { Search = NullIfBlank(_fileSearch.Text), Extensions = SplitList(_fileExt.Text), Globs = SplitList(_fileGlob.Text) };
            var manifest = _manifest;
            var diff = _diff;
            var (filtered, tree, rows) = await Task.Run(() =>
            {
                if (diff is not null)
                {
                    var changes = diff.Changes.Where(c => filter.Matches(c.New ?? c.Old!)).ToList();
                    var files = changes.Select(c => c.New ?? c.Old!).ToList();
                    return (files, ManifestTreeNode.Build(files), changes.Select(c => new FileRow(c.New ?? c.Old!, c.Kind.ToString())).ToList());
                }
                var all = filter.Apply(manifest.Files).ToList();
                return (all, ManifestTreeNode.Build(all), all.Select(f => new FileRow(f, "")).ToList());
            });
            _fileFiltered = filtered;
            FolderTree.Fill(_fileTree, tree);
            _fileList.ItemsSource = rows;
        }

        private async void OnFileTreeSelected(ManifestTreeNode node)
        {
            var prefix = node.FullPath + "/";
            var filtered = _fileFiltered;
            var diff = _diff;
            _fileList.ItemsSource = await Task.Run(() =>
            {
                var change = diff?.Changes.ToDictionary(c => c.Path, c => c.Kind.ToString(), StringComparer.Ordinal);
                return filtered.Where(f => f.Path.StartsWith(prefix, StringComparison.Ordinal))
                    .Select(f => new FileRow(f, change is not null && change.TryGetValue(f.Path, out var kind) ? kind : "")).ToList();
            });
        }

        private async Task OnDownloadFilesAsync()
        {
            if (_manifest is null) return;
            var manifest = _manifest;
            var files = _fileList.SelectedRows.OfType<FileRow>().Select(r => r.Entry).Where(f => manifest.Files.Contains(f)).ToList();
            if (files.Count == 0)
            {
                Log("select files in the list first");
                return;
            }
            var entry = _index.Find(Channel.Key, manifest.Version);
            await DownloadAsync(DownloadLayout.ForFiles(Root, Channel.Key, entry?.Platform ?? "Windows", manifest, files));
        }

        private async Task OnExportFilesAsync()
        {
            if (_manifest is null) return;
            var path = PickSaveJson($"manifest-{_manifest.Version}");
            if (string.IsNullOrEmpty(path)) return;
            if (_diff is not null)
                await File.WriteAllTextAsync(path, JsonSerializer.Serialize(_diff, new JsonSerializerOptions { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } }));
            else
                await new FileManifest(_manifest.Kind, _manifest.Version, _manifest.BaseUrl, _fileFiltered).ExportAsync(path);
            Log("exported " + path);
        }

        // ---------------- install check ----------------

        private InstallScanContext? CurrentInstallContext()
        {
            var game = _gameBox.Text.Trim();
            var root = Root;
            if (game.Length == 0 || root.Length == 0 || _installChannel.SelectedItem is not ChannelProfile channel ||
                _installPlatform.SelectedItem is not string platform)
                return null;
            try
            {
                return new InstallScanContext(Path.TrimEndingDirectorySeparator(Path.GetFullPath(game)),
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)), channel, platform, _installGameFiles.Checked, _installHash.Checked);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
            {
                return null;
            }
        }

        private void OnInstallInputChanged()
        {
            if (_initializing) return;
            _installScan = null;
            _installList.ItemsSource = null;
        }

        private static InstallRow WithFetchedCounts(InstallRow row)
        {
            var fetched = 0;
            long remaining = 0;
            foreach (var request in row.Requests)
            {
                var info = new FileInfo(request.DestinationPath);
                if (info.Exists && (request.ExpectedSize is null || info.Length == request.ExpectedSize))
                    fetched++;
                else
                    remaining += request.ExpectedSize ?? 0;
            }
            return row with { FetchedCount = fetched, RemainingBytes = remaining };
        }

        private static string? TryReadLocalResVersion(string gameFolder)
        {
            try
            {
                foreach (var root in InstallScanner.ResourceRoots(gameFolder))
                {
                    var index = Path.Combine(root, "index_main.json");
                    if (!File.Exists(index)) continue;
                    var decoded = AnimeStudio.Packages.Crypto.ManifestCodecs.DecodeResourceIndex(File.ReadAllBytes(index));
                    using var document = JsonDocument.Parse(decoded);
                    if (document.RootElement.TryGetProperty("version", out var v) && v.GetString() is { Length: > 0 } version)
                        return version;
                }
            }
            catch (Exception ex) when (ex is IOException or FormatException or JsonException or InvalidDataException)
            {
                // The local version is informational only.
            }
            return null;
        }

        private async Task TryRestoreInstallScanAsync()
        {
            if (CurrentInstallContext() is not { } scan) return;
            var cached = await Task.Run(() => EnsureCache(scan.Root).TryGetInstallScan(scan.CacheKey));
            if (cached is null) return;
            try
            {
                var rows = JsonSerializer.Deserialize<List<InstallRow>>(cached.Value.PayloadJson, ApiJson.Options);
                if (rows is null) return;
                var refreshed = await Task.Run(() => rows.Select(WithFetchedCounts).ToList());
                if (_installScan is not null || CurrentInstallContext() != scan) return;
                _installScan = scan;
                _installList.ItemsSource = refreshed;
                Log($"restored cached install check from {cached.Value.ScannedAt.ToLocalTime():yyyy-MM-dd HH:mm} ({refreshed.Sum(r => r.Requests.Count)} gaps, {refreshed.Sum(r => r.FetchedCount)} already in packages folder)");
            }
            catch (JsonException ex)
            {
                Log("cached install check is unreadable; run Scan again: " + ex.Message);
            }
        }

        private async Task ScanInstallAsync()
        {
            if (CurrentInstallContext() is not { } scan || !ToolSettings.LooksLikeGameFolder(scan.Game))
            {
                Log("set a valid game folder and download root, then run Scan");
                return;
            }
            SaveUiSettings();
            var (game, root, channel, platform, withGameFiles, hash) = scan;
            var force = _forceManifestRefresh.Checked;
            await RunBusyAsync("Install check", async ct =>
            {
                _installScan = null;
                _installList.ItemsSource = null;
                var (rows, localRes, liveRes, gameVersion) = await Task.Run(async () =>
                {
                    var cache = EnsureCache(root);
                    using var api = new LauncherApiClient();
                    var service = new ManifestService(api, cache);
                    var latest = await api.GetLatestGameAsync(channel, null, ct);
                    var resources = await api.GetLatestResourcesAsync(channel, platform, latest, ct);
                    var localVersion = TryReadLocalResVersion(game);
                    var list = new List<InstallRow>();
                    foreach (var bundle in resources.Resources)
                    {
                        var manifest = await service.LoadResourceIndexAsync(bundle, ct, force);
                        var report = await InstallScanner.CompareResourcesAsync(game, manifest.Files, hash, ct);
                        var indexUpdate = InstallApplier.ForResourceIndex(game, bundle);
                        foreach (var category in report.Categories)
                        {
                            var gaps = report.Gaps.Where(g => g.Category == category.Category).Select(g => g.Entry).ToList();
                            var requests = DownloadLayout.ForFiles(root, channel.Key, platform, manifest, gaps);
                            var applies = gaps.Zip(requests, (entry, request) => InstallApplier.ForResourceGap(game, request, entry)).ToList();
                            list.Add(WithFetchedCounts(new InstallRow(bundle.Name + "/" + category.Category, category, requests, 0, -1, applies, indexUpdate)));
                        }
                    }
                    if (withGameFiles)
                    {
                        var package = await service.LoadGameFilesAsync(latest, ct, force);
                        var report = await InstallScanner.CompareGameFilesAsync(game, package.Files, hash, ct);
                        foreach (var category in report.Categories)
                        {
                            var gaps = report.Gaps.Where(g => g.Category == category.Category).Select(g => g.Entry).ToList();
                            var requests = DownloadLayout.ForFiles(root, channel.Key, platform, package, gaps);
                            var applies = gaps.Zip(requests, (entry, request) => InstallApplier.ForGameFileGap(game, request, entry)).ToList();
                            list.Add(WithFetchedCounts(new InstallRow(category.Category, category, requests, 0, -1, applies, null)));
                        }
                    }
                    var ordered = list.OrderByDescending(r => r.Totals.MissingBytes).ToList();
                    cache.PutInstallScan(scan.CacheKey, JsonSerializer.Serialize(ordered, ApiJson.Options));
                    return (ordered, localVersion, resources.ResVersion, latest.Version);
                }, ct);
                if (CurrentInstallContext() != scan)
                {
                    Log("install inputs changed during the scan; run Scan again");
                    return;
                }
                _installScan = scan;
                _installList.ItemsSource = rows;
                var remaining = rows.Sum(r => r.RemainingBytes >= 0 ? r.RemainingBytes : r.Totals.MissingBytes);
                Log($"install check ({gameVersion}): local res {localRes ?? "?"} vs live {liveRes}; {rows.Sum(r => r.Requests.Count)} gaps ({rows.Sum(r => r.FetchedCount)} already in packages folder, {Format.Bytes(remaining)} remaining)");
            });
        }

        private static bool IsOptionalLanguageCategory(string category) =>
            category.Contains("voice-", StringComparison.OrdinalIgnoreCase) || category.Contains("lipsync-", StringComparison.OrdinalIgnoreCase);

        private async Task OnDownloadAndInstallAsync()
        {
            if (_cts is not null)
            {
                Log("busy: wait for the current task or cancel it");
                return;
            }
            if (_installScan is not { } scan || CurrentInstallContext() != scan ||
                !ToolSettings.LooksLikeGameFolder(scan.Game) || _installList.ItemsSource is not List<InstallRow> allRows)
            {
                Log("run Scan for the current game and download folders, channel and platform");
                return;
            }
            var game = scan.Game;
            var root = scan.Root;
            var allGapRows = allRows.Where(r => r.Requests.Count > 0).ToList();
            if (allGapRows.Count == 0)
            {
                Log("no missing or different files to install");
                return;
            }
            if (allGapRows.Any(r => r.ApplyItems is null || r.ApplyItems.Count != r.Requests.Count))
            {
                Log("cached scan is from an older format: click Scan once to refresh apply paths");
                return;
            }

            var selectedGapRows = _installList.SelectedRows.OfType<InstallRow>().Where(r => r.Requests.Count > 0).ToList();
            using var dialog = new InstallDialog(game, root, allGapRows, selectedGapRows, IsOptionalLanguageCategory);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            if (_installScan != scan || CurrentInstallContext() != scan || !ReferenceEquals(_installList.ItemsSource, allRows))
            {
                Log("install inputs changed; scan again before applying");
                return;
            }
            var chosenRows = dialog.ChosenRows();
            if (chosenRows.Count == 0)
            {
                Log("no categories matched the selected options");
                return;
            }
            if (InstallApplier.IsGameRunning())
            {
                Log("error: Endfield.exe is running; close the game before installing files");
                return;
            }

            var requests = chosenRows.SelectMany(r => r.Requests).ToList();
            var applyItems = chosenRows.SelectMany(r => r.ApplyItems!).ToList();
            var indexUpdates = dialog.UpdateIndexes ? dialog.CompleteIndexes(chosenRows) : new List<ResourceIndexUpdate>();
            var concurrency = Concurrency;
            var appliedOk = false;

            await RunBusyAsync("Download & install", async ct =>
            {
                // Stage 1: download and MD5-verify into the packages root; the game folder stays protected.
                var protectedRoots = DownloadLayout.DefaultProtectedRoots.ToList();
                protectedRoots.Add(game);
                using var engine = new DownloadEngine(new DownloadOptions { MaxConcurrency = concurrency, VerifyMd5 = true, ProtectedRoots = protectedRoots, SkipPreflight = true });
                _statusText.Text = $"Preflight check ({requests.Count:N0} files)...";
                var need = await Task.Run(() => engine.Preflight(requests), ct);
                _activeEngine = engine;
                _pauseButton.Enabled = true;
                Log($"[install] downloading {requests.Count:N0} files ({Format.Bytes(need.Values.Sum())} remaining, MD5 verified) to staging...");
                var results = await Task.Run(() => engine.RunAsync(requests, DownloadProgressReporter("Download "), ct), ct);
                _pauseButton.Enabled = false;
                _activeEngine = null;

                var failed = results.Where(r => r.Outcome == DownloadOutcome.Failed).ToList();
                var canceled = results.Count(r => r.Outcome == DownloadOutcome.Canceled);
                foreach (var f in failed) Log($"FAILED {f.Request.Name}: {f.Error}");
                if (failed.Count > 0 || canceled > 0)
                {
                    Log($"[install] apply aborted: {failed.Count} failed, {canceled} cancelled; the game folder was not modified");
                    return;
                }
                if (_installScan != scan || CurrentInstallContext() != scan)
                {
                    Log("install inputs changed during the download; files are staged and the game folder was not modified");
                    return;
                }

                // Stage 2: verify and apply to the confirmed game folder.
                Log($"[install] applying {applyItems.Count:N0} verified files{(indexUpdates.Count > 0 ? $" + {indexUpdates.Count} index file(s)" : "")} to {game}...");
                var applyProgress = new Progress<InstallApplyProgress>(p =>
                {
                    SetProgress(p.Total > 0 ? (double)p.Done / p.Total : 0);
                    _statusText.Text = $"Installing {p.Done}/{p.Total}: {p.CurrentFile}";
                });
                var applied = await Task.Run(async () =>
                {
                    using var api = indexUpdates.Count > 0 ? new LauncherApiClient() : null;
                    return await InstallApplier.ApplyAsync(game, root, applyItems, indexUpdates, api, checkGameRunning: true, applyProgress, ct);
                }, ct);
                Log($"[install] done: applied {applied.Applied} files, updated {applied.IndexesUpdated} index(es), backed up {applied.BackedUp} file(s)" +
                    (applied.BackupDirectory is { } backups ? $" to {backups}" : ""));
                appliedOk = true;
            });
            if (appliedOk)
                await ScanInstallAsync();
        }

        private async Task OnDownloadGapsAsync()
        {
            if (_installScan is not { } scan || CurrentInstallContext() != scan)
            {
                Log("run Scan before downloading gaps for the current selection");
                return;
            }
            var requests = _installList.SelectedRows.OfType<InstallRow>().SelectMany(r => r.Requests).ToList();
            if (requests.Count == 0)
            {
                Log("select categories with gaps first");
                return;
            }
            await DownloadAsync(requests);
            if (_installList.ItemsSource is List<InstallRow> rows)
            {
                var refreshed = await Task.Run(() => rows.Select(WithFetchedCounts).ToList());
                if (_installScan == scan && CurrentInstallContext() == scan && ReferenceEquals(_installList.ItemsSource, rows))
                    _installList.ItemsSource = refreshed;
            }
        }

        // ---------------- responses and snapshots ----------------

        private async Task LoadSnapshotsAsync()
        {
            var request = ++_snapshotListRequest;
            var root = Root;
            if (root.Length == 0) return;
            var source = _snapSourceCombo.SelectedIndex > 0 ? (string)_snapSourceCombo.SelectedItem! : null;
            var search = NullIfBlank(_snapSearch.Text);
            var list = await Task.Run(() => EnsureCache(root).ListSnapshots(source, search));
            if (request != _snapshotListRequest || Root != root) return;
            _snapList.ItemsSource = list.Select(s => new SnapshotRow(s)).ToList();
            if (list.Count == 0)
                _snapMetaText.Text = "No snapshots stored yet: click 'Fetch live responses' or run 'Quick crawl'.";
        }

        private async Task OnRefreshSnapshotsAsync()
        {
            var root = Root;
            var imported = await Task.Run(() => EnsureCache(root).ImportDiskSnapshots(root));
            await LoadSnapshotsAsync();
            UpdateCacheStats();
            if (imported > 0) Log($"imported {imported} JSON snapshots from disk into the cache");
        }

        private void ClearSnapshotPreview()
        {
            _snapshotSelectionRequest++;
            _loadedSnapshot = null;
            _snapViewerBox.Text = "";
        }

        private LoadedSnapshot? CurrentSnapshot() =>
            _loadedSnapshot is { } snapshot && snapshot.Root == Root && ReferenceEquals(snapshot.Row, _snapList.SelectedItem) ? snapshot : null;

        private async Task OnSnapSelectedAsync()
        {
            if (_initializing) return;
            if (_snapList.SelectedItem is SnapshotRow same && _loadedSnapshot?.Row == same) return;
            ClearSnapshotPreview();
            if (_snapList.SelectedItem is not SnapshotRow row)
            {
                _snapMetaText.Text = "";
                return;
            }
            var request = _snapshotSelectionRequest;
            var root = Root;
            _snapMetaText.Text = $"Loading {row.Source}/{row.Path}...";
            string? formatted;
            try
            {
                formatted = await Task.Run(() => EnsureCache(root).GetSnapshotText(row.Summary.Key) is { } raw ? Json.Pretty(raw) : null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Data.Common.DbException)
            {
                if (request == _snapshotSelectionRequest && Root == root)
                    _snapMetaText.Text = $"Could not read {row.Source}/{row.Path}: {ex.Message}";
                return;
            }
            if (request != _snapshotSelectionRequest || Root != root || !ReferenceEquals(row, _snapList.SelectedItem))
                return;
            if (formatted is null)
            {
                _snapMetaText.Text = $"{row.Source}/{row.Path} (payload unavailable)";
                return;
            }
            _loadedSnapshot = new LoadedSnapshot(row, root, formatted);
            const int previewLimit = 512 * 1024;
            var truncated = formatted.Length > previewLimit;
            _snapMetaText.Text = $"{row.Source}/{row.Path}  •  {Format.Bytes(row.Summary.Size)}  •  {row.Summary.CapturedAt.ToLocalTime():yyyy-MM-dd HH:mm:ss}  •  {row.Summary.Url}" +
                                (truncated ? "  [preview truncated to 512 KiB; use Copy or Export for the full text]" : "");
            _snapViewerBox.Text = (truncated ? formatted[..previewLimit] + Environment.NewLine + "... (truncated)" : formatted).ReplaceLineEndings("\r\n");
        }

        private void OnCopySnapshot()
        {
            if (CurrentSnapshot() is not { } snapshot)
            {
                Log("select a snapshot and wait for it to load");
                return;
            }
            Clipboard.SetText(snapshot.Text);
            Log($"copied {snapshot.Row.Path} ({Format.Bytes(snapshot.Text.Length)}) to the clipboard");
        }

        private async Task OnExportSnapshotAsync()
        {
            if (CurrentSnapshot() is not { } snapshot)
            {
                Log("select a snapshot and wait for it to load");
                return;
            }
            var name = Path.GetFileNameWithoutExtension(snapshot.Row.Path);
            var path = PickSaveJson(string.IsNullOrEmpty(name) ? "snapshot" : name);
            if (string.IsNullOrEmpty(path)) return;
            await File.WriteAllTextAsync(path, snapshot.Text);
            Log("exported " + path);
        }

        private Task OnFetchLiveResponsesAsync()
        {
            var root = Root;
            var channel = _snapChannelCombo.SelectedItem as ChannelProfile ?? KnownChannels.All[0];
            var platform = _snapPlatformCombo.SelectedItem as string ?? "Windows";
            return RunBusyAsync("Fetch live responses", async ct =>
            {
                var saved = await Task.Run(async () =>
                {
                    var cache = EnsureCache(root);
                    using var api = new LauncherApiClient();
                    var count = 0;

                    async Task SaveAsync(string source, string relative, string url, string text)
                    {
                        var bytes = Encoding.UTF8.GetBytes(text);
                        var file = DownloadLayout.SafeRelative(Path.Combine(root, source), relative);
                        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                        await File.WriteAllBytesAsync(file, bytes, ct);
                        cache.PutSnapshot(source, relative, url, bytes);
                        count++;
                    }

                    // 1. game/get_latest and game/get_latest_resources
                    var latestUri = LauncherApiClient.BuildGameLatestUri(channel, null);
                    var latestJson = await api.GetLatestGameRawAsync(channel, null, ct);
                    await SaveAsync("game-api", $"{channel.Key}/get_latest.json", latestUri.ToString(), latestJson);
                    Info($"fetched {channel.Key}/get_latest.json ({Format.Bytes(latestJson.Length)})");
                    var latest = JsonSerializer.Deserialize<GameLatestResponse>(latestJson, ApiJson.Options);
                    if (latest?.Package is not null)
                    {
                        var resourcesJson = await api.GetLatestResourcesRawAsync(channel, platform, latest, ct);
                        await SaveAsync("game-api", $"{channel.Key}/{platform}/get_latest_resources.json", $"get_latest_resources:{channel.Key}/{platform}", resourcesJson);
                        Info($"fetched {channel.Key}/{platform}/get_latest_resources.json ({Format.Bytes(resourcesJson.Length)})");
                    }

                    // 2. launcher/get_latest and get_latest_launcher
                    var query = $"appcode={channel.LauncherAppCode}&channel={channel.Channel}&sub_channel={channel.LauncherSubChannel}";
                    foreach (var (name, relativeUri) in new[]
                    {
                        ("launcher_get_latest.json", $"launcher/get_latest?{query}&target_app=EndField"),
                        ("launcher_get_latest_exe.json", $"launcher/get_latest_launcher?{query}&ta=endfield"),
                    })
                    {
                        try
                        {
                            var uri = new Uri(channel.ApiBase, relativeUri);
                            await SaveAsync("game-api", $"{channel.Key}/{name}", uri.ToString(), await api.GetStringAsync(uri, ct));
                        }
                        catch (LauncherApiException ex) { Info($"{name}: {ex.Message}"); }
                    }

                    // 3. launcher content (banner, announcement, background)
                    var language = channel.Region == LauncherRegion.China ? "zh-cn" : "en-us";
                    var region = channel.Region == LauncherRegion.China ? "cn" : "global";
                    foreach (var kind in new[] { "get_banner", "get_announcement", "get_main_bg_image" })
                    {
                        try
                        {
                            var body = new JsonObject
                            {
                                ["proxy_reqs"] = new JsonArray(new JsonObject
                                {
                                    ["kind"] = kind,
                                    [kind + "_req"] = new JsonObject
                                    {
                                        ["appcode"] = channel.GameAppCode,
                                        ["channel"] = channel.Channel.ToString(CultureInfo.InvariantCulture),
                                        ["sub_channel"] = channel.SubChannel.ToString(CultureInfo.InvariantCulture),
                                        ["language"] = language,
                                        ["platform"] = platform,
                                    },
                                }),
                            };
                            var uri = new Uri(channel.ApiBase, "proxy/web/batch_proxy");
                            await SaveAsync(CatalogueSources.LauncherContent, $"{region}/{language}/{kind}.json", uri + "#" + kind, await api.PostJsonAsync(uri, body.ToJsonString(), ct));
                        }
                        catch (LauncherApiException ex) { Info($"{kind}: {ex.Message}"); }
                    }

                    // 4. public SKPORT map endpoints
                    const string zonai = "https://zonai.skport.com/web/v1/game/endfield/map/";
                    foreach (var endpoint in new[] { "tree", "catalog", "bulletin" })
                    {
                        try
                        {
                            var uri = new Uri(zonai + endpoint);
                            await SaveAsync(CatalogueSources.SkportMap, $"map/{endpoint}.json", uri.ToString(), await api.GetStringAsync(uri, ct));
                        }
                        catch (LauncherApiException ex) { Info($"skport-map/{endpoint}: {ex.Message}"); }
                    }
                    return count;
                }, ct);
                await LoadSnapshotsAsync();
                Log($"captured {saved} live server responses into the cache");
                _snapList.SelectIndex(0);
            });
        }

        // ---------------- vfs viewer ----------------

        private Task OnLoadVfsAsync()
        {
            var mode = _vfsSourceCombo.SelectedIndex; // 0 local main, 1 local initial, 2 server main, 3 server initial
            var bundleName = mode is 1 or 3 ? "initial" : "main";
            var isLocal = mode is 0 or 1;
            var game = _gameBox.Text.Trim();
            var root = Root;
            var channel = _vfsChannelCombo.SelectedItem as ChannelProfile ?? KnownChannels.All[0];
            var platform = _vfsPlatformCombo.SelectedItem as string ?? "Windows";
            var force = _forceManifestRefresh.Checked;
            if (isLocal && !ToolSettings.LooksLikeGameFolder(game))
            {
                Log("set a valid game folder in the Install check tab first to inspect the local VFS");
                return Task.CompletedTask;
            }
            return RunBusyAsync($"Load VFS ({(isLocal ? "local" : channel.Key)} {bundleName})", async ct =>
            {
                _vfsSummaryText.Text = $"Loading {(isLocal ? "local" : channel.Key + " " + platform)} {bundleName}...";
                var (manifest, rows, versionLabel) = await Task.Run(async () =>
                {
                    FileManifest m;
                    string versionText;
                    if (isLocal)
                    {
                        var indexPath = InstallScanner.ResourceRoots(game).Select(r => Path.Combine(r, $"index_{bundleName}.json")).FirstOrDefault(File.Exists)
                            ?? throw new FileNotFoundException($"Could not find index_{bundleName}.json under {game}");
                        var decoded = AnimeStudio.Packages.Crypto.ManifestCodecs.DecodeResourceIndex(await File.ReadAllBytesAsync(indexPath, ct));
                        using var document = JsonDocument.Parse(decoded);
                        versionText = document.RootElement.TryGetProperty("version", out var v) ? v.GetString() ?? "local" : "local";
                        m = new FileManifest(ManifestKind.ResourceIndex, versionText, "", ManifestParser.ParseResourceIndexJson(Encoding.UTF8.GetString(decoded))) { Name = bundleName };
                    }
                    else
                    {
                        using var api = new LauncherApiClient();
                        var service = new ManifestService(api, EnsureCache(root));
                        var latest = await api.GetLatestGameAsync(channel, null, ct);
                        var resources = await api.GetLatestResourcesAsync(channel, platform, latest, ct);
                        var bundle = resources.Resources.FirstOrDefault(b => string.Equals(b.Name, bundleName, StringComparison.OrdinalIgnoreCase))
                                     ?? throw new LauncherApiException($"No '{bundleName}' resource bundle for {channel.Key}/{platform}");
                        m = await service.LoadResourceIndexAsync(bundle, ct, force);
                        versionText = bundle.Version;
                    }

                    var hasGame = ToolSettings.LooksLikeGameFolder(game);
                    var roots = hasGame ? InstallScanner.ResourceRoots(game) : null;
                    var vfsRows = new List<VfsRow>(m.Files.Count);
                    foreach (var f in m.Files)
                    {
                        var status = "-";
                        if (roots != null)
                        {
                            var relative = f.Path.Replace('/', Path.DirectorySeparatorChar);
                            var persistent = new FileInfo(Path.Combine(roots[0], relative));
                            var streaming = new FileInfo(Path.Combine(roots[1], relative));
                            status = (persistent.Exists && persistent.Length == f.Size, streaming.Exists && streaming.Length == f.Size) switch
                            {
                                (true, true) => "Both",
                                (true, false) => "Persistent",
                                (false, true) => "Streaming",
                                _ => persistent.Exists || streaming.Exists ? "Different" : "Missing",
                            };
                        }
                        vfsRows.Add(new VfsRow(f, VfsCategories.Of(f), status));
                    }
                    return (m, vfsRows, versionText);
                }, ct);

                _vfsManifest = manifest;
                _vfsAllRows = rows;
                _vfsChannelKey = channel.Key;
                _vfsPlatform = platform;
                var categories = new[] { "(all categories)" }.Concat(rows.Select(r => r.Category).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)).ToList();
                _initializing = true;
                Fill(_vfsCategoryCombo, categories);
                _initializing = false;
                _vfsSummaryText.Text = $"VFS {(isLocal ? "local" : channel.Key + " " + platform)} {bundleName} ({versionLabel})  •  {rows.Count:N0} files  •  {Format.Bytes(manifest.TotalSize)}  •  {categories.Count - 1} categories";
                await ApplyVfsFilterAsync();
                Log($"loaded VFS {bundleName} ({versionLabel}): {rows.Count:N0} files, {Format.Bytes(manifest.TotalSize)}");
            });
        }

        private async Task ApplyVfsFilterAsync()
        {
            var category = _vfsCategoryCombo.SelectedIndex > 0 ? (string)_vfsCategoryCombo.SelectedItem! : null;
            var query = NullIfBlank(_vfsSearch.Text);
            var all = _vfsAllRows;
            var (filtered, tree) = await Task.Run(() =>
            {
                var list = all.Where(r =>
                    (category is null || r.Category == category) &&
                    (query is null || r.Path.Contains(query, StringComparison.OrdinalIgnoreCase)
                                   || r.Category.Contains(query, StringComparison.OrdinalIgnoreCase)
                                   || r.Md5.Contains(query, StringComparison.OrdinalIgnoreCase))).ToList();
                return (list, ManifestTreeNode.Build(list.Select(r => new FileEntry(r.Category + "/" + r.Path, r.Entry.Size, r.Entry.Md5, r.Entry.Type))));
            });
            _vfsFiltered = filtered;
            FolderTree.Fill(_vfsTree, tree);
            _vfsList.ItemsSource = filtered.ToList();
        }

        private async void OnVfsTreeSelected(ManifestTreeNode node)
        {
            var prefix = node.FullPath + "/";
            var filtered = _vfsFiltered;
            _vfsList.ItemsSource = await Task.Run(() => filtered.Where(r => (r.Category + "/" + r.Path).StartsWith(prefix, StringComparison.Ordinal)).ToList());
        }

        private Task OnInspectVfsAsync()
        {
            if (_vfsList.SelectedItem is not VfsRow row)
            {
                Log("select a VFS row to inspect");
                return Task.CompletedTask;
            }
            var relative = row.Path.Replace('/', Path.DirectorySeparatorChar);
            var game = _gameBox.Text.Trim();
            var localPath = ToolSettings.LooksLikeGameFolder(game)
                ? InstallScanner.ResourceRoots(game).Select(r => Path.Combine(r, relative)).FirstOrDefault(File.Exists)
                : null;
            if (localPath is null && _vfsManifest is not null)
            {
                var staged = DownloadLayout.SafeRelative(Path.Combine(Root, DownloadLayout.ResourcesSource),
                    DownloadLayout.ResourceRelative(_vfsChannelKey, _vfsPlatform, _vfsManifest.Name, _vfsManifest.Version, row.Entry));
                if (File.Exists(staged)) localPath = staged;
            }
            if (localPath is not null)
                PreviewDialogs.ShowFile(this, $"{row.Category} / {row.Path}", localPath, _vfsManifest?.UrlOf(row.Entry) ?? "", row.Md5);
            else
                PreviewDialogs.ShowText(this, row.Path,
                    $"Category: {row.Category} (VFS type {row.TypeText})\nPath: {row.Path}\nSize: {row.SizeText} ({row.Entry.Size:N0} bytes)\nMD5: {row.Md5}\nLocal status: {row.LocalStatus}\nURL: {(_vfsManifest is { BaseUrl.Length: > 0 } ? _vfsManifest.UrlOf(row.Entry) : "(local index)")}", "");
            return Task.CompletedTask;
        }

        private async Task OnDownloadVfsSelectedAsync()
        {
            if (_vfsManifest is null || string.IsNullOrEmpty(_vfsManifest.BaseUrl))
            {
                Log("load a Server (main or initial) VFS index first to download files");
                return;
            }
            var selected = _vfsList.SelectedRows.OfType<VfsRow>().Select(r => r.Entry).ToList();
            if (selected.Count == 0)
            {
                Log("select VFS rows first");
                return;
            }
            if (_vfsAnimeStudioLayout.Checked)
            {
                List<DownloadRequest> requests;
                var directory = AnimeStudioLayout.ResourceFolder(Root, _vfsChannelKey, _vfsPlatform, _vfsManifest);
                try { requests = AnimeStudioLayout.ForResourceView(Root, _vfsChannelKey, _vfsPlatform, _vfsManifest, selected); }
                catch (InvalidDataException error)
                {
                    Log(error.Message);
                    return;
                }
                if (requests.Count > 0 && await DownloadAsync(requests, requireVerification: true) is { } results &&
                    results.All(result => result.Outcome is DownloadOutcome.Completed or DownloadOutcome.AlreadyPresent))
                    OfferOpen(directory);
            }
            else
                await DownloadAsync(DownloadLayout.ForFiles(Root, _vfsChannelKey, _vfsPlatform, _vfsManifest, selected));
        }

        private async Task OnExportVfsAsync()
        {
            if (_vfsManifest is null)
            {
                Log("load a VFS index first");
                return;
            }
            var path = PickSaveJson($"vfs-{_vfsManifest.Name}-{_vfsManifest.Version}");
            if (string.IsNullOrEmpty(path)) return;
            await new FileManifest(_vfsManifest.Kind, _vfsManifest.Version, _vfsManifest.BaseUrl, _vfsFiltered.Select(r => r.Entry).ToList()) { Name = _vfsManifest.Name }.ExportAsync(path);
            Log($"exported {_vfsFiltered.Count:N0} VFS entries to {path}");
        }

        // ---------------- downloads ----------------

        private Progress<DownloadProgress> DownloadProgressReporter(string prefix) => new(p =>
        {
            var fraction = p.TotalBytes > 0 ? Math.Clamp((double)p.DoneBytes / p.TotalBytes, 0, 1) : 0;
            SetProgress(fraction);
            var eta = p.BytesPerSecond > 1024 && p.TotalBytes > p.DoneBytes
                ? "  ETA " + Format.Duration(TimeSpan.FromSeconds((p.TotalBytes - p.DoneBytes) / p.BytesPerSecond))
                : "";
            var stage = string.IsNullOrEmpty(p.Stage) ? "" : "  |  " + p.Stage;
            _statusText.Text = $"{prefix}{fraction * 100:0.0}%  {Format.Bytes(p.DoneBytes)} / {Format.Bytes(p.TotalBytes)}  {Format.Bytes((long)p.BytesPerSecond)}/s{eta}  files {p.FilesDone}/{p.FilesTotal}, failed {p.FilesFailed}{(p.Paused ? "  [paused]" : "")}{stage}";
        });

        private async Task<IReadOnlyList<DownloadResult>?> DownloadAsync(List<DownloadRequest> requests, bool requireVerification = false)
        {
            IReadOnlyList<DownloadResult>? finalResults = null;
            var root = Root;
            var concurrency = Concurrency;
            var verifyMd5 = requireVerification || _verifyMd5Check.Checked;
            var gameFolder = _gameBox.Text.Trim();
            await RunBusyAsync("Download", async ct =>
            {
                var protectedRoots = DownloadLayout.DefaultProtectedRoots.ToList();
                if (!string.IsNullOrWhiteSpace(gameFolder)) protectedRoots.Add(gameFolder);
                using var engine = new DownloadEngine(new DownloadOptions { MaxConcurrency = concurrency, VerifyMd5 = verifyMd5, ProtectedRoots = protectedRoots, SkipPreflight = true });
                _statusText.Text = $"Preflight check ({requests.Count:N0} files)...";
                var need = await Task.Run(() => engine.Preflight(requests), ct);
                _activeEngine = engine;
                _pauseButton.Enabled = true;
                Log($"downloading {requests.Count:N0} files ({Format.Bytes(requests.Sum(r => r.ExpectedSize ?? 0))} total, {Format.Bytes(need.Values.Sum())} remaining, concurrency {concurrency}, MD5 {(verifyMd5 ? "on" : "off")}) to {root}");
                var results = await Task.Run(() => engine.RunAsync(requests, DownloadProgressReporter(""), ct), ct);
                finalResults = results;
                foreach (var r in results.Where(r => r.Outcome == DownloadOutcome.Failed)) Log($"FAILED {r.Request.Name}: {r.Error}");
                Log($"download finished: completed {results.Count(r => r.Outcome == DownloadOutcome.Completed)}, present {results.Count(r => r.Outcome == DownloadOutcome.AlreadyPresent)}, failed {results.Count(r => r.Outcome == DownloadOutcome.Failed)}, cancelled {results.Count(r => r.Outcome == DownloadOutcome.Canceled)}");
            });
            return finalResults;
        }

        private static string? NullIfBlank(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        private static List<string> SplitList(string s) => s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    }
}

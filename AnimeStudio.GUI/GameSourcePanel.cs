#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using AnimeStudio.Endfield;
using AnimeStudio.Packages.Api;
using AnimeStudio.Packages.Cache;
using AnimeStudio.Packages.Download;
using AnimeStudio.Packages.Online;

namespace AnimeStudio.GUI
{
    /// <summary>
    /// Chooses the build being extracted (server, platform, version) and offers to download, from the official public
    /// CDN of that build, the chunks the local VFS metadata lists but the install lacks. Downloads go to a cache folder
    /// outside the game folder and are verified against the published size and MD5 before they are used.
    /// </summary>
    internal sealed class GameSourcePanel : TableLayoutPanel
    {
        private readonly ComboBox _server = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110, AccessibleName = "Server" };
        private readonly ComboBox _platform = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 80, AccessibleName = "Platform" };
        private readonly ComboBox _version = new() { DropDownStyle = ComboBoxStyle.DropDown, Width = 90, AccessibleName = "Game version" };
        private readonly Button _listVersions = new() { Text = "Versions online", AutoSize = true };
        private readonly Label _detected = new() { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = SystemColors.GrayText };
        private readonly Button _check = new() { Text = "Check missing files", AutoSize = true };
        private readonly Button _release = new() { Text = "Compare with release…", AutoSize = true };
        private readonly Label _missing = new() { AutoSize = true, Anchor = AnchorStyles.Left, Text = "Missing files: not checked yet." };
        private readonly Button _download = new() { Text = "Download", AutoSize = true, Visible = false };
        private readonly ProgressBar _progress = new() { Width = 160, Visible = false };
        private CancellationTokenSource? _cancel;
        private string _gameFolder = "";
        private string? _proposedVersion;
        private MissingFilesPlan? _plan;

        public GameSourcePanel()
        {
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Dock = DockStyle.Top;
            ColumnCount = 1;
            Padding = new Padding(10, 8, 10, 0);
            _server.Items.AddRange(GameSource.Servers.Cast<object>().ToArray());
            _platform.Items.AddRange(GameSource.Platforms.Cast<object>().ToArray());
            _server.SelectedIndex = 0;
            _platform.SelectedIndex = 0;
            var choice = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = Padding.Empty };
            choice.Controls.AddRange(new Control[]
            {
                Caption("Game build"), Caption("Server"), _server, Caption("Platform"), _platform, Caption("Version"), _version,
                _listVersions, _detected, _check, _release,
            });
            var missing = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = Padding.Empty };
            missing.Controls.AddRange(new Control[] { _missing, _download, _progress });
            Controls.Add(choice, 0, 0);
            Controls.Add(missing, 0, 1);
            var tips = new ToolTip();
            tips.SetToolTip(_version, "The game version of the files being extracted. It is read from the game folder; choose another one only for files of another build.");
            tips.SetToolTip(_listVersions, "List the versions the package browser knows for this server, plus the one the launcher serves now.");
            tips.SetToolTip(_check, "Find chunks the local metadata lists but the folder lacks, and which of them the official CDN serves for this build.");
            tips.SetToolTip(_download, "Download them into the missing-file cache (outside the game folder). Each file is checked against the published size and MD5.");

            _server.SelectedIndexChanged += (_, _) => ResetCheck();
            _platform.SelectedIndexChanged += (_, _) => ResetCheck();
            _version.TextChanged += (_, _) => ResetCheck();
            _listVersions.Click += async (_, _) => await ListVersionsAsync();
            _check.Click += async (_, _) => await CheckAsync();
            _release.Click += async (_, _) => await CompareReleaseAsync();
            tips.SetToolTip(_release, "Compare the local hot update and block metadata with the newest release of this build: changed blocks, blocks only on the CDN, and unused files. Choose which blocks read the release.");
            _download.Click += async (_, _) => await OfferDownloadAsync();
        }

        /// <summary>Asks the user to confirm a download; replaced by tests. Returns true for yes.</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        internal Func<string, bool>? Confirm { get; set; }

        /// <summary>Root of the missing-file cache (a folder per server, platform and version below it).</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string CacheRoot { get; set; } = GameSource.DefaultCacheRoot;

        /// <summary>Whether a check or download is running.</summary>
        public bool Busy => _cancel != null;

        /// <summary>The selected build, or null while the version is not a valid version.</summary>
        public GameSource? Source => GameSource.IsVersion(_version.Text) ? new GameSource((string)_server.SelectedItem!, (string)_platform.SelectedItem!, _version.Text) : null;

        /// <summary>The last check's plan for the selected build.</summary>
        public MissingFilesPlan? Plan => _plan;

        /// <summary>The game or resource folder; proposes its detected version unless the user chose another.</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string GameFolder
        {
            get => _gameFolder;
            set
            {
                _gameFolder = value.Trim();
                var detected = EndfieldGameVersion.Detect(_gameFolder);
                if (_version.Text.Length == 0 || _version.Text == _proposedVersion)
                    _version.Text = detected?.Version ?? "";
                _proposedVersion = detected?.Version;
                _detected.Text = detected == null ? "" : $"Detected {detected.Version}";
                ResetCheck();
            }
        }

        /// <summary>The decompile-game options of the selected build, so the CLI reads the cache after the local files.</summary>
        public IReadOnlyList<string> Arguments()
        {
            if (Source is not { } source)
                return Array.Empty<string>();
            return new[] { "--server", source.Server, "--platform", source.Platform, "--game-version", source.Version, "--online-cache", Path.GetFullPath(CacheRoot) };
        }

        /// <summary>Restores the build of a saved task.</summary>
        public void Load(EndfieldDecompileTask task)
        {
            if (task.Server is { } server && GameSource.Servers.Contains(server))
                _server.SelectedItem = server;
            if (task.Platform is { } platform && GameSource.Platforms.Contains(platform))
                _platform.SelectedItem = platform;
            if (task.GameVersion is { Length: > 0 } version)
                _version.Text = version;
            if (task.OnlineCache is { Length: > 0 } cache)
                CacheRoot = cache;
        }

        public void SetRunning(bool running) => _server.Enabled = _platform.Enabled = _version.Enabled = _listVersions.Enabled = _check.Enabled = _release.Enabled = !running;

        private void ResetCheck()
        {
            _plan = null;
            _download.Visible = false;
            if (!Busy)
                _missing.Text = Source == null ? "Missing files: choose the game version to look missing files up online." : "Missing files: not checked yet.";
        }

        private async Task ListVersionsAsync()
        {
            var server = (string)_server.SelectedItem!;
            _listVersions.Enabled = false;
            try
            {
                using var api = new LauncherApiClient();
                var versions = await MissingFilesResolver.CreateDefault(api, null).KnownVersionsAsync(server);
                var typed = _version.Text;
                _version.Items.Clear();
                _version.Items.AddRange(versions.Cast<object>().ToArray());
                _version.Text = typed;
                _missing.Text = versions.Count == 0 ? "No versions are known for this server. Refresh the version list in Packages and downloads." : $"{versions.Count} versions listed for {server}.";
                if (versions.Count > 0)
                    _version.DroppedDown = true;
            }
            catch (Exception e) when (IsOnlineFailure(e))
            {
                _missing.Text = "The version list could not be read: " + e.Message;
            }
            finally
            {
                _listVersions.Enabled = true;
            }
        }

        /// <summary>
        /// Finds missing chunks and what the CDN serves for them; null when the check could not run. Blocks in
        /// <paramref name="adopt"/> take the release's metadata (see <see cref="CompareReleaseAsync"/>).
        /// </summary>
        public async Task<MissingFilesPlan?> CheckAsync(IReadOnlyCollection<string>? adopt = null)
        {
            if (Busy)
                return null;
            if (EndfieldInstallLocator.FindInput(_gameFolder) is not { } input)
            {
                _missing.Text = "Missing files: choose the game folder first.";
                return null;
            }
            if (Source is not { } source)
            {
                _missing.Text = "Missing files: choose the game version first.";
                return null;
            }
            var cache = source.CacheFolder(CacheRoot);
            _plan = null;
            _download.Visible = false;
            _cancel = new CancellationTokenSource();
            SetRunning(true);
            _missing.Text = "Missing files: looking for chunks the local metadata lists…";
            try
            {
                var roots = Directory.Exists(Path.Combine(cache, EndfieldVfsLoader.VfsDirectoryName)) ? input with { Supplements = new[] { cache } } : input;
                var missing = await Task.Run(() => EndfieldVfsMissingChunks.Find(roots), _cancel.Token);
                if (missing.Count == 0 && adopt is not { Count: > 0 })
                {
                    _missing.Text = $"Missing files: none. Every chunk the local metadata lists is present{(roots.Supplements.Count > 0 ? " (with the downloaded files)" : "")}.";
                    return _plan = new MissingFilesPlan { Source = source, CacheFolder = cache, Available = Array.Empty<OnlineFile>(), Unavailable = Array.Empty<UnavailableFile>() };
                }
                _missing.Text = $"Missing files: {missing.Count:N0} chunks are not on disk; checking the official CDN for {source}…";
                using var api = new LauncherApiClient();
                using var store = new CacheStore(CacheStore.DefaultPath(DownloadLayout.DefaultRoot));
                // Blocks whose local metadata names chunks the build's resource release replaced get that release's
                // metadata (staged, applied on download), the way the game's hot update resolves them.
                _plan = await Task.Run(() => MissingFilesResolver.CreateDefault(api, store).ResolveAsync(source, layers =>
                    EndfieldVfsMissingChunks.Find(input with { Supplements = layers.Where(l => Directory.Exists(Path.Combine(l, EndfieldVfsLoader.VfsDirectoryName))).ToArray() })
                        .Select(m => new NeededFile(m.RelativePath, m.IsMetadata ? null : m.Length, m.Layer)).ToList(), cache, _cancel.Token,
                    EndfieldGameVersion.Detect(_gameFolder)?.Version, adopt));
                ShowPlan(_plan);
                return _plan;
            }
            catch (Exception e) when (IsOnlineFailure(e) || e is IOException or UnauthorizedAccessException or InvalidDataException or EndfieldVfsException)
            {
                _missing.Text = "Missing files: the check failed. " + e.Message;
                return null;
            }
            finally
            {
                _cancel.Dispose();
                _cancel = null;
                SetRunning(false);
            }
        }

        /// <summary>Shows the release dialog; replaced by tests.</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        internal Func<ReleaseCheckDialog, DialogResult>? ShowReleaseDialog { get; set; }

        /// <summary>The last release comparison.</summary>
        internal ReleaseCheck? LastRelease { get; private set; }

        /// <summary>
        /// Compares the local hot update and block metadata with the build's newest release and shows the result. The
        /// user's choices are applied after confirmation: adopted blocks are resolved and offered for download, restored
        /// blocks lose their cached release metadata, and unused cached chunks are deleted. Local files are never changed.
        /// </summary>
        public async Task<ReleaseCheck?> CompareReleaseAsync()
        {
            if (Busy)
                return null;
            if (EndfieldInstallLocator.FindInput(_gameFolder) is not { } input)
            {
                _missing.Text = "Release: choose the game folder first.";
                return null;
            }
            if (Source is not { } source)
            {
                _missing.Text = "Release: choose the game version first.";
                return null;
            }
            var cache = source.CacheFolder(CacheRoot);
            ReleaseCheck check;
            _cancel = new CancellationTokenSource();
            SetRunning(true);
            _missing.Text = $"Release: comparing the local files with the newest {source} release…";
            try
            {
                using var api = new LauncherApiClient();
                using var store = new CacheStore(CacheStore.DefaultPath(DownloadLayout.DefaultRoot));
                var resolver = MissingFilesResolver.CreateDefault(api, store);
                var release = await Task.Run(() => resolver.StageReleaseMetadataAsync(source, cache, _cancel.Token));
                var local = await Task.Run(() => resolver.CompareReleaseAsync(source, new[] { input.Primary, input.Fallback }.OfType<string>(), _cancel.Token));
                var withCache = Directory.Exists(Path.Combine(cache, EndfieldVfsLoader.VfsDirectoryName)) ? input with { Supplements = new[] { cache } } : input;
                var (blocks, unused) = await Task.Run(() => (EndfieldVfsReleaseCheck.Compare(withCache, release.Folder), EndfieldVfsReleaseCheck.FindUnusedChunks(withCache)));
                LastRelease = check = new ReleaseCheck(source, cache, release, local, blocks, unused);
                _missing.Text = "Release: " + local.Message;
            }
            catch (Exception e) when (IsOnlineFailure(e) || e is IOException or UnauthorizedAccessException or InvalidDataException or EndfieldVfsException)
            {
                _missing.Text = "Release: the comparison failed. " + e.Message;
                return null;
            }
            finally
            {
                _cancel.Dispose();
                _cancel = null;
                SetRunning(false);
            }

            using var dialog = new ReleaseCheckDialog(check);
            var answer = ShowReleaseDialog?.Invoke(dialog) ?? dialog.ShowDialog(FindForm());
            if (answer != DialogResult.OK)
                return check;
            var confirm = Confirm ?? (text => MessageBox.Show(FindForm(), text, "Release", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes);
            var restore = dialog.Restore;
            if (restore.Count > 0 && confirm($"Return {restore.Count:N0} blocks to the local metadata ({string.Join(", ", restore)})? Their release metadata is deleted from the missing-file cache."))
            {
                var (deleted, _) = MissingFilesResolver.DeleteFromCache(cache, restore.Select(h => Path.Combine(cache, EndfieldVfsLoader.VfsDirectoryName, h, h + ".blc")));
                _missing.Text = $"Release: {deleted.Count:N0} blocks read the local metadata again.";
            }
            if (dialog.Prune)
            {
                // After a restore the restored blocks' chunks are unused too, so the list is made now.
                var current = Directory.Exists(Path.Combine(cache, EndfieldVfsLoader.VfsDirectoryName)) ? input with { Supplements = new[] { cache } } : input;
                var unusedCache = (await Task.Run(() => EndfieldVfsReleaseCheck.FindUnusedChunks(current))).Where(u => u.InCache).ToList();
                if (unusedCache.Count > 0 && confirm($"Delete {unusedCache.Count:N0} cached chunk files ({Format.Bytes(unusedCache.Sum(u => u.Length))}) that this folder does not read? " +
                        $"Only the missing-file cache in {cache} is changed. Other folders of the same build may share it; deleted files are fetched again when needed."))
                {
                    var (deleted, bytes) = MissingFilesResolver.DeleteFromCache(cache, unusedCache.Select(u => u.Path));
                    _missing.Text = $"Release: deleted {deleted.Count:N0} unused cached files ({Format.Bytes(bytes)}).";
                }
            }
            if (dialog.Adopt.Count > 0 && await CheckAsync(dialog.Adopt) is { Available.Count: > 0 })
                await OfferDownloadAsync();
            return check;
        }

        private void ShowPlan(MissingFilesPlan plan)
        {
            var text = plan.Available.Count > 0
                ? $"Missing files: {plan.Available.Count:N0} available online ({Format.Bytes(plan.AvailableBytes)})"
                : "Missing files: none of them are available online";
            if (plan.MetadataFiles > 0)
                text += $", including {plan.MetadataFiles:N0} updated block metadata";
            if (plan.Unavailable.Count > 0)
                text += $", {plan.Unavailable.Count:N0} not available ({plan.Unavailable[0].Reason})";
            _missing.Text = text + (plan.Available.Count > 0 ? " —" : ".");
            _download.Visible = plan.Available.Count > 0;
        }

        /// <summary>
        /// Shows the count and size of the available files and downloads them on yes. True when every file was
        /// downloaded and verified, false when the user declined, nothing was available or a file failed.
        /// </summary>
        public async Task<bool> OfferDownloadAsync()
        {
            if (Busy || _plan is not { Available.Count: > 0 } plan)
                return false;
            var question = $"{plan.Available.Count:N0} missing files ({Format.Bytes(plan.AvailableBytes)}) are available from the official {plan.Source.Server} CDN for {plan.Source}." +
                (plan.MetadataFiles > 0
                    ? $"{Environment.NewLine}{Environment.NewLine}{plan.MetadataFiles:N0} of them are block metadata from the resource release: the local metadata of those blocks " +
                      "names chunks the release replaced, so, as in the game's hot update, the release's metadata is used for them and the chunks it names are included."
                    : "") +
                $"{Environment.NewLine}{Environment.NewLine}Download them into{Environment.NewLine}{plan.CacheFolder}?" +
                $"{Environment.NewLine}{Environment.NewLine}Each file is checked against the published size and MD5 before it is used. The game folder is not changed.";
            var confirm = Confirm ?? (text => MessageBox.Show(FindForm(), text, "Download missing files", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes);
            if (!confirm(question))
            {
                _missing.Text = $"Missing files: {plan.Available.Count:N0} available online ({Format.Bytes(plan.AvailableBytes)}); not downloaded.";
                return false;
            }
            _cancel = new CancellationTokenSource();
            SetRunning(true);
            _download.Enabled = false;
            _progress.Visible = true;
            _progress.Value = 0;
            try
            {
                var progress = new Progress<DownloadProgress>(p =>
                {
                    if (p.TotalBytes <= 0 || IsDisposed)
                        return;
                    _progress.Value = (int)Math.Clamp(p.DoneBytes * 1000 / p.TotalBytes, 0, 1000);
                    _missing.Text = $"Downloading {p.FilesDone:N0} / {p.FilesTotal:N0} files, {Format.Bytes(p.DoneBytes)} / {Format.Bytes(p.TotalBytes)}…";
                });
                _progress.Maximum = 1000;
                var protectedRoots = new[] { _gameFolder }.Concat(EndfieldInstallLocator.FindInput(_gameFolder) is { } input
                    ? new[] { input.DataDirectory, input.Primary }.Concat(input.Fallback == null ? Array.Empty<string>() : new[] { input.Fallback })
                    : Array.Empty<string>());
                var result = await MissingFilesResolver.DownloadAsync(plan, protectedRoots, progress, _cancel.Token);
                _missing.Text = result.Complete
                    ? $"Missing files: downloaded and verified {result.Verified.Count:N0} files ({Format.Bytes(result.Verified.Sum(f => f.Entry.Size))}). Extraction reads them after the local files."
                    : $"Missing files: {result.Verified.Count:N0} verified, {result.Failed.Count:N0} failed ({result.Failed.FirstOrDefault()?.Reason}).";
                _download.Visible = !result.Complete;
                return result.Complete;
            }
            catch (Exception e) when (IsOnlineFailure(e) || e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                _missing.Text = "Missing files: the download failed. " + e.Message;
                return false;
            }
            finally
            {
                _cancel.Dispose();
                _cancel = null;
                _download.Enabled = true;
                _progress.Visible = false;
                SetRunning(false);
            }
        }

        /// <summary>Stops a running check or download; partial downloads resume next time.</summary>
        public void Cancel() => _cancel?.Cancel();

        private static bool IsOnlineFailure(Exception e) =>
            e is LauncherApiException or HttpRequestException or JsonException or TaskCanceledException or OperationCanceledException;

        private static Label Caption(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 3, 0) };
    }
}

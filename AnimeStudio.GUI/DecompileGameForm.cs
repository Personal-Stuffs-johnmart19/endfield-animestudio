#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using AnimeStudio.Endfield;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.GUI
{
    internal sealed class DecompileGameForm : Form
    {
        private static readonly Dictionary<string, string> StepNames = new(StringComparer.Ordinal)
        {
            ["il2cpp"] = "Managed code",
            ["vfs"] = "Game files",
            ["index"] = "Game file index",
            ["release"] = "Release identity",
            ["memorypack"] = "Gameplay and lip-sync JSON",
            ["flatbuffers"] = "Scene and streaming data",
            ["placements"] = "Tree placements and scene controls",
            ["terrain"] = "Terrain maps",
            ["iv"] = "Irradiance volumes",
            ["ifix"] = "Gameplay hot patches (iFix)",
            ["story"] = "Story dialogue graphs",
            ["server-configs"] = "Server Unity configurations",
            ["tables"] = "Config tables",
            ["features"] = "Feature catalogue",
            ["protocol"] = "Protocol database",
            ["cabmaps"] = "Bundle dependencies",
            ["assets"] = "Unity assets",
            ["loose"] = "Loose Unity files",
            ["unity"] = "Unity project",
            ["report"] = "Report",
            ["resources"] = "Resources repository",
        };

        private readonly TextBox _game = new() { Dock = DockStyle.Fill };
        private readonly TextBox _output = new() { Dock = DockStyle.Fill };
        private readonly TextBox _metadata = new() { Dock = DockStyle.Fill, PlaceholderText = "Optional matching IL2CPP metadata file" };
        private readonly Button _chooseGame = new() { Text = "Browse…", AutoSize = true };
        private readonly Button _chooseOutput = new() { Text = "Browse…", AutoSize = true };
        private readonly Button _chooseMetadata = new() { Text = "Browse…", AutoSize = true };
        private readonly TextBox _repository = new() { Dock = DockStyle.Fill, PlaceholderText = "Optional: a folder for the text and data repository (Lua, tables, decoded JSON, type map, coverage)" };
        private readonly Button _chooseRepository = new() { Text = "Browse…", AutoSize = true };
        private readonly CheckBox _resources = new() { Text = "Resources repository", AutoSize = true };
        private readonly TextBox _resourcesLabel = new() { Width = 90, PlaceholderText = "Version" };
        private readonly Label _detectedVersion = new() { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = SystemColors.GrayText };
        private readonly TextBox _resourcesPlatform = new() { Width = 74, Text = "pc", AccessibleName = "Repository platform" };
        private readonly NumericUpDown _maxChunks = new() { Width = 90, Maximum = int.MaxValue, AccessibleName = "Bundle chunk limit" };
        private readonly Button _extractionOptions = new() { Text = "Extraction options…", AutoSize = true };
        private readonly EndfieldDecompileTask _options = new();
        private readonly FlowLayoutPanel _advanced = new() { AutoSize = true, Dock = DockStyle.Fill };
        private readonly CheckBox _managed = new() { Text = "Managed code", Checked = true, AutoSize = true };
        private readonly CheckBox _vfs = new() { Text = "Game files", Checked = true, AutoSize = true };
        private readonly CheckBox _index = new() { Text = "VFS index", Checked = true, AutoSize = true };
        private readonly CheckBox _json = new() { Text = "Gameplay and lip-sync JSON", Checked = true, AutoSize = true };
        private readonly CheckBox _flatBuffers = new() { Text = "Scene and streaming data", Checked = true, AutoSize = true };
        private readonly CheckBox _placements = new() { Text = "Tree placements and scene controls", Checked = true, AutoSize = true };
        private readonly CheckBox _terrain = new() { Text = "Terrain maps", Checked = true, AutoSize = true };
        private readonly CheckBox _iv = new() { Text = "Irradiance volumes", Checked = true, AutoSize = true };
        private readonly CheckBox _ifix = new() { Text = "Gameplay hot patches (iFix)", Checked = true, AutoSize = true };
        private readonly CheckBox _story = new() { Text = "Story dialogue graphs", Checked = true, AutoSize = true };
        private readonly CheckBox _serverConfigs = new() { Text = "Server Unity configurations", AutoSize = true };
        private readonly CheckBox _cabmaps = new() { Text = "CAB maps", Checked = true, AutoSize = true };
        private readonly CheckBox _assets = new() { Text = "Unity assets", Checked = true, AutoSize = true };
        private readonly CheckBox _cs = new() { Text = "C# declarations", AutoSize = true };
        private readonly CheckBox _isil = new() { Text = "ISIL method bodies", AutoSize = true };
        private readonly CheckBox _strict = new() { Text = "Require full decoding", AutoSize = true };
        private readonly CheckBox _serverBlocks = new() { Text = "Server game files only", AutoSize = true };
        private readonly Button _serverPreset = new() { Text = "Server only", AutoSize = true };
        private readonly CheckBox _loose = new() { Text = "Preserve loose files", AutoSize = true };
        private readonly CheckBox _unity = new() { Text = "Unity project", AutoSize = true };
        private readonly Button _openUnity = new() { Text = "Open in Unity", AutoSize = true, Enabled = false };
        private readonly ToolTip _tips = new();
        private readonly FlowLayoutPanel _selection = new() { AutoSize = true, Dock = DockStyle.Fill };
        private readonly Button _start = new() { Text = "Start / resume", AutoSize = true };
        private readonly Button _resumeTask = new() { Text = "Resume saved task…", AutoSize = true };
        private readonly Button _cancel = new() { Text = "Pause", AutoSize = true, Enabled = false };
        private readonly Button _openOutput = new() { Text = "Open output folder", AutoSize = true, Enabled = false };
        private readonly ProgressBar _steps = new() { Dock = DockStyle.Top, Height = 20, Margin = new Padding(3, 4, 3, 4), Visible = false };
        private readonly ProgressBar _progress = new() { Dock = DockStyle.Top, Height = 20, Margin = new Padding(3, 4, 3, 4), Visible = false };
        private readonly Label _overallLabel = RowLabel("Overall");
        private readonly Label _currentLabel = RowLabel("Current step");
        private readonly Label _status = new() { AutoSize = true, Text = "Choose the folders and select what to extract." };
        private readonly Label _results = new() { AutoSize = true };
        private readonly TextBox _log = new()
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
            Font = new System.Drawing.Font(FontFamily.GenericMonospace, 9f),
        };
        private readonly GameSourcePanel _source = new();
        private readonly Action<string> _rememberGame;
        private List<string> _activeSteps = new();
        private string? _activeStep;
        private Process? _process;
        private bool _cancelled;

        public DecompileGameForm(string? gameFolder, Action<string> rememberGame)
        {
            _rememberGame = rememberGame;
            Text = "Decompile Endfield";
            Size = new Size(1000, 660);
            MinimumSize = new Size(710, 490);
            StartPosition = FormStartPosition.CenterParent;
            _game.Text = gameFolder ?? "";
            _output.Text = SuggestedOutput(_game.Text);

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 12, Padding = new Padding(10) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            for (var row = 0; row < 11; row++)
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.Controls.Add(RowLabel("Game folder"), 0, 0);
            layout.Controls.Add(_game, 1, 0);
            layout.Controls.Add(_chooseGame, 2, 0);
            layout.Controls.Add(RowLabel("Output folder"), 0, 1);
            layout.Controls.Add(_output, 1, 1);
            layout.Controls.Add(_chooseOutput, 2, 1);
            layout.Controls.Add(RowLabel("Metadata file"), 0, 2);
            layout.Controls.Add(_metadata, 1, 2);
            layout.Controls.Add(_chooseMetadata, 2, 2);
            layout.Controls.Add(RowLabel("Repository"), 0, 3);
            layout.Controls.Add(_repository, 1, 3);
            layout.Controls.Add(_chooseRepository, 2, 3);
            _selection.Controls.AddRange(new Control[] { _managed, _vfs, _index, _json, _flatBuffers, _placements, _terrain, _iv, _ifix, _story, _serverConfigs, _cabmaps, _assets, _cs, _isil, _loose, _unity, _strict, _serverBlocks, _resources, _serverPreset });
            layout.Controls.Add(RowLabel("Extract"), 0, 4);
            layout.Controls.Add(_selection, 1, 4);
            layout.SetColumnSpan(_selection, 2);
            _advanced.Controls.AddRange(new Control[] { RowLabel("Bundle chunk limit (0 = all)"), _maxChunks,
                RowLabel("Repository platform"), _resourcesPlatform, RowLabel("Version"), _resourcesLabel, _detectedVersion,
                _extractionOptions, RowLabel("MD5 verification and report are automatic") });
            layout.Controls.Add(RowLabel("Options"), 0, 5);
            layout.Controls.Add(_advanced, 1, 5);
            layout.SetColumnSpan(_advanced, 2);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
            actions.Controls.AddRange(new Control[] { _start, _resumeTask, _cancel, _openOutput, _openUnity });
            layout.Controls.Add(actions, 1, 6);
            layout.SetColumnSpan(actions, 2);
            layout.Controls.Add(_overallLabel, 0, 7);
            layout.Controls.Add(_steps, 1, 7);
            layout.SetColumnSpan(_steps, 2);
            layout.Controls.Add(_currentLabel, 0, 8);
            layout.Controls.Add(_progress, 1, 8);
            layout.SetColumnSpan(_progress, 2);
            layout.Controls.Add(_status, 0, 9);
            layout.SetColumnSpan(_status, 3);
            layout.Controls.Add(_results, 0, 10);
            layout.SetColumnSpan(_results, 3);
            layout.Controls.Add(_log, 0, 11);
            layout.SetColumnSpan(_log, 3);
            Controls.Add(layout);
            // Docked above the fill layout: the build being extracted and its missing-file download.
            Controls.Add(_source);

            _chooseGame.Click += (_, _) => ChooseFolder(_game, false);
            _game.Validated += (_, _) => UpdateNativeChoices();
            _metadata.Validated += (_, _) => UpdateNativeChoices();
            _chooseMetadata.Click += (_, _) =>
            {
                using var dialog = new OpenFileDialog { Title = "Choose matching IL2CPP metadata", Filter = "Metadata files (*.dat)|*.dat|All files (*.*)|*.*" };
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;
                _metadata.Text = dialog.FileName;
                UpdateNativeChoices();
            };
            _chooseOutput.Click += (_, _) => ChooseFolder(_output, true);
            _chooseRepository.Click += (_, _) => ChooseRepository();
            _repository.TextChanged += (_, _) => _resources.Checked = _repository.Text.Trim().Length > 0;
            _resources.CheckedChanged += (_, _) => UpdateRepositoryChoices();
            _assets.CheckedChanged += (_, _) => _maxChunks.Enabled = _assets.Checked || _unity.Checked;
            _unity.CheckedChanged += (_, _) => _maxChunks.Enabled = _assets.Checked || _unity.Checked;
            _extractionOptions.Click += (_, _) =>
            {
                using var dialog = new DecompileOptionsDialog(_options);
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    dialog.Apply(_options);
            };
            _tips.SetToolTip(_unity, "Write a Unity project (prefabs, materials, meshes, textures, animations, and the game's assemblies for scripts) into unity-project/ to open with the game's Unity release.");
            _tips.SetToolTip(_openUnity, "Open unity-project/ in the installed Unity editor of the game's release.");
            _openUnity.Click += (_, _) => OpenInUnity();
            UpdateRepositoryChoices();
            _game.TextChanged += (_, _) =>
            {
                ProposeVersion();
                UpdateNativeChoices();
            };
            ProposeVersion();
            _output.TextChanged += (_, _) => UpdateOutputButtons();
            UpdateOutputButtons();
            ShowProgress(false);
            UpdateNativeChoices();
            _start.Click += async (_, _) => await StartAsync();
            _serverPreset.Click += (_, _) => ApplyServerPreset();
            _resumeTask.Click += async (_, _) => await ResumeAsync();
            _cancel.Click += (_, _) => Cancel();
            _openOutput.Click += (_, _) => Process.Start(new ProcessStartInfo(_output.Text) { UseShellExecute = true });
            FormClosing += (_, e) =>
            {
                if (_process != null && MessageBox.Show(this, "Pause the extraction and close this window?", Text,
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    e.Cancel = true;
                else
                    Cancel();
            };
        }

        private void UpdateRepositoryChoices() => _resourcesPlatform.Enabled = _resourcesLabel.Enabled = _resources.Checked;

        private static Label RowLabel(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left };

        private static string SuggestedOutput(string folder) => !Directory.Exists(folder) ? "" :
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) +
            (EndfieldGameVersion.Detect(folder)?.Version is { } version ? $"-{version}" : "") + "-decompiled";

        private string? _proposedLabel;

        /// <summary>Proposes the version found in the game folder as the repository version, unless the user typed another one.</summary>
        private void ProposeVersion()
        {
            var detected = EndfieldGameVersion.Detect(_game.Text);
            _source.GameFolder = _game.Text;
            _resourcesLabel.PlaceholderText = detected?.Version ?? "Version";
            if (_resourcesLabel.Text.Length == 0 || _resourcesLabel.Text == _proposedLabel)
                _resourcesLabel.Text = detected?.Version ?? "";
            _proposedLabel = detected?.Version;
            _detectedVersion.Text = detected == null ? "" : $"Game version {detected.Version}";
        }

        private void ChooseFolder(TextBox field, bool output)
        {
            using var dialog = new FolderBrowserDialog
            {
                Description = output ? "Choose the extraction output folder" : "Choose the Endfield installation",
                UseDescriptionForTitle = true,
                SelectedPath = Directory.Exists(field.Text) ? field.Text : "",
                ShowNewFolderButton = output,
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            var suggested = _output.Text.Length == 0 || _output.Text == SuggestedOutput(_game.Text);
            field.Text = dialog.SelectedPath;
            if (!output && suggested)
                _output.Text = SuggestedOutput(field.Text);
            if (!output)
                UpdateNativeChoices();
        }

        private void ChooseRepository()
        {
            using var dialog = new FolderBrowserDialog
            {
                Description = "Choose the resources repository folder (its platform folder is rebuilt on every export)",
                UseDescriptionForTitle = true,
                SelectedPath = Directory.Exists(_repository.Text) ? _repository.Text : "",
                ShowNewFolderButton = true,
            };
            if (dialog.ShowDialog(this) == DialogResult.OK)
                _repository.Text = dialog.SelectedPath;
        }

        private void UpdateNativeChoices()
        {
            var folder = _game.Text.Trim();
            var input = EndfieldInstallLocator.FindInput(folder);
            var metadata = _metadata.Text.Trim();
            var enabled = input != null && File.Exists(Path.Combine(folder, "GameAssembly.dll")) &&
                File.Exists(metadata.Length == 0 ? Path.Combine(input.DataDirectory, "il2cpp_data", "Metadata", "global-metadata.dat") : metadata);
            if (_managed.Enabled == enabled) return;
            _managed.Enabled = _json.Enabled = _flatBuffers.Enabled = _cs.Enabled = _isil.Enabled = enabled;
            _managed.Checked = _json.Checked = _flatBuffers.Checked = enabled;
            if (!enabled)
                _cs.Checked = _isil.Checked = false;
        }

        private List<string> SelectedSteps()
        {
            var selected = new List<string>();
            if (_managed.Checked || _cs.Checked || _isil.Checked)
                selected.Add("il2cpp");
            if (_vfs.Checked || _resources.Checked)
                selected.Add("vfs");
            if (_index.Checked || _resources.Checked)
                selected.Add("index");
            // The release identity (release/release.json) takes seconds, so it always runs, like the report.
            selected.Add("release");
            if (_json.Checked)
                selected.Add("memorypack");
            if (_flatBuffers.Checked)
                selected.Add("flatbuffers");
            if (_placements.Checked)
                selected.Add("placements");
            if (_terrain.Checked)
                selected.Add("terrain");
            if (_iv.Checked)
                selected.Add("iv");
            if (_ifix.Checked)
                selected.Add("ifix");
            if (_story.Checked)
                selected.Add("story");
            if (_serverConfigs.Checked)
                selected.Add("server-configs");
            // Table schemas are read from the Table block's own type definitions (seconds), with the decoded tables.
            if (_vfs.Checked)
            {
                selected.Add("tables");
                selected.Add("features");
            }
            // The protocol database takes seconds and reads what the other steps wrote, so it runs with the managed dump.
            if (_managed.Checked)
                selected.Add("protocol");
            if (_cabmaps.Checked)
                selected.Add("cabmaps");
            if (_assets.Checked)
                selected.Add("assets");
            if (_loose.Checked)
                selected.Add("loose");
            if (_unity.Checked)
                selected.Add("unity");
            selected.Add("report");
            if (_resources.Checked)
                selected.Add("resources");
            return selected;
        }

        private string UnityProjectPath => Path.Combine(_output.Text.Trim(), "unity-project");

        private void UpdateOutputButtons()
        {
            _openOutput.Enabled = Directory.Exists(_output.Text);
            _openUnity.Enabled = _output.Text.Trim().Length > 0 && File.Exists(Path.Combine(UnityProjectPath, "ProjectSettings", "ProjectVersion.txt"));
        }

        /// <summary>Opens unity-project/ with the installed editor of the project's Unity release, or says which release to install.</summary>
        private void OpenInUnity()
        {
            var version = UnityEditorLocator.ProjectVersion(UnityProjectPath);
            if (UnityEditorLocator.Matching(version) is not { } editor)
            {
                var installed = UnityEditorLocator.Installed();
                MessageBox.Show(this, $"Install Unity {version} with Unity Hub (any build of the same release works), then open the project again. Installed editors: " +
                    (installed.Count > 0 ? string.Join(", ", installed.Select(e => e.Version)) : "none") + ".", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var start = new ProcessStartInfo(editor.Executable) { UseShellExecute = false };
            start.ArgumentList.Add("-projectPath");
            start.ArgumentList.Add(UnityProjectPath);
            Process.Start(start);
            _status.Text = $"Opening the Unity project with Unity {editor.Version}. The first import takes a while.";
        }

        internal static string? FindCli()
        {
            var baseDir = AppContext.BaseDirectory;
            var candidates = new[]
            {
                Path.Combine(baseDir, "AnimeStudio.CLI.exe"),
                Path.GetFullPath(Path.Combine(baseDir, "..", "CLI", "AnimeStudio.CLI.exe")),
                Path.Combine(baseDir.Replace(Path.DirectorySeparatorChar + "AnimeStudio.GUI" + Path.DirectorySeparatorChar,
                    Path.DirectorySeparatorChar + "AnimeStudio.CLI" + Path.DirectorySeparatorChar), "AnimeStudio.CLI.exe"),
            };
            return candidates.FirstOrDefault(File.Exists);
        }

        private async Task ResumeAsync()
        {
            using var dialog = new FolderBrowserDialog
            {
                Description = "Choose the saved extraction task's output folder",
                UseDescriptionForTitle = true,
                SelectedPath = Directory.Exists(_output.Text) ? _output.Text : "",
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            try
            {
                var task = EndfieldDecompileTask.Load(dialog.SelectedPath);
                _output.Text = dialog.SelectedPath;
                _game.Text = task.GameFolder;
                _metadata.Text = task.Metadata ?? "";
                _repository.Text = task.ResourcesRepository ?? "";
                _resources.Checked = task.ResourcesRepository != null;
                _resourcesLabel.Text = task.ResourcesLabel ?? "";
                _resourcesPlatform.Text = task.ResourcesPlatform ?? "pc";
                _maxChunks.Value = task.MaxChunks ?? 0;
                UpdateNativeChoices();
                _managed.Checked = task.Steps.Contains("il2cpp");
                _vfs.Checked = task.Steps.Contains("vfs");
                _index.Checked = task.Steps.Contains("index");
                _json.Checked = task.Steps.Contains("memorypack");
                _flatBuffers.Checked = task.Steps.Contains("flatbuffers");
                _placements.Checked = task.Steps.Contains("placements");
                _terrain.Checked = task.Steps.Contains("terrain");
                _iv.Checked = task.Steps.Contains("iv");
                _ifix.Checked = task.Steps.Contains("ifix");
                _story.Checked = task.Steps.Contains("story");
                _serverConfigs.Checked = task.Steps.Contains("server-configs");
                _cabmaps.Checked = task.Steps.Contains("cabmaps");
                _assets.Checked = task.Steps.Contains("assets");
                _loose.Checked = task.Steps.Contains("loose");
                _unity.Checked = task.Steps.Contains("unity");
                _cs.Checked = task.ManagedOutputs?.Split(',').Contains("cs") == true;
                _isil.Checked = task.ManagedOutputs?.Split(',').Contains("isil") == true;
                _strict.Checked = task.RequireFullyDecoded;
                _serverBlocks.Checked = task.VfsBlocks != null;
                _options.Jobs = task.Jobs;
                _options.VerifyAssets = task.VerifyAssets;
                _options.KeepRaw = task.KeepRaw;
                _options.FlatBuffersStructure = task.FlatBuffersStructure;
                _options.ReleaseOnline = task.ReleaseOnline;
                _source.Load(task);
                await StartAsync(task);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException)
            {
                _status.Text = e.Message;
            }
        }

        private async Task StartAsync(EndfieldDecompileTask? task = null, bool adopt = false)
        {
            var cli = FindCli();
            if (cli == null)
            {
                _status.Text = "The extraction engine is missing. Keep the CLI and GUI folders from the portable package together.";
                return;
            }
            var game = _game.Text.Trim();
            if (EndfieldInstallLocator.FindInput(game) == null || string.IsNullOrWhiteSpace(_output.Text))
            {
                _status.Text = "Choose an extracted package or a resource version folder and an output folder.";
                return;
            }
            UpdateNativeChoices();
            _activeSteps = task?.Steps.ToList() ?? SelectedSteps();
            if (_resources.Checked && _repository.Text.Trim().Length == 0)
            {
                _status.Text = "Choose the resources repository folder, or clear Resources repository.";
                return;
            }

            if (task == null && !await OfferMissingFilesAsync())
                return;
            var output = _output.Text.Trim();
            var arguments = (task == null ? SelectedArguments(game, output) : new[] { "decompile-game", "--resume", output })
                .Concat(adopt ? new[] { "--adopt-existing" } : Array.Empty<string>()).ToList();
            var info = new ProcessStartInfo(cli) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            foreach (var arg in arguments)
                info.ArgumentList.Add(arg);
            info.Environment["DOTNET_ROLL_FORWARD"] = "Major";

            _cancelled = false;
            _activeStep = null;
            _steps.Maximum = _activeSteps.Count;
            _steps.Value = 0;
            ShowProgress(true);
            _progress.Style = ProgressBarStyle.Marquee;
            _log.Clear();
            _results.Text = "";
            _status.Text = "Checking inputs…";
            SetRunning(true);
            var adoptAfterExit = false;
            using var process = new Process { StartInfo = info };
            try
            {
                if (!process.Start())
                    throw new InvalidOperationException("Could not start the extraction engine.");
                _process = process;
                try { _rememberGame(game); }
                catch (Exception error) when (error is IOException or System.Configuration.ConfigurationErrorsException) { }
                process.OutputDataReceived += (_, e) => QueueLine(process, e.Data);
                process.ErrorDataReceived += (_, e) => QueueLine(process, e.Data);
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                await process.WaitForExitAsync();
                if (!IsDisposed && !Disposing)
                    ShowResult(output, process.ExitCode);
                // An output from an older AnimeStudio resume format: offer to continue it instead of starting over.
                if (!adopt && process.ExitCode != 0 && !_cancelled && !IsDisposed && _log.Text.Contains("--adopt-existing", StringComparison.Ordinal) &&
                    MessageBox.Show(this, "This output folder was made by an older AnimeStudio build or from different inputs.\r\n\r\n" +
                        "Continue it with this build? Finished steps are kept; the log lists the ones made by another build, which can be rebuilt later.",
                        Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    adoptAfterExit = true;
            }
            catch (Exception e) when (e is IOException or Win32Exception or InvalidOperationException)
            {
                if (!IsDisposed && !Disposing)
                    _status.Text = e.Message;
            }
            finally
            {
                _process = null;
                if (!IsDisposed && !Disposing)
                {
                    _progress.Style = ProgressBarStyle.Blocks;
                    SetRunning(false);
                }
            }
            if (adoptAfterExit)
                await StartAsync(task, adopt: true);
        }

        /// <summary>
        /// Before a new run: finds chunks missing locally and, when the official CDN of the selected build serves them,
        /// shows their count and size and downloads them on yes. False only while a check is already running.
        /// </summary>
        private async Task<bool> OfferMissingFilesAsync()
        {
            if (_source.Busy)
                return false;
            _status.Text = "Checking for missing files…";
            if (await _source.CheckAsync() is { Available.Count: > 0 })
                await _source.OfferDownloadAsync();
            return !IsDisposed;
        }

        /// <summary>
        /// Selects what the local server reads (decompile-game --profile server): managed code, game files limited to the
        /// server's blocks, the index, gameplay JSON, placements and interactive states, iFix and dialogue graphs.
        /// </summary>
        private void ApplyServerPreset()
        {
            foreach (var box in new[] { _managed, _vfs, _index, _json, _placements, _ifix, _story, _serverConfigs, _serverBlocks })
                box.Checked = box.Enabled;
            foreach (var box in new[] { _flatBuffers, _terrain, _iv, _cabmaps, _assets, _loose, _unity, _cs, _isil })
                box.Checked = false;
        }

        private IReadOnlyList<string> SelectedArguments(string game, string output)
        {
            var task = new EndfieldDecompileTask
            {
                GameFolder = game,
                Steps = _activeSteps.ToArray(),
                Metadata = OptionalText(_metadata),
                ManagedOutputs = (_cs.Checked, _isil.Checked) switch
                {
                    (true, true) => "cs,isil",
                    (true, false) => "cs",
                    (false, true) => "isil",
                    _ => null,
                },
                RequireFullyDecoded = _strict.Checked,
                VfsBlocks = _serverBlocks.Checked && (_vfs.Checked || _resources.Checked)
                    ? string.Join(",", EndfieldDecompileTask.ServerVfsBlocks) : null,
                MaxChunks = (_assets.Checked || _unity.Checked) && _maxChunks.Value > 0 ? (int)_maxChunks.Value : null,
                Jobs = _options.Jobs,
                VerifyAssets = _assets.Checked && _options.VerifyAssets,
                KeepRaw = _options.KeepRaw,
                FlatBuffersStructure = _flatBuffers.Checked && _options.FlatBuffersStructure,
                ReleaseOnline = _options.ReleaseOnline,
                ResourcesRepository = _resources.Checked ? OptionalText(_repository) : null,
                ResourcesPlatform = _resources.Checked ? OptionalText(_resourcesPlatform) : null,
                ResourcesLabel = _resources.Checked ? OptionalText(_resourcesLabel) : null,
            };
            return task.Arguments(output).Concat(_source.Arguments()).ToArray();

            static string? OptionalText(TextBox box) => box.Text.Trim() is { Length: > 0 } text ? text : null;
        }

        /// <summary>The progress rows appear once a run starts; an idle, empty bar does not render in the dark theme.</summary>
        private void ShowProgress(bool visible)
        {
            _steps.Visible = _progress.Visible = _overallLabel.Visible = _currentLabel.Visible = visible;
        }

        private void SetRunning(bool running)
        {
            _start.Enabled = _selection.Enabled = _chooseGame.Enabled = _chooseOutput.Enabled = _chooseRepository.Enabled = _chooseMetadata.Enabled = !running;
            _advanced.Enabled = !running;
            _resumeTask.Enabled = !running;
            _game.ReadOnly = _output.ReadOnly = _repository.ReadOnly = _metadata.ReadOnly = running;
            _cancel.Enabled = running;
            _source.SetRunning(running);
            _openOutput.Enabled = Directory.Exists(_output.Text);
        }

        private void QueueLine(Process process, string? line)
        {
            if (line == null || !IsHandleCreated || IsDisposed || Disposing)
                return;
            try
            {
                BeginInvoke(() => { if (!IsDisposed && !Disposing && _process == process) OnLine(line); });
            }
            catch (InvalidOperationException) when (!IsHandleCreated || IsDisposed || Disposing) { }
        }

        private void OnLine(string line)
        {
            if (line.StartsWith("[progress] ", StringComparison.Ordinal))
            {
                var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length == 4 && fields[1] == _activeStep && int.TryParse(fields[2], out var done) && int.TryParse(fields[3], out var total) && total > 0)
                {
                    _progress.Style = ProgressBarStyle.Blocks;
                    _progress.Maximum = total;
                    _progress.Value = Math.Clamp(done, 0, total);
                    _status.Text = $"{StepName(fields[1])} · {_progress.Value:N0} / {total:N0}";
                }
                return;
            }
            if (_log.TextLength > 4_000_000)
                _log.Text = _log.Text[^1_000_000..];
            _log.AppendText(line + Environment.NewLine);
            var tagEnd = line.IndexOf("] ", StringComparison.Ordinal);
            if (!line.StartsWith('[') || tagEnd <= 1)
                return;
            var message = line[(tagEnd + 2)..];
            var skipped = message is "already done" or "already done; skipping.";
            if (message != "starting" && !skipped)
                return;

            var step = line[1..tagEnd];
            var index = _activeSteps.IndexOf(step);
            if (index < 0)
            {
                // The extractor can enable an additional stage or come from a newer build.
                index = _activeStep == null ? 0 : _activeSteps.IndexOf(_activeStep) + 1;
                _activeSteps.Insert(index, step);
                _steps.Maximum = _activeSteps.Count;
            }

            _activeStep = step;
            _steps.Value = skipped ? index + 1 : index;
            _progress.Style = skipped ? ProgressBarStyle.Blocks : ProgressBarStyle.Marquee;
            _progress.Value = skipped ? _progress.Maximum : 0;
            _status.Text = $"{index + 1} / {_activeSteps.Count} · {StepName(step)}" + (skipped ? " · already completed" : "");
        }

        private static string StepName(string step) => StepNames.TryGetValue(step, out var name) ? name : step;

        private void ShowResult(string output, int exit)
        {
            _results.Text = "";
            if (_cancelled)
            {
                _status.Text = File.Exists(EndfieldDecompileTask.ReceiptPath(output))
                    ? "Paused. Use Resume saved task with the same output folder."
                    : "Paused. Use Start / resume with the same options and output folder.";
                return;
            }
            if (exit != 0 && exit != 2)
            {
                _status.Text = $"Extraction stopped with exit code {exit}. See the log for details.";
                return;
            }
            try
            {
                var report = JObject.Parse(File.ReadAllText(Path.Combine(output, "decompile-report.json")));
                var vfs = ReportObject(report["vfs"], "vfs");
                var bundle = ReportObject(report["assets"], "assets");
                var index = ReportObject(report["index"], "index");
                var loose = ReportObject(report["loose"], "loose");
                var json = ReportObject(report["memoryPack"], "memoryPack")?.Properties()
                    .Sum(block => (long)Count(ReportObject(block.Value, $"memoryPack.{block.Name}"), "Decoded")) ?? 0;
                var failedSteps = ReportObject(report["state"], "state")?["Failures"] switch
                {
                    null or { Type: JTokenType.Null } => 0,
                    JArray failures => failures.Count,
                    _ => throw new InvalidDataException("Report field 'state.Failures' must be an array."),
                };
                var fullyDecoded = ReportFlag(report, "fullyDecoded");
                var fullRunComplete = ReportFlag(report, "fullRunComplete");
                var selectionComplete = ReportFlag(report, "selectionComplete");
                var verifiedOnly = Count(bundle, "chunksVerifiedOnly");
                var bundleNote = verifiedOnly == 0 ? "" : $" ({verifiedOnly:N0} verified only)";
                _results.Text = $"VFS decoded {Count(vfs, "decoded"):N0}   Raw {Count(vfs, "raw"):N0}   JSON decoded {json:N0}   Bundles {Count(bundle, "chunksExported"):N0}/{Count(bundle, "chunksTotal"):N0}{bundleNote}   Loose files {Count(loose, "raw"):N0}\r\n"
                    + $"VFS MD5 verified {Count(index, "verifiedFileCount"):N0}   Missing {Count(vfs, "missing"):N0}   Read failures {Count(vfs, "failed"):N0}   Decode failures {Count(vfs, "decodeFailures"):N0}   Decryption failures {Count(vfs, "decryptionFailures"):N0}   Unresolved issues {failedSteps:N0}";
                _status.Text = fullyDecoded ? "All tracked decoder stages completed. See the report for coverage."
                    : _strict.Checked && exit == 2 ? "Full decoding was required. See the coverage report and failures log."
                    : fullRunComplete ? "The workflow finished with unresolved coverage. See decompile-report.json for details."
                    : failedSteps > 0 ? "Extraction has unresolved issues. See failures.jsonl and decompile-report.json."
                    : "Selected stages completed. See decompile-report.json for coverage.";
                if (selectionComplete)
                {
                    _steps.Value = _steps.Maximum;
                    _progress.Value = _progress.Maximum;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                _status.Text = $"Could not read the extraction report. {e.Message}";
            }

            static JObject? ReportObject(JToken? value, string field) => value switch
            {
                null or { Type: JTokenType.Null } => null,
                JObject section => section,
                _ => throw new InvalidDataException($"Report field '{field}' must be an object."),
            };

            static int Count(JObject? section, string field) => section?[field] switch
            {
                null or { Type: JTokenType.Null } => 0,
                JValue { Type: JTokenType.Integer, Value: long value } when value is >= 0 and <= int.MaxValue => (int)value,
                _ => throw new InvalidDataException($"Report field '{field}' must be a nonnegative integer."),
            };

            static bool ReportFlag(JObject report, string field) => report[field] switch
            {
                null or { Type: JTokenType.Null } => false,
                JValue { Type: JTokenType.Boolean, Value: bool value } => value,
                _ => throw new InvalidDataException($"Report field '{field}' must be a boolean."),
            };
        }

        private void Cancel()
        {
            _source.Cancel();
            if (_process == null)
                return;
            _cancelled = true;
            try { _process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (Win32Exception e) { if (!IsDisposed) _status.Text = e.Message; }
        }
    }
}

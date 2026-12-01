#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using AnimeStudio.Endfield;

namespace AnimeStudio.GUI
{
    /// <summary>
    /// Rebuilds the text and data tree of a resources repository from a decompile-game output. Runs the CLI's
    /// <c>export-resources</c> command; the platform folder is replaced, other repository files are left alone.
    /// </summary>
    internal sealed class ResourceExportForm : Form
    {
        private readonly TextBox _source = new() { Dock = DockStyle.Fill };
        private readonly TextBox _repository = new() { Dock = DockStyle.Fill };
        private readonly Button _chooseSource = new() { Text = "Browse…", AutoSize = true };
        private readonly Button _chooseRepository = new() { Text = "Browse…", AutoSize = true };
        private readonly TextBox _platform = new() { Width = 90, Text = "pc", AccessibleName = "Platform folder" };
        private readonly TextBox _label = new() { Width = 120, PlaceholderText = "e.g. 1.7.2", AccessibleName = "Version label" };
        private readonly Button _start = new() { Text = "Export", AutoSize = true };
        private readonly Button _cancel = new() { Text = "Stop", AutoSize = true, Enabled = false };
        private readonly Button _openRepository = new() { Text = "Open repository folder", AutoSize = true };
        private readonly Label _status = new() { AutoSize = true, Text = "Choose a decompile-game output (steps vfs and index) and the repository folder." };
        private readonly TextBox _log = new()
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
            Font = new System.Drawing.Font(FontFamily.GenericMonospace, 9f),
        };
        private readonly CliRunner _runner;
        private string? _lastError;
        private string? _proposedLabel;
        private readonly Label _versionSource = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Padding = new Padding(0, 6, 0, 0) };

        public ResourceExportForm(string? decompileOutput)
        {
            Text = "Export Endfield resources repository";
            Size = new Size(900, 580);
            MinimumSize = new Size(680, 420);
            StartPosition = FormStartPosition.CenterParent;
            _runner = new CliRunner(this, line =>
            {
                if (line.StartsWith("Error: ", StringComparison.Ordinal))
                    _lastError = line["Error: ".Length..];
                _log.AppendText(line + Environment.NewLine);
            });

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 7, Padding = new Padding(10) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            for (var row = 0; row < 6; row++)
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.Controls.Add(RowLabel("Decompile output"), 0, 0);
            layout.Controls.Add(_source, 1, 0);
            layout.Controls.Add(_chooseSource, 2, 0);
            layout.Controls.Add(RowLabel("Repository folder"), 0, 1);
            layout.Controls.Add(_repository, 1, 1);
            layout.Controls.Add(_chooseRepository, 2, 1);
            layout.Controls.Add(RowLabel("Platform folder"), 0, 2);
            layout.Controls.Add(Flow(_platform, RowLabel("   Version label"), _label, _versionSource), 1, 2);
            var note = new Label
            {
                AutoSize = true, ForeColor = SystemColors.GrayText,
                Text = "The platform folder is rebuilt from scratch. The root README, .gitattributes and .gitignore are rewritten; other files are kept.",
            };
            layout.Controls.Add(note, 1, 3);
            layout.SetColumnSpan(note, 2);
            layout.Controls.Add(Flow(_start, _cancel, _openRepository), 1, 4);
            layout.Controls.Add(_status, 0, 5);
            layout.SetColumnSpan(_status, 3);
            layout.Controls.Add(_log, 0, 6);
            layout.SetColumnSpan(_log, 3);
            Controls.Add(layout);

            _chooseSource.Click += (_, _) => Choose(_source, "Choose a decompile-game output folder", false);
            _chooseRepository.Click += (_, _) => Choose(_repository, "Choose the resources repository folder", true);
            _source.TextChanged += (_, _) =>
            {
                FillFromTask();
                _status.Text = MissingInput(_source.Text.Trim()) ?? "Ready to export.";
            };
            _repository.TextChanged += (_, _) => _openRepository.Enabled = Directory.Exists(_repository.Text);
            _start.Click += async (_, _) => await StartAsync();
            _cancel.Click += (_, _) => _runner.Cancel();
            _openRepository.Click += (_, _) =>
            {
                if (Directory.Exists(_repository.Text))
                    Process.Start(new ProcessStartInfo(_repository.Text) { UseShellExecute = true });
            };
            FormClosing += (_, _) => _runner.Cancel();

            _source.Text = decompileOutput ?? "";
            _openRepository.Enabled = Directory.Exists(_repository.Text);
        }

        private static Label RowLabel(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 6, 0, 0) };

        private static FlowLayoutPanel Flow(params Control[] controls)
        {
            var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
            panel.Controls.AddRange(controls);
            return panel;
        }

        /// <summary>What the chosen folder lacks for export-resources, or null when the VFS ledger and index are present.</summary>
        internal static string? MissingInput(string source)
        {
            if (!Directory.Exists(source))
                return "Choose a decompile-game output folder.";
            if (!File.Exists(Path.Combine(source, "vfs", "_extract", "ledger.jsonl")))
                return "This output has no extracted game files yet. Run Decompile game with Game files and VFS index selected.";
            if (!File.Exists(Path.Combine(source, "index", "vfs-index.jsonl")))
                return "This output has no VFS index yet. Run Decompile game with VFS index selected (it takes a few minutes).";
            return null;
        }

        /// <summary>Takes the repository, platform and label saved with a decompile-game task, when the fields are still empty.</summary>
        private void FillFromTask()
        {
            var detected = EndfieldGameVersion.Detect(_source.Text);
            _label.PlaceholderText = detected?.Version ?? "e.g. 1.7.2";
            if (_label.Text.Length == 0 || _label.Text == _proposedLabel)
                _label.Text = detected?.Version ?? "";
            _proposedLabel = detected?.Version;
            _versionSource.Text = detected == null ? "No version found in this output" : $"Detected from the {detected.Source}";
            if (!File.Exists(EndfieldDecompileTask.ReceiptPath(_source.Text)))
                return;
            try
            {
                var task = EndfieldDecompileTask.Load(_source.Text);
                if (_repository.Text.Length == 0 && task.ResourcesRepository != null)
                    _repository.Text = Path.GetFullPath(Path.Combine(_source.Text, task.ResourcesRepository));
                if (task.ResourcesPlatform != null)
                    _platform.Text = task.ResourcesPlatform;
                if (_label.Text.Length == 0 && task.ResourcesLabel != null)
                    _label.Text = task.ResourcesLabel;
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or Newtonsoft.Json.JsonException or ArgumentException)
            {
                _status.Text = "The saved task could not be read: " + e.Message;
            }
        }

        private void Choose(TextBox field, string description, bool newFolder)
        {
            using var dialog = new FolderBrowserDialog { Description = description, UseDescriptionForTitle = true, ShowNewFolderButton = newFolder, SelectedPath = Directory.Exists(field.Text) ? field.Text : "" };
            if (dialog.ShowDialog(this) == DialogResult.OK)
                field.Text = dialog.SelectedPath;
        }

        private async Task StartAsync()
        {
            var source = _source.Text.Trim();
            var repository = _repository.Text.Trim();
            var platform = _platform.Text.Trim();
            if (!Directory.Exists(source) || repository.Length == 0)
            {
                _status.Text = "Choose an existing decompile output and a repository folder.";
                return;
            }
            if (platform.Length == 0 || platform.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || platform is "." or "..")
            {
                _status.Text = "The platform folder must be a plain folder name, for example pc.";
                return;
            }
            var arguments = new List<string> { "export-resources", source, "-o", repository, "--platform", platform };
            if (_label.Text.Trim() is { Length: > 0 } label)
                arguments.AddRange(new[] { "--label", label });

            _log.Clear();
            _lastError = null;
            SetRunning(true);
            _status.Text = "Exporting the resources repository…";
            var exit = await _runner.RunAsync(new[] { (IReadOnlyList<string>)arguments });
            if (IsDisposed)
                return;
            SetRunning(false);
            _status.Text = exit switch
            {
                0 => $"Exported to {Path.Combine(repository, platform)}. Review and commit the changes with Git.",
                -2 => "Stopped. The platform folder is only replaced when an export finishes, so it is normally unchanged.",
                _ => "The export failed: " + (_lastError ?? "see the log."),
            };
        }

        private void SetRunning(bool running)
        {
            _start.Enabled = _chooseSource.Enabled = _chooseRepository.Enabled = !running;
            _source.ReadOnly = _repository.ReadOnly = _platform.ReadOnly = _label.ReadOnly = running;
            _cancel.Enabled = running;
            _openRepository.Enabled = !running && Directory.Exists(_repository.Text);
        }
    }
}

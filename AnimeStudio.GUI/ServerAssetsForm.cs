#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AnimeStudio.GUI
{
    /// <summary>
    /// Writes a LR-S style server's <c>assets/tables</c> and <c>assets/configs</c> from a resources platform folder. Runs
    /// the CLI's <c>export-server-assets</c> command: every table and config the server already has is rewritten, plus
    /// the ones named here.
    /// </summary>
    internal sealed class ServerAssetsForm : Form
    {
        private readonly TextBox _source = new() { Dock = DockStyle.Fill };
        private readonly TextBox _server = new() { Dock = DockStyle.Fill };
        private readonly Button _chooseSource = new() { Text = "Browse…", AutoSize = true };
        private readonly Button _chooseServer = new() { Text = "Browse…", AutoSize = true };
        private readonly TextBox _guideAssets = new() { Dock = DockStyle.Fill, PlaceholderText = "Optional. Defaults to the platform's guides folder.", AccessibleName = "Converted guide assets" };
        private readonly Button _chooseGuideAssets = new() { Text = "Browse…", AutoSize = true };
        private readonly TextBox _tables = new() { Dock = DockStyle.Fill, PlaceholderText = "e.g. CharGrowthTable, ItemTable", AccessibleName = "Additional tables" };
        private readonly TextBox _configs = new() { Dock = DockStyle.Fill, PlaceholderText = "e.g. NpcProxyDefinitions, SnsDialogGraph", AccessibleName = "Additional configs" };
        private readonly CheckBox _declared = new() { Text = "Also write every table and config the server's code declares", AutoSize = true, Checked = true };
        private readonly CheckBox _check = new() { Text = "Check the fields the server requires and list files no code reads", AutoSize = true, Checked = true };
        private readonly Button _start = new() { Text = "Export", AutoSize = true };
        private readonly Button _cancel = new() { Text = "Stop", AutoSize = true, Enabled = false };
        private readonly Button _openServer = new() { Text = "Open assets folder", AutoSize = true };
        private readonly Label _status = new() { AutoSize = true, Text = "Choose a resources platform folder (export-resources output, e.g. endfield-resources/pc) and the server repository." };
        private readonly TextBox _log = new()
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
            Font = new System.Drawing.Font(FontFamily.GenericMonospace, 9f),
        };
        private readonly CliRunner _runner;
        private string? _lastError;

        public ServerAssetsForm(string? platformFolder)
        {
            Text = "Export server tables and configs";
            Size = new Size(900, 560);
            MinimumSize = new Size(680, 400);
            StartPosition = FormStartPosition.CenterParent;
            _runner = new CliRunner(this, line =>
            {
                if (line.StartsWith("Error: ", StringComparison.Ordinal))
                    _lastError = line["Error: ".Length..];
                _log.AppendText(line + Environment.NewLine);
            });

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 11, Padding = new Padding(10) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            for (var row = 0; row < 10; row++)
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.Controls.Add(RowLabel("Platform folder"), 0, 0);
            layout.Controls.Add(_source, 1, 0);
            layout.Controls.Add(_chooseSource, 2, 0);
            layout.Controls.Add(RowLabel("Server repository"), 0, 1);
            layout.Controls.Add(_server, 1, 1);
            layout.Controls.Add(_chooseServer, 2, 1);
            layout.Controls.Add(RowLabel("Add tables"), 0, 2);
            layout.Controls.Add(_tables, 1, 2);
            layout.Controls.Add(RowLabel("Add configs"), 0, 3);
            layout.Controls.Add(_configs, 1, 3);
            var note = new Label
            {
                AutoSize = true, ForeColor = SystemColors.GrayText,
                Text = "Every table in assets/tables and every config in assets/configs is rewritten from this release; other files are kept.",
            };
            layout.Controls.Add(RowLabel("Guide assets"), 0, 4);
            layout.Controls.Add(_guideAssets, 1, 4);
            layout.Controls.Add(_chooseGuideAssets, 2, 4);
            layout.Controls.Add(note, 1, 5);
            layout.SetColumnSpan(note, 2);
            layout.Controls.Add(_declared, 1, 6);
            layout.SetColumnSpan(_declared, 2);
            layout.Controls.Add(_check, 1, 7);
            layout.SetColumnSpan(_check, 2);
            layout.Controls.Add(Flow(_start, _cancel, _openServer), 1, 8);
            layout.Controls.Add(_status, 0, 9);
            layout.SetColumnSpan(_status, 3);
            layout.Controls.Add(_log, 0, 10);
            layout.SetColumnSpan(_log, 3);
            Controls.Add(layout);

            _chooseSource.Click += (_, _) => Choose(_source, "Choose a resources platform folder");
            _chooseServer.Click += (_, _) => Choose(_server, "Choose the server repository");
            _chooseGuideAssets.Click += (_, _) => Choose(_guideAssets, "Choose the folder containing converted guide assets");
            _source.TextChanged += (_, _) => _status.Text = MissingInput(_source.Text.Trim()) ?? "Ready to export.";
            _server.TextChanged += (_, _) => _openServer.Enabled = Directory.Exists(AssetsFolder());
            _start.Click += async (_, _) => await StartAsync();
            _cancel.Click += (_, _) => _runner.Cancel();
            _openServer.Click += (_, _) =>
            {
                if (Directory.Exists(AssetsFolder()))
                    Process.Start(new ProcessStartInfo(AssetsFolder()) { UseShellExecute = true });
            };
            FormClosing += (_, _) => _runner.Cancel();

            _source.Text = platformFolder ?? "";
            _openServer.Enabled = Directory.Exists(AssetsFolder());
        }

        private string AssetsFolder() => Path.Combine(_server.Text.Trim(), "assets");

        private static Label RowLabel(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 6, 0, 0) };

        private static FlowLayoutPanel Flow(params Control[] controls)
        {
            var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
            panel.Controls.AddRange(controls);
            return panel;
        }

        /// <summary>What the chosen folder lacks, or null when it has the exported tables and their schemas.</summary>
        internal static string? MissingInput(string source)
        {
            if (!Directory.Exists(source))
                return "Choose a resources platform folder.";
            if (!Directory.Exists(Path.Combine(source, "files", "Table", "Table")) || !Directory.Exists(Path.Combine(source, "tables", "schemas")))
                return "This folder has no exported tables and schemas. Choose the platform folder export-resources wrote (for example endfield-resources/pc).";
            return null;
        }

        internal static IEnumerable<string> Names(string text) =>
            text.Split(new[] { ',', ';', ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal);

        private void Choose(TextBox field, string description)
        {
            using var dialog = new FolderBrowserDialog { Description = description, UseDescriptionForTitle = true, SelectedPath = Directory.Exists(field.Text) ? field.Text : "" };
            if (dialog.ShowDialog(this) == DialogResult.OK)
                field.Text = dialog.SelectedPath;
        }

        private async Task StartAsync()
        {
            var source = _source.Text.Trim();
            var server = _server.Text.Trim();
            if (MissingInput(source) != null || !Directory.Exists(server))
            {
                _status.Text = MissingInput(source) ?? "Choose the server repository folder.";
                return;
            }
            var arguments = new List<string> { "export-server-assets", source, "-o", server };
            foreach (var table in Names(_tables.Text))
                arguments.AddRange(new[] { "--table", table });
            foreach (var config in Names(_configs.Text))
                arguments.AddRange(new[] { "--config", config });
            if (_guideAssets.Text.Trim() is { Length: > 0 } guideAssets)
                arguments.AddRange(new[] { "--guide-assets", guideAssets });
            if (!_declared.Checked)
                arguments.Add("--no-declared");
            if (_check.Checked)
                arguments.Add("--check");

            _log.Clear();
            _lastError = null;
            SetRunning(true);
            _status.Text = "Writing the server's tables and configs…";
            var exit = await _runner.RunAsync(new[] { (IReadOnlyList<string>)arguments });
            if (IsDisposed)
                return;
            SetRunning(false);
            _status.Text = exit switch
            {
                0 => $"Wrote {AssetsFolder()}. Review and commit the changes with Git.",
                1 when _check.Checked && _lastError == null => "Wrote the files, but the check found missing fields; see the log.",
                -2 => "Stopped. Files are only replaced after every table is converted, so the server is normally unchanged.",
                _ => "The export failed: " + (_lastError ?? "see the log."),
            };
        }

        private void SetRunning(bool running)
        {
            _start.Enabled = _chooseSource.Enabled = _chooseServer.Enabled = _chooseGuideAssets.Enabled = !running;
            _source.ReadOnly = _server.ReadOnly = _tables.ReadOnly = _configs.ReadOnly = _guideAssets.ReadOnly = running;
            _declared.Enabled = _check.Enabled = !running;
            _cancel.Enabled = running;
            _openServer.Enabled = !running && Directory.Exists(AssetsFolder());
        }
    }
}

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
    /// Endfield audio: the Wwise packages of the Audio, InitAudio, hotfix and per-language voice blocks decoded to
    /// FLAC or WAV (or kept as WEM), for the selected voice languages. Runs the CLI's <c>audio</c> command.
    /// </summary>
    internal sealed class AudioExportForm : Form
    {
        private static readonly (string Value, string Title)[] Blocks =
        {
            ("all", "Everything (shared sound and voice)"), ("voice", "Voice only (per language)"), ("audio", "Shared sound effects and music"),
            ("initial-audio", "Startup audio"), ("hotfix-audio", "Hotfix audio"), ("audit-audio", "Audit audio"),
        };

        private readonly TextBox _game = new() { Dock = DockStyle.Fill };
        private readonly TextBox _output = new() { Dock = DockStyle.Fill };
        private readonly Button _chooseGame = new() { Text = "Browse…", AutoSize = true };
        private readonly Button _chooseOutput = new() { Text = "Browse…", AutoSize = true };
        private readonly CheckBox[] _languages =
        {
            new() { Text = "Chinese", Tag = "chinese", Checked = true, AutoSize = true },
            new() { Text = "English", Tag = "english", Checked = true, AutoSize = true },
            new() { Text = "Japanese", Tag = "japanese", Checked = true, AutoSize = true },
            new() { Text = "Korean", Tag = "korean", Checked = true, AutoSize = true },
        };
        private readonly ComboBox _format = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
        private readonly ComboBox _block = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 280 };
        private readonly Button _start = new() { Text = "Export", AutoSize = true };
        private readonly Button _cancel = new() { Text = "Stop", AutoSize = true, Enabled = false };
        private readonly Button _openOutput = new() { Text = "Open output folder", AutoSize = true };
        private readonly Label _status = new() { AutoSize = true, Text = "Choose the game folder (or an extracted package) and an output folder." };
        private readonly TextBox _log = new()
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
            Font = new System.Drawing.Font(FontFamily.GenericMonospace, 9f),
        };
        private readonly CliRunner _runner;

        public AudioExportForm(string? gameFolder)
        {
            Text = "Export Endfield audio";
            Size = new Size(900, 620);
            MinimumSize = new Size(700, 460);
            StartPosition = FormStartPosition.CenterParent;
            _runner = new CliRunner(this, line => _log.AppendText(line + Environment.NewLine));
            _game.Text = gameFolder ?? "";
            SuggestOutput();
            _format.Items.AddRange(new object[] { "FLAC (lossless)", "WAV", "WEM (original Wwise files)" });
            _format.SelectedIndex = 0;
            _block.Items.AddRange(Blocks.Select(b => (object)b.Title).ToArray());
            _block.SelectedIndex = 0;

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 7, Padding = new Padding(10) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            for (var row = 0; row < 6; row++)
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.Controls.Add(RowLabel("Game folder"), 0, 0);
            layout.Controls.Add(_game, 1, 0);
            layout.Controls.Add(_chooseGame, 2, 0);
            layout.Controls.Add(RowLabel("Output folder"), 0, 1);
            layout.Controls.Add(_output, 1, 1);
            layout.Controls.Add(_chooseOutput, 2, 1);
            layout.Controls.Add(RowLabel("Voice languages"), 0, 2);
            layout.Controls.Add(Flow(_languages), 1, 2);
            layout.Controls.Add(RowLabel("Content"), 0, 3);
            layout.Controls.Add(Flow(_block, RowLabel("   Format"), _format), 1, 3);
            layout.Controls.Add(Flow(_start, _cancel, _openOutput), 1, 4);
            layout.Controls.Add(_status, 0, 5);
            layout.SetColumnSpan(_status, 3);
            layout.Controls.Add(_log, 0, 6);
            layout.SetColumnSpan(_log, 3);
            Controls.Add(layout);

            _chooseGame.Click += (_, _) => Choose(_game, "Choose the Endfield game folder or an extracted package", false);
            _chooseOutput.Click += (_, _) => Choose(_output, "Choose the folder for the exported audio", true);
            _game.TextChanged += (_, _) => SuggestOutput();
            _start.Click += async (_, _) => await StartAsync();
            _cancel.Click += (_, _) => _runner.Cancel();
            _openOutput.Click += (_, _) =>
            {
                if (Directory.Exists(_output.Text))
                    Process.Start(new ProcessStartInfo(_output.Text) { UseShellExecute = true });
            };
            FormClosing += (_, _) => _runner.Cancel();
        }

        private static Label RowLabel(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 6, 0, 0) };

        private void SuggestOutput()
        {
            if (_output.Text.Length == 0 && Directory.Exists(_game.Text))
                _output.Text = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_game.Text)) + "-audio";
        }

        private static FlowLayoutPanel Flow(params Control[] controls)
        {
            var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
            panel.Controls.AddRange(controls);
            return panel;
        }

        private void Choose(TextBox field, string description, bool newFolder)
        {
            using var dialog = new FolderBrowserDialog { Description = description, UseDescriptionForTitle = true, ShowNewFolderButton = newFolder, SelectedPath = Directory.Exists(field.Text) ? field.Text : "" };
            if (dialog.ShowDialog(this) == DialogResult.OK)
                field.Text = dialog.SelectedPath;
        }

        private async Task StartAsync()
        {
            var game = _game.Text.Trim();
            var input = EndfieldInstallLocator.FindInput(game);
            var output = _output.Text.Trim();
            if (input == null || output.Length == 0)
            {
                _status.Text = "Choose a game folder (or extracted package) with VFS data and an output folder.";
                return;
            }
            var block = Blocks[_block.SelectedIndex].Value;
            var languages = _languages.Where(l => l.Checked).Select(l => (string)l.Tag!).ToList();
            if (languages.Count == 0 && block is "all" or "voice")
            {
                _status.Text = "Select at least one voice language.";
                return;
            }
            var format = _format.SelectedIndex switch { 1 => "wav", 2 => "wem", _ => "flac" };
            var arguments = new List<string> { "audio", "-s", input.Primary, "-o", output, "-f", format, "-b", block, "--separate-voices" };
            if (input.Fallback != null)
                arguments.AddRange(new[] { "--fallback-assets", input.Fallback });
            if (block is "all" or "voice")
                arguments.AddRange(new[] { "-l", string.Join(",", languages) });

            _log.Clear();
            SetRunning(true);
            _status.Text = "Exporting audio…";
            var exit = await _runner.RunAsync(new[] { (IReadOnlyList<string>)arguments });
            if (IsDisposed)
                return;
            SetRunning(false);
            _status.Text = exit switch
            {
                0 => "Audio exported.",
                -2 => "Stopped. Finished files are kept.",
                1 or 2 => "Finished with failures. See the log.",
                _ => "The export stopped. See the log.",
            };
        }

        private void SetRunning(bool running)
        {
            _start.Enabled = _chooseGame.Enabled = _chooseOutput.Enabled = _format.Enabled = _block.Enabled = !running;
            foreach (var language in _languages)
                language.Enabled = !running;
            _game.ReadOnly = _output.ReadOnly = running;
            _cancel.Enabled = running;
        }
    }
}

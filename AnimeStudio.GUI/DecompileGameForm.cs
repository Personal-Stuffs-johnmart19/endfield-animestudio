#nullable enable
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AnimeStudio.GUI
{
    /// <summary>
    /// Runs "AnimeStudio.CLI decompile-game" as a child process with live progress. Cancel stops the process; running
    /// again with the same output folder resumes, because every step and bundle chunk records its completion.
    /// </summary>
    internal sealed class DecompileGameForm : Form
    {
        private static readonly Regex ChunkProgress = new(@"\((\d+)/(\d+)\)\s*$", RegexOptions.Compiled);
        private static readonly string[] StepNames = { "il2cpp", "vfs", "memorypack", "cabmaps", "assets", "report" };

        private readonly TextBox _game = new() { Dock = DockStyle.Fill };
        private readonly TextBox _output = new() { Dock = DockStyle.Fill };
        private readonly NumericUpDown _maxChunks = new() { Minimum = 0, Maximum = 100000, Value = 0, Width = 90 };
        private readonly Button _start = new() { Text = "Start / resume", AutoSize = true };
        private readonly Button _cancel = new() { Text = "Cancel", AutoSize = true, Enabled = false };
        private readonly Button _openOutput = new() { Text = "Open output folder", AutoSize = true };
        private readonly ProgressBar _steps = new() { Dock = DockStyle.Fill, Maximum = StepNames.Length };
        private readonly ProgressBar _chunks = new() { Dock = DockStyle.Fill };
        private readonly Label _status = new() { Dock = DockStyle.Fill, AutoEllipsis = true, Text = "Choose the game folder and an empty (or previous) output folder." };
        private readonly TextBox _log = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new System.Drawing.Font(FontFamily.GenericMonospace, 9f) };
        private Process? _process;
        private bool _cancelled;

        public DecompileGameForm(string? gameFolder)
        {
            Text = "Decompile full game";
            Size = new Size(1000, 680);
            StartPosition = FormStartPosition.CenterParent;
            _game.Text = gameFolder ?? "";
            _output.Text = string.IsNullOrEmpty(gameFolder) ? "" : Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(gameFolder)) ?? gameFolder, "Endfield-decompiled");

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 8, Padding = new Padding(8) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (var i = 0; i < 6; i++)
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(new Label { Text = "Game folder", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
            layout.Controls.Add(_game, 1, 0);
            layout.Controls.Add(new Label { Text = "Output folder", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
            layout.Controls.Add(_output, 1, 1);
            var options = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            options.Controls.AddRange(new Control[] { new Label { Text = "Bundle chunks per run (0 = all):", AutoSize = true, Margin = new Padding(0, 6, 4, 0) }, _maxChunks, _start, _cancel, _openOutput });
            layout.Controls.Add(options, 1, 2);
            layout.Controls.Add(new Label { Text = "Steps", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 3);
            layout.Controls.Add(_steps, 1, 3);
            layout.Controls.Add(new Label { Text = "Bundle chunks", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 4);
            layout.Controls.Add(_chunks, 1, 4);
            layout.Controls.Add(new Label
            {
                Text = "Steps: Cpp2IL dump, VFS extraction (all blocks but bundles), MemoryPack JsonData and lip sync to JSON, CAB maps, every bundle chunk exported, coverage report. "
                    + "The whole game takes many hours and more free disk than the install itself; cancel any time and press Start again to resume.",
                AutoSize = true, MaximumSize = new Size(900, 0),
            }, 1, 5);
            layout.Controls.Add(_log, 0, 6);
            layout.SetColumnSpan(_log, 2);
            layout.Controls.Add(_status, 0, 7);
            layout.SetColumnSpan(_status, 2);
            Controls.Add(layout);

            _start.Click += async (_, _) => await StartAsync();
            _cancel.Click += (_, _) => Cancel();
            _openOutput.Click += (_, _) =>
            {
                if (Directory.Exists(_output.Text))
                    Process.Start(new ProcessStartInfo("explorer.exe", _output.Text) { UseShellExecute = true });
            };
            FormClosing += (_, e) =>
            {
                if (_process != null && MessageBox.Show(this, "The job is running. Stop it? It resumes the next time you start it with the same output folder.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    e.Cancel = true;
                else
                    Cancel();
            };
        }

        /// <summary>The CLI next to the GUI: CLI/ beside GUI/ in the portable package, or the matching build output.</summary>
        internal static string? FindCli()
        {
            var baseDir = AppContext.BaseDirectory;
            var candidates = new[]
            {
                Path.Combine(baseDir, "AnimeStudio.CLI.exe"),
                Path.GetFullPath(Path.Combine(baseDir, "..", "CLI", "AnimeStudio.CLI.exe")),
                baseDir.Replace(Path.DirectorySeparatorChar + "AnimeStudio.GUI" + Path.DirectorySeparatorChar, Path.DirectorySeparatorChar + "AnimeStudio.CLI" + Path.DirectorySeparatorChar) + "AnimeStudio.CLI.exe",
            };
            return candidates.FirstOrDefault(File.Exists);
        }

        private async Task StartAsync()
        {
            var cli = FindCli();
            if (cli == null)
            {
                MessageBox.Show(this, "AnimeStudio.CLI.exe was not found next to the GUI. Use the complete portable package (GUI and CLI folders side by side).", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!Directory.Exists(_game.Text) || string.IsNullOrWhiteSpace(_output.Text))
            {
                MessageBox.Show(this, "Choose the game folder (the one with Endfield_Data and GameAssembly.dll) and an output folder.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var info = new ProcessStartInfo(cli) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            info.ArgumentList.Add("decompile-game");
            info.ArgumentList.Add(_game.Text);
            info.ArgumentList.Add("-o");
            info.ArgumentList.Add(_output.Text);
            if (_maxChunks.Value > 0)
            {
                info.ArgumentList.Add("--max-chunks");
                info.ArgumentList.Add(((int)_maxChunks.Value).ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            info.Environment["DOTNET_ROLL_FORWARD"] = "Major";

            _cancelled = false;
            _start.Enabled = false;
            _cancel.Enabled = true;
            _steps.Value = 0;
            _log.Clear();
            _status.Text = "Running...";
            _process = Process.Start(info);
            if (_process == null)
            {
                _status.Text = "Could not start " + cli;
                _start.Enabled = true;
                _cancel.Enabled = false;
                return;
            }
            _process.OutputDataReceived += (_, e) => { if (e.Data != null) BeginInvoke(() => OnLine(e.Data)); };
            _process.ErrorDataReceived += (_, e) => { if (e.Data != null) BeginInvoke(() => OnLine(e.Data)); };
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
            await _process.WaitForExitAsync();
            var exit = _process.ExitCode;
            _process.Dispose();
            _process = null;
            _start.Enabled = true;
            _cancel.Enabled = false;
            _status.Text = _cancelled
                ? "Cancelled. Press Start / resume to continue where it stopped."
                : exit == 0 ? "Finished. See decompile-report.json in the output folder."
                : exit == 2 ? "Finished with failures: see failures.jsonl and decompile-report.json in the output folder."
                : $"Stopped with exit code {exit}; the log above says why.";
        }

        private void OnLine(string line)
        {
            if (_log.TextLength > 4_000_000)
                _log.Text = _log.Text[^1_000_000..];
            _log.AppendText(line + Environment.NewLine);
            var step = Array.FindIndex(StepNames, s => line.StartsWith($"[{s}] starting", StringComparison.Ordinal) || line.StartsWith($"[{s}] already done", StringComparison.Ordinal));
            if (step >= 0)
            {
                _steps.Value = Math.Max(_steps.Value, step);
                _status.Text = $"Step {step + 1} of {StepNames.Length}: {StepNames[step]}";
            }
            if (line.StartsWith("[assets]", StringComparison.Ordinal) && ChunkProgress.Match(line) is { Success: true } m)
            {
                _chunks.Maximum = int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                _chunks.Value = Math.Min(_chunks.Maximum, int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
                _status.Text = $"Exporting bundle chunk {m.Groups[1].Value} of {m.Groups[2].Value}";
            }
            if (line.StartsWith("[report] decompile-report.json", StringComparison.Ordinal))
                _steps.Value = StepNames.Length;
        }

        private void Cancel()
        {
            if (_process == null)
                return;
            _cancelled = true;
            try
            {
                _process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // The process exited between the check and the kill.
            }
        }
    }
}

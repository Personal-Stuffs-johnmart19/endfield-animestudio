#nullable enable
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using AnimeStudio.Il2Cpp;
using AssetRipper.Primitives;

namespace AnimeStudio.GUI
{
    /// <summary>Runs the Cpp2IL managed dump off the UI thread and opens the result as the current IL2CPP session.</summary>
    internal sealed class Il2CppDumpForm : Form
    {
        private readonly TextBox _game = new() { Dock = DockStyle.Fill };
        private readonly TextBox _output = new() { Dock = DockStyle.Fill };
        private readonly TextBox _metadata = new() { Dock = DockStyle.Fill, PlaceholderText = "Optional: found next to the game files when empty" };
        private readonly TextBox _unityVersion = new() { Width = 160, PlaceholderText = "e.g. 2021.3.34f1", AccessibleName = "Unity version" };
        private readonly Button _openOutput = new() { Text = "Open output folder", AutoSize = true };
        private readonly CheckBox _dummyDll = new() { Text = "Dummy assemblies (MonoBehaviour fields)", Checked = true, AutoSize = true };
        private readonly CheckBox _map = new() { Text = "Address map (code browser)", Checked = true, AutoSize = true };
        private readonly CheckBox _memoryPack = new() { Text = "MemoryPack schema (JsonData)", Checked = true, AutoSize = true };
        private readonly CheckBox _protocol = new() { Text = "Protocol (messages, packet ids, registry)", Checked = true, AutoSize = true };
        private readonly CheckBox _cs = new() { Text = "Diffable C# (about 2 min)", AutoSize = true };
        private readonly CheckBox _isil = new() { Text = "ISIL per type (slow: tens of minutes)", AutoSize = true };
        private readonly Button _start = new() { Text = "Dump", AutoSize = true };
        private readonly Button _cancel = new() { Text = "Cancel", AutoSize = true, Enabled = false };
        private readonly ProgressBar _progress = new() { Dock = DockStyle.Fill, Style = ProgressBarStyle.Continuous };
        private readonly Label _status = new() { Dock = DockStyle.Fill, AutoEllipsis = true, Text = "Pick the game folder (the one with GameAssembly.dll) and press Dump." };
        private readonly TextBox _log = new() { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Both, ReadOnly = true, WordWrap = false, Font = new System.Drawing.Font(FontFamily.GenericMonospace, 9f) };
        private CancellationTokenSource? _cts;

        public Il2CppDumpForm(string? gameFolder)
        {
            Text = "Dump managed code (Cpp2IL)";
            Size = new Size(860, 600);
            MinimumSize = new Size(640, 420);
            StartPosition = FormStartPosition.CenterParent;

            _game.Text = gameFolder ?? "";
            _output.Text = string.IsNullOrEmpty(gameFolder) ? "" : DefaultOutput(gameFolder);
            _game.TextChanged += (_, _) =>
            {
                if (Directory.Exists(_game.Text))
                    _output.Text = DefaultOutput(_game.Text);
            };

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 9, Padding = new Padding(8) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            for (var i = 0; i < 7; i++)
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            layout.Controls.Add(new Label { Text = "Game folder or GameAssembly.dll", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
            layout.Controls.Add(_game, 1, 0);
            layout.Controls.Add(Buttons(BrowseButton(_game, folder: true, "Folder…"),
                BrowseButton(_game, folder: false, "File…", "Game binary|GameAssembly.dll;libil2cpp.so|All files|*.*")), 2, 0);
            layout.Controls.Add(new Label { Text = "Output folder", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
            layout.Controls.Add(_output, 1, 1);
            layout.Controls.Add(BrowseButton(_output, folder: true, "Browse…"), 2, 1);
            layout.Controls.Add(new Label { Text = "Metadata", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 2);
            layout.Controls.Add(_metadata, 1, 2);
            layout.Controls.Add(BrowseButton(_metadata, folder: false, "Browse…", "IL2CPP metadata|*.dat|All files|*.*"), 2, 2);
            layout.Controls.Add(new Label { Text = "Unity version", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 3);
            layout.Controls.Add(Buttons(_unityVersion, new Label { Text = "Optional: read from globalgamemanagers when empty", AutoSize = true, Padding = new Padding(0, 6, 0, 0) }), 1, 3);

            var outputs = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
            outputs.Controls.AddRange(new Control[] { _dummyDll, _map, _memoryPack, _protocol, _cs, _isil });
            layout.Controls.Add(new Label { Text = "Outputs", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 4);
            layout.Controls.Add(outputs, 1, 4);
            layout.SetColumnSpan(outputs, 2);

            layout.Controls.Add(Buttons(_start, _cancel, _openOutput), 1, 5);
            layout.Controls.Add(_progress, 0, 6);
            layout.SetColumnSpan(_progress, 3);
            layout.Controls.Add(_log, 0, 7);
            layout.SetColumnSpan(_log, 3);
            layout.Controls.Add(_status, 0, 8);
            layout.SetColumnSpan(_status, 3);
            Controls.Add(layout);

            _output.TextChanged += (_, _) => _openOutput.Enabled = Directory.Exists(_output.Text);
            _openOutput.Enabled = Directory.Exists(_output.Text);
            _openOutput.Click += (_, _) =>
            {
                if (Directory.Exists(_output.Text))
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_output.Text) { UseShellExecute = true });
            };
            _start.Click += async (_, _) => await StartAsync();
            _cancel.Click += (_, _) =>
            {
                _cts?.Cancel();
                _status.Text = "Cancelling: the dump stops after the current step (loading the game cannot be interrupted).";
            };
            FormClosing += (_, e) =>
            {
                if (_cts != null)
                {
                    e.Cancel = true;
                    MessageBox.Show(this, "The dump is still running. Cancel it first; it stops after the current step.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            };
        }

        public Il2CppSession? Session { get; private set; }

        internal static string DefaultOutput(string game)
        {
            var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(game)));
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AnimeStudio", "il2cpp", name);
        }

        private static FlowLayoutPanel Buttons(params Control[] controls)
        {
            var panel = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
            panel.Controls.AddRange(controls);
            return panel;
        }

        private Button BrowseButton(TextBox target, bool folder, string text, string filter = "All files|*.*")
        {
            var button = new Button { Text = text, AutoSize = true };
            button.Click += (_, _) =>
            {
                if (folder)
                {
                    using var dialog = new FolderBrowserDialog { SelectedPath = Directory.Exists(target.Text) ? target.Text : "" };
                    if (dialog.ShowDialog(this) == DialogResult.OK)
                        target.Text = dialog.SelectedPath;
                }
                else
                {
                    using var dialog = new OpenFileDialog { Filter = filter, CheckFileExists = true };
                    if (File.Exists(target.Text))
                        dialog.FileName = target.Text;
                    if (dialog.ShowDialog(this) == DialogResult.OK)
                        target.Text = dialog.FileName;
                }
            };
            return button;
        }

        private ManagedDumpOutputs SelectedOutputs()
        {
            var outputs = ManagedDumpOutputs.None;
            if (_dummyDll.Checked) outputs |= ManagedDumpOutputs.DummyDll;
            if (_map.Checked) outputs |= ManagedDumpOutputs.AddressMap;
            if (_memoryPack.Checked) outputs |= ManagedDumpOutputs.MemoryPackSchema;
            if (_protocol.Checked) outputs |= ManagedDumpOutputs.Protocol;
            if (_cs.Checked) outputs |= ManagedDumpOutputs.DiffableCs;
            if (_isil.Checked) outputs |= ManagedDumpOutputs.Isil;
            return outputs;
        }

        private async Task StartAsync()
        {
            Il2CppInputs inputs;
            UnityVersion? unityVersion = null;
            try
            {
                var metadata = _metadata.Text.Trim();
                inputs = Il2CppInputs.Locate(_game.Text.Trim(), metadata.Length > 0 ? metadata : null);
            }
            catch (Exception e) when (e is ArgumentException or FileNotFoundException or DirectoryNotFoundException)
            {
                MessageBox.Show(this, e.Message + "\n\nPick the game folder: the one that contains GameAssembly.dll and Endfield_Data.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (_unityVersion.Text.Trim() is { Length: > 0 } versionText)
            {
                try
                {
                    unityVersion = UnityVersion.Parse(versionText);
                }
                catch (Exception e) when (e is ArgumentException or FormatException)
                {
                    MessageBox.Show(this, $"\"{versionText}\" is not a Unity version. Use the form 2021.3.34f1, or leave it empty.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }
            var outputs = SelectedOutputs();
            if (outputs == ManagedDumpOutputs.None || string.IsNullOrWhiteSpace(_output.Text))
            {
                MessageBox.Show(this, "Choose an output folder and at least one output.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var steps = 1 + Enum.GetValues<ManagedDumpOutputs>().Count(o => o is not (ManagedDumpOutputs.None or ManagedDumpOutputs.Default or ManagedDumpOutputs.All) && outputs.HasFlag(o));
            var done = 0;
            _progress.Maximum = steps;
            _progress.Value = 0;
            _cts = new CancellationTokenSource();
            _start.Enabled = false;
            _cancel.Enabled = true;
            _log.Clear();
            _status.Text = "Loading the game into Cpp2IL (about a minute, 3 GB of memory)...";
            void Log(string line) => BeginInvoke(() =>
            {
                _log.AppendText(line + Environment.NewLine);
                if (line.StartsWith("Loaded ", StringComparison.Ordinal) || line.StartsWith("Wrote ", StringComparison.Ordinal))
                    _progress.Value = Math.Min(_progress.Maximum, ++done);
                if (line.StartsWith("Writing ", StringComparison.Ordinal) || line.StartsWith("Loaded ", StringComparison.Ordinal))
                    _status.Text = line;
            });

            var output = _output.Text;
            var token = _cts.Token;
            try
            {
                var result = await Task.Run(() => ManagedDumper.Run(new ManagedDumpOptions(inputs, output) { Outputs = outputs, UnityVersion = unityVersion }, Log, token));
                Session = Il2CppSession.Open(output);
                _progress.Value = _progress.Maximum;
                _status.Text = $"Done in {result.Seconds["total"]:F0} s: {result.TypeDefinitions:N0} types, {result.MethodDefinitions:N0} methods. The dump is now loaded.";
            }
            catch (OperationCanceledException)
            {
                _status.Text = "Cancelled. Outputs written before the cancel are kept in the output folder.";
            }
            catch (Exception e)
            {
                _status.Text = "The dump failed: " + e.Message;
                _log.AppendText(e + Environment.NewLine);
            }
            finally
            {
                _cts.Dispose();
                _cts = null;
                _start.Enabled = true;
                _cancel.Enabled = false;
                _openOutput.Enabled = Directory.Exists(_output.Text);
            }
        }
    }
}

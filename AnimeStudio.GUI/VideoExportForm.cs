#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.GUI
{
    /// <summary>
    /// Endfield videos with their soundtrack: pick a decompile output, the videos and the voice languages, and the
    /// CLI's export-videos writes each video with one audio track per language (video stream untouched).
    /// </summary>
    internal sealed class VideoExportForm : Form
    {
        private static readonly (string Name, string Title)[] Languages =
            { ("chinese", "Chinese"), ("english", "English"), ("japanese", "Japanese"), ("korean", "Korean") };

        private sealed record VideoRow(string Path, string FmvId, string[] Languages);

        private readonly TextBox _source = new() { Dock = DockStyle.Fill };
        private readonly TextBox _output = new() { Dock = DockStyle.Fill };
        private readonly Button _chooseSource = new() { Text = "Browse…", AutoSize = true };
        private readonly Button _chooseOutput = new() { Text = "Browse…", AutoSize = true };
        private readonly Button _load = new() { Text = "Load videos", AutoSize = true };
        private readonly TextBox _filter = new() { Width = 260, PlaceholderText = "Filter by path" };
        private readonly CheckBox _withSoundtrack = new() { Text = "Only videos with a soundtrack", AutoSize = true, Checked = true };
        private readonly Button _selectAll = new() { Text = "Select shown", AutoSize = true };
        private readonly Button _selectNone = new() { Text = "Clear selection", AutoSize = true };
        private readonly ListView _videos = new() { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, HideSelection = false };
        private readonly CheckBox[] _languages = Languages.Select(l => new CheckBox { Text = l.Title, Checked = true, AutoSize = true, Tag = l.Name }).ToArray();
        private readonly ComboBox _container = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
        private readonly ComboBox _resolution = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260, AccessibleName = "Resolution" };
        private readonly Button _start = new() { Text = "Export", AutoSize = true };
        private readonly Button _cancel = new() { Text = "Stop", AutoSize = true, Enabled = false };
        private readonly Button _openOutput = new() { Text = "Open output folder", AutoSize = true };
        private readonly ProgressBar _progress = new() { Dock = DockStyle.Fill };
        private readonly Label _status = new() { AutoSize = true, Text = "Choose a decompile-game output (steps vfs and assets) and load its videos." };
        private readonly TextBox _log = new()
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
            Font = new System.Drawing.Font(FontFamily.GenericMonospace, 9f),
        };
        private readonly HashSet<string> _checked = new(StringComparer.OrdinalIgnoreCase);
        private readonly CliRunner _runner;
        private CliRunner? _listRunner;
        private List<VideoRow> _all = new();
        private string? _loadedSource;
        private bool _loading;

        public VideoExportForm(string? decompileOutput)
        {
            Text = "Export Endfield videos with soundtrack";
            Size = new Size(1100, 760);
            MinimumSize = new Size(760, 520);
            StartPosition = FormStartPosition.CenterParent;
            _runner = new CliRunner(this, HandleLine);
            _source.Text = decompileOutput ?? "";
            SuggestOutput();
            _container.Items.AddRange(new object[] { "MKV, lossless FLAC audio", "MP4, lossless ALAC audio" });
            _container.SelectedIndex = 0;
            _resolution.Items.AddRange(new object[] { "Original (stream copied, best quality)", "4K: upscale to 2160 lines, lossless HEVC (very large)" });
            _resolution.SelectedIndex = 0;
            _videos.Columns.Add("Video", 640);
            _videos.Columns.Add("Soundtrack languages", 300);

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 9, Padding = new Padding(10) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            foreach (var size in new[] { 0, 0, 0, 60, 0, 0, 0, 0, 40 })
                layout.RowStyles.Add(size == 0 ? new RowStyle(SizeType.AutoSize) : new RowStyle(SizeType.Percent, size));
            layout.Controls.Add(RowLabel("Decompile output"), 0, 0);
            layout.Controls.Add(_source, 1, 0);
            layout.Controls.Add(_chooseSource, 2, 0);
            layout.Controls.Add(RowLabel("Output folder"), 0, 1);
            layout.Controls.Add(_output, 1, 1);
            layout.Controls.Add(_chooseOutput, 2, 1);
            var tools = Flow(_load, _filter, _withSoundtrack, _selectAll, _selectNone);
            layout.Controls.Add(tools, 0, 2);
            layout.SetColumnSpan(tools, 3);
            layout.Controls.Add(_videos, 0, 3);
            layout.SetColumnSpan(_videos, 3);
            var options = Flow(new Control[] { RowLabel("Languages") }.Concat(_languages).Concat(new Control[] { RowLabel("   Format"), _container, RowLabel("   Resolution"), _resolution }).ToArray());
            layout.Controls.Add(options, 0, 4);
            layout.SetColumnSpan(options, 3);
            var actions = Flow(_start, _cancel, _openOutput);
            layout.Controls.Add(actions, 0, 5);
            layout.SetColumnSpan(actions, 3);
            layout.Controls.Add(_progress, 0, 6);
            layout.SetColumnSpan(_progress, 3);
            layout.Controls.Add(_status, 0, 7);
            layout.SetColumnSpan(_status, 3);
            layout.Controls.Add(_log, 0, 8);
            layout.SetColumnSpan(_log, 3);
            Controls.Add(layout);

            _chooseSource.Click += (_, _) => Choose(_source, "Choose a decompile-game output folder", newFolder: false);
            _chooseOutput.Click += (_, _) => Choose(_output, "Choose the folder for the exported videos", newFolder: true);
            _source.TextChanged += (_, _) =>
            {
                _loadedSource = null;
                _all.Clear();
                _checked.Clear();
                ShowRows();
                SuggestOutput();
            };
            _load.Click += async (_, _) => await LoadVideosAsync();
            var filterDelay = new Timer { Interval = 250 };
            filterDelay.Tick += (_, _) =>
            {
                filterDelay.Stop();
                ShowRows();
            };
            _filter.TextChanged += (_, _) =>
            {
                filterDelay.Stop();
                filterDelay.Start();
            };
            FormClosed += (_, _) => filterDelay.Dispose();
            _withSoundtrack.CheckedChanged += (_, _) => ShowRows();
            _selectAll.Click += (_, _) => SetShownChecked(true);
            _selectNone.Click += (_, _) =>
            {
                _checked.Clear();
                SetShownChecked(false);
            };
            _videos.ItemChecked += (_, e) =>
            {
                if (e.Item.Tag is VideoRow row)
                {
                    if (e.Item.Checked) _checked.Add(row.Path);
                    else _checked.Remove(row.Path);
                }
                UpdateStatus();
            };
            _start.Click += async (_, _) => await StartAsync();
            _cancel.Click += (_, _) => _runner.Cancel();
            _openOutput.Click += (_, _) =>
            {
                if (Directory.Exists(_output.Text))
                    Process.Start(new ProcessStartInfo(_output.Text) { UseShellExecute = true });
            };
            FormClosing += (_, e) =>
            {
                if (_runner.Running && MessageBox.Show(this, "Stop the video export?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    e.Cancel = true;
                else
                {
                    _runner.Cancel();
                    _listRunner?.Cancel();
                }
            };
            Shown += async (_, _) =>
            {
                if (Directory.Exists(Path.Combine(_source.Text, "vfs", "Video")))
                    await LoadVideosAsync();
            };
        }

        private static Label RowLabel(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 6, 0, 0) };

        private void SuggestOutput()
        {
            if (_output.Text.Length == 0 && Directory.Exists(_source.Text))
                _output.Text = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_source.Text)) + "-videos";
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

        private async Task LoadVideosAsync()
        {
            if (_loading || _runner.Running)
                return;
            var source = _source.Text.Trim();
            if (!Directory.Exists(Path.Combine(source, "vfs", "Video")))
            {
                _status.Text = "That folder has no vfs/Video. Choose a decompile-game output.";
                return;
            }
            _loading = true;
            _load.Enabled = _start.Enabled = _chooseSource.Enabled = false;
            _source.ReadOnly = true;
            _status.Text = "Reading videos and cutscene Timelines…";
            try
            {
                var jsonRows = new List<string>();
                _listRunner = new CliRunner(this, line =>
                {
                    if (line.StartsWith('{'))
                        jsonRows.Add(line);
                    else
                        _log.AppendText(line + Environment.NewLine);
                });
                var exit = await _listRunner.RunAsync(new[] { (IReadOnlyList<string>)new[] { "export-videos", source, "--list" } });
                if (IsDisposed)
                    return;
                if (exit != 0)
                {
                    _status.Text = "Could not list the videos. See the log.";
                    return;
                }
                _all = jsonRows.Select(JObject.Parse).Select(json =>
                    new VideoRow((string)json["path"]!, (string)json["fmvId"]!, json["languages"]!.Select(l => (string)l!).ToArray())).ToList();
                _loadedSource = source;
                _checked.Clear();
                foreach (var row in _all.Where(r => r.Languages.Length > 0))
                    _checked.Add(row.Path);
                if (_checked.Count == 0)
                    _withSoundtrack.Checked = false;
                ShowRows();
            }
            catch (Newtonsoft.Json.JsonException e)
            {
                if (!IsDisposed)
                    _status.Text = "Could not list the videos: " + e.Message;
            }
            finally
            {
                _loading = false;
                _listRunner = null;
                if (!IsDisposed)
                {
                    _load.Enabled = _start.Enabled = _chooseSource.Enabled = true;
                    _source.ReadOnly = false;
                }
            }
        }

        private IEnumerable<VideoRow> VisibleRows()
        {
            var filter = _filter.Text.Trim();
            return _all.Where(r => (!_withSoundtrack.Checked || r.Languages.Length > 0) &&
                                   (filter.Length == 0 || r.Path.Contains(filter, StringComparison.OrdinalIgnoreCase)));
        }

        private void ShowRows()
        {
            _videos.BeginUpdate();
            _videos.Items.Clear();
            foreach (var row in VisibleRows())
                _videos.Items.Add(new ListViewItem(new[] { row.Path, row.Languages.Length == 0 ? "No timeline in this export" : string.Join(", ", row.Languages) })
                {
                    Tag = row,
                    Checked = _checked.Contains(row.Path),
                });
            _videos.EndUpdate();
            UpdateStatus();
        }

        private void SetShownChecked(bool value)
        {
            _videos.BeginUpdate();
            foreach (ListViewItem item in _videos.Items)
                item.Checked = value;
            _videos.EndUpdate();
            UpdateStatus();
        }

        private void UpdateStatus()
        {
            if (!_runner.Running)
                _status.Text = $"{_all.Count:N0} videos, {_all.Count(r => r.Languages.Length > 0):N0} with a soundtrack; {_checked.Count:N0} selected.";
        }

        private async Task StartAsync()
        {
            var source = _source.Text.Trim();
            var output = _output.Text.Trim();
            if (_loading || _runner.Running)
                return;
            if (_loadedSource != source)
            {
                _status.Text = "Load the videos from the selected decompile output first.";
                return;
            }
            var languages = _languages.Where(c => c.Checked).Select(c => (string)c.Tag!).ToList();
            if (_checked.Count == 0 || languages.Count == 0 || output.Length == 0)
            {
                _status.Text = "Select videos, at least one language and an output folder.";
                return;
            }
            _log.Clear();
            _progress.Value = 0;
            SetRunning(true);
            _status.Text = "Preparing the selected videos…";
            string? list = null;
            try
            {
                list = Path.GetTempFileName();
                File.WriteAllLines(list, _checked.Order(StringComparer.Ordinal));
                var arguments = new[] { "export-videos", source, "-o", output, "--languages", string.Join(",", languages),
                    "--container", _container.SelectedIndex == 1 ? "mp4" : "mkv", "--video-list", list }
                    .Concat(_resolution.SelectedIndex == 1 ? new[] { "--upscale", "2160" } : Array.Empty<string>()).ToArray();
                var exit = await _runner.RunAsync(new[] { (IReadOnlyList<string>)arguments });
                if (!IsDisposed)
                    _status.Text = exit switch
                    {
                        0 => "Selected videos exported. See videos-report.jsonl for soundtrack coverage.",
                        -2 => "Stopped. Finished videos are kept.",
                        2 => "Finished with failures. See the log and videos-report.jsonl.",
                        _ => $"The export stopped with exit code {exit}. See the log.",
                    };
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (!IsDisposed)
                    _status.Text = e.Message;
            }
            finally
            {
                if (list != null)
                {
                    try { File.Delete(list); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        if (!IsDisposed)
                            _log.AppendText("Could not remove the temporary video selection: " + e.Message + Environment.NewLine);
                    }
                }
                if (!IsDisposed)
                    SetRunning(false);
            }
        }

        private void SetRunning(bool running)
        {
            _start.Enabled = _load.Enabled = _chooseSource.Enabled = _chooseOutput.Enabled = _videos.Enabled = !running;
            _filter.Enabled = _withSoundtrack.Enabled = _selectAll.Enabled = _selectNone.Enabled = !running;
            _source.ReadOnly = _output.ReadOnly = running;
            foreach (var language in _languages)
                language.Enabled = !running;
            _container.Enabled = _resolution.Enabled = !running;
            _cancel.Enabled = running;
        }

        private void HandleLine(string line)
        {
            if (line.StartsWith("[progress] videos ", StringComparison.Ordinal))
            {
                var fields = line.Split(' ');
                if (fields.Length == 4 && int.TryParse(fields[2], out var done) && int.TryParse(fields[3], out var total) && total > 0)
                {
                    _progress.Maximum = total;
                    _progress.Value = Math.Clamp(done, 0, total);
                    _status.Text = $"Video {Math.Min(done + 1, total):N0} of {total:N0}";
                }
                return;
            }
            _log.AppendText(line + Environment.NewLine);
        }
    }
}

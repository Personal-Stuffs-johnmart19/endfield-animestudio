#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using AnimeStudio.Endfield;

namespace AnimeStudio.GUI
{
    internal sealed class EndfieldExtractionBrowserForm : Form
    {
        private const int MaxResults = 500;
        private readonly ComboBox _sources = new() { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly TextBox _query = new() { Width = 350, PlaceholderText = "Search file paths" };
        private readonly ListBox _files = new() { Dock = DockStyle.Fill, HorizontalScrollbar = true, IntegralHeight = false };
        private readonly TextBox _preview = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false };
        private readonly Label _status = new() { Dock = DockStyle.Bottom, AutoSize = true };
        private CancellationTokenSource? _search;

        private sealed record Source(EndfieldExtractionIndex.Extraction Info)
        {
            public override string ToString()
            {
                var label = Info.Label == null ? "" : Info.Label + (Info.LabelSource == "folder" ? " (folder label)  " : "  ");
                var vfs = Info.VfsVersions.Length == 0 ? "" : "VFS " + string.Join(", ", Info.VfsVersions) + "  ";
                return label + vfs + Info.Status + "  " + Info.Root;
            }
        }

        public EndfieldExtractionBrowserForm(string folder)
        {
            Text = "Endfield extracted files";
            Width = 1200;
            Height = 720;
            StartPosition = FormStartPosition.CenterParent;
            var search = new Button { Text = "Search", AutoSize = true };
            var show = new Button { Text = "Show in Explorer", AutoSize = true, Enabled = false };
            var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
            actions.Controls.AddRange(new Control[] { _query, search, show });
            var split = new SplitContainer { Dock = DockStyle.Fill };
            split.Panel1.Controls.Add(_files);
            split.Panel2.Controls.Add(_preview);
            Controls.Add(split);
            Controls.Add(_status);
            Controls.Add(actions);
            Controls.Add(_sources);
            Load += (_, _) => split.SplitterDistance = Width * 2 / 5;
            Shown += async (_, _) => await LoadSourcesAsync(folder);
            _sources.SelectedIndexChanged += async (_, _) => await SearchAsync();
            search.Click += async (_, _) => await SearchAsync();
            _query.KeyDown += async (_, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                await SearchAsync();
            };
            _files.SelectedIndexChanged += (_, _) =>
            {
                show.Enabled = _files.SelectedItem != null;
                Preview();
            };
            show.Click += (_, _) =>
            {
                if (SelectedPath() is not { } path) return;
                try
                {
                    var explorer = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
                    explorer.ArgumentList.Add("/select," + path);
                    using var process = Process.Start(explorer);
                }
                catch (System.ComponentModel.Win32Exception e) { _status.Text = e.Message; }
            };
            FormClosed += (_, _) => _search?.Cancel();
        }

        private async Task LoadSourcesAsync(string folder)
        {
            try
            {
                var entries = await Task.Run(() => EndfieldExtractionIndex.Discover(folder));
                if (IsDisposed) return;
                _sources.Items.AddRange(entries.Select(x => new Source(x)).ToArray());
                if (_sources.Items.Count == 0)
                    _status.Text = "No AnimeStudio extraction or generated resources platform was found.";
                else
                    _sources.SelectedIndex = 0;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or Newtonsoft.Json.JsonException)
            {
                if (!IsDisposed) _status.Text = e.Message;
            }
        }

        private async Task SearchAsync()
        {
            if (_sources.SelectedItem is not Source source) return;
            _search?.Cancel();
            using var search = new CancellationTokenSource();
            _search = search;
            _files.Items.Clear();
            _preview.Clear();
            _status.Text = "Searching extracted files…";
            var query = _query.Text.Trim().Replace('\\', '/');
            try
            {
                var rows = await Task.Run(() => EndfieldExtractionIndex.FindFiles(source.Info, query, search.Token)
                    .Take(MaxResults + 1).ToArray(), search.Token);
                if (search.IsCancellationRequested || IsDisposed) return;
                _files.Items.AddRange(rows.Take(MaxResults).ToArray());
                _status.Text = rows.Length > MaxResults
                    ? $"Showing {MaxResults:N0} matches. Refine the search for more specific paths."
                    : $"{rows.Length:N0} matching files.";
            }
            catch (OperationCanceledException) { }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (!IsDisposed && !search.IsCancellationRequested) _status.Text = e.Message;
            }
            finally
            {
                if (_search == search) _search = null;
            }
        }

        private string? SelectedPath() => _sources.SelectedItem is Source source && _files.SelectedItem is string file
            ? Path.Combine(source.Info.Root, file) : null;

        private void Preview()
        {
            if (SelectedPath() is not { } path)
            {
                _preview.Clear();
                return;
            }
            try
            {
                using var stream = File.OpenRead(path);
                var bytes = new byte[(int)Math.Min(stream.Length, 64 * 1024)];
                stream.ReadExactly(bytes);
                var text = Path.GetExtension(path).ToLowerInvariant() is ".json" or ".jsonl" or ".txt" or ".lua"
                    or ".csv" or ".cs" or ".md" or ".xml" or ".yaml" or ".shader" or ".hlsl";
                _preview.Text = path + Environment.NewLine + $"{stream.Length:N0} bytes" + Environment.NewLine + Environment.NewLine
                    + (text ? Encoding.UTF8.GetString(bytes) : Convert.ToHexString(bytes.AsSpan(0, Math.Min(bytes.Length, 256))));
                if (bytes.Length < stream.Length)
                    _preview.AppendText(Environment.NewLine + "Preview shortened. Use Show in Explorer to access the full file.");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _preview.Text = e.Message; }
        }
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using AnimeStudio.Packages.Download;
using AnimeStudio.Packages.Install;

namespace AnimeStudio.GUI.PackageBrowser
{
    /// <summary>Confirms which install-check gaps are downloaded, verified and installed into the game folder.</summary>
    internal sealed class InstallDialog : Form
    {
        private readonly List<InstallRow> _allGapRows;
        private readonly List<InstallRow> _selectedGapRows;
        private readonly Func<string, bool> _isOptionalLanguage;
        private readonly CheckBox _useAll = new() { Text = "Install all missing categories together", AutoSize = true };
        private readonly CheckBox _includeLanguages = new() { Text = "Include optional voice and lip-sync language packs", AutoSize = true };
        private readonly CheckBox _updateIndexes = new() { Text = "Update Persistent indexes for complete resource bundles", AutoSize = true, Checked = true };
        private readonly Label _summary = new() { AutoSize = true, MaximumSize = new Size(560, 0) };
        private readonly string _game;
        private readonly string _root;

        public InstallDialog(string game, string root, List<InstallRow> allGapRows, List<InstallRow> selectedGapRows, Func<string, bool> isOptionalLanguage)
        {
            _game = game;
            _root = root;
            _allGapRows = allGapRows;
            _selectedGapRows = selectedGapRows;
            _isOptionalLanguage = isOptionalLanguage;
            Text = "Download and install into the game folder";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            _useAll.Checked = selectedGapRows.Count == 0;
            _useAll.Enabled = selectedGapRows.Count > 0;
            _includeLanguages.Checked = selectedGapRows.Any(r => isOptionalLanguage(r.Category));
            _useAll.CheckedChanged += (_, _) => RefreshSummary();
            _includeLanguages.CheckedChanged += (_, _) => RefreshSummary();

            var ok = new Button { Text = "Download && install", AutoSize = true, DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
            AcceptButton = ok;
            CancelButton = cancel;
            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
            buttons.Controls.AddRange(new Control[] { cancel, ok });

            var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Padding = new Padding(12), Dock = DockStyle.Fill };
            layout.Controls.Add(_useAll);
            layout.Controls.Add(_includeLanguages);
            layout.Controls.Add(_updateIndexes);
            layout.Controls.Add(_summary);
            if (InstallApplier.IsGameRunning())
                layout.Controls.Add(new Label { AutoSize = true, ForeColor = System.Drawing.Color.OrangeRed, Text = "Endfield.exe appears to be running. Close the game before continuing." });
            layout.Controls.Add(buttons);
            Controls.Add(layout);
            RefreshSummary();
        }

        public bool UpdateIndexes => _updateIndexes.Checked && _updateIndexes.Enabled;

        /// <summary>The rows the current options select.</summary>
        public List<InstallRow> ChosenRows() => _useAll.Checked
            ? _allGapRows.Where(r => _includeLanguages.Checked || !_isOptionalLanguage(r.Category)).ToList()
            : _selectedGapRows;

        /// <summary>Index updates of bundles whose every gap is chosen; a partly chosen bundle keeps its old index.</summary>
        public List<ResourceIndexUpdate> CompleteIndexes(List<InstallRow> chosen)
        {
            var partial = _allGapRows.Except(chosen).Select(r => r.IndexUpdate?.TargetPath).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            return chosen.Select(r => r.IndexUpdate).OfType<ResourceIndexUpdate>()
                .Where(u => !partial.Contains(u.TargetPath))
                .DistinctBy(u => u.TargetPath, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private void RefreshSummary()
        {
            var chosen = ChosenRows();
            var selectedIndexes = chosen.Select(r => r.IndexUpdate?.TargetPath).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Count();
            var completeIndexes = CompleteIndexes(chosen).Count;
            _updateIndexes.Enabled = completeIndexes > 0;
            _includeLanguages.Enabled = _useAll.Checked;
            var remaining = chosen.Sum(r => r.RemainingBytes >= 0 ? r.RemainingBytes : r.Totals.MissingBytes);
            _summary.Text =
                $"Target game folder: {_game}\n" +
                $"Categories: {chosen.Count} ({string.Join(", ", chosen.Take(6).Select(r => r.Category))}{(chosen.Count > 6 ? ", ..." : "")})\n" +
                $"Files: {chosen.Sum(r => r.Requests.Count):N0} ({chosen.Sum(r => r.FetchedCount):N0} already in the packages folder)\n" +
                $"Total size: {Format.Bytes(chosen.Sum(r => r.Totals.MissingBytes))}  |  To download: {Format.Bytes(remaining)}\n" +
                $"Overwritten files are backed up to {Path.Combine(_root, "backups")}." +
                (selectedIndexes > completeIndexes ? $"\n{selectedIndexes - completeIndexes} VFS index update(s) deferred because some bundle gaps are not selected." : "");
        }
    }
}

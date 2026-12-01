#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using AnimeStudio.Endfield;
using AnimeStudio.Packages.Download;
using AnimeStudio.Packages.Online;

namespace AnimeStudio.GUI
{
    /// <summary>The local files compared with the build's newest resource release.</summary>
    /// <param name="Source">Selected build.</param>
    /// <param name="CacheFolder">Missing-file cache of the build.</param>
    /// <param name="Release">The release's staged block metadata.</param>
    /// <param name="Local">The local resource index compared with the release.</param>
    /// <param name="Blocks">Blocks compared by metadata.</param>
    /// <param name="Unused">Chunk files no metadata in use lists.</param>
    internal sealed record ReleaseCheck(GameSource Source, string CacheFolder, ReleaseMetadataFolder Release, LocalReleaseComparison Local,
        IReadOnlyList<EndfieldVfsBlockComparison> Blocks, IReadOnlyList<EndfieldVfsUnusedChunk> Unused)
    {
        /// <summary>Blocks the user can switch between the local and the release metadata.</summary>
        public IReadOnlyList<EndfieldVfsBlockComparison> Choices =>
            Blocks.Where(b => b.State is EndfieldVfsBlockState.Differs or EndfieldVfsBlockState.ReleaseOnly || b.Adopted).ToList();
    }

    /// <summary>
    /// Shows how the local hot update relates to the release the CDN serves, and which blocks read the release's metadata.
    /// Checking a block adopts the release's metadata (and the chunks it names) for it; unchecking an adopted block
    /// returns it to the local metadata. Unused cached chunks can be deleted; local files are never changed.
    /// </summary>
    internal sealed class ReleaseCheckDialog : Form
    {
        private readonly ReleaseCheck _check;
        private readonly CheckedListBox _blocks = new() { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false };
        private readonly CheckBox _prune = new() { AutoSize = true };
        private readonly Button _apply = new() { Text = "Apply", AutoSize = true, DialogResult = DialogResult.OK };
        private readonly Button _close = new() { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };

        public ReleaseCheckDialog(ReleaseCheck check)
        {
            _check = check;
            Text = $"Compare with the {check.Source} release";
            Size = new Size(860, 560);
            MinimumSize = new Size(600, 400);
            StartPosition = FormStartPosition.CenterParent;
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(10) };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var same = check.Blocks.Count(b => b.State == EndfieldVfsBlockState.Same);
            var changed = check.Blocks.Count(b => b.State == EndfieldVfsBlockState.Differs);
            var releaseOnly = check.Blocks.Count(b => b.State == EndfieldVfsBlockState.ReleaseOnly);
            layout.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(820, 0), Text = check.Local.Message }, 0, 0);
            layout.Controls.Add(new Label
            {
                AutoSize = true, MaximumSize = new Size(820, 0), Margin = new Padding(3, 8, 3, 3),
                Text = $"Release {check.Release.MainVersion ?? check.Release.ResourceVersion}: {same:N0} blocks are the same, {changed:N0} changed, {releaseOnly:N0} only on the CDN. " +
                       "Checked blocks read the release's metadata and the chunks it names (downloaded after you confirm); unchecked blocks keep the local metadata.",
            }, 0, 1);
            foreach (var block in check.Choices)
                _blocks.Items.Add(new Choice(block), block.Adopted);
            layout.Controls.Add(_blocks, 0, 2);
            var unusedLocal = check.Unused.Where(u => !u.InCache).ToList();
            var unusedCache = check.Unused.Where(u => u.InCache).ToList();
            var notes = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            if (unusedLocal.Count > 0)
                notes.Controls.Add(new Label
                {
                    AutoSize = true, MaximumSize = new Size(820, 0), ForeColor = SystemColors.GrayText,
                    Text = $"{unusedLocal.Count:N0} local chunk files ({Format.Bytes(unusedLocal.Sum(u => u.Length))}) are not read by extraction (no metadata in use names them, or another copy is read). The game folder is not changed.",
                });
            _prune.Text = $"Delete cached chunk files this folder does not read (now {unusedCache.Count:N0}, {Format.Bytes(unusedCache.Sum(u => u.Length))}; " +
                          "also those of blocks returned to the local metadata; only the cache, which other folders of this build may share)";
            notes.Controls.Add(_prune);
            layout.Controls.Add(notes, 0, 3);
            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            buttons.Controls.AddRange(new Control[] { _close, _apply });
            layout.Controls.Add(buttons, 0, 4);
            Controls.Add(layout);
            AcceptButton = _apply;
            CancelButton = _close;
        }

        /// <summary>Blocks to adopt: checked and not yet adopted.</summary>
        public IReadOnlyList<string> Adopt => Selected(true).Where(b => !b.Adopted).Select(b => b.HashDirectory).ToList();

        /// <summary>Adopted blocks to return to the local metadata: unchecked.</summary>
        public IReadOnlyList<string> Restore => Selected(false).Where(b => b.Adopted).Select(b => b.HashDirectory).ToList();

        /// <summary>Whether unused cached chunks are deleted (listed again after any restore, and confirmed).</summary>
        public bool Prune => _prune.Checked;

        /// <summary>Checks or unchecks a block (tests).</summary>
        internal void SetChecked(string hash, bool value)
        {
            for (var i = 0; i < _blocks.Items.Count; i++)
                if (((Choice)_blocks.Items[i]).Block.HashDirectory.Equals(hash, StringComparison.OrdinalIgnoreCase))
                    _blocks.SetItemChecked(i, value);
        }

        /// <summary>Checks the delete-unused option (tests).</summary>
        internal void SetPrune(bool value) => _prune.Checked = value;

        private IEnumerable<EndfieldVfsBlockComparison> Selected(bool isChecked) =>
            Enumerable.Range(0, _blocks.Items.Count).Where(i => _blocks.GetItemChecked(i) == isChecked).Select(i => ((Choice)_blocks.Items[i]).Block);

        private sealed record Choice(EndfieldVfsBlockComparison Block)
        {
            public override string ToString() =>
                $"{Block.HashDirectory}  {Block.BlockType}: " +
                (Block.State switch
                {
                    EndfieldVfsBlockState.Differs => $"changed, {Block.OnlyLocal:N0} chunks only local, {Block.OnlyRelease:N0} only in the release",
                    EndfieldVfsBlockState.ReleaseOnly => $"only on the CDN, {Block.ReleaseChunks:N0} chunks",
                    _ => "same as the release",
                }) + $" ({Format.Bytes(Block.ReleaseBytes)} to fetch)" + (Block.Adopted ? " — release in use" : "");
        }
    }
}

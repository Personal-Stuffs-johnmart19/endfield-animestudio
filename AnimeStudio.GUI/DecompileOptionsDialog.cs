#nullable enable
using System.Windows.Forms;
using AnimeStudio.Endfield;

namespace AnimeStudio.GUI
{
    internal sealed class DecompileOptionsDialog : Form
    {
        private readonly NumericUpDown _jobs = new() { Width = 80, Maximum = int.MaxValue, AccessibleName = "Parallel converters" };
        private readonly CheckBox _verifyAssets = new() { Text = "Verify bundle assets and keep only their reports", AutoSize = true };
        private readonly CheckBox _keepRaw = new() { Text = "Keep raw intermediate files", AutoSize = true };
        private readonly CheckBox _flatBuffersStructure = new() { Text = "Write inferred FlatBuffer structures", AutoSize = true };
        private readonly CheckBox _releaseOnline = new() { Text = "Check the public launcher API for release metadata", AutoSize = true };

        public DecompileOptionsDialog(EndfieldDecompileTask options)
        {
            Text = "Extraction options";
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MaximizeBox = MinimizeBox = false;

            _jobs.Value = options.Jobs ?? 0;
            _verifyAssets.Checked = options.VerifyAssets;
            _keepRaw.Checked = options.KeepRaw;
            _flatBuffersStructure.Checked = options.FlatBuffersStructure;
            _releaseOnline.Checked = options.ReleaseOnline;

            var layout = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(12) };
            var workers = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            workers.Controls.Add(new Label { Text = "Parallel converters (0 = automatic)", AutoSize = true, Anchor = AnchorStyles.Left });
            workers.Controls.Add(_jobs);
            layout.Controls.Add(workers);
            foreach (var check in new[] { _verifyAssets, _keepRaw, _flatBuffersStructure, _releaseOnline })
                layout.Controls.Add(check);

            var actions = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right, WrapContents = false };
            var ok = new Button { Text = "OK", AutoSize = true, DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
            actions.Controls.AddRange(new Control[] { ok, cancel });
            layout.Controls.Add(actions);
            Controls.Add(layout);
            AcceptButton = ok;
            CancelButton = cancel;
        }

        public void Apply(EndfieldDecompileTask options)
        {
            options.Jobs = _jobs.Value == 0 ? null : (int)_jobs.Value;
            options.VerifyAssets = _verifyAssets.Checked;
            options.KeepRaw = _keepRaw.Checked;
            options.FlatBuffersStructure = _flatBuffersStructure.Checked;
            options.ReleaseOnline = _releaseOnline.Checked;
        }
    }
}

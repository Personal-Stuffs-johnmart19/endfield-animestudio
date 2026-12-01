#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AnimeStudio.GUI
{
    /// <summary>
    /// Every AnimeStudio.CLI tool in one window: pick a tool, read its help, fill the arguments (folder and file pickers
    /// insert paths), run it and follow the log. The command line shown is the exact one that runs, so it can be copied.
    /// </summary>
    internal sealed class ToolRunnerForm : Form
    {
        internal sealed record Tool(string Command, string Group, string Title, string Description, string Template, bool HasHelp = true);

        internal static readonly Tool[] Tools =
        {
            new("decompile-game", "Workflows", "Decompile game", "The whole resumable job: managed code, VFS, index, MemoryPack JSON, CAB maps, Unity assets, report and the optional resources repository.",
                "<GAME_FOLDER> -o <OUTPUT> --resources-repo <REPOSITORY> --resources-label <VERSION>"),
            new("export-resources", "Workflows", "Export resources repository", "Rebuild the text and data repository tree from a decompile-game output (status per file, committed text, type map, coverage).",
                "<DECOMPILE_OUTPUT> -o <REPOSITORY> --platform pc --label <VERSION>"),
            new("export-videos", "Workflows", "Export videos with soundtrack", "Videos of a decompile-game output with one soundtrack per voice language. Add --list to see what is available.",
                "<DECOMPILE_OUTPUT> -o <OUTPUT> --languages english,japanese --container mkv"),
            new("audio", "Workflows", "Export audio", "Wwise packages decoded to FLAC or WAV per block and voice language.",
                "-s <STREAMING_OR_PERSISTENT_ROOT> -o <OUTPUT> -l all -f flac -b all"),
            new("inspect-extraction", "Workflows", "Inspect existing extraction", "Find saved game versions and search their local files.",
                "<FOLDER> --find <TEXT> --limit 100"),
            new("packages", "Workflows", "Packages and downloads", "Launcher packages, manifests, diffs, resource CDN, catalogue recheck and downloads. Run with help for every command.",
                "help"),
            new("il2cpp-dump", "Managed code", "Dump managed code (Cpp2IL)", "DummyDll, type map, MemoryPack schema, and optionally C# and ISIL method bodies.",
                "<GAME_FOLDER> -o <OUTPUT> --outputs dummydll,map,memorypack"),
            new("memorypack-decode", "Managed code", "Decode MemoryPack data", "JsonData and JsonLip binaries to JSON with a managed dump's schema.",
                "<DATA_JSON_FOLDER> --schema <memorypack-schema.json> -o <OUTPUT>"),
            new("vfs-extract", "VFS", "Extract VFS blocks", "Every logical file of the selected blocks, decoded where a decoder exists, with a resumable ledger.",
                "--streaming-assets <VFS_ROOT> -o <OUTPUT>"),
            new("dump", "VFS", "Dump VFS files", "Raw logical files of the selected blocks, optionally filtered by name.",
                "--streaming-assets <VFS_ROOT> -o <OUTPUT> -b lua"),
            new("vfs-index", "VFS", "Index VFS", "Every block, chunk and logical file as JSON or JSONL, optionally with MD5 verification.",
                "--streaming-assets <VFS_ROOT> --jsonl -o <FILE.jsonl>"),
            new("vfs-audit", "VFS", "Audit VFS", "Integrity of chunks and metadata against the block catalogue, as JSON and Markdown reports.",
                "--streaming-assets <VFS_ROOT> --summary-json <FILE.json> --report-md <FILE.md>"),
            new("vfs-inner-audit", "VFS", "Audit VFS inner structure", "Inner formats of decrypted files per block type.",
                "--streaming-assets <VFS_ROOT> -o <OUTPUT>"),
            new("vfs-profile", "VFS", "Profile VFS", "Classify every logical file by detected format and report coverage gates.",
                "--streaming-assets <VFS_ROOT> -o <OUTPUT>"),
            new("list", "VFS", "List block types", "The VFS block types the tools accept for -b and --block-type.",
                ""),
            new("stream", "VFS", "Stream VFS files", "Read the matching logical files (by block and name) through the loader, for timing and integrity checks.",
                "--streaming-assets <VFS_ROOT> -b lua --file-regex <REGEX>"),
            new("extend-data", "VFS", "Decode extend data", "One CompressData container (ExtendData blocks) to JSON.",
                "--input <COMPRESS_DATA.bin> -o <OUTPUT>"),
            new("audio-audit", "VFS", "Audit audio", "Wwise package and bank structure census of the audio blocks.",
                "-s <VFS_ROOT> -o <OUTPUT>"),
            new("inspect-object", "Recovery", "Inspect object", "Look up an object by path id (and optional source and type) in an export object index (JSONL).",
                "--index <OBJECT_INDEX.jsonl> --path-id <PATH_ID>", HasHelp: false),
            new("audit-refs", "Recovery", "Audit references", "Check every PPtr reference recorded in an export object index.",
                "--index <OBJECT_INDEX.jsonl>", HasHelp: false),
            new("certify-index", "Recovery", "Certify index", "Validate an export object index's rows and summary.",
                "--index <OBJECT_INDEX.jsonl>", HasHelp: false),
            new("replay", "Recovery", "Replay lookups", "Run a JSONL file of object lookups against an export object index.",
                "--index <OBJECT_INDEX.jsonl> --requests <REQUESTS.jsonl>", HasHelp: false),
            new("dummydll-index", "Recovery", "Index DummyDll", "Types and fields of a DummyDll folder as an index.",
                "--input <DummyDll> --output <FILE.json>", HasHelp: false),
            new("schema-diff", "Recovery", "Compare schemas", "Differences between two schema JSON files.",
                "--left <A.json> --right <B.json>", HasHelp: false),
            new("shader-recover", "Recovery", "Recover shader", "Decompile one SPIR-V shader blob to HLSL.",
                "--input <SHADER.bin> --output <FILE.hlsl>", HasHelp: false),
        };

        private readonly ListView _tools = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false };
        private readonly TextBox _help = new()
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
            Font = new System.Drawing.Font(FontFamily.GenericMonospace, 9f),
        };
        private readonly TextBox _arguments = new() { Dock = DockStyle.Fill, Font = new System.Drawing.Font(FontFamily.GenericMonospace, 9.5f) };
        private readonly Button _insertFolder = new() { Text = "Insert folder…", AutoSize = true };
        private readonly Button _insertFile = new() { Text = "Insert file…", AutoSize = true };
        private readonly Button _run = new() { Text = "Run", AutoSize = true };
        private readonly Button _stop = new() { Text = "Stop", AutoSize = true, Enabled = false };
        private readonly Button _copy = new() { Text = "Copy command line", AutoSize = true };
        private readonly Label _status = new() { AutoSize = true, Text = "Select a tool. Replace each <PLACEHOLDER> in the arguments, then Run." };
        private readonly TextBox _log = new()
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
            Font = new System.Drawing.Font(FontFamily.GenericMonospace, 9f),
        };
        private readonly CliRunner _runner;
        private readonly Dictionary<string, string> _helpCache = new(StringComparer.Ordinal);

        public ToolRunnerForm(string? command = null)
        {
            Text = "AnimeStudio command-line tools";
            Size = new Size(1200, 800);
            MinimumSize = new Size(820, 560);
            StartPosition = FormStartPosition.CenterParent;
            _runner = new CliRunner(this, AppendLog);
            _tools.Columns.Add("Tool", 230);
            _tools.Columns.Add("Command", 150);
            foreach (var group in Tools.GroupBy(t => t.Group))
            {
                var listGroup = new ListViewGroup(group.Key);
                _tools.Groups.Add(listGroup);
                foreach (var tool in group)
                    _tools.Items.Add(new ListViewItem(new[] { tool.Title, tool.Command }, listGroup) { Tag = tool });
            }

            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(6, 0, 0, 0) };
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
            right.Controls.Add(_help, 0, 0);
            right.Controls.Add(new Label { Text = "Arguments", AutoSize = true, Padding = new Padding(0, 6, 0, 0) }, 0, 1);
            right.Controls.Add(_arguments, 0, 2);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
            actions.Controls.AddRange(new Control[] { _insertFolder, _insertFile, _run, _stop, _copy });
            right.Controls.Add(actions, 0, 3);
            right.Controls.Add(_status, 0, 4);
            right.Controls.Add(_log, 0, 5);

            var split = new SplitContainer { Dock = DockStyle.Fill };
            split.Panel1.Controls.Add(_tools);
            split.Panel2.Controls.Add(right);
            Controls.Add(split);
            Load += (_, _) => split.SplitterDistance = 400;

            _tools.SelectedIndexChanged += async (_, _) => await SelectToolAsync();
            _insertFolder.Click += (_, _) => InsertPath(folder: true);
            _insertFile.Click += (_, _) => InsertPath(folder: false);
            _run.Click += async (_, _) => await RunAsync();
            _stop.Click += (_, _) => _runner.Cancel();
            _copy.Click += (_, _) =>
            {
                if (SelectedTool is { } tool)
                    Clipboard.SetText(CliRunner.CommandLine(new[] { tool.Command }.Concat(SplitArguments(_arguments.Text))));
            };
            FormClosing += (_, _) => _runner.Cancel();
            Shown += (_, _) =>
            {
                var index = Array.FindIndex(Tools, t => t.Command == command);
                if (index < 0) index = 0;
                _tools.Items[index].Selected = true;
                _tools.Items[index].EnsureVisible();
                _tools.Select();
            };
        }

        private Tool? SelectedTool => _tools.SelectedItems.Count > 0 ? _tools.SelectedItems[0].Tag as Tool : null;

        private void AppendLog(string line)
        {
            if (_log.TextLength > 4_000_000)
                _log.Text = _log.Text[^1_000_000..];
            _log.AppendText(line + Environment.NewLine);
        }

        private async Task SelectToolAsync()
        {
            if (SelectedTool is not { } tool)
                return;
            _arguments.Text = tool.Template;
            var header = $"{tool.Title}  ({tool.Command})\r\n{tool.Description}\r\n\r\n";
            if (!tool.HasHelp)
            {
                _help.Text = header + "Arguments: " + tool.Template;
                return;
            }
            if (!_helpCache.TryGetValue(tool.Command, out var help))
            {
                _help.Text = header + "Loading help…";
                var lines = new StringBuilder();
                var runner = new CliRunner(this, line => lines.AppendLine(line));
                await runner.RunAsync(new[] { (IReadOnlyList<string>)(tool.Command == "packages" ? new[] { "packages", "help" } : new[] { tool.Command, "--help" }) });
                help = string.Join("\r\n", lines.ToString().Split('\n').Select(l => l.TrimEnd('\r')).Where(l => !l.StartsWith("> ", StringComparison.Ordinal) && !l.StartsWith("Exit code", StringComparison.Ordinal)));
                _helpCache[tool.Command] = help;
            }
            if (SelectedTool == tool)
                _help.Text = header + help;
        }

        private void InsertPath(bool folder)
        {
            string? path = null;
            if (folder)
            {
                using var dialog = new FolderBrowserDialog { ShowNewFolderButton = true, UseDescriptionForTitle = true, Description = "Choose a folder to insert" };
                if (dialog.ShowDialog(this) == DialogResult.OK) path = dialog.SelectedPath;
            }
            else
            {
                using var dialog = new OpenFileDialog { CheckFileExists = false, Title = "Choose a file to insert" };
                if (dialog.ShowDialog(this) == DialogResult.OK) path = dialog.FileName;
            }
            if (path == null)
                return;
            var quoted = path.Contains(' ') ? $"\"{path}\"" : path;
            // Replace the first remaining placeholder when there is one, else insert at the cursor.
            var text = _arguments.Text;
            var start = text.IndexOf('<');
            var end = start >= 0 ? text.IndexOf('>', start) : -1;
            if (start >= 0 && end > start)
                _arguments.Text = text[..start] + quoted + text[(end + 1)..];
            else
            {
                var cursor = _arguments.SelectionStart;
                _arguments.Text = text.Insert(cursor, (cursor > 0 && text[cursor - 1] != ' ' ? " " : "") + quoted);
            }
        }

        /// <summary>Splits like a command line: spaces separate arguments, double quotes group them.</summary>
        internal static List<string> SplitArguments(string text)
        {
            var result = new List<string>();
            var current = new StringBuilder();
            var quoted = false;
            var any = false;
            foreach (var c in text)
            {
                if (c == '"')
                {
                    quoted = !quoted;
                    any = true;
                }
                else if (char.IsWhiteSpace(c) && !quoted)
                {
                    if (any) result.Add(current.ToString());
                    current.Clear();
                    any = false;
                }
                else
                {
                    current.Append(c);
                    any = true;
                }
            }
            if (any) result.Add(current.ToString());
            return result;
        }

        private async Task RunAsync()
        {
            if (SelectedTool is not { } tool)
                return;
            var arguments = SplitArguments(_arguments.Text);
            if (arguments.FirstOrDefault(a => a.StartsWith('<') && a.EndsWith('>')) is { } placeholder)
            {
                _status.Text = $"Replace {placeholder} first (Insert folder/file fills the next placeholder).";
                return;
            }
            _log.Clear();
            _run.Enabled = _tools.Enabled = false;
            _stop.Enabled = true;
            _status.Text = $"Running {tool.Title}…";
            var exit = await _runner.RunAsync(new[] { (IReadOnlyList<string>)new[] { tool.Command }.Concat(arguments).ToList() });
            if (IsDisposed)
                return;
            _run.Enabled = _tools.Enabled = true;
            _stop.Enabled = false;
            _status.Text = exit switch
            {
                0 => $"{tool.Title} finished.",
                -2 => "Stopped.",
                2 => $"{tool.Title} finished with reported failures. See the log.",
                _ => $"{tool.Title} stopped with an error. See the log.",
            };
        }
    }
}

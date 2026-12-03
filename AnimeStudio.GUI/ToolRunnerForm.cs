#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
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
        internal sealed record Tool(string Command, string Group, string Title, string Description, string Template)
        {
            public string[] Prefix => Command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            public string DisplayCommand => Command.Length == 0 ? "AnimeStudio.CLI.exe" : Command;
        }

        internal sealed record HelpOption(string Flag, string? Value)
        {
            public override string ToString() => Value == null ? Flag : Flag + " " + (Value.Length > 42 ? "<VALUE>" : Value);
        }

        internal static readonly Tool[] Tools =
        {
            new("decompile-game", "Workflows", "Decompile game", "The whole resumable job: managed code, VFS, index, MemoryPack JSON, CAB maps, Unity assets, report and the optional resources repository.",
                "<GAME_FOLDER> -o <OUTPUT>"),
            new("export-resources", "Workflows", "Export resources repository", "Rebuild the text and data repository tree from a decompile-game output (status per file, committed text, type map, coverage).",
                "<DECOMPILE_OUTPUT> -o <REPOSITORY> --platform pc --label <VERSION>"),
            new("export-videos", "Workflows", "Export videos with soundtrack", "Videos of a decompile-game output with one soundtrack per voice language. Add --list to see what is available.",
                "<DECOMPILE_OUTPUT> -o <OUTPUT> --languages english,japanese --container mkv"),
            new("audio", "Workflows", "Export audio", "Wwise packages decoded to FLAC or WAV per block and voice language.",
                "-s <STREAMING_OR_PERSISTENT_ROOT> -o <OUTPUT> -l all -f flac -b all"),
            new("game-version", "Workflows", "Detect game version", "Find the game version of a local install, extracted package or decompile output, offline.",
                "<GAME_OR_OUTPUT_FOLDER>"),
            new("missing-files", "Workflows", "Find missing files online", "Chunks the local VFS metadata lists but the folder lacks, and which of them the official CDN serves for the chosen server, platform and version. --download fetches them (MD5 and size verified) into a cache outside the game folder.",
                "<GAME_FOLDER> --server global --platform pc --game-version <VERSION>"),
            new("inspect-extraction", "Workflows", "Inspect existing extraction", "Find saved game versions and search their local files.",
                "<FOLDER> --find <TEXT> --limit 100"),
            new("", "Unity assets", "Export Unity assets", "Convert, dump, index or map Unity assets using the main CLI command.",
                "<INPUT> <OUTPUT> --game ArknightsEndfield"),
            new("il2cpp-dump", "Managed code", "Dump managed code (Cpp2IL)", "DummyDll, type map, MemoryPack schema, and optionally C# and ISIL method bodies.",
                "<GAME_FOLDER> -o <OUTPUT> --outputs dummydll,map,memorypack"),
            new("memorypack-decode", "Managed code", "Decode MemoryPack data", "JsonData and JsonLip binaries to JSON with a managed dump's schema.",
                "<DATA_JSON_FOLDER> --schema <memorypack-schema.json> -o <OUTPUT>"),
            new("flatbuffers-decode", "Managed code", "Decode FlatBuffers data", "DynamicStreaming and Streaming FlatBuffers to JSON with the schemas from a managed dump.",
                "<il2cpp-map.json> <BYTES_FILE_OR_FOLDER> -o <OUTPUT>"),
            new("terrain-decode", "VFS", "Convert terrain tiles", "Terrain block TRET textures (height, control and albedo maps) to PNG.",
                "<TERRAIN_FILE_OR_FOLDER> -o <OUTPUT>"),
            new("vfs-extract", "VFS", "Extract VFS blocks", "Decode selected VFS files with a resumable ledger. Use --asset-path-regex to select bundles by their Unity asset paths.",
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
            new("packages", "Packages", "Package commands", "Overview of package commands, filters and defaults.", "help"),
            new("packages channels", "Packages", "List channels", "Show known launcher channels.", ""),
            new("packages latest", "Packages", "Latest version", "Query the selected channel for its latest release.", "--channel global"),
            new("packages versions", "Packages", "Version history", "List known versions or refresh their availability.", "--channel global"),
            new("packages manifest", "Packages", "Package manifest", "List the files in a version's manifest.", "--version <VERSION>"),
            new("packages diff", "Packages", "Compare package versions", "Compare two game file manifests.", "--from <VERSION> --to <VERSION>"),
            new("packages patchinfo", "Packages", "Patch manifest", "Inspect a patch package.", "--from <VERSION>"),
            new("packages resources", "Packages", "Resource files", "List, export or download the resource files for a platform.", "--platform Windows"),
            new("packages download", "Packages", "Download package", "Download a full package, patch, selected files or AnimeStudio inputs.", "--version <VERSION> --animestudio --dry-run"),
            new("packages install", "Packages", "Check installed files", "Compare the installed files with their manifests.", "--game <GAME_FOLDER>"),
            new("packages recheck", "Packages", "Refresh catalogue", "Check known package and resource files and update the local catalogue.", ""),
            new("packages catalogue", "Packages", "Browse catalogue", "Filter the last saved catalogue.", ""),
            new("packages get", "Packages", "Download catalogue files", "Choose and download files from the saved catalogue.", "--dry-run"),
            new("packages config", "Packages", "Package settings", "Show or update download paths.", ""),
            new("inspect-object", "Recovery", "Inspect object", "Look up an object by path id (and optional source and type) in an export object index (JSONL).",
                "--index <OBJECT_INDEX.jsonl> --path-id <PATH_ID>"),
            new("audit-refs", "Recovery", "Audit references", "Check every PPtr reference recorded in an export object index.",
                "--index <OBJECT_INDEX.jsonl>"),
            new("certify-index", "Recovery", "Certify index", "Validate an export object index's rows and summary.",
                "--index <OBJECT_INDEX.jsonl>"),
            new("replay", "Recovery", "Replay lookups", "Run a JSONL file of object lookups against an export object index.",
                "--index <OBJECT_INDEX.jsonl> --requests <REQUESTS.jsonl>"),
            new("dummydll-index", "Recovery", "Index DummyDll", "Types and fields of a DummyDll folder as an index.",
                "--input <DUMMY_DLLS> --output <FILE.json>"),
            new("schema-diff", "Recovery", "Compare schemas", "Differences between two schema JSON files.",
                "--left <A.json> --right <B.json>"),
            new("shader-recover", "Recovery", "Recover shader", "Decompile one SPIR-V shader blob to HLSL.",
                "--input <SHADER.bin> --output <FILE.hlsl>"),
        };

        private readonly ListView _tools = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false };
        private readonly TextBox _help = new()
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true,
            Font = new System.Drawing.Font(FontFamily.GenericMonospace, 9f),
        };
        private readonly TextBox _arguments = new() { Dock = DockStyle.Fill, Font = new System.Drawing.Font(FontFamily.GenericMonospace, 9.5f) };
        private readonly ComboBox _options = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 295, DropDownWidth = 460, Enabled = false, AccessibleName = "CLI option" };
        private readonly Button _addOption = new() { Text = "Add option", AutoSize = true, Enabled = false };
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
        private CliRunner? _helpRunner;
        private static readonly Regex OptionLine = new(@"^ *(?:-[A-Za-z?], *)*(?<flag>--[\w-]+)(?:[ =]+(?<value><[^>]+>))?", RegexOptions.CultureInvariant);
        private static readonly Regex Placeholder = new(@"(?<!\S)<[A-Z][\w.-]*>(?!\S)", RegexOptions.CultureInvariant);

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
                    _tools.Items.Add(new ListViewItem(new[] { tool.Title, tool.DisplayCommand }, listGroup) { Tag = tool });
            }

            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7, Padding = new Padding(6, 0, 0, 0) };
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
            right.Controls.Add(_help, 0, 0);
            right.Controls.Add(new Label { Text = "Arguments", AutoSize = true, Padding = new Padding(0, 6, 0, 0) }, 0, 1);
            right.Controls.Add(_arguments, 0, 2);
            var optionActions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
            optionActions.Controls.AddRange(new Control[] { _options, _addOption });
            right.Controls.Add(optionActions, 0, 3);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
            actions.Controls.AddRange(new Control[] { _insertFolder, _insertFile, _run, _stop, _copy });
            right.Controls.Add(actions, 0, 4);
            right.Controls.Add(_status, 0, 5);
            right.Controls.Add(_log, 0, 6);

            var split = new SplitContainer { Dock = DockStyle.Fill };
            split.Panel1.Controls.Add(_tools);
            split.Panel2.Controls.Add(right);
            Controls.Add(split);
            Load += (_, _) => split.SplitterDistance = 400;

            _tools.SelectedIndexChanged += async (_, _) => await SelectToolAsync();
            _insertFolder.Click += (_, _) => InsertPath(folder: true);
            _insertFile.Click += (_, _) => InsertPath(folder: false);
            _addOption.Click += (_, _) =>
            {
                if (_options.SelectedItem is HelpOption option)
                {
                    if (_arguments.TextLength > 0 && !char.IsWhiteSpace(_arguments.Text[^1]))
                        _arguments.AppendText(" ");
                    _arguments.AppendText(option.Flag);
                    if (option.Value != null)
                    {
                        _arguments.AppendText(" <VALUE>");
                        _arguments.Select(_arguments.TextLength - "<VALUE>".Length, "<VALUE>".Length);
                    }
                    _arguments.Focus();
                }
            };
            _run.Click += async (_, _) => await RunAsync();
            _stop.Click += (_, _) => _runner.Cancel();
            _copy.Click += (_, _) =>
            {
                if (SelectedTool is { } tool && TryReadArguments(out var args))
                    Clipboard.SetText(CliRunner.CommandLine(tool.Prefix.Concat(args), DecompileGameForm.FindCli() ?? "AnimeStudio.CLI.exe"));
            };
            FormClosing += (_, _) => { _runner.Cancel(); _helpRunner?.Cancel(); };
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
            _helpRunner?.Cancel();
            _helpRunner = null;
            _options.Items.Clear();
            _options.Enabled = _addOption.Enabled = false;
            if (SelectedTool is not { } tool)
                return;
            _arguments.Text = tool.Template;
            var header = $"{tool.Title}  ({tool.DisplayCommand})\r\n{tool.Description}\r\n\r\n";
            if (!_helpCache.TryGetValue(tool.Command, out var help))
            {
                _help.Text = header + "Loading help…";
                var lines = new StringBuilder();
                var runner = new CliRunner(this, line => lines.AppendLine(line));
                _helpRunner = runner;
                var exit = await runner.RunAsync(new[] { (IReadOnlyList<string>)tool.Prefix.Append("--help").ToArray() });
                if (!ReferenceEquals(_helpRunner, runner) || IsDisposed)
                    return;
                _helpRunner = null;
                help = string.Join("\r\n", lines.ToString().Split('\n').Select(l => l.TrimEnd('\r'))
                    .Where(l => !l.StartsWith("> ", StringComparison.Ordinal) && !l.StartsWith("Exit code", StringComparison.Ordinal))
                    .Select(l => OptionLine.IsMatch(l) ? "  " + Regex.Replace(l.TrimStart(), " {3,}", "  ") : l));
                if (exit == 0)
                    _helpCache[tool.Command] = help;
            }
            if (SelectedTool == tool)
            {
                _help.Text = header + help;
                var options = ReadHelpOptions(help);
                _options.Items.AddRange(options);
                _options.Enabled = _addOption.Enabled = options.Length > 0;
                if (options.Length > 0)
                    _options.SelectedIndex = 0;
            }
        }

        internal static HelpOption[] ReadHelpOptions(string help) =>
            help.Split('\n').Select(line => OptionLine.Match(line))
                .Where(match => match.Success)
                .Select(match => new HelpOption(match.Groups["flag"].Value, match.Groups["value"].Success ? match.Groups["value"].Value : null))
                .DistinctBy(option => option.Flag).ToArray();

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
            var quoted = CliArguments.Quote(path);
            var text = _arguments.Text;
            if (_arguments.SelectionLength == 0 && Placeholder.Match(text) is { Success: true } match)
                _arguments.Select(match.Index, match.Length);
            if (_arguments.SelectionLength > 0)
                _arguments.SelectedText = quoted;
            else
            {
                var cursor = _arguments.SelectionStart;
                var before = cursor > 0 && !char.IsWhiteSpace(text[cursor - 1]) ? " " : "";
                var after = cursor < text.Length && !char.IsWhiteSpace(text[cursor]) ? " " : "";
                _arguments.SelectedText = before + quoted + after;
            }
        }

        private bool TryReadArguments(out List<string> arguments)
        {
            try
            {
                arguments = CliArguments.Split(_arguments.Text);
                return true;
            }
            catch (FormatException error)
            {
                _status.Text = error.Message;
                arguments = new List<string>();
                return false;
            }
        }

        private async Task RunAsync()
        {
            if (SelectedTool is not { } tool || !TryReadArguments(out var arguments))
                return;
            if (Placeholder.Match(_arguments.Text) is { Success: true } placeholder)
            {
                _status.Text = $"Replace {placeholder.Value} first. Use Insert folder or Insert file for paths.";
                return;
            }
            _log.Clear();
            _run.Enabled = _tools.Enabled = false;
            _stop.Enabled = true;
            _status.Text = $"Running {tool.Title}…";
            var exit = await _runner.RunAsync(new[] { (IReadOnlyList<string>)tool.Prefix.Concat(arguments).ToArray() });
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

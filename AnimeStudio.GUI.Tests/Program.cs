using System.Drawing.Imaging;
using System.Reflection;
using AnimeStudio.GUI;
using AnimeStudio.GUI.PackageBrowser;

// GUI smoke test: opens every Endfield window, lets its start-up work finish, checks the controls a user needs are
// there and working (menu entries, tool help, video list, package tabs), and renders each window to a PNG for review.
//   AnimeStudio.GUI.Tests <screenshot-folder> [--decompile-output DIR] [--game DIR] [--offscreen] [--export-test-video]
internal static class Program
{
    private static readonly List<string> Failures = new();
    private static string _shots = "";
    private static bool _offscreen;

    [STAThread]
    private static int Main(string[] args)
    {
        _shots = Path.GetFullPath(args.Length > 0 && !args[0].StartsWith("--") ? args[0] : "gui-smoke");
        var decompileOutput = Option(args, "--decompile-output");
        var game = Option(args, "--game");
        _offscreen = args.Contains("--offscreen");
        Directory.CreateDirectory(_shots);
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using var context = new ApplicationContext();
        using var start = new System.Windows.Forms.Timer { Interval = 1 };
        var exitCode = 1;
        start.Tick += (_, _) =>
        {
            start.Stop();
            try
            {
                exitCode = RunTests(args, decompileOutput, game);
            }
            catch (Exception e)
            {
                File.WriteAllText(Path.Combine(_shots, "result.txt"), e.ToString());
            }
            finally
            {
                context.ExitThread();
            }
        };
        start.Start();
        Application.Run(context);
        return exitCode;
    }

    private static int RunTests(string[] args, string? decompileOutput, string? game)
    {
        Expect(DecompileGameForm.FindCli() != null, "the GUI finds AnimeStudio.CLI.exe beside it");

        using (var main = new MainForm())
        {
            Show(main, "main-window", 1000);
            var menu = Field<MenuStrip>(main, "menuStrip1");
            var endfield = menu.Items.OfType<ToolStripMenuItem>().FirstOrDefault(i => i.Text == "&Endfield");
            Expect(endfield != null, "the main menu has an Endfield menu");
            var entries = endfield?.DropDownItems.OfType<ToolStripMenuItem>().Select(i => i.Text).ToList() ?? new List<string?>();
            foreach (var expected in new[]
                     {
                         "Packages and downloads...", "Browse game data (VFS)...", "Decompile game...", "Open existing extraction...", "Export resources repository...",
                         "Export videos with soundtrack...", "Export audio...", "Dump managed code (Cpp2IL)...", "Open managed dump...",
                         "Code browser", "Command-line tools...",
                     })
                Expect(entries.Contains(expected), $"Endfield menu lists '{expected}'");
            File.WriteAllLines(Path.Combine(_shots, "endfield-menu.txt"), entries.Select(e => e ?? ""));
            Close(main);
        }

        using (var packages = new PackageBrowserForm(game, null))
        {
            Show(packages, "packages", 2500);
            var tabs = Field<TabControl>(packages, "_tabs");
            Expect(tabs.TabCount == 5, "the package window has its five tabs");
            for (var i = 0; i < tabs.TabCount; i++)
            {
                tabs.SelectedIndex = i;
                Pump(400);
                Capture(packages, $"packages-tab{i + 1}-{Slug(tabs.TabPages[i].Text)}");
            }
            Close(packages);
        }

        using (var decompile = new DecompileGameForm(game, _ => { }))
        {
            Show(decompile, "decompile-game", 800);
            foreach (var control in new[] { "_cs", "_isil", "_strict", "_index", "_cabmaps" })
                Expect(Field<CheckBox>(decompile, control).Visible, $"decompile exposes {control}");
            Expect(Field<NumericUpDown>(decompile, "_maxChunks").Visible, "decompile exposes the bundle chunk limit");
            Expect(Field<TextBox>(decompile, "_resourcesPlatform").Visible, "decompile exposes the repository platform");
            if (AnimeStudio.Endfield.EndfieldGameVersion.Detect(game) is { } gameVersion)
                Expect(Field<TextBox>(decompile, "_resourcesLabel").Text == gameVersion.Version &&
                       Field<TextBox>(decompile, "_output").Text.Contains(gameVersion.Version, StringComparison.Ordinal),
                    "decompile proposes the detected game version for the label and output folder");
            Expect(Field<Button>(decompile, "_resumeTask").Enabled, "the saved task picker is available");
            var extractionInput = Option(args, "--extract-test-input");
            if (extractionInput != null)
            {
                Field<TextBox>(decompile, "_game").Text = extractionInput;
                var output = Path.Combine(_shots, "selected-vfs");
                Field<TextBox>(decompile, "_output").Text = output;
                foreach (var control in new[] { "_assets", "_cabmaps", "_managed", "_json", "_loose" })
                    Field<CheckBox>(decompile, control).Checked = false;
                var repository = Path.Combine(_shots, "generated-repository");
                Field<TextBox>(decompile, "_repository").Text = repository;
                Field<TextBox>(decompile, "_resourcesPlatform").Text = "test-pc";
                var start = Field<Button>(decompile, "_start");
                start.PerformClick();
                WaitFor(() => start.Enabled, 180_000);
                var reportPath = Path.Combine(output, "decompile-report.json");
                Expect(File.Exists(reportPath), "the selected VFS extraction writes a report");
                Expect(File.Exists(AnimeStudio.Endfield.EndfieldDecompileTask.ReceiptPath(output)), "the GUI run saves a resumable task");
                if (File.Exists(reportPath))
                {
                    using var extractionReport = System.Text.Json.JsonDocument.Parse(File.ReadAllText(reportPath));
                    var root = extractionReport.RootElement;
                    Expect(root.GetProperty("selectionComplete").GetBoolean(), "the chosen VFS stages complete");
                    Expect(root.GetProperty("selectedSteps").EnumerateArray().Select(s => s.GetString()).SequenceEqual(new[] { "vfs", "index", "report", "resources" }),
                        "the GUI passes only the requested stages");
                }
                Expect(File.Exists(Path.Combine(repository, "test-pc", "export-manifest.json")),
                    "the command uses the custom platform entered in the form");
                Field<TextBox>(decompile, "_repository").Clear();
                Field<CheckBox>(decompile, "_vfs").Checked = false;
                start.PerformClick();
                WaitFor(() => start.Enabled, 60_000);
                var task = AnimeStudio.Endfield.EndfieldDecompileTask.Load(output);
                Expect(task.Steps.SequenceEqual(new[] { "index", "report" }), "the VFS index can run on its own");
            }
            Close(decompile);
        }

        if (Option(args, "--browse-test-extraction") is { } existing)
        {
            using var browser = new EndfieldExtractionBrowserForm(existing);
            Show(browser, "existing-extraction", 600);
            var sources = Field<ComboBox>(browser, "_sources");
            var files = Field<ListBox>(browser, "_files");
            WaitFor(() => sources.Items.Count > 0 && files.Items.Count > 0, 20_000);
            Expect(sources.Items.Count > 0 && files.Items.Count > 0, "existing extraction is recognized and searchable");
            if (files.Items.Count > 0)
            {
                files.SelectedIndex = 0;
                Expect(Field<TextBox>(browser, "_preview").Text.Contains("bytes", StringComparison.Ordinal), "the selected extracted file is previewed");
            }
            Close(browser);
        }

        using (var audio = new AudioExportForm(game))
        {
            Show(audio, "export-audio", 800);
            var languages = Field<CheckBox[]>(audio, "_languages");
            Expect(languages.Select(l => l.Text).SequenceEqual(new[] { "Chinese", "English", "Japanese", "Korean" }),
                "standalone audio offers all four voice languages");
            if (game != null)
                Expect(Field<TextBox>(audio, "_output").Text.Length > 0, "audio suggests an output for the supplied game");
            Expect(Field<CheckBox>(audio, "_separateVoices").Visible && Field<NumericUpDown>(audio, "_jobs").Visible &&
                   Field<TextBox>(audio, "_sharedOutput").Visible, "audio exposes voice folders, parallel jobs and the shared folder");
            var block = Field<ComboBox>(audio, "_block");
            block.SelectedIndex = 2;
            Expect(!languages[0].Enabled && Field<TextBox>(audio, "_sharedOutput").Enabled, "shared-only audio disables the voice languages");
            block.SelectedIndex = 1;
            Expect(languages[0].Enabled && !Field<TextBox>(audio, "_sharedOutput").Enabled, "voice-only audio disables the shared folder");
            block.SelectedIndex = 0;
            Close(audio);
        }

        using (var resources = new ResourceExportForm(decompileOutput))
        {
            Show(resources, "export-resources", 800);
            Expect(Field<TextBox>(resources, "_platform").Text.Length > 0, "resources export proposes a platform folder");
            if (decompileOutput != null)
            {
                var repository = Path.Combine(_shots, "resource-form-repository");
                Field<TextBox>(resources, "_repository").Text = repository;
                Field<TextBox>(resources, "_platform").Text = "gui-pc";
                Field<TextBox>(resources, "_label").Text = "gui-test";
                var start = Field<Button>(resources, "_start");
                start.PerformClick();
                WaitFor(() => start.Enabled, 600_000);
                if (ResourceExportForm.MissingInput(decompileOutput) == null)
                    Expect(File.Exists(Path.Combine(repository, "gui-pc", "export-manifest.json")), "the resources window exports the repository tree");
                else
                    Expect(Field<Label>(resources, "_status").Text.Contains("decompile-game with the", StringComparison.Ordinal),
                        "the resources window shows why an incomplete output cannot be exported");
                Capture(resources, "export-resources-done");
            }
            Close(resources);
        }

        using (var videos = new VideoExportForm(decompileOutput))
        {
            Show(videos, "export-videos", decompileOutput == null ? 800 : 1000);
            if (decompileOutput != null)
            {
                var list = Field<ListView>(videos, "_videos");
                WaitFor(() => list.Items.Count > 0, 600_000);
                Expect(list.Items.Count > 0, "the video window lists the decompile output's videos");
                Expect(list.Items.Cast<ListViewItem>().Any(i => i.Checked), "videos with a soundtrack are selected");
                Capture(videos, "export-videos-loaded");
                if (args.Contains("--export-test-video") && list.Items.Count > 0)
                {
                    for (var i = 1; i < list.Items.Count; i++)
                        list.Items[i].Checked = false;
                    foreach (var language in Field<CheckBox[]>(videos, "_languages"))
                        language.Checked = language.Text is "English" or "Japanese";
                    var output = Path.Combine(_shots, "video-export");
                    Field<TextBox>(videos, "_output").Text = output;
                    var start = Field<Button>(videos, "_start");
                    start.PerformClick();
                    WaitFor(() => start.Enabled, 120_000);
                    var status = Field<Label>(videos, "_status").Text;
                    Expect(status.StartsWith("Selected videos exported.", StringComparison.Ordinal),
                        "the video form exports the selected video and reports completion: " + status);
                    Expect(Directory.Exists(output) && Directory.GetFiles(output, "*.mkv", SearchOption.AllDirectories).Length == 1,
                        "only one selected video was exported");
                    Field<TextBox>(videos, "_source").Text = Path.Combine(_shots, "different-source");
                    Expect(list.Items.Count == 0, "changing the source clears the old videos and selection");
                }
            }
            Close(videos);
        }

        using (var tools = new ToolRunnerForm())
        {
            Show(tools, "command-line-tools", 1500);
            var list = Field<ListView>(tools, "_tools");
            var help = Field<TextBox>(tools, "_help");
            var options = Field<ComboBox>(tools, "_options");
            var arguments = Field<TextBox>(tools, "_arguments");
            var log = Field<TextBox>(tools, "_log");
            var run = Field<Button>(tools, "_run");
            Expect(list.Items.Count == ToolRunnerForm.Tools.Length, "every tool is listed");
            foreach (ListViewItem item in list.Items)
            {
                var tool = (ToolRunnerForm.Tool)item.Tag!;
                list.SelectedItems.Clear();
                item.Selected = true;
                WaitFor(() => !help.Text.Contains("Loading help…"), 60_000);
                var text = help.Text;
                Expect(text.Contains(tool.DisplayCommand), $"{tool.DisplayCommand} help names the command");
                Expect(text.Contains("Usage", StringComparison.OrdinalIgnoreCase) || text.Contains("Commands", StringComparison.OrdinalIgnoreCase),
                    $"{tool.DisplayCommand} shows CLI help");
                Expect(!text.Contains("Unexpected argument") && !text.Contains("Unknown command", StringComparison.Ordinal), $"{tool.DisplayCommand} accepts help");
                foreach (var argument in CliArguments.Split(tool.Template).Where(a => a.StartsWith("--")))
                    Expect(options.Items.Cast<ToolRunnerForm.HelpOption>().Any(option => option.Flag == argument.Split('=')[0]),
                        $"{tool.DisplayCommand} has a picker entry for {argument}");
            }

            var quotedArguments = new[] { "", "D:\\Space Folder\\", "a \"quoted\" regex", @"^a\b$", "<file>", "a b" };
            Expect(CliArguments.Split(string.Join(" ", quotedArguments.Select(CliArguments.Quote))).SequenceEqual(quotedArguments),
                "quoted paths, empty arguments and embedded quotes round-trip");

            ChooseTool("");
            arguments.Clear();
            var version = options.Items.Cast<ToolRunnerForm.HelpOption>().FirstOrDefault(option => option.Flag == "--version");
            Expect(version != null, "root Unity command exposes --version");
            if (version != null)
            {
                options.SelectedItem = version;
                Field<Button>(tools, "_addOption").PerformClick();
                Expect(arguments.Text == "--version", "the option picker inserts a switch without a value field");
                run.PerformClick();
                WaitFor(() => run.Enabled, 30_000);
                Expect(log.Text.Contains("Exit code 0."), "the root Unity command runs through the GUI");
            }

            ChooseTool("packages channels");
            run.PerformClick();
            WaitFor(() => run.Enabled, 30_000);
            Expect(log.Text.Contains("launcher_appcode") && log.Text.Contains("Exit code 0."),
                "package subcommands are dispatched as separate arguments");

            ChooseTool("schema-diff");
            var left = Path.Combine(_shots, "left & sample.json");
            var right = Path.Combine(_shots, "right sample.json");
            File.WriteAllText(left, "{\"left\":1}");
            File.WriteAllText(right, "{\"right\":1}");
            arguments.Text = string.Join(" ", new[] { left, right }.Select(CliArguments.Quote));
            run.PerformClick();
            WaitFor(() => run.Enabled, 30_000);
            Expect(log.Text.Contains("\"equal\": false") && log.Text.Contains("Exit code 2."),
                "schema diff compares both files with quoted positional paths");

            list.SelectedItems.Clear();
            list.Items[1].Selected = true;
            Pump(1500);
            Capture(tools, "command-line-tools-export-resources");
            Close(tools);

            void ChooseTool(string command)
            {
                list.SelectedItems.Clear();
                list.Items.Cast<ListViewItem>().Single(item => ((ToolRunnerForm.Tool)item.Tag!).Command == command).Selected = true;
                WaitFor(() => !help.Text.Contains("Loading help…"), 30_000);
            }
        }

        using (var dump = new Il2CppDumpForm(game))
        {
            Show(dump, "dump-managed-code", 800);
            Expect(Field<TextBox>(dump, "_metadata").Visible && Field<TextBox>(dump, "_unityVersion").Visible,
                "the managed dump exposes the metadata file and Unity version");
            Close(dump);
        }

        var report = Path.Combine(_shots, "result.txt");
        File.WriteAllLines(report, Failures.Count == 0 ? new[] { "GUI smoke test passed." } : Failures);
        Console.WriteLine(Failures.Count == 0 ? "GUI smoke test passed." : string.Join(Environment.NewLine, Failures));
        return Failures.Count == 0 ? 0 : 1;
    }

    private static string? Option(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private static string Slug(string text) => new(text.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray());

    private static T Field<T>(object owner, string name) where T : class =>
        owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(owner) as T
        ?? throw new InvalidOperationException($"{owner.GetType().Name} has no field {name}");

    private static void Show(Form form, string name, int settleMs)
    {
        form.StartPosition = FormStartPosition.Manual;
        form.ShowInTaskbar = !_offscreen;
        form.Location = _offscreen ? new Point(SystemInformation.VirtualScreen.Right + 64, 0) : Point.Empty;
        form.Show();
        Pump(settleMs);
        Capture(form, name);
    }

    private static void ShowAndClose(Form form, string name, int settleMs)
    {
        Show(form, name, settleMs);
        Close(form);
    }

    private static void Close(Form form)
    {
        form.Close();
        Pump(200);
    }

    private static void Capture(Form form, string name)
    {
        using var bitmap = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
        bitmap.Save(Path.Combine(_shots, name + ".png"), ImageFormat.Png);
    }

    private static void Pump(int milliseconds)
    {
        var until = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (DateTime.UtcNow < until)
        {
            Application.DoEvents();
            Thread.Sleep(15);
        }
    }

    private static void WaitFor(Func<bool> condition, int timeoutMs)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition() && DateTime.UtcNow < until)
            Pump(100);
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition)
            Failures.Add("FAILED: " + message);
    }
}

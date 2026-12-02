using System.Drawing.Imaging;
using System.Reflection;
using AnimeStudio.GUI;
using AnimeStudio.GUI.PackageBrowser;

// GUI smoke test: opens every Endfield window, lets its start-up work finish, checks the controls a user needs are
// there and working (menu entries, tool help, video list, package tabs), and renders each window to a PNG for review.
//   AnimeStudio.GUI.Tests <screenshot-folder> [--decompile-output DIR] [--game DIR] [--offscreen] [--export-test-video]
//                         [--missing-test-input PARTIAL_VFS_DIR [--missing-test-version 1.7.2] [--missing-test-server global] [--missing-test-platform pc]]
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
        ViewerTests.Run();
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
            foreach (var control in new[] { "_cs", "_isil", "_strict", "_index", "_cabmaps", "_unity" })
                Expect(Field<CheckBox>(decompile, control).Visible, $"decompile exposes {control}");
            Expect(Field<Button>(decompile, "_openUnity").Visible, "decompile offers to open the Unity project");
            Expect(!Field<ProgressBar>(decompile, "_steps").Visible && Field<ProgressBar>(decompile, "_steps").Height >= 16 && Field<ProgressBar>(decompile, "_progress").Height >= 16,
                "the progress rows stay hidden until a run and have a visible height");
            var openOutput = Field<TextBox>(decompile, "_output").Text;
            var unityProject = Path.Combine(_shots, "unity-output");
            Directory.CreateDirectory(Path.Combine(unityProject, "unity-project", "ProjectSettings"));
            File.WriteAllText(Path.Combine(unityProject, "unity-project", "ProjectSettings", "ProjectVersion.txt"), "m_EditorVersion: 2021.3.34f1\n");
            Field<TextBox>(decompile, "_output").Text = unityProject;
            Expect(Field<Button>(decompile, "_openUnity").Enabled, "Open in Unity is enabled once the output holds a Unity project");
            Field<TextBox>(decompile, "_output").Text = openOutput;
            Expect(Field<NumericUpDown>(decompile, "_maxChunks").Visible, "decompile exposes the bundle chunk limit");
            Expect(Field<TextBox>(decompile, "_resourcesPlatform").Visible, "decompile exposes the repository platform");
            if (AnimeStudio.Endfield.EndfieldGameVersion.Detect(game) is { } gameVersion)
                Expect(Field<TextBox>(decompile, "_resourcesLabel").Text == gameVersion.Version &&
                       Field<TextBox>(decompile, "_output").Text.Contains(gameVersion.Version, StringComparison.Ordinal),
                    "decompile proposes the detected game version for the label and output folder");
            Expect(Field<Button>(decompile, "_resumeTask").Enabled, "the saved task picker is available");
            TestGameSource(decompile, args, game);
            Expect(Field<CheckBox>(decompile, "_flatBuffers").Enabled == Field<CheckBox>(decompile, "_json").Enabled,
                "scene and streaming data decoding follows the managed dump's availability");
            var extractionInput = Option(args, "--extract-test-input");
            if (extractionInput != null)
            {
                Field<TextBox>(decompile, "_game").Text = extractionInput;
                var output = Path.Combine(_shots, "selected-vfs");
                Field<TextBox>(decompile, "_output").Text = output;
                foreach (var control in new[] { "_assets", "_cabmaps", "_managed", "_json", "_flatBuffers", "_terrain", "_loose" })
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

        // Real data: load a bundle chunk, show a rigged character, play one of its animations and render it.
        if (Option(args, "--viewer-chunk") is { } chunk && Option(args, "--cab-map-dir") is { } mapDir)
        {
            Studio.Game = AnimeStudio.GameManager.GetGame(AnimeStudio.GameType.ArknightsEndfield);
            Studio.assetsManager.Game = Studio.Game;
            AnimeStudio.AssetsHelper.MapName = mapDir;
            var maps = Directory.GetFiles(mapDir, "*.bin").OrderBy(m => m, StringComparer.Ordinal).ToArray();
            Expect(AnimeStudio.AssetsHelper.LoadCABMapInternal(Path.GetFileNameWithoutExtension(maps[0])), "the CAB map loads");
            foreach (var fallback in maps.Skip(1))
                AnimeStudio.AssetsHelper.LoadCABMapFallback(fallback);
            Studio.assetsManager.ResolveDependencies = true;
            Studio.assetsManager.LoadFiles(chunk);
            Studio.BuildAssetData();
            using var realViewer = new AnimeStudio.GUI.Viewer.ModelViewerForm(Studio.exportableAssets, MainForm.LoadForViewer, MainForm.ClassifyForViewer);
            Show(realViewer, "model-viewer-real", 400);
            var characters = Studio.exportableAssets.Where(a => a.Type == AnimeStudio.ClassIDType.Animator && MainForm.ClassifyForViewer(a) == AnimeStudio.GUI.Viewer.ViewerKind.Character).ToList();
            Expect(characters.Count > 0, "the chunk has rigged characters");
            if (Option(args, "--viewer-diagnose") != null)
                foreach (var c in characters.Take(15))
                {
                    var d = MainForm.LoadForViewer(c);
                    var anim = c.Asset as AnimeStudio.Animator;
                    Console.WriteLine($"diag {c.Text}: meshes={d?.Scene?.Meshes.Count} animations={d?.Animations.Count} hasGO={anim?.m_GameObject.TryGet(out var go)} avatar={!anim?.m_Avatar.IsNull} controller={!anim?.m_Controller.IsNull}");
                }
            AnimeStudio.GUI.Viewer.ViewerContent? content = null;
            AssetItem? character = null;
            foreach (var candidate in characters)
                if (candidate.Asset is AnimeStudio.Animator { m_Avatar.IsNull: false } && MainForm.LoadForViewer(candidate) is { Animations.Count: > 0, Scene.Meshes.Count: > 0 } found)
                {
                    (content, character) = (found, candidate);
                    break;
                }
            Expect(content != null, $"a character with meshes has animations ({characters.Count} rigged characters in the chunk)");
            if (content != null && character != null)
            {
                realViewer.Display(content);
                Application.DoEvents();
                var rest = realViewer.CaptureView();
                SaveView(rest, "viewer-character-rest");
                if (Option(args, "--viewer-diagnose") != null && content.LoadAnimation?.Invoke(0) is { } diagModel)
                {
                    // Skinning with no tracks must reproduce the bind pose drawn from the frames.
                    var still = AnimeStudio.GUI.Viewer.ViewerScene.FromImported("still", diagModel);
                    var skinned = AnimeStudio.GUI.Viewer.ViewerScene.FromImported("skinned", diagModel);
                    var empty = new AnimeStudio.ImportedKeyframedAnimation { Name = "empty", TrackList = new List<AnimeStudio.ImportedAnimationKeyframedTrack>() };
                    new AnimeStudio.GUI.Viewer.ViewerAnimator(diagModel, skinned, empty).Apply(0);
                    var worst = 0f;
                    for (var m = 0; m < still.Meshes.Count; m++)
                        for (var i = 0; i < still.Meshes[m].Vertices.Length; i += AnimeStudio.GUI.Viewer.ViewerMesh.Stride)
                        {
                            var a = OpenTK.Mathematics.Vector3.TransformPosition(new OpenTK.Mathematics.Vector3(still.Meshes[m].Vertices[i], still.Meshes[m].Vertices[i + 1], still.Meshes[m].Vertices[i + 2]), still.Meshes[m].World);
                            var b = OpenTK.Mathematics.Vector3.TransformPosition(new OpenTK.Mathematics.Vector3(skinned.Meshes[m].Vertices[i], skinned.Meshes[m].Vertices[i + 1], skinned.Meshes[m].Vertices[i + 2]), skinned.Meshes[m].World);
                            worst = Math.Max(worst, (a - b).Length);
                        }
                    Console.WriteLine($"diag rest skinning error {worst}");
                    // A correct bind pose makes bind × bone rest world the same matrix (the mesh's bind-time world) for every bone.
                    foreach (var mesh in diagModel.MeshList.Where(m => m.BoneList is { Count: > 3 }).Take(3))
                    {
                        var frames = mesh.BoneList.Select(b => diagModel.RootFrame.FindFrameByPath(b.Path)).ToList();
                        foreach (var (label, convert) in new (string, Func<AnimeStudio.Matrix4x4, OpenTK.Mathematics.Matrix4>)[]
                        {
                            ("transposed", AnimeStudio.GUI.Viewer.ViewerSkinning.ToRowMatrix),
                            ("as stored", m => new OpenTK.Mathematics.Matrix4(m.M00, m.M01, m.M02, m.M03, m.M10, m.M11, m.M12, m.M13, m.M20, m.M21, m.M22, m.M23, m.M30, m.M31, m.M32, m.M33)),
                        })
                        {
                            var products = mesh.BoneList.Select((b, i) => frames[i] == null ? (OpenTK.Mathematics.Matrix4?)null : convert(b.Matrix) * AnimeStudio.GUI.Viewer.ViewerScene.WorldOf(frames[i]!)).Where(x => x != null).Select(x => x!.Value).ToList();
                            var deviations = products.Select(x => Math.Abs(x.M41 - products[0].M41) + Math.Abs(x.M42 - products[0].M42) + Math.Abs(x.M43 - products[0].M43) + Math.Abs(x.M11 - products[0].M11) + Math.Abs(x.M22 - products[0].M22) + Math.Abs(x.M12 - products[0].M12)).ToList();
                            var spread = deviations.Count(d => d < 0.01) * 1.0 / deviations.Count;
                            var frameWorld = mesh.Frame == null ? OpenTK.Mathematics.Matrix4.Identity : AnimeStudio.GUI.Viewer.ViewerScene.WorldOf(mesh.Frame);
                            Console.WriteLine($"diag {mesh.Path}: {label} agreeing bones {spread:P0} of {deviations.Count}; product translation {products[0].Row3}; renderer frame translation {frameWorld.Row3}");
                        }
                    }
                }                // Some clips (dialog poses) drive bones of other actors; play the first that moves this rig.
                var played = 0;
                for (var i = 0; i < Math.Min(content.Animations.Count, 8); i++)
                {
                    realViewer.PlayAnimation(i);
                    if (realViewer.Animator is { AnimatedFrames: > 0, Duration: > 0.1f })
                    {
                        played = i;
                        break;
                    }
                }
                if (Option(args, "--viewer-diagnose") != null)
                {
                    var clipAsset = Studio.exportableAssets.FirstOrDefault(a => a.Type == AnimeStudio.ClassIDType.AnimationClip && a.Text == content.Animations[played])?.Asset as AnimeStudio.AnimationClip;
                    var bindings = clipAsset?.m_MuscleClip?.m_Clip is { } muscle ? (clipAsset.m_ClipBindingConstant ?? muscle.ConvertValueArrayToGenericBinding()).genericBindings : null;
                    Console.WriteLine($"diag clip {content.Animations[played]}: legacy={clipAsset?.m_Legacy} humanMotion={clipAsset?.m_MuscleClip != null} bindings={bindings?.Count}");
                    foreach (var group in bindings?.GroupBy(b => (b.typeID, b.attribute)).OrderByDescending(g => g.Count()).Take(12) ?? Enumerable.Empty<IGrouping<(AnimeStudio.ClassIDType, uint), AnimeStudio.GenericBinding>>())
                        Console.WriteLine($"diag   binding {group.Key.Item1} attribute {group.Key.Item2}: {group.Count()}");
                    if (content.LoadAnimation?.Invoke(played) is { AnimationList.Count: > 0 } animated)
                    {
                        var tracks = animated.AnimationList[0].TrackList.Where(t => t.Rotations.Count > 1).ToList();
                        float Spread(AnimeStudio.ImportedAnimationKeyframedTrack t) => t.Rotations.Max(k => 1 - Math.Abs(k.value.X * t.Rotations[0].value.X + k.value.Y * t.Rotations[0].value.Y + k.value.Z * t.Rotations[0].value.Z + k.value.W * t.Rotations[0].value.W));
                        var rotating = tracks.Where(t => Spread(t) > 0.001f).ToList();
                        Console.WriteLine($"diag rotation tracks {tracks.Count}, moving {rotating.Count}, keys per track {tracks.Select(t => t.Rotations.Count).DefaultIfEmpty(0).Max()}");
                        foreach (var t in tracks.Where(t => System.Text.RegularExpressions.Regex.IsMatch(t.Path.Split('/').Last(), "(?i)spine|arm|leg|hip|pelvis|clavicle|hand|thigh|calf|knee|elbow|shoulder|neck|root")).Take(25))
                            Console.WriteLine($"diag   {t.Path}: spread {Spread(t):0.0000}, first {t.Rotations[0].value.X:0.000},{t.Rotations[0].value.Y:0.000},{t.Rotations[0].value.Z:0.000},{t.Rotations[0].value.W:0.000}");

                    }
                }                var animator = realViewer.Animator;
                Expect(animator != null && animator.Duration > 0 && animator.AnimatedFrames > 0,
                    $"{character.Text} plays {content.Animations[played]} ({animator?.AnimatedFrames} bones, {animator?.Duration:0.00} s, {animator?.SkinnedMeshes} skinned meshes)");
                realViewer.Pose((animator?.Duration ?? 0) * 0.5f);
                var moving = realViewer.CaptureView();
                SaveView(moving, "viewer-character-animated");
                Expect(rest != null && moving != null && CountDifferent(rest, moving) > 500, "the animated pose renders differently from the bind pose");
                Console.WriteLine($"Viewer real-data check: {character.Text} with {content.Scene!.Meshes.Count} meshes and {content.Animations.Count} animations; played {content.Animations[played]} ({animator?.AnimatedFrames} bones, {animator?.SkinnedMeshes} skinned meshes, {animator?.Duration:0.00} s).");
            }
            Close(realViewer);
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

        using (var viewer = new AnimeStudio.GUI.Viewer.ModelViewerForm(Array.Empty<AssetItem>(), _ => null))
        {
            Show(viewer, "model-viewer", 600);
            // A red-textured quad facing the camera fills the middle of the 3D view.
            var scene = new AnimeStudio.GUI.Viewer.ViewerScene { Name = "quad" };
            scene.Textures.Add(new AnimeStudio.GUI.Viewer.ViewerTexture("red", 2, 2, Enumerable.Repeat(new byte[] { 230, 20, 20, 255 }, 4).SelectMany(p => p).ToArray()));
            float[] V(float x, float y, float u, float v) => new[] { x, y, 0f, 0f, 0f, 1f, u, v, 1f, 1f, 1f, 1f };
            scene.Meshes.Add(new AnimeStudio.GUI.Viewer.ViewerMesh
            {
                Name = "quad",
                Vertices = V(-1, -1, 0, 0).Concat(V(1, -1, 1, 0)).Concat(V(1, 1, 1, 1)).Concat(V(-1, 1, 0, 1)).ToArray(),
                Indices = new[] { 0, 1, 2, 0, 2, 3 },
                Parts = new List<AnimeStudio.GUI.Viewer.ViewerPart> { new(0, 6, 0) },
            });
            viewer.Display(new AnimeStudio.GUI.Viewer.ViewerContent(scene, null));
            Application.DoEvents();
            var view = viewer.CaptureView();
            Expect(view != null && view.Width > 100, "the 3D view renders");
            if (view != null)
            {
                var center = (view.Height / 2 * view.Width + view.Width / 2) * 4;
                Expect(view.Rgba[center] > 120 && view.Rgba[center + 1] < 90 && view.Rgba[center + 2] < 90,
                    $"the textured mesh is drawn at the centre (got {view.Rgba[center]},{view.Rgba[center + 1]},{view.Rgba[center + 2]})");
            }
            Capture(viewer, "model-viewer-3d");
            viewer.Display(new AnimeStudio.GUI.Viewer.ViewerContent(null, scene.Textures[0]));
            Expect(Field<AnimeStudio.GUI.Viewer.ImageView>(viewer, "_image").Visible && viewer.CaptureView()?.Name == "red", "2D images switch to the image view");
            Close(viewer);
        }

        using (var videos = new VideoExportForm(decompileOutput))
        {
            Show(videos, "export-videos", decompileOutput == null ? 800 : 1000);
            Expect(Field<ComboBox>(videos, "_resolution").Visible && Field<ComboBox>(videos, "_resolution").Items.Count == 2,
                "the video window offers the original stream or a 4K upscale");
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

    /// <summary>
    /// The build selector and missing-file download of the decompile window. Offline: the server, platform and version
    /// choices and the CLI options they produce. With --missing-test-input DIR (a partial VFS folder) and network: the
    /// check finds missing chunks on the official CDN, a declined prompt downloads nothing, an accepted prompt downloads
    /// and verifies them into a cache below the screenshot folder, and a second check finds nothing missing.
    /// </summary>
    private static void TestGameSource(DecompileGameForm decompile, string[] args, string? game)
    {
        var source = Field<GameSourcePanel>(decompile, "_source");
        var server = Field<ComboBox>(source, "_server");
        var platform = Field<ComboBox>(source, "_platform");
        var version = Field<ComboBox>(source, "_version");
        Expect(source.Visible && server.Visible && platform.Visible && version.Visible, "decompile shows the server, platform and version of the build");
        Expect(server.Items.Cast<string>().SequenceEqual(new[] { "global", "global-epic", "global-gpg", "cn", "cn-bilibili" }),
            "the server choice lists every public launcher channel");
        Expect(platform.Items.Cast<string>().SequenceEqual(new[] { "pc", "android" }), "the platform choice lists pc and android");
        Expect(Field<Button>(source, "_check").Visible && Field<Button>(source, "_listVersions").Visible, "decompile offers the missing-file check and the online version list");
        if (AnimeStudio.Endfield.EndfieldGameVersion.Detect(game) is { } detected)
        {
            Expect(version.Text == detected.Version, "the build version is proposed from the game folder");
            Expect(source.Arguments().SequenceEqual(new[] { "--server", "global", "--platform", "pc", "--game-version", detected.Version, "--online-cache", Path.GetFullPath(source.CacheRoot) }),
                "the selected build is passed to decompile-game");
        }
        if (Option(args, "--missing-test-input") is not { } partial)
            return;

        var cacheRoot = Path.Combine(_shots, "missing-files-cache");
        if (Directory.Exists(cacheRoot))
            Directory.Delete(cacheRoot, recursive: true);
        Field<TextBox>(decompile, "_game").Text = partial;
        source.CacheRoot = cacheRoot;
        server.SelectedItem = Option(args, "--missing-test-server") ?? "global";
        platform.SelectedItem = Option(args, "--missing-test-platform") ?? "pc";
        version.Text = Option(args, "--missing-test-version") ?? "1.7.2";
        var plan = Await(source.CheckAsync(), 600_000);
        var label = Field<Label>(source, "_missing");
        Expect(plan is { Available.Count: > 0 } && label.Text.Contains("available online", StringComparison.Ordinal) && Field<Button>(source, "_download").Visible,
            $"the check finds missing chunks the CDN serves and offers the download ({label.Text})");
        Capture(decompile, "decompile-missing-files-offer");
        if (plan is not { Available.Count: > 0 })
            return;

        string? question = null;
        source.Confirm = text => { question = text; return false; };
        Expect(!Await(source.OfferDownloadAsync(), 10_000) && !Directory.Exists(Path.Combine(source.Source!.CacheFolder(cacheRoot), "VFS")),
            "declining the prompt downloads nothing");
        Expect(question != null && question.Contains($"{plan.Available.Count:N0} missing files", StringComparison.Ordinal) &&
               question.Contains(AnimeStudio.Packages.Download.Format.Bytes(plan.AvailableBytes), StringComparison.Ordinal),
            "the prompt states the file count and size before downloading");
        source.Confirm = _ => true;
        Expect(Await(source.OfferDownloadAsync(), 1_800_000), $"the accepted download completes with every file verified ({label.Text})");
        Expect(plan.Available.All(f => new FileInfo(f.Destination).Length == f.Entry.Size) &&
               File.Exists(Path.Combine(plan.CacheFolder, AnimeStudio.Packages.Online.MissingFilesResolver.ReceiptName)),
            "downloads land in the cache with the published sizes and a receipt");
        Expect(!Path.GetFullPath(plan.CacheFolder).StartsWith(Path.GetFullPath(partial), StringComparison.OrdinalIgnoreCase), "the cache is outside the input folder");
        var recheck = Await(source.CheckAsync(), 600_000);
        Expect(recheck is { Available.Count: 0, Unavailable.Count: 0 }, $"after the download nothing is missing ({label.Text})");
        Capture(decompile, "decompile-missing-files-done");

        // Release comparison: adopt the smallest block only the CDN has, then return it and delete its cached chunks.
        var blockFolder = "";
        source.ShowReleaseDialog = dialog =>
        {
            var smallest = source.LastRelease!.Choices.Where(b => b.State == AnimeStudio.Endfield.EndfieldVfsBlockState.ReleaseOnly && b.ReleaseBytes > 0)
                .OrderBy(b => b.ReleaseBytes).First();
            blockFolder = Path.Combine(plan.CacheFolder, "VFS", smallest.HashDirectory);
            dialog.SetChecked(smallest.HashDirectory, true);
            dialog.Show(decompile);
            Pump(500);
            Capture(dialog, "release-check-dialog");
            dialog.Hide();
            return DialogResult.OK;
        };
        var compared = Await(source.CompareReleaseAsync(), 1_800_000);
        Expect(compared is { Choices.Count: > 0 } && compared.Release.Blocks > 0, "the release comparison lists the blocks that differ from the release");
        Expect(compared?.Local.Relation == AnimeStudio.Packages.Online.ReleaseRelation.Unknown, "a folder without a resource index is compared by block metadata");
        var adoptedMetadata = Path.Combine(blockFolder, Path.GetFileName(blockFolder) + ".blc");
        Expect(File.Exists(adoptedMetadata) && Directory.EnumerateFiles(blockFolder, "*.chk").Any(), $"adopting a block downloads its release metadata and chunks ({label.Text})");

        source.ShowReleaseDialog = dialog =>
        {
            Expect(source.LastRelease!.Choices.Single(b => b.HashDirectory == Path.GetFileName(blockFolder)).Adopted, "the comparison marks the adopted block");
            dialog.SetChecked(Path.GetFileName(blockFolder), false);
            dialog.SetPrune(true);
            return DialogResult.OK;
        };
        Await(source.CompareReleaseAsync(), 600_000);
        Expect(!File.Exists(adoptedMetadata) && !Directory.EnumerateFiles(blockFolder, "*.chk").Any(),
            "unchecking returns the block to the local metadata and pruning deletes its cached chunks");
        Expect(Directory.EnumerateFiles(Path.Combine(partial, "VFS"), "*", SearchOption.AllDirectories).Any(), "the input folder is not changed");
    }

    private static T Await<T>(Task<T> task, int timeoutMs)
    {
        WaitFor(() => task.IsCompleted, timeoutMs);
        return task.IsCompletedSuccessfully ? task.Result : default!;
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

    private static void SaveView(AnimeStudio.GUI.Viewer.ViewerTexture? view, string name)
    {
        if (view == null)
            return;
        using var bitmap = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(view.Width, view.Height, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul));
        System.Runtime.InteropServices.Marshal.Copy(view.Rgba, 0, bitmap.GetPixels(), view.Rgba.Length);
        using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(Path.Combine(_shots, name + ".png"), data.ToArray());
    }

    private static int CountDifferent(AnimeStudio.GUI.Viewer.ViewerTexture a, AnimeStudio.GUI.Viewer.ViewerTexture b)
    {
        if (a.Width != b.Width || a.Height != b.Height)
            return int.MaxValue;
        var different = 0;
        for (var i = 0; i < a.Rgba.Length; i += 4)
            if (Math.Abs(a.Rgba[i] - b.Rgba[i]) + Math.Abs(a.Rgba[i + 1] - b.Rgba[i + 1]) + Math.Abs(a.Rgba[i + 2] - b.Rgba[i + 2]) > 30)
                different++;
        return different;
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition)
            Failures.Add("FAILED: " + message);
    }
}

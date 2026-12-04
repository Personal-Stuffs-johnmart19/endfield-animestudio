using System.Drawing.Imaging;
using System.Reflection;
using AnimeStudio.GUI;
using AnimeStudio.GUI.PackageBrowser;
using Newtonsoft.Json.Linq;

// GUI smoke test: opens every Endfield window, lets its start-up work finish, checks the controls a user needs are
// there and working (menu entries, tool help, video list, package tabs), and renders each window to a PNG for review.
//   AnimeStudio.GUI.Tests <screenshot-folder> [--decompile-output DIR] [--game DIR] [--offscreen] [--export-test-video]
//                         [--missing-test-input PARTIAL_VFS_DIR [--missing-test-version 1.7.2] [--missing-test-server global] [--missing-test-platform pc]]
//                         [--server-assets-platform PLATFORM_DIR --server-assets-guides GUIDE_JSON_DIR]
//                         [--placements-test-input GAME_DIR --placements-test-reference CLI_OUTPUT_DIR]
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
            TestDecompileProgress();
            TestExtractionOptions(decompile);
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
            Field<Button>(decompile, "_serverPreset").PerformClick();
            Expect(Field<CheckBox>(decompile, "_serverBlocks").Checked && Field<CheckBox>(decompile, "_vfs").Checked && !Field<CheckBox>(decompile, "_assets").Checked
                && !Field<CheckBox>(decompile, "_flatBuffers").Checked && !Field<CheckBox>(decompile, "_cabmaps").Checked,
                "the server preset selects the server steps and blocks without the bundle export");
            var placements = Field<CheckBox>(decompile, "_placements");
            var selectedSteps = typeof(DecompileGameForm).GetMethod("SelectedSteps", BindingFlags.Instance | BindingFlags.NonPublic)!;
            Expect(placements.Visible && placements.Text.Contains("scene controls", StringComparison.OrdinalIgnoreCase) &&
                placements.Checked && ((List<string>)selectedSteps.Invoke(decompile, null)!).Contains("placements"),
                "the shared placements stage exposes scene controls and is selected by the server preset");
            placements.Checked = false;
            Expect(!((List<string>)selectedSteps.Invoke(decompile, null)!).Contains("placements"),
                "unchecking placements omits the placements step");
            placements.Checked = true;
            foreach (var control in new[] { "_assets", "_cabmaps", "_flatBuffers", "_terrain", "_iv" })
                Field<CheckBox>(decompile, control).Checked = Field<CheckBox>(decompile, control).Enabled;
            Field<CheckBox>(decompile, "_serverBlocks").Checked = false;
            TestGameSource(decompile, args, game);
            Expect(Field<CheckBox>(decompile, "_flatBuffers").Enabled == Field<CheckBox>(decompile, "_json").Enabled,
                "scene and streaming data decoding follows the managed dump's availability");
            var extractionInput = Option(args, "--extract-test-input");
            if (extractionInput != null)
            {
                Field<TextBox>(decompile, "_game").Text = extractionInput;
                var output = Path.Combine(_shots, "selected-vfs");
                Field<TextBox>(decompile, "_output").Text = output;
                foreach (var control in new[] { "_assets", "_cabmaps", "_managed", "_vfs", "_json", "_flatBuffers",
                    "_placements", "_terrain", "_iv", "_ifix", "_story", "_loose", "_unity" })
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
                    Expect(root.GetProperty("selectedSteps").EnumerateArray().Select(s => s.GetString()).SequenceEqual(new[] { "vfs", "index", "release", "report", "resources" }),
                        "the GUI passes only the requested stages");
                }
                Expect(File.Exists(Path.Combine(repository, "test-pc", "export-manifest.json")),
                    "the command uses the custom platform entered in the form");
                Field<TextBox>(decompile, "_repository").Clear();
                Field<CheckBox>(decompile, "_vfs").Checked = false;
                start.PerformClick();
                WaitFor(() => start.Enabled, 60_000);
                var task = AnimeStudio.Endfield.EndfieldDecompileTask.Load(output);
                Expect(task.Steps.SequenceEqual(new[] { "index", "release", "report" }), "the VFS index runs with release identity and reporting");
            }
            if (Option(args, "--placements-test-input") is { } placementsInput)
            {
                Field<TextBox>(decompile, "_game").Text = placementsInput;
                Field<ComboBox>(Field<GameSourcePanel>(decompile, "_source"), "_version").Text = "";
                var output = Path.Combine(_shots, "selected-placements");
                Field<TextBox>(decompile, "_output").Text = output;
                foreach (var control in new[] { "_managed", "_cs", "_isil", "_vfs", "_index", "_json", "_flatBuffers",
                    "_terrain", "_iv", "_ifix", "_story", "_cabmaps", "_assets", "_loose", "_unity", "_resources" })
                    Field<CheckBox>(decompile, control).Checked = false;
                placements.Checked = true;
                var start = Field<Button>(decompile, "_start");
                start.PerformClick();
                var directory = Path.Combine(output, "placements");
                WaitFor(() => start.Enabled && File.Exists(Path.Combine(output, "decompile-report.json")), 180_000);
                var complete = AnimeStudio.Endfield.EndfieldDynamicSceneTrees.HasCompleteOutput(directory);
                Expect(complete,
                    $"the selected GUI placement run publishes tree placements and scene controls ({Field<Label>(decompile, "_status").Text})");
                if (complete)
                    Expect(AnimeStudio.Endfield.EndfieldDecompileTask.Load(output).Steps.SequenceEqual(new[] { "release", "placements", "report" }),
                        "the GUI preserves the selected placements-only task when a game folder is entered");
                if (Option(args, "--placements-test-reference") is { } reference)
                {
                    foreach (var file in new[] { "trees.jsonl", "interactive-state.jsonl", "mission-control.jsonl", "summary.json" })
                    {
                        var actual = Path.Combine(directory, file);
                        var expected = Path.Combine(reference, "placements", file);
                        Expect(File.Exists(actual) && File.Exists(expected) &&
                            File.ReadAllBytes(actual).AsSpan().SequenceEqual(File.ReadAllBytes(expected)),
                            $"{file} matches the CLI placement export");
                    }
                }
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
            if (Option(args, "--viewer-materials") is { } materialFilter)
                foreach (var m in Studio.exportableAssets.Where(a => a.Type == AnimeStudio.ClassIDType.Material && System.Text.RegularExpressions.Regex.IsMatch(a.Text, materialFilter, System.Text.RegularExpressions.RegexOptions.IgnoreCase)).Select(a => a.Asset).OfType<AnimeStudio.Material>())
                {
                    var shaderName = m.m_Shader.TryGet(out var sh) ? sh.m_ParsedForm?.m_Name ?? sh.m_Name : "?";
                    Console.WriteLine($"mat {m.m_Name} shader={shaderName} keywords={string.Join(" ", m.m_ValidKeywords ?? Array.Empty<string>())}");
                    foreach (var te in m.m_SavedProperties.m_TexEnvs) Console.WriteLine($"mat   tex {te.Key} = {(te.Value.m_Texture.TryGet(out var tx) ? tx.m_Name : "-")} scale {te.Value.m_Scale.X:0.##},{te.Value.m_Scale.Y:0.##} offset {te.Value.m_Offset.X:0.##},{te.Value.m_Offset.Y:0.##}");
                    foreach (var c in m.m_SavedProperties.m_Colors) Console.WriteLine($"mat   color {c.Key} = {c.Value.R:0.##},{c.Value.G:0.##},{c.Value.B:0.##},{c.Value.A:0.##}");
                    Console.WriteLine("mat   floats " + string.Join(" ", m.m_SavedProperties.m_Floats.Select(f => $"{f.Key}={f.Value:0.##}")));
                }
            AnimeStudio.GUI.Viewer.ViewerContent? content = null;
            AssetItem? character = null;
            var preferred = Option(args, "--viewer-character");
            foreach (var candidate in characters.OrderBy(c => preferred != null && c.Text.Contains(preferred, StringComparison.OrdinalIgnoreCase) ? 0 : 1))
                if (candidate.Asset is AnimeStudio.Animator { m_Avatar.IsNull: false } && MainForm.LoadForViewer(candidate) is { Animations.Count: > 0, Scene.Meshes.Count: > 0 } found)
                {
                    (content, character) = (found, candidate);
                    break;
                }
            Expect(content != null, $"a character with meshes has animations ({characters.Count} rigged characters in the chunk)");
            if (content != null && character != null)
            {
                if (Option(args, "--viewer-materials") != null && content.LoadAnimation?.Invoke(0) is { } matModel)
                    foreach (var mm in matModel.MaterialList.Where(x => System.Text.RegularExpressions.Regex.IsMatch(x.Name, "eye|brow|face", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
                        Console.WriteLine($"imported {mm.Name}: " + string.Join(", ", mm.Textures.Select(x => $"{x.Name}->{x.Dest} bytes={AnimeStudio.ImportedHelpers.FindTexture(x.Name, matModel.TextureList)?.Data?.Length}")));
                if (Option(args, "--viewer-materials") != null)
                    foreach (var tex in content.Scene!.Textures.Where(x => System.Text.RegularExpressions.Regex.IsMatch(x.Name, "eye", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
                        SaveView(tex, "texture-" + Path.GetFileNameWithoutExtension(tex.Name));
                if (Option(args, "--viewer-materials") != null)
                    foreach (var tx in Studio.exportableAssets.Where(x => x.Type == AnimeStudio.ClassIDType.Texture2D && System.Text.RegularExpressions.Regex.IsMatch(x.Text, "ikut_eye|eyeshadow_01")).Select(x => (x, x.Asset as AnimeStudio.Texture2D)))
                        Console.WriteLine($"tex2d {tx.x.Text} {tx.Item2?.m_Width}x{tx.Item2?.m_Height} {tx.Item2?.m_TextureFormat} mips={tx.Item2?.m_MipCount} file={tx.x.SourceFile?.fileName} path={tx.x.m_PathID}");
                realViewer.Display(content);
                Application.DoEvents();
                var rest = realViewer.CaptureView();
                SaveView(rest, "viewer-character-rest");
                SaveView(realViewer.CaptureHead(0), "viewer-character-head-front");
                SaveView(realViewer.CaptureHead(MathF.PI), "viewer-character-head-back");
                if (Option(args, "--viewer-diagnose") != null && content.LoadAnimation?.Invoke(0) is { } diagModel)
                {
                    // Skinning with no tracks must reproduce the bind pose drawn from the frames.
                    var still = AnimeStudio.GUI.Viewer.ViewerScene.FromImported("still", diagModel);
                    var skinned = AnimeStudio.GUI.Viewer.ViewerScene.FromImported("skinned", diagModel);
                    var empty = new AnimeStudio.ImportedKeyframedAnimation { Name = "empty", TrackList = new List<AnimeStudio.ImportedAnimationKeyframedTrack>() };
                    new AnimeStudio.GUI.Viewer.ViewerAnimator(diagModel, skinned, empty) { SkinOnCpu = true }.Apply(0);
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
                var wantedClip = Option(args, "--viewer-clip");
                if (Option(args, "--viewer-diagnose") != null) Console.WriteLine("diag clips " + string.Join(" ", content.Animations));
                var wantedIndex = wantedClip == null ? -1 : content.Animations.Select((n, i) => (n, i)).Where(x => System.Text.RegularExpressions.Regex.IsMatch(x.n, wantedClip, System.Text.RegularExpressions.RegexOptions.IgnoreCase)).Select(x => x.i).DefaultIfEmpty(-1).First();
                if (wantedIndex >= 0) { realViewer.PlayAnimation(wantedIndex); played = wantedIndex; }
                else
                for (var i = 0; i < Math.Min(content.Animations.Count, 40); i++)
                {
                    realViewer.PlayAnimation(i);
                    if (realViewer.Animator is { AnimatedFrames: > 0, Duration: > 0.1f } playing && (playing.HumanBones > 0 || Option(args, "--viewer-diagnose") == null && i == Math.Min(content.Animations.Count, 40) - 1))
                    {
                        played = i;
                        break;
                    }
                }
                if (Option(args, "--viewer-diagnose") != null)
                {
                    var clipAsset = Studio.exportableAssets.FirstOrDefault(a => a.Type == AnimeStudio.ClassIDType.AnimationClip && a.Text == content.Animations[played])?.Asset as AnimeStudio.AnimationClip;
                    var bindings = clipAsset?.m_MuscleClip?.m_Clip is { } muscle ? (clipAsset.m_ClipBindingConstant ?? muscle.ConvertValueArrayToGenericBinding()).genericBindings : null;
                    if (clipAsset?.m_AclCompressedBuffer is { } acl && clipAsset.m_ClipBindingConstant is { } bc) { var cs = new HashSet<int>((acl.m_ConstantIndexs ?? Array.Empty<ushort>()).Select(i => (int)i)); var ds = new HashSet<int>((acl.m_DefaultIndexs ?? Array.Empty<ushort>()).Select(i => (int)i)); Console.WriteLine($"diag acl tracks {acl.OutputTrackCount} floats {acl.FloatCurveCount} constants {cs.Count} ({acl.m_ConstantValues?.Length} values) defaults {ds.Count} deltas {clipAsset.m_MuscleClip.m_ValueArrayDelta?.Count}"); Console.WriteLine("diag bindings " + string.Join(" ", bc.genericBindings.Select((b, i) => (b, i)).Where(x => x.b.typeID != AnimeStudio.ClassIDType.Transform).Select(x => (x.b, x.i)).Select(((AnimeStudio.GenericBinding b, int i) x) => { var (b, i) = x; return $"{i}:{(b.typeID == AnimeStudio.ClassIDType.Transform ? "T" + b.attribute : b.typeID == AnimeStudio.ClassIDType.Animator ? (b.path == 0 ? "H" : "A") + b.attribute : b.typeID.ToString())}{(cs.Contains(i) ? "c" : ds.Contains(i) ? "d" : "")}"; }).Take(200))); }
                    if (clipAsset?.m_MuscleClip?.m_ValueArrayDelta is { } deltas && clipAsset.m_ClipBindingConstant is { } bc2) { var hOffset = bc2.genericBindings.TakeWhile(b => b.typeID == AnimeStudio.ClassIDType.Transform).Sum(b => b.attribute == 2 ? 4 : 3); Console.WriteLine($"diag deltas H from {hOffset}: " + string.Join(" ", Enumerable.Range(0, 143).Where(i => hOffset + i < deltas.Count).Select(i => $"{i}={deltas[hOffset + i].m_Start:0.00}"))); }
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
                }                if (Option(args, "--viewer-diagnose") != null && content.Avatar is { } diagAvatar && content.LoadAnimation?.Invoke(played) is { } humanModel)
                {
                    Console.WriteLine($"diag root frame {humanModel.RootFrame?.Name}, children {string.Join(",", Enumerable.Range(0, humanModel.RootFrame?.Count ?? 0).Select(i => humanModel.RootFrame![i].Name).Take(6))}");
                    foreach (var path in new AnimeStudio.GUI.Viewer.ViewerHumanoid(diagAvatar).BonePaths.Take(6))
                        Console.WriteLine($"diag human path '{path}' found={humanModel.RootFrame?.FindFrameByPath(path) != null}");
                    var human = diagAvatar.m_Avatar.m_Human; var hips = human.m_HumanBoneIndex[0]; var g = OpenTK.Mathematics.Quaternion.Identity;
                    for (var n = hips; n >= 0; n = human.m_Skeleton.m_Node[n].m_ParentId) { var q = human.m_SkeletonPose.m_X[n].q; g = new OpenTK.Mathematics.Quaternion(q.X, q.Y, q.Z, q.W) * g; Console.WriteLine($"diag chain node {n} local q {q.X:0.000},{q.Y:0.000},{q.Z:0.000},{q.W:0.000} t {human.m_SkeletonPose.m_X[n].t.X:0.000},{human.m_SkeletonPose.m_X[n].t.Y:0.000},{human.m_SkeletonPose.m_X[n].t.Z:0.000}"); }
                    Console.WriteLine($"diag hips node {hips} rest global {g}; RootX q {human.m_RootX.q.X:0.000},{human.m_RootX.q.Y:0.000},{human.m_RootX.q.Z:0.000},{human.m_RootX.q.W:0.000} t {human.m_RootX.t.X:0.000},{human.m_RootX.t.Y:0.000},{human.m_RootX.t.Z:0.000} scale {human.m_Scale}");
                    var hipsAxes = human.m_Skeleton.m_Node[hips].m_AxesId; Console.WriteLine($"diag hips axes {hipsAxes}");
                    var clip = humanModel.AnimationList[0]; foreach (var k in new uint[] { 7, 8, 9, 10, 11, 12, 13 }) Console.WriteLine($"diag root curve {k}: {(clip.HumanCurves.TryGetValue(k, out var c) ? c[0].value.ToString("0.000") : "none")}");
                    for (var bone = 0; bone < Math.Min(human.m_HumanBoneIndex.Length, 22); bone++) { var node = human.m_HumanBoneIndex[bone]; if (node < 0) continue; var ax = human.m_Skeleton.m_Node[node].m_AxesId; if (ax < 0) continue; var z = AnimeStudio.GUI.Viewer.ViewerHumanoid.AxesToQuaternion(human.m_Skeleton.m_AxesArray[ax], OpenTK.Mathematics.Vector3.Zero); var r = human.m_SkeletonPose.m_X[node].q; var dot = Math.Abs(z.X * r.X + z.Y * r.Y + z.Z * r.Z + z.W * r.W); var lim = human.m_Skeleton.m_AxesArray[ax].m_Limit; Console.WriteLine($"diag axes bone {bone} node {node}: |zero.rest| {dot:0.000} min {Fmt(lim.m_Min)} max {Fmt(lim.m_Max)} sgn {Fmt(human.m_Skeleton.m_AxesArray[ax].m_Sgn)} muscles z {(humanModel.AnimationList[0].HumanCurves.TryGetValue((uint)(42 + new[] { -1, 21, 29, 24, 32 }[Math.Min(bone, 4)]), out var mc) ? string.Join(" ", mc.Where((_, i) => i % 6 == 0).Select(k => k.value.ToString("0.00"))) : "-")} len {human.m_Skeleton.m_AxesArray[ax].m_Length}"); }
                    Console.WriteLine("diag curves " + string.Join(" ", humanModel.AnimationList[0].HumanCurves.OrderBy(c => c.Key).Select(c => $"{c.Key}={c.Value.Average(k => k.value):0.00}")));
                    for (var bone = 1; bone < Math.Min(human.m_HumanBoneIndex.Length, 25); bone++) { var node = human.m_HumanBoneIndex[bone]; if (node < 0) continue; var ax = human.m_Skeleton.m_Node[node].m_AxesId; if (ax < 0) continue; var r = human.m_SkeletonPose.m_X[node].q; var m = AnimeStudio.GUI.Viewer.ViewerHumanoid.QuaternionToAxes(human.m_Skeleton.m_AxesArray[ax], new OpenTK.Mathematics.Quaternion(r.X, r.Y, r.Z, r.W)); Console.WriteLine($"diag tpose bone {bone}: x {m.X:0.00} y {m.Y:0.00} z {m.Z:0.00}"); }
                    var someFrame = humanModel.MeshList.SelectMany(m => m.BoneList).Select(b => b.Path).FirstOrDefault(x => x.Contains("Pelvis") || x.Contains("Spine"));
                    Console.WriteLine($"diag bone path sample {someFrame}");
                }
                var animator = realViewer.Animator;
                Expect(animator != null && animator.Duration > 0 && animator.AnimatedFrames > 0,
                    $"{character.Text} plays {content.Animations[played]} ({animator?.AnimatedFrames} bones, {animator?.HumanBones} humanoid, {animator?.Duration:0.00} s, {animator?.SkinnedMeshes} skinned meshes)");
                var poseClock = System.Diagnostics.Stopwatch.StartNew();
                for (var f = 0; f < 60; f++) { realViewer.Pose(f / 30f); realViewer.Refresh(); }
                Console.WriteLine($"Viewer frame time: {poseClock.Elapsed.TotalMilliseconds / 60:0.0} ms per posed and drawn frame");
                var applyClock = System.Diagnostics.Stopwatch.StartNew(); for (var f = 0; f < 60; f++) realViewer.Animator?.Apply(f / 30f); Console.WriteLine($"Viewer pose time: {applyClock.Elapsed.TotalMilliseconds / 60:0.0} ms per pose"); Console.WriteLine($"Viewer draw time: {realViewer.MeasureDraw(60):0.0} ms per frame on {realViewer.GpuName}");
                realViewer.Pose((animator?.Duration ?? 0) * 0.5f);
                var moving = realViewer.CaptureView();
                SaveView(moving, "viewer-character-animated");
                Expect(rest != null && moving != null && CountDifferent(rest, moving) > 500, "the animated pose renders differently from the bind pose");
                Console.WriteLine($"Viewer real-data check: {character.Text} with {content.Scene!.Meshes.Count} meshes and {content.Animations.Count} animations; played {content.Animations[played]} ({animator?.AnimatedFrames} bones, {animator?.HumanBones} humanoid bones, {animator?.SkinnedMeshes} skinned meshes, {animator?.Duration:0.00} s).");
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

        using (var serverAssets = new ServerAssetsForm(null))
        {
            Show(serverAssets, "export-server-assets", 400);
            var platform = Path.Combine(_shots, "server-assets-platform");
            var server = Path.Combine(_shots, "server-assets-server");
            Directory.CreateDirectory(Path.Combine(platform, "files", "Table", "Table"));
            Directory.CreateDirectory(Path.Combine(platform, "tables", "schemas"));
            File.WriteAllText(Path.Combine(platform, "files", "Table", "Table", "StageTable.json"), "{\"7\": {\"stage\": 7}}");
            File.WriteAllText(Path.Combine(platform, "tables", "schemas", "StageTable.json"),
                "{\"root\": {\"type\": \"map\", \"key\": \"int\", \"value\": \"Stage\"}, \"beans\": [{\"name\": \"Stage\", \"fields\": [{\"name\": \"stage\", \"type\": \"int\"}]}]}");
            var gameplayConfig = Path.Combine(platform, "files", "JsonData", "Data", "Json", "GameplayConfig");
            Directory.CreateDirectory(gameplayConfig);
            File.WriteAllText(Path.Combine(gameplayConfig, "NpcProxyTable.json"), """{"dataTable":{}}""");
            File.WriteAllText(Path.Combine(gameplayConfig, "DialogIdTable.json"), """{"dialogStrToNum":[],"dialogOptionStrToNum":[],"dialogBriefInfo":[]}""");
            var storySource = Path.Combine(platform, "story");
            Directory.CreateDirectory(storySource);
            File.WriteAllText(Path.Combine(storySource, "dialogue-graphs.jsonl"), "");
            File.WriteAllText(Path.Combine(gameplayConfig, "NpcProxyExDataTable.json"), """
                {"proxyNumId2Str":{"5":"simple_proxy"},"proxyInfoData":{"simple_proxy":{"npcId":"npc","mapId":"map","npcProxyType":0}},
                 "data":{"simple_proxy":[]}}
                """);
            var missions = Path.Combine(platform, "files", "JsonData", "Data", "Json", "MissionRuntimeAsset");
            Directory.CreateDirectory(missions);
            File.WriteAllText(Path.Combine(missions, "x1m1.json"), """
                {"missionId":"x1m1","clientActionMapKey":[{"questId":"x1m1_q#1","action":1}],"clientActionMapValue":[5],
                 "questDic":{"x1m1_q#1":{}}, "actionMapRaw":{"dataMap":{"actionList":[{"_ID":5,
                 "$type":"Beyond.Gameplay.Actions.ManuallyAcceptClientGuideGroup, Gameplay.Beyond","_groupId":{"constValue":"guide_fixture"}}]}}}
                """);
            var scripts = Path.Combine(platform, "files", "JsonData", "Data", "Json", "LevelScriptData", "map01");
            Directory.CreateDirectory(scripts);
            File.WriteAllText(Path.Combine(scripts, "100010002.json"), """
                {"scriptId":100010002,"triggerVolumes":[[80001,{"slotId":80001,"triggerCountLimit":1}]]}
                """);
            var tableSource = Path.Combine(platform, "files", "Table", "Table");
            File.WriteAllText(Path.Combine(tableSource, "SNSConst.json"), """{"snsDialogStartContentId":1}""");
            File.WriteAllText(Path.Combine(tableSource, "StrIdNumTable.json"), """{"sns_dialog_option_id":{"dic":{}}}""");
            foreach (var name in new[] { "SNSDialogOptionTable", "SNSChatTable", "SNSDialogValidMapTable", "SNSDialogTable", "SkipChapterTable", "ActivityTable",
                "ActivitySkipChapterTable", "TimeRangeTable", "SkipChapterFactoryTable", "SkipChapterFactoryBuildingTable", "EquipTable", "SubmitItem" })
                File.WriteAllText(Path.Combine(tableSource, name + ".json"), "{}");
            Directory.CreateDirectory(server);
            Field<TextBox>(serverAssets, "_source").Text = platform;
            Field<TextBox>(serverAssets, "_server").Text = server;
            Field<TextBox>(serverAssets, "_tables").Text = "StageTable";
            Field<TextBox>(serverAssets, "_configs").Text =
                "NpcProxyDefinitions, MissionGuideBindings, LevelScriptVolumes, SnsDialogGraph, ChapterSkipRoutes, DialogContracts, " +
                "EquipmentTurnInRoutes, QuestGuideRoutes, QuestArrivals, ValleyPacPlacement, ValleyRelayTutorial, RefiningTutorial, RefiningPlacement, " +
                "RefiningProduction, ValleyBppcGate, ValleyBppcArrival, ValleyBppcInvestigation, ValleyBppcCombat, ValleyBppcCrew, ValleyMaymay, ValleySemyon, " +
                "ValleyAndreHandoff, ValleyQinHandoff, ValleyCommRepair, ValleyCommFinale, ValleyBridgeEncounter, ValleyBridgeAftermath, ValleyBridgeWave, ValleyBridgeReturn, ValleyBridgeInspection, ValleyBridgePower";
            var guideAssets = Path.Combine(_shots, "converted guide assets");
            Directory.CreateDirectory(guideAssets);
            var guideField = Field<TextBox>(serverAssets, "_guideAssets");
            Expect(guideField.Visible && guideField.Enabled, "the server assets window provides a guide input folder");
            guideField.Text = guideAssets;
            var start = Field<Button>(serverAssets, "_start");
            start.PerformClick();
            WaitFor(() => start.Enabled, 120_000);
            var written = Path.Combine(server, "assets", "tables", "StageTable.json");
            Expect(File.Exists(written) && File.ReadAllText(written).Contains("\"Key\": 7", StringComparison.Ordinal),
                "the server assets window writes a requested table in the server layout");
            var writtenConfig = Path.Combine(server, "assets", "configs", "NpcProxyDefinitions.json");
            Expect(File.Exists(writtenConfig) && File.ReadAllText(writtenConfig).Contains(""" "proxyNumId": 5 """.Trim(), StringComparison.Ordinal),
                "the server assets window exports the NPC proxy recipe to the selected folder");
            var writtenRefining = Path.Combine(server, "assets", "configs", "RefiningTutorial.json");
            var refiningConfig = File.Exists(writtenRefining) ? File.ReadAllText(writtenRefining) : "";
            Expect(refiningConfig.Contains("\"tutorial\": null", StringComparison.Ordinal) &&
                !refiningConfig.Contains("\"returnRoute\"", StringComparison.Ordinal) &&
                !refiningConfig.Contains("\"origocrustTurnIn\"", StringComparison.Ordinal) &&
                !refiningConfig.Contains("\"directorMessage\"", StringComparison.Ordinal),
                "the server assets window exports empty Refining Unit bindings for a fixture without the Valley mission");
            var writtenPlacement = Path.Combine(server, "assets", "configs", "RefiningPlacement.json");
            var placementConfig = File.Exists(writtenPlacement) ? File.ReadAllText(writtenPlacement) : "";
            Expect(placementConfig.Contains("\"placement\": null", StringComparison.Ordinal) &&
                !placementConfig.Contains("\"mining\"", StringComparison.Ordinal) && !placementConfig.Contains("\"grinder\"", StringComparison.Ordinal),
                "the server assets window exports empty Refining Unit bindings for a fixture without the Valley mission");
            var writtenProduction = Path.Combine(server, "assets", "configs", "RefiningProduction.json");
            var productionConfig = File.Exists(writtenProduction) ? File.ReadAllText(writtenProduction) : "";
            Expect(productionConfig.Contains("\"production\": null", StringComparison.Ordinal) && !productionConfig.Contains("\"grinder\"", StringComparison.Ordinal),
                "the server assets window omits Shredding Unit production when the fixture has no Valley mission");
            var writtenGate = Path.Combine(server, "assets", "configs", "ValleyBppcGate.json");
            Expect(File.Exists(writtenGate) && File.ReadAllText(writtenGate).Contains("\"gate\": null", StringComparison.Ordinal),
                "the server assets window exports the Valley BPPC gate binding to the selected folder");
            var writtenArrival = Path.Combine(server, "assets", "configs", "ValleyBppcArrival.json");
            Expect(File.Exists(writtenArrival) && File.ReadAllText(writtenArrival).Contains("\"arrival\": null", StringComparison.Ordinal),
                "the server assets window exports the BPPC arrival binding to the selected folder");
            var writtenInvestigation = Path.Combine(server, "assets", "configs", "ValleyBppcInvestigation.json");
            Expect(File.Exists(writtenInvestigation) && File.ReadAllText(writtenInvestigation).Contains("\"investigation\": null", StringComparison.Ordinal),
                "the server assets window exports the BPPC investigation binding to the selected folder");
            var writtenCombat = Path.Combine(server, "assets", "configs", "ValleyBppcCombat.json");
            Expect(File.Exists(writtenCombat) && File.ReadAllText(writtenCombat).Contains("\"combat\": null", StringComparison.Ordinal),
                "the server assets window exports the BPPC Landbreaker wave binding to the selected folder");
            var writtenCrew = Path.Combine(server, "assets", "configs", "ValleyBppcCrew.json");
            var crewConfig = File.Exists(writtenCrew) ? File.ReadAllText(writtenCrew) : "";
            Expect(crewConfig.Contains("\"crew\": null", StringComparison.Ordinal) && crewConfig.Contains("\"repair\": null", StringComparison.Ordinal) &&
                !crewConfig.Contains("\"exitObjectives\"", StringComparison.Ordinal) && !crewConfig.Contains("\"exit\"", StringComparison.Ordinal),
                "the server assets window exports empty BPPC crew bindings for a fixture without the Valley mission");
            var maymayPath = Path.Combine(server, "assets", "configs", "ValleyMaymay.json");
            Expect(File.Exists(maymayPath) && JObject.Parse(File.ReadAllText(maymayPath))["route"]?.Type == JTokenType.Null,
                "the server assets window writes an empty Maymay route for a fixture without the Valley mission");
            var semyonPath = Path.Combine(server, "assets", "configs", "ValleySemyon.json");
            Expect(File.Exists(semyonPath) && JObject.Parse(File.ReadAllText(semyonPath))["route"]?.Type == JTokenType.Null,
                "the server assets window writes an empty Semyon route for a fixture without the Valley mission");
            var andrePath = Path.Combine(server, "assets", "configs", "ValleyAndreHandoff.json");
            Expect(File.Exists(andrePath) && JObject.Parse(File.ReadAllText(andrePath))["route"]?.Type == JTokenType.Null,
                "the server assets window writes an empty Andre handoff for a fixture without the Valley mission");
            var qinPath = Path.Combine(server, "assets", "configs", "ValleyQinHandoff.json");
            Expect(File.Exists(qinPath) && JObject.Parse(File.ReadAllText(qinPath))["route"]?.Type == JTokenType.Null,
                "the server assets window writes an empty Qin handoff for a fixture without the Valley mission");
            var repairPath = Path.Combine(server, "assets", "configs", "ValleyCommRepair.json");
            Expect(File.Exists(repairPath) && JObject.Parse(File.ReadAllText(repairPath))["route"]?.Type == JTokenType.Null,
                "the server assets window writes an empty repair route for a fixture without the Valley mission");
            var finalePath = Path.Combine(server, "assets", "configs", "ValleyCommFinale.json");
            Expect(File.Exists(finalePath) && JObject.Parse(File.ReadAllText(finalePath))["route"]?.Type == JTokenType.Null,
                "the server assets window writes an empty finale route for a fixture without the Valley mission");
            var bridgePath = Path.Combine(server, "assets", "configs", "ValleyBridgeEncounter.json");
            Expect(File.Exists(bridgePath) && JObject.Parse(File.ReadAllText(bridgePath))["route"]?.Type == JTokenType.Null,
                "the server assets window leaves the bridge route empty for a source without its mission");
            var aftermathPath = Path.Combine(server, "assets", "configs", "ValleyBridgeAftermath.json");
            Expect(File.Exists(aftermathPath) && JObject.Parse(File.ReadAllText(aftermathPath))["route"]?.Type == JTokenType.Null,
                "the server assets window leaves the bridge aftermath empty without its quest");
            var wavePath = Path.Combine(server, "assets", "configs", "ValleyBridgeWave.json");
            Expect(File.Exists(wavePath) && JObject.Parse(File.ReadAllText(wavePath))["route"]?.Type == JTokenType.Null,
                "the server assets window leaves the bridge wave empty without its quest");
            var bridgeReturnPath = Path.Combine(server, "assets", "configs", "ValleyBridgeReturn.json");
            Expect(File.Exists(bridgeReturnPath) && JObject.Parse(File.ReadAllText(bridgeReturnPath))["route"]?.Type == JTokenType.Null,
                "the server assets window leaves the bridge return empty without its quest");
            var inspectionPath = Path.Combine(server, "assets", "configs", "ValleyBridgeInspection.json");
            Expect(File.Exists(inspectionPath) && JObject.Parse(File.ReadAllText(inspectionPath))["route"]?.Type == JTokenType.Null,
                "the server assets window leaves the bridge inspection empty without its quest");
            var bridgePowerPath = Path.Combine(server, "assets", "configs", "ValleyBridgePower.json");
            Expect(File.Exists(bridgePowerPath) && JObject.Parse(File.ReadAllText(bridgePowerPath))["route"]?.Type == JTokenType.Null,
                "the server assets window leaves bridge power empty without its quests");
            var writtenGuides = Path.Combine(server, "assets", "configs", "MissionGuideBindings.json");
            Expect(File.Exists(writtenGuides) && File.ReadAllText(writtenGuides).Contains("guide_fixture", StringComparison.Ordinal),
                "the server assets window exports the mission guide recipe to the selected folder");
            var writtenVolumes = Path.Combine(server, "assets", "configs", "LevelScriptVolumes.json");
            Expect(File.Exists(writtenVolumes) && File.ReadAllText(writtenVolumes).Contains("80001", StringComparison.Ordinal),
                "the server assets window exports authored trigger-volume slots to the selected folder");
            var writtenSns = Path.Combine(server, "assets", "configs", "SnsDialogGraph.json");
            Expect(File.Exists(writtenSns) && File.ReadAllText(writtenSns).Contains("startContentId", StringComparison.Ordinal),
                "the server assets window exports the SNS graph to the selected folder");
            Expect(File.Exists(Path.Combine(server, "assets", "configs", "ChapterSkipRoutes.json")),
                "the server assets window exports chapter skip rules to the selected folder");
            Expect(File.Exists(Path.Combine(server, "assets", "configs", "DialogContracts.json")),
                "the server assets window exports dialogue contracts to the selected folder");
            Expect(File.Exists(Path.Combine(server, "assets", "configs", "EquipmentTurnInRoutes.json")),
                "the server assets window exports equipment hand-in routes to the selected folder");
            Expect(File.Exists(Path.Combine(server, "assets", "configs", "QuestGuideRoutes.json")),
                "the server assets window exports the supported quest guide routes to the selected folder");
            Expect(File.Exists(Path.Combine(server, "assets", "configs", "QuestArrivals.json")),
                "the server assets window exports mission arrival routes to the selected folder");
            Expect(File.Exists(Path.Combine(server, "assets", "configs", "ValleyPacPlacement.json")),
                "the server assets window exports the Valley PAC recipe to the selected folder");
            Expect(File.Exists(Path.Combine(server, "assets", "configs", "ValleyRelayTutorial.json")),
                "the server assets window exports the Valley transmission tutorial to the selected folder");
            Capture(serverAssets, "export-server-assets-done");

            if (Option(args, "--server-assets-platform") is { } mounted)
            {
                var mountedServer = Path.Combine(_shots, "server-assets-mounted");
                Directory.CreateDirectory(mountedServer);
                Field<TextBox>(serverAssets, "_source").Text = mounted;
                Field<TextBox>(serverAssets, "_server").Text = mountedServer;
                Field<TextBox>(serverAssets, "_tables").Text = "FactoryItemTable";
                Field<TextBox>(serverAssets, "_configs").Text =
                    "QuestGuideRoutes, RefiningProduction, QuestArrivals, MissionDefinitions, ValleyMaymay, ValleySemyon, ValleyAndreHandoff, ValleyQinHandoff, ValleyCommRepair, ValleyCommFinale, ValleyBridgeEncounter, ValleyBridgeAftermath, ValleyBridgeWave, ValleyBridgeReturn, ValleyBridgeInspection, ValleyBridgePower, ValleyPassEntry, ValleyPassRoad, ValleyCampBriefing, ValleySubPac, ValleyResourceDungeon, FactoryLiquidBodies";
                Field<CheckBox>(serverAssets, "_declared").Checked = false;
                guideField.Text = Option(args, "--server-assets-guides") ?? "";
                start.PerformClick();
                WaitFor(() => start.Enabled, 120_000);
                var dir = Path.Combine(mountedServer, "assets", "configs");
                var routes = ReadConfig("QuestGuideRoutes")["routes"];
                var pools = (JArray)ReadConfig("FactoryLiquidBodies")["bodies"]!;
                var finitePool = pools.Single(row => (ulong?)row["id"] == 32000020001);
                var infinitePool = pools.Single(row => (ulong?)row["id"] == 22800680001);
                Expect((bool?)finitePool["isInfinite"] == false && (int?)finitePool["amountCurrent"] == 250 &&
                    (int?)finitePool["amountMax"] == 500 && (int?)finitePool["mapId"] == 318 &&
                    (bool?)infinitePool["isInfinite"] == true && (int?)infinitePool["mapId"] == 85 &&
                    (string?)infinitePool["liquidId"] == "item_liquid_acid" && (string?)infinitePool["chapterId"] == "domain_2",
                    "the mounted GUI preserves a finite tutorial reservoir and an infinite Wuling acid source");
                var factoryItems = JArray.Parse(File.ReadAllText(Path.Combine(mountedServer, "assets", "tables", "FactoryItemTable.json")));
                var originium = factoryItems.Single(row => (string?)row["Key"] == "item_originium_ore")["Value"];
                Expect((bool?)originium?["showInUnloader"] == true && (int?)originium["phaseType"] == 1,
                    "the mounted GUI exports the source table that makes the tutorial ore selectable");
                var loader = routes?["guide_group_loader_e1m6"];
                Expect((string?)loader?["questId"] == "e1m6_q#5d1" && (string?)loader["predecessor"] == "e1m6_q#5" &&
                    (string?)loader["conditionId"] == "d7c69549" && (string?)loader["levelId"] == "map01_lv002" &&
                    (bool?)loader["keyStep"] == true && (string?)loader["selectorItemId"] == "item_originium_ore",
                    "the mounted GUI preserves the Loader guide and its authored Originium Ore key step");
                var route = routes?["guide_group_open_grinder"];
                var production = ReadConfig("RefiningProduction");
                Expect((string?)route?["conditionId"] == "807c2315" && (bool?)route["keyStep"] == false && (string?)route["closeMissionId"] == "e1m3",
                    "the mounted server-assets GUI writes the Shredding Unit guide's authored objective and close rule");
                Expect((string?)production["grinder"]?["recipe"]?["formulaId"] == "grinder_originium_powder_1" &&
                    (int?)production["grinder"]?["ownedGoal"]?["count"] == 10 && production["production"]?["recipes"] is JArray { Count: > 0 },
                    "the mounted server-assets GUI exports Shredding Unit production and preserves Refining Unit recipes");
                var maymay = ReadConfig("ValleyMaymay")["route"];
                var arrivals = ReadConfig("QuestArrivals")["routes"];
                var pass = ReadConfig("ValleyPassEntry")["route"];
                Expect((string?)pass?["previousMissionId"] == "e1m4" && (int?)pass["sourceScene"] == 21 &&
                    (int?)pass["destinationScene"] == 2 && (int?)pass["gridSide"] == 16 && pass["levelIds"] is JArray { Count: 256 } &&
                    (ulong?)pass["scriptId"] == 200010009 && (int?)pass["volumeSlot"] == 80001 && (float?)pass["volumeYaw"] == 324.0976f &&
                    pass["volumeHalf"]?.Values<float>().SequenceEqual(new[] { 11.5f, 5f, 5f }) == true && (float?)pass["activationRadius"] == 58f &&
                    (string?)pass["callbackEvent"] == "#8e52d936" && (int?)pass["dialogId"] == 154 &&
                    pass["dialogFinishIds"]?.Values<int>().SequenceEqual(new[] { 0 }) == true &&
                    pass["dialogOptionPaths"] is JArray { Count: 2 } passOptions &&
                    passOptions[0].Values<int>().SequenceEqual(new[] { 115, 3470 }) && passOptions[1].Values<int>().SequenceEqual(new[] { 88, 3470 }),
                    "the mounted server-assets GUI keeps the Valley Pass boundary, leader box, dialogue branches and callback");
                Expect((int?)arrivals?["e1m5_q#1"]?["sceneId"] == 21 && arrivals["e1m5_q#2"] == null &&
                    (int?)arrivals["e1m5_q#3"]?["sceneId"] == 2 && (int?)arrivals["e1m5_q#4"]?["sceneId"] == 2 &&
                    (int?)arrivals["e1m5_q#4d5"]?["sceneId"] == 2 && (float?)arrivals["e1m5_q#4d5"]?["bounds"]?["orientedBox"]?["yaw"] == 359.799683f,
                    "the mounted server-assets GUI keeps the separate Valley Pass move zones in their respective scenes");
                var passRoad = ReadConfig("ValleyPassRoad")["route"];
                var roadApproach = passRoad?["approach"];
                var roadFlight = roadApproach?["teleport"];
                var roadFight = passRoad?["encounter"];
                var roadAftermath = passRoad?["aftermath"];
                var passQuests = ReadConfig("MissionDefinitions")["missions"]?["e1m5"]?["quests"];
                var roadFightQuest = passQuests?.Single(row => (string?)row["id"] == "e1m5_q#6");
                Expect((ulong?)roadApproach?["scriptId"] == 200010013 && (int?)roadApproach["dialogId"] == 275 &&
                    (string?)roadApproach["callbackEvent"] == "#4032b11d" && roadApproach["dialogOptionPaths"]?[0] is JArray { Count: 0 } &&
                    (string?)roadFlight?["validationId"] == "TpForLs_200010013_d8ac1951" && (int?)roadFlight["reason"] == 1002 &&
                    roadFlight["position"]?.Values<float>().SequenceEqual(new[] { -604.7f, 126.9609f, 15.3f }) == true,
                    "the mounted server-assets GUI keeps the option-free road cinematic and its validated reason-1002 flight");
                Expect((long?)roadFightQuest?["objectives"]?[0]?["target"] == 4 && (int?)roadFight?["comparator"] == 3 && (int?)roadFight["target"] == 4 &&
                    roadFight["enemies"] is JArray roadEnemies && roadEnemies.Select(enemy => (ulong)enemy["logicId"]!).SequenceEqual(
                        new ulong[] { 200001258, 200001627, 200001554, 200001557 }) &&
                    roadEnemies.Select(enemy => (int)enemy["level"]!).SequenceEqual(new[] { 12, 12, 12, 13 }),
                    "the mounted server-assets GUI keeps the four authored enemy placements and the mission kill target");
                Expect((ulong?)roadAftermath?["scriptId"] == 200010014 && (float?)roadAftermath["bounds"]?["sphere"] == 15f &&
                    (int?)roadAftermath["dialogId"] == 200 && roadAftermath["dialogOptionPaths"]?[0]?.Values<int>().SequenceEqual(new[] { 1156 }) == true &&
                    (string?)roadAftermath["callbackEvent"] == "#712e6dd5" && (string?)arrivals?["e1m5_q#7"]?["conditionId"] == "9324df35" &&
                    (float?)arrivals["e1m5_q#7"]?["bounds"]?["sphere"] == 12f,
                    "the mounted server-assets GUI keeps the q6d5 aftermath and the separate q7 arrival sphere");
                var secondRoad = passRoad?["second"];
                var secondApproach = secondRoad?["approach"];
                var secondFlight = secondApproach?["teleport"];
                var secondFight = secondRoad?["encounter"];
                var secondAftermath = secondRoad?["aftermath"];
                var secondFightQuest = passQuests?.Single(row => (string?)row["id"] == "e1m5_q#8");
                Expect((ulong?)secondApproach?["scriptId"] == 200010015 && (float?)secondApproach["bounds"]?["sphere"] == 12f &&
                    (int?)secondApproach["dialogId"] == 87 && (string?)secondApproach["callbackEvent"] == "#8e94c0ce" &&
                    secondApproach["dialogOptionPaths"]?[0] is JArray { Count: 0 } &&
                    (string?)secondFlight?["validationId"] == "TpForLs_200010015_a5a62810" && (int?)secondFlight["reason"] == 1002 &&
                    secondFlight["position"]?.Values<float>().SequenceEqual(new[] { -619.52f, 118.9634f, 125.94f }) == true,
                    "the mounted server-assets GUI keeps the second road's spherical trigger and reason-1002 landing");
                Expect((long?)secondFightQuest?["objectives"]?[0]?["target"] == 5 && (int?)secondFight?["target"] == 5 &&
                    secondFight["enemies"] is JArray secondEnemies && secondEnemies.Select(enemy => (ulong)enemy["logicId"]!).SequenceEqual(
                        new ulong[] { 200001306, 200001307, 200001271, 200001272, 200001354 }) &&
                    secondEnemies.Select(enemy => (int)enemy["level"]!).SequenceEqual(new[] { 12, 12, 12, 15, 14 }),
                    "the mounted server-assets GUI keeps the second fight's five authored enemies and target");
                var secondPaths = secondAftermath?["dialogOptionPaths"];
                var secondExit = arrivals?["e1m5_q#9"];
                Expect((ulong?)secondAftermath?["scriptId"] == 200010016 && (float?)secondAftermath["bounds"]?["sphere"] == 30f &&
                    (float?)secondAftermath["activationRadius"] == 80f && (int?)secondAftermath["dialogId"] == 182 &&
                    secondPaths?[0]?.Values<int>().SequenceEqual(new[] { 130, 154, 1173 }) == true &&
                    secondPaths?[1]?.Values<int>().SequenceEqual(new[] { 130, 154, 1174 }) == true &&
                    (string?)secondAftermath["callbackEvent"] == "#e4322bb6" && (string?)secondExit?["conditionId"] == "6e597b79" &&
                    (float?)secondExit["bounds"]?["orientedBox"]?["yaw"] == 326.49646f,
                    "the mounted server-assets GUI keeps both aftermath choices and the separate q9 oriented box");
                var shelter = passRoad?["shelter"];
                var shelterApproach = shelter?["approach"];
                var shelterFlight = shelterApproach?["teleport"];
                Expect((ulong?)shelterApproach?["scriptId"] == 200010017 && (int?)shelterApproach["volumeSlot"] == 80001 &&
                    (string?)shelterApproach["conditionId"] == "420e2e8b" && (string?)shelterApproach["callbackEvent"] == "#c7a50011" &&
                    (int?)shelterApproach["dialogId"] == 56 && shelterApproach["dialogOptionPaths"]?[0] is JArray { Count: 0 } &&
                    (int?)shelterFlight?["reason"] == 1002 && (string?)shelterFlight["validationId"] == "TpForLs_200010017_6bf84d1e" &&
                    shelterFlight["position"]?.Values<float>().SequenceEqual(new[] { -676.3255f, 117.1805f, 145.8752f }) == true,
                    "the mounted server-assets GUI exports the shelter dialogue and its exact reason-1002 landing");
                var aji = shelter?["conversations"]?[0];
                var soth = shelter?["conversations"]?[1];
                var sothChoices = soth?["dialogOptionPaths"];
                Expect((string?)aji?["conditionId"] == "648a00d9" && (int?)aji["proxyNumId"] == 1870 && (int?)aji["slot"] == 2 &&
                    (int?)aji["dialogId"] == 132 && aji["center"]?.Values<float>().SequenceEqual(new[] { -679f, 116.943f, 139f }) == true &&
                    aji["dialogOptionPaths"]?[0] is JArray { Count: 0 } && (string?)soth?["conditionId"] == "79ecde3c" &&
                    (int?)soth["proxyNumId"] == 755 && (int?)soth["slot"] == 2 && (int?)soth["dialogId"] == 276 &&
                    soth["center"]?.Values<float>().SequenceEqual(new[] { -680.581f, 116.9134f, 145.153f }) == true &&
                    sothChoices is JArray { Count: 40 } && sothChoices.Any(path => path.Values<int>().SequenceEqual(new[] { 230, 229, 2065, 2066, 2067, 2069 })),
                    "the mounted server-assets GUI binds the exact Aji and Soth proxy slots and all of Soth's valid finish paths");
                var afterShelter = arrivals?["e1m6_q#0d5"];
                Expect((string?)afterShelter?["missionId"] == "e1m6" && (int?)afterShelter["sceneId"] == 2 &&
                    (string?)afterShelter["conditionId"] == "9db6a719" && (float?)afterShelter["bounds"]?["orientedBox"]?["yaw"] == 0.6740828f &&
                    afterShelter["bounds"]?["orientedBox"]?["half"]?.Values<float>().SequenceEqual(new[] { 10f, 1.5f, 5f }) == true &&
                    arrivals?["e1m6_q#1"] == null, "the mounted server-assets GUI keeps the authored opening arrival of e1m6");
                var camp = ReadConfig("ValleyCampBriefing")["route"];
                var campBriefing = camp?["briefing"];
                var campFight = camp?["encounter"];
                var campQuest = ReadConfig("MissionDefinitions")["missions"]?["e1m6"]?["quests"]?.Single(row => (string?)row["id"] == "e1m6_q#2");
                Expect((int?)camp?["sceneId"] == 2 && (ulong?)campBriefing?["scriptId"] == 200000064 && (int?)campBriefing["volumeSlot"] == 80001 &&
                    (float?)campBriefing["activationRadius"] == 70f && (float?)campBriefing["enterYaw"] == 342.57666f &&
                    (float?)campBriefing["exitYaw"] == 342.57666f && campBriefing["enterHalf"]?.Values<float>().SequenceEqual(new[] { 12f, 5f, 5f }) == true &&
                    campBriefing["exitHalf"]?.Values<float>().SequenceEqual(new[] { 15f, 8f, 8f }) == true && (int?)campBriefing["doneProperty"] == 1 &&
                    (string?)campBriefing["callbackEvent"] == "#63ab9c1c" && (int?)campBriefing["dialogId"] == 46 &&
                    campBriefing["dialogFinishIds"]?.Values<int>().SequenceEqual(new[] { 0 }) == true && campBriefing["dialogOptionPaths"]?[0] is JArray { Count: 0 },
                    "the mounted server-assets GUI keeps both Valley Camp leader volumes, the done property and the exact briefing dialogue");
                Expect((long?)campQuest?["objectives"]?[0]?["target"] == 7 && (string?)campFight?["conditionId"] == "c96bf77e" &&
                    (int?)campFight["target"] == 7 && (int?)campFight["comparator"] == 3 && campFight["enemies"] is JArray campEnemies &&
                    campEnemies.Select(enemy => (ulong)enemy["logicId"]!).SequenceEqual(new ulong[]
                        { 200001402, 200001403, 200001404, 200001621, 200001622, 200001623, 200001624 }) &&
                    campEnemies.All(enemy => (int?)enemy["level"] == 14) && arrivals?["e1m6_q#3"] == null,
                    "the mounted server-assets GUI exports the seven Valley Camp placements without treating q3 as an arrival");
                var outpost = passRoad?["outpost"];
                var outpostApproach = outpost?["approach"];
                var outpostFlight = outpostApproach?["teleport"];
                Expect((string?)outpost?["missionId"] == "e1m6" && (string?)outpostApproach?["questId"] == "e1m6_q#2d7" &&
                    (string?)outpostApproach["predecessor"] == "e1m6_q#2" && (string?)outpostApproach["conditionId"] == "7eddb002" &&
                    (ulong?)outpostApproach["scriptId"] == 200020006 && (int?)outpostApproach["volumeSlot"] == 80001 &&
                    (float?)outpostApproach["bounds"]?["sphere"] == 50f && (float?)outpostApproach["activationRadius"] == 125f &&
                    (int?)outpostApproach["dialogId"] == 99 && outpostApproach["dialogOptionPaths"]?[0]?.Values<int>().SequenceEqual(new[] { 1172 }) == true &&
                    outpostApproach["dialogFinishIds"]?.Values<int>().SequenceEqual(new[] { 0 }) == true &&
                    (string?)outpostApproach["callbackEvent"] == "#48b7690f" && (int?)outpostFlight?["reason"] == 1002 &&
                    (string?)outpostFlight["validationId"] == "TpForLs_200020006_457c76a1" &&
                    outpostFlight["position"]?.Values<float>().SequenceEqual(new[] { -705f, 130.383f, 201f }) == true &&
                    outpostFlight["rotation"]?.Values<float>().SequenceEqual(new[] { 359.2032f, 257.5055f, 359.9281f }) == true,
                    "the mounted server-assets GUI keeps the outpost's quest gate, dialogue, and exact position and rotation");
                var tutorialRoute = passRoad?["subPacTutorial"];
                var tutorial = tutorialRoute?["approach"];
                var tutorialPrelude = tutorial?["prelude"];
                var tutorialTravel = tutorial?["teleport"];
                Expect((string?)tutorialRoute?["missionId"] == "e1m6" && (string?)tutorial?["questId"] == "e1m6_q#3" &&
                    (string?)tutorial["predecessor"] == "e1m6_q#2d5" && (string?)tutorial["conditionId"] == "512234b1" &&
                    (ulong?)tutorial["scriptId"] == 200020011 && (int?)tutorial["volumeSlot"] == 80001 &&
                    tutorial["bounds"]?["orientedBox"]?["half"]?.Values<float>().SequenceEqual(new[] { 12.5f, 5f, 12.5f }) == true &&
                    (float?)tutorial["activationRadius"] == 125f && (string?)tutorial["callbackEvent"] == "#4dd905da" &&
                    (int?)tutorialPrelude?["dialogId"] == 922 && (int?)tutorial["dialogId"] == 923 &&
                    tutorialPrelude["dialogOptionPaths"]?[0]?.Values<int>().SequenceEqual(new[] { 1166 }) == true &&
                    tutorial["dialogOptionPaths"]?[0]?.Values<int>().SequenceEqual(new[] { 1167 }) == true &&
                    tutorialPrelude["dialogFinishIds"]?.Values<int>().SequenceEqual(new[] { 0 }) == true &&
                    tutorial["dialogFinishIds"]?.Values<int>().SequenceEqual(new[] { 0 }) == true &&
                    (string?)tutorialTravel?["validationId"] == "TpForLs_200020011_898d3b02" && (int?)tutorialTravel["reason"] == 1002 &&
                    tutorialTravel["position"]?.Values<float>().SequenceEqual(new[] { -709.4377f, 130.38297f, 203.1446f }) == true &&
                    tutorialTravel["rotation"]?.Values<float>().SequenceEqual(new[] { 0f, 270f, 0f }) == true,
                    "the mounted server-assets GUI exports the ordered Sub-PAC tutorial dialogue, trigger and exact travel");
                var departure = ReadConfig("ValleyPassRoad")["route"]?["settlementDeparture"]?["approach"];
                Expect((ulong?)departure?["scriptId"] == 200020009 && (int?)departure["volumeSlot"] == 80001 &&
                    (float?)departure["bounds"]?["sphere"] == 15f && (float?)departure["activationRadius"] == 58f &&
                    (string?)departure["callbackEvent"] == "#ee0e466c" && (int?)departure["dialogId"] == 1147 &&
                    departure["dialogOptionPaths"]?[1]?.Values<int>().SequenceEqual(new[] { 1482, 1991, 1993 }) == true &&
                    (string?)departure["teleport"]?["validationId"] == "TpForLs_200020009_dc75c105" &&
                    (int?)departure["teleport"]?["reason"] == 1002, "the mounted export preserves the post-settlement cutscene");
                var subPac = ReadConfig("ValleySubPac")["route"];
                var dungeon = ReadConfig("ValleyResourceDungeon")["route"];
                var stages = dungeon?["stages"];
                Expect((int?)dungeon?["arenaSceneId"] == 129 && (ulong?)dungeon["entrance"]?["id"] == 200001663 &&
                    (int?)dungeon["startStatePropertyId"] == 7 && (int?)stages?[0]?["staminaCost"] == 40 &&
                    (string?)stages?[1]?["requiresClear"] == "dung01_exp01" && (int?)stages?[1]?["staminaCost"] == 50 &&
                    stages?[0]?["waves"]?.Select(w => (int)w["id"]!).SequenceEqual(new[] { 1, 7 }) == true &&
                    stages?[1]?["waves"]?.Select(w => (int)w["id"]!).SequenceEqual(new[] { 29, 20, 16 }) == true,
                    "the mounted export preserves both story EXP stages and the ordered authored waves");
                Expect(stages is JArray { Count: 5 } && stages.Skip(2).Select(row => (int)row["minimumWorldLevel"]!).SequenceEqual(new[] { 3, 5, 6 }) &&
                    stages.Select(row => (int)row["staminaCost"]!).SequenceEqual(new[] { 40, 50, 60, 70, 80 }) &&
                    stages.Skip(2).Select(row => (string?)row["requiresClear"]).SequenceEqual(new[] { "dung01_exp02", "dung01_exp03", "dung01_exp04" }) &&
                    (int?)stages[4]?["waves"]?[0]?["groups"]?[1]?["mode"] == 2 && (int?)stages[4]?["waves"]?[0]?["groups"]?[1]?["priorKills"] == 2,
                    "the full EXP series uses the authored costs, world levels, previous clears and partial-kill group");
                Expect((string?)dungeon?["entranceMission"] == "e1m4" && (float?)dungeon["entranceRadius"] == 2f &&
                    (float?)dungeon["startRadius"] == 2f, "the EXP entrance and start preserve their centered trigger spheres and mission lock");
                var hornbreaker = stages?[3]?["waves"]?.SelectMany(wave => wave["groups"]!).SelectMany(group => group["enemies"]!)
                    .FirstOrDefault(enemy => (string?)enemy["templateId"] == "eny_0023_aghornb_dungeon");
                Expect((string?)hornbreaker?["attributeTemplateId"] == "eny_0023_aghornb",
                    "the fourth EXP stage preserves the dungeon enemy id and its separate attribute template");
                var firstEnemy = stages?[0]?["waves"]?[0]?["groups"]?[0]?["enemies"]?[0];
                var secondGroupEnemy = stages?[0]?["waves"]?[0]?["groups"]?[1]?["enemies"]?[0];
                Expect(firstEnemy?["position"]?.Values<float>().SequenceEqual(new[] { 0f, 0f, 7f }) == true &&
                    secondGroupEnemy?["position"]?.Values<float>().SequenceEqual(new[] { -4f, 0f, 0f }) == true,
                    "the mounted export seeds separate authored spawn action poses");
                var settlementHandoff = subPac?["settlementHandoff"];
                var settlementReport = settlementHandoff?["report"];
                var settlementApproach = settlementHandoff?["approach"];
                var settlementArrival = arrivals?["e1m6_q#10"];
                Expect((int?)settlementReport?["dialogId"] == 1833 && (int?)settlementReport["finishId"] == 0 &&
                    (int?)settlementReport["proxyNumId"] == 754 && (int?)settlementReport["slot"] == 1 &&
                    (int?)settlementApproach?["proxyNumId"] == 767 && (string?)settlementArrival?["conditionId"] == "9f0e3994" &&
                    (float?)settlementArrival["bounds"]?["sphere"] == 15f,
                    "the mounted export preserves Soth's rooted settlement finish and Dannier's arrival area");
                var subPacBeacon = subPac?["beacon"];
                var subPacCinematic = subPac?["cinematic"];
                Expect((string?)subPac?["missionId"] == "e1m6" && (int?)subPac["sceneId"] == 2 &&
                    (string?)subPacBeacon?["predecessor"] == "e1m6_q#2d7" && (string?)subPacBeacon["conditionId"] == "de0cbc1e" &&
                    (ulong?)subPacBeacon["actorId"] == 200020010 && (string?)subPacBeacon["templateId"] == "int_mission_beacon_high" &&
                    (ulong?)subPacBeacon["scriptId"] == 200020014 && (int?)subPacBeacon["actorProperty"] == 1025 &&
                    (float?)subPacBeacon["radius"] == 8f && (float?)subPacBeacon["activationRadius"] == 58f &&
                    (string?)subPacBeacon["eventName"] == "sethub" && (string?)subPacBeacon["callbackEvent"] == "#4cfe2c18" &&
                    (string?)subPacBeacon["interactTextKey"] == "lang_int_factory_hub_activate_option",
                    "the mounted server-assets GUI keeps the exact Valley Sub-PAC beacon binding and event");
                Expect((string?)subPacCinematic?["predecessor"] == "e1m6_q#2d1" && (string?)subPacCinematic["conditionId"] == "694e5931" &&
                    (ulong?)subPacCinematic["scriptId"] == 200020007 && (int?)subPacCinematic["volumeSlot"] == 80001 &&
                    subPacCinematic["volumeHalf"]?.Values<float>().SequenceEqual(new[] { 12.5f, 5f, 12.5f }) == true &&
                    (float?)subPacCinematic["volumeYaw"] == 0f && (float?)subPacCinematic["activationRadius"] == 125f &&
                    (int?)subPacCinematic["dialogId"] == 277 && subPacCinematic["dialogFinishIds"]?.Values<int>().SequenceEqual(new[] { 0 }) == true &&
                    subPacCinematic["dialogOptionPaths"]?[0] is JArray { Count: 0 } && (string?)subPacCinematic["callbackEvent"] == "#d34b6bec",
                    "the mounted server-assets GUI keeps the authored Sub-PAC cinematic");
                var lesson = subPac?["lesson"];
                Expect((string?)lesson?["questId"] == "e1m6_q#5" && (string?)lesson["predecessor"] == "e1m6_q#3" &&
                    (string?)lesson["conditionId"] == "a946d96e" && (ulong?)lesson["scriptId"] == 200020000 &&
                    (string?)lesson["callbackEvent"] == "#236df247" && (int?)lesson["doneProperty"] == 7 &&
                    (int?)lesson["guideProperty"] == 16 && (int?)lesson["taskProgressProperty"] == 32 &&
                    (int?)lesson["taskTargetProperty"] == 1057 && (int?)lesson["outer"]?["slot"] == 80002 &&
                    (int?)lesson["inner"]?["slot"] == 80003 && (float?)lesson["inner"]?["radius"] == 10f,
                    "the mounted server-assets GUI exports the authored Sub-PAC introduction and separates its guide task properties");
                var refiningLesson = lesson?["refining"];
                var subPacReturn = arrivals?["e1m6_q#5d6"];
                Expect((string?)refiningLesson?["panelQuestId"] == "e1m6_q#5d4" &&
                    (string?)refiningLesson["buildingId"] == "furnance_1" && (string?)refiningLesson["panelConditionId"] == "93eef1c5" &&
                    (string?)refiningLesson["inventoryQuestId"] == "e1m6_q#5d5" &&
                    (string?)refiningLesson["inventoryConditionId"] == "7d3bb26c" &&
                    (string?)refiningLesson["itemId"] == "item_crystal_shell" && (int?)refiningLesson["count"] == 30 &&
                    (string?)subPacReturn?["conditionId"] == "3ef21c77" && (int?)subPacReturn["sceneId"] == 2 &&
                    subPacReturn["center"]?.Values<float>().SequenceEqual(new[] { -718.5f, 129f, 202f }) == true &&
                    subPacReturn["bounds"]?["box"]?.Values<float>().SequenceEqual(new[] { 12.5f, 5f, 12f }) == true,
                    "the mounted GUI exports the Sub-PAC panel, Crystal Shell goal and authored return box");
                var depotGuide = subPac?["lesson"]?["depotUnloader"];
                Expect((string?)depotGuide?["groupId"] == "guide_group_depot_unloader_e1m6" &&
                    (string?)depotGuide["activeQuestId"] == "e1m6_q#5d1" && (string?)depotGuide["taskId"] == "1cd676f8" &&
                    (string?)depotGuide["conditionId"] == "1bcff5e7", "the mounted GUI exports the separate Depot Unloader script task");
                var defense = subPac?["defenseSupply"];
                var defenseArrival = arrivals?["e1m6_q#6d1"];
                Expect((string?)defense?["questId"] == "e1m6_q#6" && (string?)defense["technologyId"] == "tech_tundra_1_battle_turret_1" &&
                    (string?)defense["kitItemId"] == "item_port_battle_turret_1" && (int?)defense["kitCount"] == 3 &&
                    (string?)defenseArrival?["conditionId"] == "f7c4b8ef" && (float?)defenseArrival["bounds"]?["sphere"] == 20,
                    "the mounted GUI exports the authored turret supply and defense arrival");
                var defensePlacement = subPac?["defense"];
                Expect((float?)defensePlacement?["wireLength"] == 80 && (string?)defensePlacement["powered"]?["conditionId"] == "80a5e0ca" &&
                    (int?)defensePlacement["turret"]?["powerCost"] == 5 && (int?)defensePlacement["turret"]?["energyMax"] == 2400 &&
                    defensePlacement["pylon"]?["range"]?.Values<int>().SequenceEqual(new[] { 5, 5, 5 }) == true,
                    "the mounted GUI exports the defense placements, manual wire and Pylon coverage");
                var subPacDeployment = subPac?["deployment"];
                var subPacPanel = subPacDeployment?["panel"];
                var subPacObjective = subPacDeployment?["objective"];
                var subPacHub = subPacDeployment?["hub"];
                var subPacRefinery = subPacDeployment?["refinery"];
                Expect((string?)subPacDeployment?["chapterId"] == "domain_1" && (int?)subPacDeployment["mapId"] == 2 && (long?)subPacDeployment["beltRoundMs"] == 2000 &&
                    (int?)subPacPanel?["index"] == 0 && (int?)subPacPanel["level"] == 1 &&
                    subPacPanel["start"]?.Values<int>().SequenceEqual(new[] { -732, 104, 190 }) == true &&
                    subPacPanel["size"]?.Values<int>().SequenceEqual(new[] { 27, 50, 24 }) == true &&
                    (string?)subPacObjective?["questId"] == "e1m6_q#2d5" && (string?)subPacObjective["conditionId"] == "b063e0dd" &&
                    subPacObjective["center"]?.Values<float>().SequenceEqual(new[] { -712.99f, 131.596954f, 202.37f }) == true &&
                    subPacObjective["half"]?.Values<float>().SequenceEqual(new[] { 12.5f, 5f, 12.5f }) == true,
                    "the mounted server-assets GUI keeps the exact Sub-PAC panel, region and deployment objective");
                Expect((string?)subPacDeployment?["layoutPolicy"] == "localTutorial" &&
                    subPacHub?["position"]?.Values<int>().SequenceEqual(new[] { -722, 131, 197 }) == true && (int?)subPacHub["face"] == 0 &&
                    subPacRefinery?["position"]?.Values<int>().SequenceEqual(new[] { -712, 131, 210 }) == true && (int?)subPacRefinery["face"] == 2 &&
                    (string?)subPacHub["instKey"] == "map01_lv002_sp_sub_hub_1_1" && (long?)subPacHub["powerCost"] == 0 &&
                    (long?)subPacHub["powerGenerate"] == 0 && (long?)subPacHub["powerStorageCapacity"] == 100000 &&
                    (bool?)subPacHub["initialHide"] == true && (bool?)subPacHub["initialDoNotPlace"] == true &&
                    (string?)subPacRefinery["instKey"] == "map01_lv002_furnance_1_1" && (long?)subPacRefinery["powerCost"] == 5 &&
                    (bool?)subPacRefinery["needPower"] == true && subPacHub["inputPorts"] is JArray { Count: 14 } &&
                    subPacHub["outputPorts"] is JArray { Count: 6 } && subPacRefinery["inputPorts"] is JArray { Count: 4 } refineryInputs &&
                    subPacRefinery["outputPorts"] is JArray { Count: 4 } refineryOutputs &&
                    (bool?)refineryInputs[3]["isPipe"] == true && (bool?)refineryOutputs[3]["isPipe"] == true,
                    "the mounted server-assets GUI labels the bounded local layout and retains the native facility data and ports");
                Expect((int?)maymay?["dialogue"]?["dialogId"] == 90 && (int?)maymay["dialogue"]?["cancelFinishId"] == 2 &&
                    (int?)maymay["submission"]?["count"] == 10 && maymay["rockQuest"]?["rocks"] is JArray { Count: 2 } &&
                    (int?)maymay["bomb"]?["spawner"]?["slot"] == 40001 && (float?)maymay["bomb"]?["spawner"]?["carryRange"] == 30,
                    "the mounted server-assets GUI writes Maymay's authored dialogue, bill, two rocks and bomb supply");
                Expect((float?)arrivals?["e1m3_q#26"]?["bounds"]?["orientedBox"]?["yaw"] == 19.973711f &&
                    (float?)arrivals?["e1m3_q#29"]?["bounds"]?["orientedBox"]?["yaw"] == 20.97498f,
                    "the mounted server-assets GUI preserves the yaw on both Maymay arrival areas");
                var semyon = ReadConfig("ValleySemyon")["route"];
                var weaponGuide = routes?["guide_group_weapon"];
                Expect((int?)semyon?["dialogue"]?["dialogId"] == 86 &&
                    semyon["dialogue"]?["options"]?.Values<int>().SequenceEqual(new[] { 84, 4284 }) == true &&
                    (int?)semyon["savedProxy"]?["tradeFinishId"] == 1 && semyon["shop"]?["goods"] is JArray { Count: 10 },
                    "the mounted server-assets GUI preserves Semyon's story and shop choices and the complete local catalog");
                Expect((string?)weaponGuide?["conditionId"] == "156589b5" && (bool?)weaponGuide["keyStep"] == true &&
                    (long?)semyon?["followUp"]?["scriptId"] == 2100130049L &&
                    (string?)semyon["followUp"]?["validationId"] == "TpForLs_2100130049_dccc8c27",
                    "the mounted server-assets GUI writes the keyed weapon guide and Semyon's authored follow-up travel");
                var basement = ReadConfig("ValleyAndreHandoff")["route"];
                Expect((string?)arrivals?["e1m3_q#39"]?["conditionId"] == "7a7ac529" &&
                    arrivals["e1m3_q#39"]?["bounds"]?["box"]?.Values<float>().SequenceEqual(new[] { 10f, 5.5f, 15f }) == true &&
                    (long?)basement?["scriptId"] == 2100130027L && (string?)basement["terminalEvent"] == "#ad503cc2",
                    "the mounted server-assets GUI writes the basement arrival and handoff trigger");
                Expect(basement?["firstDialogue"]?["options"]?.Values<int>().SequenceEqual(new[] { 2142, 1149 }) == true &&
                    basement["secondDialogue"]?["options"]?.Values<int>().SequenceEqual(new[] { 257, 241 }) == true &&
                    (string?)basement["remoteCommId"] == "remotecomm_e1m3_3",
                    "the mounted server-assets GUI writes both dialogue paths and the remote communication binding");
                var commStation = arrivals?["e1m3_q#42"];
                Expect((string?)commStation?["conditionId"] == "1b764a9b" &&
                    commStation["center"]?.Values<float>().SequenceEqual(new[] { -20.65876f, 97.99737f, -373.464539f }) == true &&
                    commStation["bounds"]?["box"]?.Values<float>().SequenceEqual(new[] { 5f, 2.5f, 5f }) == true,
                    "the mounted server-assets GUI writes the authored comm station arrival box");
                var qin = ReadConfig("ValleyQinHandoff")["route"];
                var paths = qin?["dialogue"]?["optionPaths"] as JArray;
                Expect((long?)qin?["scriptId"] == 2100130043L && (string?)qin["terminalEvent"] == "#8c31e97d" &&
                    (int?)qin["dialogue"]?["dialogId"] == 168 && paths is { Count: 2 } &&
                    paths[0].Values<int>().SequenceEqual(new[] { 137, 2062, 2063, 16 }) && paths[1].Values<int>().SequenceEqual(new[] { 137, 2062, 2063, 1150 }) &&
                    (string?)qin["validationId"] == "TpForLs_2100130043_54772412" && (float?)qin["landingYaw"] == 270f,
                    "the mounted server-assets GUI writes both Qin dialogue paths and the authored handoff travel");
                var repair = ReadConfig("ValleyCommRepair")["route"];
                Expect((long?)repair?["boardActorId"] == 2100130040L && (float?)repair["radius"] == 5f &&
                    repair["boardIds"]?.Values<string>().SequenceEqual(new[] { "M01L01_guide01", "M01L01_guide02" }) == true &&
                    (long?)repair["terminalActorId"] == 2100130029L && (string?)repair["fixedConditionId"] == "a38a8398" &&
                    (string?)repair["cutsceneId"] == "cutscene_e1m3_2" && (string?)repair["finishEvent"] == "#04f62301",
                    "the mounted server-assets GUI writes the repair boards, fixed terminal and separate cutscene");
                var finale = ReadConfig("ValleyCommFinale")["route"];
                Expect((string?)finale?["conditionId"] == "cc968178" && (float?)finale["activationRadius"] == 125f &&
                    (int?)finale["debrief"]?["dialogue"]?["dialogId"] == 130 &&
                    (string?)finale["debrief"]?["validationId"] == "TpForLs_2100130002_c7b02631" &&
                    (int?)finale["farewell"]?["dialogue"]?["dialogId"] == 894 &&
                    finale["farewell"]?["dialogue"]?["options"]?.Values<int>().SequenceEqual(new[] { 1151, 1152 }) == true,
                    "the mounted server-assets GUI writes the separate debrief travel and farewell dialogue bindings");
                Expect((bool?)finale?["productionGuide"]?["keyStep"] == false &&
                    (string?)finale["productionGuide"]?["armorItemId"] == "item_equip_t0_parts_tundra01_body_01" &&
                    (bool?)finale["equipmentGuide"]?["keyStep"] == true &&
                    (string?)finale["equipmentGuide"]?["prerequisiteGuideId"] == "guide_group_produce_equip_2" &&
                    (string?)finale["equipmentGuide"]?["closeMissionId"] == "e1m4",
                    "the mounted server-assets GUI preserves the separate production and keyed equipment guide routes");

                var bridge = ReadConfig("ValleyBridgeEncounter")["route"];
                var encounter = bridge?["encounter"];
                Expect((long?)bridge?["scriptId"] == 2100170005L && (float?)bridge["activationRadius"] == 125f &&
                    (int?)bridge["approach"]?["slot"] == 80001 && (string?)bridge["approach"]?["conditionId"] == "2e155b33" &&
                    (int?)encounter?["slot"] == 80002 && (string?)encounter["conditionId"] == "86ac289e" &&
                    (string?)bridge["aftermathQuestId"] == "e1m4_q#12" && (int?)encounter["killedPropertyId"] == 9 &&
                    encounter["enemies"] is JArray enemies && enemies.Select(row => (int?)row["slotId"]).SequenceEqual(new int?[] { 30021, 30028, 30029 }) &&
                    enemies.Select(row => (int?)row["level"]).SequenceEqual(new int?[] { 14, 12, 12 }),
                    "the mounted server-assets GUI writes both leader boxes, the fixed battle and separate aftermath marker");

                var aftermath = ReadConfig("ValleyBridgeAftermath")["route"];
                var approach = bridge?["approach"];
                Expect((long?)aftermath?["scriptId"] == 2100170005L && (int?)aftermath["triggerSlot"] == 80001 &&
                    (int?)aftermath["stage"] == 2 && (string?)aftermath["questId"] == "e1m4_q#12" &&
                    (string?)aftermath["predecessor"] == "e1m4_q#3" && (string?)aftermath["successor"] == "e1m4_q#13" &&
                    JToken.DeepEquals(aftermath["center"], approach?["center"]) && JToken.DeepEquals(aftermath["half"], approach?["half"]) &&
                    (float?)aftermath["yaw"] == (float?)approach?["yaw"] &&
                    (string?)aftermath["cinematicEvent"] == "#f5fd5bf1" && (string?)aftermath["arrivalEvent"] == "#2da349ce" &&
                    (string?)aftermath["arrivalAction"] == "c80b4b68" &&
                    aftermath["landingPosition"]?.Values<float>().SequenceEqual(new[] { -534.38336f, 121.2018f, -169.23239f }) == true &&
                    aftermath["landingRotation"]?.Values<float>().SequenceEqual(new[] { 0f, 105.67006f, 0f }) == true,
                    "the mounted server-assets GUI writes the stage-two bridge callbacks, their shared leader box and authored landing");

                var wave = ReadConfig("ValleyBridgeWave")["route"];
                Expect((long?)wave?["scriptId"] == 2100170005L && (long?)wave["spawnerId"] == 2100170000L &&
                    (int?)wave["waveId"] == 1 && (int?)wave["groupId"] == 2 && (int?)wave["spawnerPropertyId"] == 11 &&
                    (string?)wave["conditionId"] == "16f3c24e" && (string?)wave["predecessor"] == "e1m4_q#12" &&
                    (string?)wave["followUpQuestId"] == "e1m4_q#22" && (string?)wave["spawnerConditionId"] == "8f4ca96b" &&
                    wave["enemies"] is JArray waveEnemies && waveEnemies.Select(row => (int?)row["actionId"]).SequenceEqual(new int?[] { 7, 11, 6, 12 }) &&
                    waveEnemies.All(row => (int?)row["spawnIndex"] == 0 && (int?)row["level"] == 12 &&
                        (string?)row["templateId"] == "eny_0029_lbmob" && (string?)row["libraryKey"] == "E10A6545" &&
                        JToken.DeepEquals(row["position"], bridge?["activationCenter"])),
                    "the mounted server-assets GUI writes the authored wave mappings, common anchor and follow-up quest");

                var bridgeReturn = ReadConfig("ValleyBridgeReturn")["route"];
                Expect((long?)bridgeReturn?["scriptId"] == 2100170005L && (int?)bridgeReturn["stage"] == 3 &&
                    (int?)bridgeReturn["triggerSlot"] == 80001 && (string?)bridgeReturn["questId"] == "e1m4_q#22" &&
                    (string?)bridgeReturn["predecessor"] == "e1m4_q#13" && (string?)bridgeReturn["successor"] == "e1m4_q#2" &&
                    (int?)bridgeReturn["dialogId"] == 75 && (int?)bridgeReturn["optionId"] == 1414 && (int?)bridgeReturn["finishId"] == 0 &&
                    JToken.DeepEquals(bridgeReturn["activationCenter"], bridge?["activationCenter"]) &&
                    (float?)bridgeReturn["activationRadius"] == (float?)bridge?["activationRadius"] &&
                    JToken.DeepEquals(bridgeReturn["center"], approach?["center"]) &&
                    (string?)bridgeReturn["release"]?["validationId"] == "TpForLs_2100170005_0e610ca6" &&
                    (string?)bridgeReturn["release"]?["event"] == "#cc101bac" &&
                    (string?)bridgeReturn["reentry"]?["validationId"] == "TpForLs_2100170005_e2f1e971" &&
                    (string?)bridgeReturn["reentry"]?["event"] == "#14ff237a" &&
                    bridgeReturn["landingPosition"]?.Values<float>().SequenceEqual(new[] { -533.8999f, 121.1987f, -165.9109f }) == true &&
                    bridgeReturn["landingRotation"]?.Values<float>().SequenceEqual(new[] { 0f, 308.5234f, 0f }) == true,
                    "the mounted server-assets GUI writes the separate stage-three return paths, shared geometry and required dialogue choice");

                var switchRoute = ReadConfig("ValleyBridgeInspection")["route"];
                var inspection = switchRoute?["inspection"];
                var survey = switchRoute?["survey"];
                Expect((int?)switchRoute?["sceneId"] == 21 && (long?)inspection?["actorId"] == 2100021144L &&
                    (int?)inspection["inspectionPropertyId"] == 7 && (int?)inspection["powerPropertyId"] == 6 &&
                    (float?)inspection["actorRadius"] == 1.2f && inspection["actorCenterOffset"]?.Values<float>().SequenceEqual(new[] { 0f, 0.2f, 0f }) == true &&
                    (float?)inspection["startRadius"] == 10f && (float?)inspection["activationRadius"] == 125f &&
                    (string?)inspection["terminalEvent"] == "#d41cca92" &&
                    (string?)inspection["submission"]?["submitId"] == "submit_e1m4_fixtool" && (int?)inspection["submission"]?["itemNumId"] == 2240,
                    "the mounted server-assets GUI keeps the authored switch scope and the separate repair bill");
                var bridgeRepair = switchRoute?["repair"];
                Expect((string?)bridgeRepair?["questId"] == "e1m4_q#16" && (string?)bridgeRepair["conditionId"] == "b53c8baf" &&
                    (int?)bridgeRepair["target"] == 2, "the mounted server-assets GUI writes the authored bridge repair objective");
                var lowering = switchRoute?["lowering"];
                Expect((string?)lowering?["questId"] == "e1m4_q#17" && (string?)lowering["conditionId"] == "c841756e" &&
                    (ulong?)lowering["scriptId"] == 2100170009 && (int?)lowering["triggerSlot"] == 80001 &&
                    (float?)lowering["triggerRadius"] == 25f && (float?)lowering["activationRadius"] == 125f &&
                    (string?)lowering["beginEvent"] == "#44685d61" && (string?)lowering["blackoutEvent"] == "#e2e0953a" &&
                    (string?)lowering["resumeEvent"] == "#7d739247" && (string?)lowering["arrivalEvent"] == "#6c17b86f" &&
                    (string?)lowering["actionId"] == "30ce631c" &&
                    lowering["landingPosition"] is JArray landing && landing.Values<float>().SequenceEqual(new[] { -535.82f, 121.2f, -168.89f }) &&
                    lowering["landingRotation"] is JArray rotation && rotation.Values<float>().SequenceEqual(new[] { 0f, 285f, 0f }),
                    "the mounted server-assets GUI writes the bridge-lowering callbacks, receiver and verified adjacent pose");
                var adventure = routes?["guide_group_adventure_book"];
                Expect((string?)adventure?["questId"] == "e1m4_q#18" && (string?)adventure["conditionId"] == "df91fb0f" &&
                    (string?)adventure["predecessor"] == "e1m4_q#17" && (string?)adventure["closeMissionId"] == "e1m4" &&
                    (bool?)adventure["keyStep"] == false && adventure["requiredSystems"] is JArray unlocks &&
                    unlocks.Values<int>().SequenceEqual(new[] { 652 }), "the mounted server-assets GUI writes the Adventure Book guide after lowering");
                var bridgeArrival = ReadConfig("QuestArrivals")["routes"]?["e1m4_q#5"];
                Expect((long?)survey?["scriptId"] == 2100170011L && (int?)survey["slot"] == 80001 && (int?)survey["stage"] == 1 &&
                    (string?)survey["stageConditionId"] == "205fc4ce" && (string?)survey["powerConditionId"] == "c400fa3f" &&
                    (int?)survey["dialogId"] == 189 && (int?)survey["optionId"] == 2105 && (int?)survey["finishId"] == 0 &&
                    (string?)survey["terminalEvent"] == "#e2e0953a" &&
                    (string?)bridgeArrival?["conditionId"] == "bb0cb6ef" && (float?)bridgeArrival["bounds"]?["sphere"] == 15f,
                    "the mounted server-assets GUI exports the survey's two alternatives and the separate q5 arrival sphere");

                var bridgePower = ReadConfig("ValleyBridgePower")["route"];
                var bridgeRadio = bridgePower?["radio"];
                Expect((int?)bridgePower?["sceneId"] == 21 && (string?)bridgeRadio?["questId"] == "e1m4_q#9" &&
                    (string?)bridgeRadio["predecessor"] == "e1m4_q#11" && (string?)bridgeRadio["conditionId"] == "c94d8d9d" &&
                    (string?)bridgeRadio["facilityId"] == "power_pole_2" && (int?)bridgeRadio["facilityStateType"] == 1 &&
                    (string?)bridgeRadio["areaId"] == "Power_pole_2_radio" && (float?)bridgeRadio["yaw"] == 2.984129f &&
                    bridgeRadio["half"]?.Values<float>().SequenceEqual(new[] { 65f, 20f, 50f }) == true &&
                    bridgePower["pending"] is JArray { Count: 2 } pendingPower && (string?)pendingPower[0]["questId"] == "e1m4_q#6" &&
                    pendingPower[0]["conditionIds"]?.Values<string>().SequenceEqual(new[] { "5ff6cd33", "6b8862c4", "37b1fab1" }) == true &&
                    (string?)pendingPower[1]["questId"] == "e1m4_q#7" &&
                    pendingPower[1]["conditionIds"]?.Values<string>().SequenceEqual(new[] { "4e3e1d62" }) == true,
                    "the mounted server-assets GUI writes the authored bridge relay and all pending port and power conditions");

                var radioScript = bridgeRadio?["script"];
                Expect((ulong?)radioScript?["scriptId"] == 2100170012 && (string?)radioScript["taskId"] == "1de33fa7" &&
                    (string?)radioScript["conditionId"] == "45e28015" && (string?)radioScript["clientEvent"] == "#7439d82b" &&
                    radioScript["activeCenter"]?.Values<float>().SequenceEqual(new[] { -467.4f, 116.730743f, -178.3f }) == true &&
                    (float?)radioScript["activeRadius"] == 125f && (int?)radioScript["progressPropertyId"] == 1 &&
                    (int?)radioScript["maxPropertyId"] == 1026,
                    "the mounted server-assets GUI exports the bridge radio script lifecycle, event and progress properties");

                var switchPower = bridgePower?["switchPower"];
                Expect((string?)switchPower?["questId"] == "e1m4_q#7" && (string?)switchPower["conditionId"] == "4e3e1d62" &&
                    (string?)switchPower["predecessor"] == "e1m4_q#6" && (int?)switchPower["actorPowerPropertyId"] == 16,
                    "the mounted server-assets GUI exports the authored q7 switch power property");

                var nexus = bridgePower?["port"];
                Expect((string?)nexus?["questId"] == "e1m4_q#6" && (string?)nexus["conditionId"] == "5ff6cd33" &&
                    (string?)nexus["predecessor"] == "e1m4_q#11" && (string?)nexus["facilityConditionId"] == "6b8862c4" &&
                    (string?)nexus["powerConditionId"] == "37b1fab1" && (string?)nexus["facilityId"] == "power_port_1" &&
                    (string?)nexus["areaId"] == "Power_port_1" && (int?)nexus["facilityStateType"] == 1 &&
                    (string?)nexus["instKey"] == "map01_lv001_power_port_1_1" && (long?)nexus["actorId"] == 2100391053L &&
                    (string?)nexus["actorTemplate"] == "int_new_e_virtual_power_port" && (int?)nexus["targetNodeType"] == 3 &&
                    nexus["actorPosition"]?.Values<float>().SequenceEqual(new[] { -538f, 121f, -157f }) == true &&
                    nexus["position"]?.Values<int>().SequenceEqual(new[] { -539, 121, -158 }) == true &&
                    nexus["size"]?.Values<int>().SequenceEqual(new[] { 2, 4, 2 }) == true &&
                    (bool?)nexus["needPower"] == true && (int?)nexus["powerCost"] == 0 && (int?)nexus["nodeType"] == 19 &&
                    (int?)nexus["componentPosition"] == 22 && (int?)nexus["componentType"] == 17 &&
                    (float?)nexus["maxLength"] == 0f && (bool?)nexus["allowOutput"] == false,
                    "the mounted server-assets GUI writes the authored target and bounded Electric Nexus input");

                JObject ReadConfig(string name)
                {
                    var path = Path.Combine(dir, name + ".json");
                    return File.Exists(path) ? JObject.Parse(File.ReadAllText(path)) : new JObject();
                }
            }
            Close(serverAssets);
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

            ChooseTool("vfs-extract");
            Expect(options.Items.Cast<ToolRunnerForm.HelpOption>().Any(option => option.Flag == "--asset-path-regex"),
                "VFS extraction exposes Unity asset selection in the GUI option picker");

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

    private static void TestDecompileProgress()
    {
        using var form = new DecompileGameForm(null, _ => { });
        var steps = Field<List<string>>(form, "_activeSteps");
        steps.AddRange(new[] { "release", "saved-addon", "report" });
        var overall = Field<ProgressBar>(form, "_steps");
        overall.Maximum = steps.Count;
        var progress = Field<ProgressBar>(form, "_progress");
        var status = Field<Label>(form, "_status");
        var onLine = typeof(DecompileGameForm).GetMethod("OnLine", BindingFlags.Instance | BindingFlags.NonPublic)!;
        void Line(string line) => onLine.Invoke(form, new object[] { line });

        Line("[release] starting");
        Expect(status.Text.Contains("Release identity", StringComparison.Ordinal) && progress.Style == ProgressBarStyle.Marquee,
            "the automatic release stage starts without a missing label");
        Line("[progress] release 2 5");
        Expect(status.Text.Contains("Release identity · 2 / 5", StringComparison.Ordinal) && progress.Value == 2 && progress.Maximum == 5,
            "release progress uses its known label and updates the bar");
        Line("[release] already done; skipping.");
        Expect(status.Text.Contains("already completed", StringComparison.Ordinal) && overall.Value == 1 && progress.Value == progress.Maximum,
            "an already-completed stage advances overall progress");

        Line("[saved-addon] starting");
        Line("[progress] saved-addon 1 2");
        Expect(status.Text.Contains("saved-addon · 1 / 2", StringComparison.Ordinal) && progress.Value == 1 && overall.Maximum == 3,
            "a saved stage with no GUI label uses its key");
        foreach (var (step, label) in new[] { ("tables", "Config tables"), ("features", "Feature catalogue"), ("protocol", "Protocol database") })
        {
            Line($"[{step}] starting");
            Line($"[progress] {step} 1 4");
            Expect(status.Text.Contains($"{label} · 1 / 4", StringComparison.Ordinal) && progress.Value == 1,
                $"the emitted {step} stage updates its own progress");
        }
        Line("[future-stage] starting");
        Line("[progress] future-stage 12 10");
        Expect(status.Text.Contains("future-stage · 10 / 10", StringComparison.Ordinal) && progress.Value == 10 &&
            overall.Maximum == 7 && steps[^1] == "report", "a future stage is counted and its progress is clamped");
        var previousStatus = status.Text;
        Line("[progress] tables 2 4");
        Line("[progress] future-stage invalid 10");
        Line("[progress] future-stage 1 0");
        Line("[future-stage] starting postprocessing data");
        Expect(status.Text == previousStatus && progress.Value == 10 && overall.Maximum == 7,
            "stale or malformed progress and ordinary logs leave the active stage untouched");

        var reportDir = Path.Combine(_shots, "report-progress-fixture");
        Directory.CreateDirectory(reportDir);
        var reportFile = Path.Combine(reportDir, "decompile-report.json");
        var showResult = typeof(DecompileGameForm).GetMethod("ShowResult", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var results = Field<Label>(form, "_results");
        void Report(string json)
        {
            File.WriteAllText(reportFile, json);
            showResult.Invoke(form, new object[] { reportDir, 0 });
        }
        Report("""{"selectionComplete":true,"state":{"Failures":[]},"vfs":{"decoded":2},"memoryPack":{"Table":{"Decoded":3}},"assets":{"chunksExported":3,"chunksTotal":5,"chunksVerifiedOnly":2},"index":null}""");
        Expect(status.Text.StartsWith("Selected stages completed.", StringComparison.Ordinal) &&
            results.Text.Contains("VFS decoded 2", StringComparison.Ordinal) && results.Text.Contains("JSON decoded 3", StringComparison.Ordinal) &&
            results.Text.Contains("Bundles 3/5 (2 verified only)", StringComparison.Ordinal) &&
            overall.Value == overall.Maximum, "a valid report summarizes counts and completes overall progress");
        foreach (var (json, field) in new[]
        {
            ("""{"state":"invalid"}""", "state"),
            ("""{"state":{"Failures":0}}""", "state.Failures"),
            ("""{"memoryPack":{"Table":33}}""", "memoryPack.Table"),
            ("""{"vfs":{"decoded":{}}}""", "decoded"),
            ("""{"selectionComplete":"yes"}""", "selectionComplete"),
        })
        {
            Report(json);
            Expect(status.Text.StartsWith("Could not read the extraction report.", StringComparison.Ordinal) &&
                status.Text.Contains($"'{field}'", StringComparison.Ordinal) && results.Text.Length == 0,
                $"an invalid {field} report field shows an error without an exception or stale counts");
        }
    }

    private static void TestExtractionOptions(DecompileGameForm form)
    {
        Expect(Field<Button>(form, "_extractionOptions").Visible, "the extraction settings are available from the main window");
        var defaults = new AnimeStudio.Endfield.EndfieldDecompileTask();
        var options = Field<AnimeStudio.Endfield.EndfieldDecompileTask>(form, "_options");
        using var dialog = new DecompileOptionsDialog(defaults);
        Show(dialog, "extraction-options", 80);
        Field<NumericUpDown>(dialog, "_jobs").Value = 3;
        foreach (var control in new[] { "_verifyAssets", "_keepRaw", "_flatBuffersStructure", "_releaseOnline" })
            Field<CheckBox>(dialog, control).Checked = true;
        dialog.Apply(options);
        Close(dialog);

        var method = typeof(DecompileGameForm).GetMethod("SelectedArguments", BindingFlags.Instance | BindingFlags.NonPublic)!;
        IReadOnlyList<string> Arguments() => (IReadOnlyList<string>)method.Invoke(form, new object[] { _shots, _shots })!;
        var assets = Field<CheckBox>(form, "_assets");
        var flatBuffers = Field<CheckBox>(form, "_flatBuffers");
        var unity = Field<CheckBox>(form, "_unity");
        var limit = Field<NumericUpDown>(form, "_maxChunks");
        var state = (assets.Checked, flatBuffers.Checked, unity.Checked, limit.Value);
        assets.Checked = flatBuffers.Checked = true;
        var args = Arguments();
        foreach (var flag in new[] { "--verify-assets", "--keep-raw", "--flatbuffers-structure", "--release-online" })
            Expect(args.Contains(flag), $"the selected extraction option passes {flag} to the CLI");
        Expect(args.Zip(args.Skip(1)).Contains(("--jobs", "3")), "the configured converter count goes to the CLI");

        assets.Checked = flatBuffers.Checked = false;
        unity.Checked = true;
        limit.Value = 4;
        args = Arguments();
        Expect(args.Zip(args.Skip(1)).Contains(("--max-chunks", "4")), "a Unity-only run honors the bundle chunk limit");
        Expect(!args.Contains("--verify-assets") && !args.Contains("--flatbuffers-structure"),
            "stage-specific options only affect selected stages");
        (assets.Checked, flatBuffers.Checked, unity.Checked, limit.Value) = state;
        using var defaultsDialog = new DecompileOptionsDialog(defaults);
        defaultsDialog.Apply(options);
        Expect(!Arguments().Contains("--release-online") && !Arguments().Contains("--jobs"), "default settings keep release lookup opt-in and workers automatic");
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

    private static string Fmt(object v) => v switch { AnimeStudio.Vector3 a => $"{a.X:0.00},{a.Y:0.00},{a.Z:0.00}", AnimeStudio.Vector4 b => $"{b.X:0.00},{b.Y:0.00},{b.Z:0.00}", _ => v?.ToString() ?? "null" };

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

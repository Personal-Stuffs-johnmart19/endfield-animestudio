#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Newtonsoft.Json;

namespace AnimeStudio.GUI
{
    /// <summary>The Endfield menu: VFS data browser, Cpp2IL dump, code browser and the full decompile job.</summary>
    partial class MainForm
    {
        private string? _endfieldGameFolder;

        private void InitializeEndfieldMenu()
        {
            var menu = new ToolStripMenuItem("&Endfield");
            menu.DropDownItems.Add(new ToolStripMenuItem("Packages and downloads...", null, (_, _) => ShowPackages()));
            menu.DropDownItems.Add(new ToolStripMenuItem("Browse game data (VFS)...", null, (_, _) => BrowseEndfieldData()));
            menu.DropDownItems.Add(new ToolStripSeparator());
            menu.DropDownItems.Add(new ToolStripMenuItem("Decompile game...", null, (_, _) => ShowGameDecompile()));
            menu.DropDownItems.Add(new ToolStripMenuItem("Open existing extraction...", null, (_, _) => ShowExistingExtraction()));
            menu.DropDownItems.Add(new ToolStripMenuItem("Export resources repository...", null, (_, _) => new ResourceExportForm(null).Show(this)));
            menu.DropDownItems.Add(new ToolStripMenuItem("Export server tables and configs...", null, (_, _) => new ServerAssetsForm(null).Show(this)));
            menu.DropDownItems.Add(new ToolStripMenuItem("Export videos with soundtrack...", null, (_, _) => new VideoExportForm(null).Show(this)));
            menu.DropDownItems.Add(new ToolStripMenuItem("Export audio...", null, (_, _) => new AudioExportForm(RememberedGameFolder()).Show(this)));
            menu.DropDownItems.Add(new ToolStripSeparator());
            menu.DropDownItems.Add(new ToolStripMenuItem("Dump managed code (Cpp2IL)...", null, (_, _) => DumpManagedCode()));
            menu.DropDownItems.Add(new ToolStripMenuItem("Open managed dump...", null, (_, _) => OpenManagedDump()));
            menu.DropDownItems.Add(new ToolStripMenuItem("Code browser", null, (_, _) => ShowCodeBrowser()));
            menu.DropDownItems.Add(new ToolStripSeparator());
            menu.DropDownItems.Add(new ToolStripMenuItem("Command-line tools...", null, (_, _) => new ToolRunnerForm().Show(this)));
            menu.DropDownItems.Add(new ToolStripSeparator());
            menu.DropDownItems.Add(new ToolStripMenuItem("Model viewer...", null, (_, _) => OpenInViewer(null)));
            contextMenuStrip1.Items.Add(new ToolStripMenuItem("Open in model viewer", null, (_, _) => OpenInViewer(GetSelectedAssets().FirstOrDefault())));
            menuStrip1.Items.Insert(Math.Max(0, menuStrip1.Items.IndexOf(miscToolStripMenuItem)), menu);
            Il2CppSession.RestoreLast();
        }

        /// <summary>The Endfield install a path belongs to (the path itself or one of its parent folders), or null.</summary>
        internal static string? InstallContaining(string? path)
        {
            for (var folder = File.Exists(path) ? Path.GetDirectoryName(path) : path; !string.IsNullOrEmpty(folder); folder = Path.GetDirectoryName(folder))
                if (EndfieldInstallLocator.IsInstall(folder))
                    return Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            return null;
        }

        /// <summary>
        /// Before loading files from an Endfield install: builds its CAB maps once (cached per install and rebuilt when the
        /// game files change, by the same decompile-game cabmaps step the CLI uses), loads them in the CLI's order and
        /// turns on dependency resolution, so bundles from the game folder resolve their dependencies with no separate
        /// CAB map step. A CAB map the user selected is kept.
        /// </summary>
        private async Task PrepareEndfieldLoad(IEnumerable<string> paths)
        {
            Studio.assetsManager.ResolveDependencies = enableResolveDependencies.Checked;
            Studio.assetsManager.LoadDependenciesOnDemand = false;
            if (Studio.Game?.Type != GameType.ArknightsEndfield || !string.IsNullOrEmpty(Properties.Settings.Default.selectedCABMapName))
                return;
            var install = paths.Select(InstallContaining).FirstOrDefault(i => i != null);
            if (install == null)
                return;
            _endfieldGameFolder = install;
            StatusStripUpdate("Preparing the bundle dependency maps of this Endfield install (first time only)...");
            IReadOnlyList<string> maps;
            try
            {
                maps = await Task.Run(() => EndfieldMapsFor(install));
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
            {
                StatusStripUpdate($"Bundle dependency maps were not built: {e.Message}");
                return;
            }
            if (maps.Count == 0 || !AssetsHelper.LoadCABMap(maps[0]))
            {
                StatusStripUpdate("This install has no bundle dependency maps; dependencies will not resolve.");
                return;
            }
            foreach (var fallback in maps.Skip(1))
                AssetsHelper.LoadCABMapFallback(fallback);
            Studio.assetsManager.ResolveDependencies = true;
            // Only the bundles the loaded assets reference are read, as the game does; the full closure is most of the game.
            Studio.assetsManager.LoadDependenciesOnDemand = true;
            StatusStripUpdate($"Loaded {maps.Count} bundle dependency maps for {install}.");
        }

        /// <summary>The CAB maps of an install from the per-install cache, building them with the bundled CLI when needed.</summary>
        internal static IReadOnlyList<string> EndfieldMapsFor(string install)
        {
            var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(install.ToUpperInvariant())))[..16];
            var cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AnimeStudio", "endfield-maps", key);
            var cli = DecompileGameForm.FindCli() ?? throw new InvalidOperationException("AnimeStudio.CLI.exe was not found beside the GUI.");
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var (exitCode, output) = RunCli(cli, "decompile-game", install, "-o", cache, "--steps", "cabmaps");
                if (exitCode == 0)
                    break;
                // The game was updated (or the cache came from an older AnimeStudio): build the maps from scratch.
                if (attempt == 0 && output.Contains("different inputs", StringComparison.OrdinalIgnoreCase) && Directory.Exists(cache))
                {
                    Directory.Delete(cache, recursive: true);
                    continue;
                }
                throw new InvalidOperationException(output.Trim().Split('\n').LastOrDefault()?.Trim() ?? $"exit code {exitCode}");
            }
            var mapsDir = Path.Combine(cache, "cabmaps");
            return Directory.Exists(mapsDir) ? Directory.GetFiles(mapsDir, "*.bin").OrderBy(m => Path.GetFileName(m), StringComparer.Ordinal).ToList() : Array.Empty<string>();
        }

        private static (int ExitCode, string Output) RunCli(string cli, params string[] arguments)
        {
            var start = new System.Diagnostics.ProcessStartInfo(cli) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var argument in arguments)
                start.ArgumentList.Add(argument);
            using var process = System.Diagnostics.Process.Start(start) ?? throw new InvalidOperationException("AnimeStudio.CLI.exe did not start.");
            var error = process.StandardError.ReadToEndAsync();
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return (process.ExitCode, output + error.Result);
        }

        private Viewer.ModelViewerForm? _viewer;

        /// <summary>Opens the standalone 2D/3D viewer over the loaded assets, optionally showing one of them.</summary>
        private void OpenInViewer(AssetItem? item)
        {
            if (_viewer == null || _viewer.IsDisposed)
            {
                _viewer = new Viewer.ModelViewerForm(Studio.exportableAssets, LoadForViewer, ClassifyForViewer);
                _viewer.Show(this);
            }
            else
                _viewer.Activate();
            if (item != null)
                _viewer.ShowAsset(item);
        }

        /// <summary>The object type of a model: a rigged Animator (with an Avatar) counts as a character unless its name says otherwise.</summary>
        internal static Viewer.ViewerKind ClassifyForViewer(AssetItem item)
        {
            var animator = item.Asset as Animator ?? (item.Asset is GameObject g ? g.m_Animator : null);
            var rigged = animator != null && !animator.m_Avatar.IsNull;
            return Viewer.ViewerCatalog.Classify(item.Text, item.Container, rigged);
        }

        /// <summary>
        /// The animation clips of a character: those its Animator's controller uses (an override controller's clips and its
        /// base controller's), then loaded clips whose names contain the character's name token.
        /// </summary>
        private static List<AnimationClip> CharacterClips(Animator animator, string name)
        {
            var clips = new List<AnimationClip>();
            void AddController(RuntimeAnimatorController? controller, int depth)
            {
                switch (controller)
                {
                    case AnimatorController animatorController:
                        foreach (var pointer in animatorController.m_AnimationClips)
                            if (pointer.TryGet(out var clip))
                                clips.Add(clip);
                        break;
                    case AnimatorOverrideController overrideController when depth < 4:
                        foreach (var pair in overrideController.m_Clips)
                            if (pair.m_OverrideClip.TryGet(out var clip))
                                clips.Add(clip);
                        if (overrideController.m_Controller.TryGet(out var baseController))
                            AddController(baseController, depth + 1);
                        break;
                }
            }
            if (animator.m_Controller.TryGet(out var controller))
                AddController(controller, 0);
            if (Viewer.ViewerCatalog.CharacterKey(name) is { } key)
                clips.AddRange(Studio.exportableAssets.Where(a => a.Type == ClassIDType.AnimationClip && Viewer.ViewerCatalog.NamesCharacter(a.Text, key))
                    .Select(a => a.Asset).OfType<AnimationClip>());
            return clips.Distinct().OrderBy(c => c.m_Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>A model (with hierarchy transforms and diffuse textures), mesh, texture or sprite for the viewer.</summary>
        internal static Viewer.ViewerContent? LoadForViewer(AssetItem item)
        {
            ModelConverter.Options Options() => new()
            {
                imageFormat = ImageFormat.Png,
                game = Studio.Game,
                collectAnimations = false,
                exportMaterials = true,
                convertTextures = true,
                materials = new HashSet<Material>(),
                uvs = JsonConvert.DeserializeObject<Dictionary<string, (bool, int)>>(Properties.Settings.Default.uvs),
                texs = Viewer.ViewerScene.DiffuseTextureSlots(),
            };
            Viewer.ViewerScene WithNotes(Viewer.ViewerScene scene, Transform? root)
            {
                var particles = 0;
                var pending = new Stack<Transform>();
                if (root != null)
                    pending.Push(root);
                while (pending.Count > 0)
                {
                    var transform = pending.Pop();
                    if (transform.m_GameObject.TryGet(out var gameObject))
                        particles += gameObject.m_Components.Count(c => c.TryGet(out var component) && component.type == ClassIDType.ParticleSystem);
                    foreach (var child in transform.m_Children)
                        if (child.TryGet(out var next))
                            pending.Push(next);
                }
                if (particles > 0)
                    scene.Notes.Add($"{particles} particle systems (effects) are listed in the prefab but not simulated in the viewer");
                return scene;
            }
            var kind = ClassifyForViewer(item);
            Viewer.ViewerContent Character(Animator animator, Transform? root)
            {
                var clips = CharacterClips(animator, item.Text);
                return new(WithNotes(Viewer.ViewerScene.FromImported(item.Text, new ModelConverter(animator, Options(), Array.Empty<AnimationClip>())), root), null)
                {
                    Kind = kind,
                    Animations = clips.Select(c => c.m_Name).ToList(),
                    LoadAnimation = index => new ModelConverter(animator, Options(), new[] { clips[index] }),
                    Avatar = animator.m_Avatar.TryGet(out var avatar) ? avatar : null,
                };
            }
            switch (item.Asset)
            {
                case GameObject gameObject when gameObject.m_Animator != null:
                    return Character(gameObject.m_Animator, gameObject.m_Transform);
                case GameObject gameObject:
                    return new(WithNotes(Viewer.ViewerScene.FromImported(item.Text, new ModelConverter(gameObject, Options(), Array.Empty<AnimationClip>())), gameObject.m_Transform), null) { Kind = kind };
                case Animator animator:
                    animator.m_GameObject.TryGet(out var owner);
                    return Character(animator, owner?.m_Transform);
                case Mesh mesh:
                    return new(Viewer.ViewerScene.FromMesh(mesh), null);
                case Texture2D texture:
                    using (var image = texture.ConvertToImage(true))
                        return image == null ? null : new(null, Viewer.ViewerScene.FromBitmap(item.Text, image));
                case Sprite sprite:
                    using (var image = sprite.GetImage())
                        return image == null ? null : new(null, Viewer.ViewerScene.FromBitmap(item.Text, image));
                default:
                    return null;
            }
        }

        private void ShowExistingExtraction()
        {
            using var dialog = new FolderBrowserDialog
            {
                Description = "Choose an AnimeStudio extraction or resources repository",
                UseDescriptionForTitle = true,
            };
            if (dialog.ShowDialog(this) == DialogResult.OK)
                new EndfieldExtractionBrowserForm(dialog.SelectedPath).Show(this);
        }

        /// <summary>Public launcher packages, manifests, resources, diffs and downloads; finished downloads open in the VFS browser.</summary>
        private void ShowPackages()
        {
            var remembered = Properties.Settings.Default.endfieldGameFolder;
            var game = EndfieldInstallLocator.IsInstall(_endfieldGameFolder) ? _endfieldGameFolder
                : EndfieldInstallLocator.IsInstall(remembered) ? remembered : EndfieldInstallLocator.Find().FirstOrDefault();
            new PackageBrowser.PackageBrowserForm(game, folder =>
            {
                if (EndfieldInstallLocator.FindInput(folder) == null)
                {
                    MessageBox.Show(this, $"{folder} has no VFS that AnimeStudio can open yet.", "Endfield", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                new EndfieldDataBrowserForm(this, folder).Show(this);
            }).Show(this);
        }

        /// <summary>The game folder used last in this session or saved in the settings, when it is still an install.</summary>
        private string? RememberedGameFolder()
        {
            if (EndfieldInstallLocator.IsInstall(_endfieldGameFolder))
                return _endfieldGameFolder;
            var remembered = Properties.Settings.Default.endfieldGameFolder;
            return EndfieldInstallLocator.IsInstall(remembered) ? remembered : EndfieldInstallLocator.Find().FirstOrDefault();
        }
        private void ShowGameDecompile()
        {
            var remembered = Properties.Settings.Default.endfieldGameFolder;
            var suggestion = EndfieldInstallLocator.FindInput(_endfieldGameFolder) != null ? _endfieldGameFolder
                : EndfieldInstallLocator.FindInput(remembered) != null ? remembered : EndfieldInstallLocator.Find().FirstOrDefault();
            new DecompileGameForm(suggestion, folder =>
            {
                _endfieldGameFolder = folder;
                Properties.Settings.Default.endfieldGameFolder = folder;
                Properties.Settings.Default.Save();
            }).Show(this);
        }

        /// <summary>
        /// The Endfield install, always chosen by the user: once per run in a folder picker that starts at the folder
        /// used last time (user settings) or, failing that, an install the launchers' records point to. A folder is
        /// accepted by its contents, wherever it is.
        /// </summary>
        private string? AskGameFolder()
        {
            if (EndfieldInstallLocator.IsInstall(_endfieldGameFolder))
                return _endfieldGameFolder;

            var remembered = Properties.Settings.Default.endfieldGameFolder;
            var detected = EndfieldInstallLocator.Find();
            var suggestion = EndfieldInstallLocator.IsInstall(remembered) ? remembered : detected.FirstOrDefault();
            var description = "Select the Endfield game folder (the one with Endfield_Data and GameAssembly.dll).";
            if (suggestion != null)
                description += $"\nSuggested: {suggestion}" + (suggestion == remembered ? " (used last time)" : " (found in the launcher's records)");
            while (true)
            {
                using var dialog = new FolderBrowserDialog { Description = description, UseDescriptionForTitle = false, SelectedPath = suggestion ?? "" };
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return null;
                if (EndfieldInstallLocator.IsInstall(dialog.SelectedPath))
                {
                    _endfieldGameFolder = dialog.SelectedPath;
                    Properties.Settings.Default.endfieldGameFolder = dialog.SelectedPath;
                    Properties.Settings.Default.Save();
                    return _endfieldGameFolder;
                }
                if (MessageBox.Show(this, $"{dialog.SelectedPath} is not an Endfield install: it needs GameAssembly.dll and Endfield_Data with a VFS folder. Choose again?",
                        "Endfield", MessageBoxButtons.RetryCancel, MessageBoxIcon.Warning) != DialogResult.Retry)
                    return null;
            }
        }

        private void BrowseEndfieldData()
        {
            var suggested = _endfieldGameFolder ?? Properties.Settings.Default.endfieldGameFolder;
            using var dialog = new FolderBrowserDialog
            {
                Description = "Choose an Endfield package or resource version folder",
                SelectedPath = Directory.Exists(suggested) ? suggested : "",
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            var folder = dialog.SelectedPath;
            if (EndfieldInstallLocator.FindInput(folder) == null)
            {
                MessageBox.Show(this, "Choose one extracted package or prepared resource version containing VFS.", "Endfield", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            new EndfieldDataBrowserForm(this, folder).Show(this);
        }

        private void DumpManagedCode()
        {
            using var form = new Il2CppDumpForm(AskGameFolder());
            form.ShowDialog(this);
            if (form.Session != null)
                StatusStripUpdate($"Managed dump loaded: {form.Session.Manifest.TypeDefinitions:N0} types from {form.Session.Folder}");
        }

        private void OpenManagedDump()
        {
            using var dialog = new FolderBrowserDialog { Description = "Select a folder written by Dump managed code (it contains dump-manifest.json)" };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            try
            {
                var session = Il2CppSession.Open(dialog.SelectedPath);
                StatusStripUpdate(string.Join("  |  ", Il2CppSession.Describe(session)));
            }
            catch (Exception e) when (e is FileNotFoundException or InvalidDataException or Newtonsoft.Json.JsonException)
            {
                MessageBox.Show(this, e.Message, "Open managed dump", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void ShowCodeBrowser()
        {
            if (Il2CppSession.Current is not { } session)
            {
                if (MessageBox.Show(this, "No managed dump is loaded. Dump the game's managed code with Cpp2IL now?", "Code browser", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    DumpManagedCode();
                if (Il2CppSession.Current is not { } dumped)
                    return;
                session = dumped;
            }
            new CodeBrowserForm(session).Show(this);
        }

        /// <summary>The script class and assembly of a MonoBehaviour, and where its field layout came from.</summary>
        private static string MonoBehaviourScriptHeader(MonoBehaviour behaviour, string typeTreeSource)
        {
            var header = behaviour.m_Script.TryGet(out var script)
                ? $"// Script: {(string.IsNullOrEmpty(script.m_Namespace) ? "" : script.m_Namespace + ".")}{script.m_ClassName}  Assembly: {script.m_AssemblyName}"
                : "// Script: unresolved (the MonoScript is in a bundle that is not loaded)";
            return header + Environment.NewLine + "// Fields: " + typeTreeSource + Environment.NewLine;
        }
    }
}

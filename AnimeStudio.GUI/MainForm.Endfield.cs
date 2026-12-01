#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;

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
            menu.DropDownItems.Add(new ToolStripMenuItem("Export resources repository...", null, (_, _) => new ToolRunnerForm("export-resources").Show(this)));
            menu.DropDownItems.Add(new ToolStripMenuItem("Export videos with soundtrack...", null, (_, _) => new VideoExportForm(null).Show(this)));
            menu.DropDownItems.Add(new ToolStripMenuItem("Export audio...", null, (_, _) => new AudioExportForm(RememberedGameFolder()).Show(this)));
            menu.DropDownItems.Add(new ToolStripSeparator());
            menu.DropDownItems.Add(new ToolStripMenuItem("Dump managed code (Cpp2IL)...", null, (_, _) => DumpManagedCode()));
            menu.DropDownItems.Add(new ToolStripMenuItem("Open managed dump...", null, (_, _) => OpenManagedDump()));
            menu.DropDownItems.Add(new ToolStripMenuItem("Code browser", null, (_, _) => ShowCodeBrowser()));
            menu.DropDownItems.Add(new ToolStripSeparator());
            menu.DropDownItems.Add(new ToolStripMenuItem("Command-line tools...", null, (_, _) => new ToolRunnerForm().Show(this)));
            menuStrip1.Items.Insert(Math.Max(0, menuStrip1.Items.IndexOf(miscToolStripMenuItem)), menu);
            Il2CppSession.RestoreLast();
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

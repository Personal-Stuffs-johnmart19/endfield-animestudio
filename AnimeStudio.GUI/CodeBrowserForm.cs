#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using AnimeStudio.Il2Cpp;

namespace AnimeStudio.GUI
{
    /// <summary>Assemblies, namespaces and types of the current IL2CPP dump with fields, offsets and method addresses.</summary>
    internal sealed class CodeBrowserForm : Form
    {
        private const int MaxSearchResults = 5000;

        private readonly Il2CppSession _session;
        private readonly TextBox _search = new() { Dock = DockStyle.Fill, PlaceholderText = "Type name, member name or address (0x...) - Enter to search" };
        private readonly TreeView _tree = new() { Dock = DockStyle.Fill, HideSelection = false };
        private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
        private readonly TextBox _declaration = CodeBox();
        private readonly TextBox _cs = CodeBox();
        private readonly TextBox _isil = CodeBox();
        private readonly Label _status = new() { Dock = DockStyle.Bottom, Height = 22, AutoEllipsis = true };
        private AddressMap? _map;
        private CancellationTokenSource? _searchCts;

        public CodeBrowserForm(Il2CppSession session)
        {
            _session = session;
            Text = "Code browser - " + session.Folder;
            Size = new Size(1280, 820);
            StartPosition = FormStartPosition.CenterParent;

            _tabs.TabPages.Add(new TabPage("Declaration") { Controls = { _declaration } });
            _tabs.TabPages.Add(new TabPage("C#") { Controls = { _cs } });
            _tabs.TabPages.Add(new TabPage("ISIL") { Controls = { _isil } });

            var left = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2 };
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.Controls.Add(_search, 0, 0);
            left.Controls.Add(_tree, 0, 1);

            var split = new SplitContainer { Dock = DockStyle.Fill };
            Load += (_, _) => split.SplitterDistance = 460;
            split.Panel1.Controls.Add(left);
            split.Panel2.Controls.Add(_tabs);
            Controls.Add(split);
            Controls.Add(_status);

            _tree.BeforeExpand += (_, e) => Populate(e.Node!);
            _tree.AfterSelect += (_, e) => Show(e.Node?.Tag as AddressMapType);
            _search.KeyDown += async (_, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    await SearchAsync(_search.Text);
                }
            };
            Shown += async (_, _) => await LoadMapAsync();
        }

        private static TextBox CodeBox() => new()
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
            Font = new System.Drawing.Font(FontFamily.GenericMonospace, 9.5f),
        };

        private async Task LoadMapAsync()
        {
            _status.Text = "Loading il2cpp-map.json (about 10 s for Endfield)...";
            UseWaitCursor = true;
            try
            {
                _map = await _session.MapAsync();
                FillAssemblies(_map.Types);
                _status.Text = $"{_map.Types.Count:N0} types in {_map.Types.Select(t => t.Assembly).Distinct().Count()} assemblies. "
                    + $"CodeRegistration {_map.CodeRegistration}, MetadataRegistration {_map.MetadataRegistration}."
                    + (_session.CsFolder == null ? " No C# output in this dump." : "")
                    + (_session.IsilFolder == null ? " No ISIL output in this dump." : "");
            }
            catch (Exception e) when (e is IOException or InvalidDataException or Newtonsoft.Json.JsonException)
            {
                _status.Text = "Could not load the address map: " + e.Message;
            }
            finally
            {
                UseWaitCursor = false;
            }
        }

        private void FillAssemblies(IEnumerable<AddressMapType> types)
        {
            _tree.BeginUpdate();
            _tree.Nodes.Clear();
            foreach (var assembly in types.GroupBy(t => t.Assembly).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
            {
                var node = new TreeNode($"{assembly.Key} ({assembly.Count():N0})") { Tag = assembly.ToList() };
                node.Nodes.Add(new TreeNode("..."));
                _tree.Nodes.Add(node);
            }
            _tree.EndUpdate();
        }

        /// <summary>Children are created on expand: Endfield has 62,019 types, too many for one tree fill.</summary>
        private void Populate(TreeNode node)
        {
            if (node.Tag is not List<AddressMapType> types || node.Nodes.Count != 1 || node.Nodes[0].Tag != null)
                return;
            _tree.BeginUpdate();
            node.Nodes.Clear();
            var isAssembly = node.Parent == null;
            if (isAssembly)
            {
                foreach (var ns in types.GroupBy(t => string.IsNullOrEmpty(t.Namespace) ? "-" : t.Namespace).OrderBy(g => g.Key, StringComparer.Ordinal))
                {
                    var child = new TreeNode($"{ns.Key} ({ns.Count():N0})") { Tag = ns.ToList() };
                    child.Nodes.Add(new TreeNode("..."));
                    node.Nodes.Add(child);
                }
            }
            else
            {
                foreach (var type in types.OrderBy(t => t.FullName, StringComparer.Ordinal))
                    node.Nodes.Add(new TreeNode($"{type.FullName[(type.Namespace.Length > 0 ? type.Namespace.Length + 1 : 0)..]}  [{type.Kind}]") { Tag = type });
            }
            _tree.EndUpdate();
        }

        private async Task SearchAsync(string text)
        {
            if (_map == null)
                return;
            _searchCts?.Cancel();
            _searchCts = new CancellationTokenSource();
            var token = _searchCts.Token;
            if (string.IsNullOrWhiteSpace(text))
            {
                FillAssemblies(_map.Types);
                return;
            }
            _status.Text = $"Searching for '{text}'...";
            var map = _map;
            var results = await Task.Run(() => map.Search(text).Take(MaxSearchResults + 1).ToList(), token);
            if (token.IsCancellationRequested)
                return;
            _tree.BeginUpdate();
            _tree.Nodes.Clear();
            foreach (var type in results.Take(MaxSearchResults))
                _tree.Nodes.Add(new TreeNode($"{type.FullName}  [{type.Assembly}]") { Tag = type });
            _tree.EndUpdate();
            _status.Text = results.Count > MaxSearchResults
                ? $"More than {MaxSearchResults:N0} types match '{text}'; showing the first {MaxSearchResults:N0}. Refine the search."
                : $"{results.Count:N0} types match '{text}'. Clear the search box and press Enter to browse by assembly.";
            if (results.Count == 1)
                _tree.SelectedNode = _tree.Nodes[0];
        }

        private void Show(AddressMapType? type)
        {
            if (type == null)
                return;
            _declaration.Text = type.Describe().Replace("\n", "\r\n");
            _cs.Text = ReadTypeFile(type, isil: false, "C#", "cs");
            _isil.Text = ReadTypeFile(type, isil: true, "ISIL", "isil");
        }

        private string ReadTypeFile(AddressMapType type, bool isil, string what, string output)
        {
            if ((isil ? _session.IsilFolder : _session.CsFolder) == null)
                return $"This dump has no {what} output. Dump again with \"{(isil ? "ISIL per type" : "Diffable C#")}\" checked (CLI: --outputs {output}).";
            var path = _session.FindTypeFile(type, isil);
            if (path == null)
                return $"No {what} file was written for {type.FullName}.";
            var text = File.ReadAllText(path);
            const int limit = 4 << 20;
            return (text.Length > limit ? text[..limit] + $"\n\n... truncated; the full file is {path}" : text).Replace("\r\n", "\n").Replace("\n", "\r\n");
        }
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using AnimeStudio.Packages;
using AnimeStudio.Packages.Catalogue;
using AnimeStudio.Packages.Download;
using AnimeStudio.Packages.History;
using AnimeStudio.Packages.Install;
using AnimeStudio.Packages.Manifests;

namespace AnimeStudio.GUI.PackageBrowser
{
    /// <summary>Row of the catalogue list.</summary>
    public sealed record CatRow(CatalogueItem Item)
    {
        public string Remote => Item.Check is null ? "?" : Item.Check.Ok ? "ok" : "no";
        public string Local => Item.Local?.ToString() ?? "-";
        public string Kind => Item.Kind.ToString();
        public string SizeText => Item.Size is { } s ? Format.Bytes(s) : Item.Check?.Size is { } c ? Format.Bytes(c) : "";
        public string Path => Item.Source + "/" + Item.Path;
        public string Note => Item.Check is { Ok: false, Error: { } e } ? e : Item.Note ?? "";
    }

    /// <summary>Row of the version list.</summary>
    public sealed record VersionRow(VersionIndexEntry Entry)
    {
        public string Kind => Entry.Kind switch
        {
            PackageKind.Full => "full",
            PackageKind.Predownload => "predownload",
            _ => string.IsNullOrEmpty(Entry.PatchInfoUrl) ? "patch" : "patch-v2",
        };
        public string Label => Entry.Label;
        public string Platform => Entry.Platform;
        public string FirstSeen => Entry.FirstSeen is { } d && d != DateTimeOffset.MinValue ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
        public string Size => Format.Bytes(Entry.DownloadSize);
        public int Parts => Entry.Parts.Count;
        public string Available => Entry.Availability is null ? "?" : Entry.Availability.Available ? "yes" : "no";
        public string Sources => string.Join(", ", Entry.Sources) + (Entry.Availability is { Available: false, Note: { } n } ? "  (" + n + ")" : "");
    }

    /// <summary>Row of the file list.</summary>
    public sealed record FileRow(FileEntry Entry, string Change)
    {
        public string SizeText => Format.Bytes(Entry.Size);
        public string Md5 => Entry.Md5;
        public string Path => Entry.Path;
    }

    /// <summary>Row of the install comparison list. Serialized into the install-scan cache.</summary>
    public sealed record InstallRow(
        string Category,
        InstallCategory Totals,
        List<DownloadRequest> Requests,
        int FetchedCount = 0,
        long RemainingBytes = -1,
        List<InstallApplyItem>? ApplyItems = null,
        ResourceIndexUpdate? IndexUpdate = null)
    {
        public int Files => Totals.Files;
        public string Listed => Format.Bytes(Totals.Bytes);
        public int Present => Totals.Present;
        public int Missing => Totals.Missing;
        public int Different => Totals.Different;
        public string FetchedText => Requests.Count == 0 ? "-" : $"{FetchedCount}/{Requests.Count}";
        public string ToFetch => Format.Bytes(RemainingBytes >= 0 ? RemainingBytes : Totals.MissingBytes);
    }

    /// <summary>Row of the server snapshots list.</summary>
    public sealed record SnapshotRow(AnimeStudio.Packages.Cache.SnapshotSummary Summary)
    {
        public string Source => Summary.Source;
        public string SizeText => Format.Bytes(Summary.Size);
        public string Path => Summary.Path;
    }

    /// <summary>Row of the VFS viewer list.</summary>
    public sealed record VfsRow(FileEntry Entry, string Category, string LocalStatus)
    {
        public string TypeText => Entry.Type is { } t ? t.ToString(CultureInfo.InvariantCulture) : "-";
        public string SizeText => Format.Bytes(Entry.Size);
        public string Md5 => Entry.Md5;
        public string Path => Entry.Path;
    }

    /// <summary>Virtual details list of row records: any number of rows, cells built only when shown.</summary>
    internal sealed class RowList<T> : ListView where T : class
    {
        private readonly Func<T, string>[] _cells;
        private IReadOnlyList<T>? _items;

        public RowList(params (string Header, int Width, Func<T, string> Cell)[] columns)
        {
            Dock = DockStyle.Fill;
            View = View.Details;
            FullRowSelect = true;
            VirtualMode = true;
            HideSelection = false;
            _cells = columns.Select(c => c.Cell).ToArray();
            foreach (var (header, width, _) in columns)
                Columns.Add(header, width);
            RetrieveVirtualItem += (_, e) =>
            {
                var row = _items![e.ItemIndex];
                e.Item = new ListViewItem(_cells.Select(cell => cell(row)).ToArray());
            };
        }

        /// <summary>The shown rows, or null.</summary>
        [System.ComponentModel.Browsable(false)]
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public IReadOnlyList<T>? ItemsSource
        {
            get => _items;
            set
            {
                SelectedIndices.Clear();
                _items = value;
                VirtualListSize = value?.Count ?? 0;
                Invalidate();
            }
        }

        /// <summary>The focused selected row, else the first selected one.</summary>
        public T? SelectedItem => _items == null || SelectedIndices.Count == 0 ? null
            : FocusedItem is { Selected: true } focused ? _items[focused.Index] : _items[SelectedIndices[0]];

        /// <summary>Selected rows in list order.</summary>
        public IEnumerable<T> SelectedRows => _items == null ? Enumerable.Empty<T>()
            : SelectedIndices.Cast<int>().Order().Select(i => _items[i]).ToList();

        /// <summary>Selects one row by index.</summary>
        public void SelectIndex(int index)
        {
            if (_items == null || index < 0 || index >= _items.Count) return;
            SelectedIndices.Clear();
            SelectedIndices.Add(index);
            EnsureVisible(index);
        }
    }

    /// <summary>Folder tree of a <see cref="ManifestTreeNode"/>, filled lazily as nodes are expanded.</summary>
    internal static class FolderTree
    {
        private static readonly object Placeholder = new();

        public static TreeView Create(Action<ManifestTreeNode> selected)
        {
            var tree = new TreeView { Dock = DockStyle.Fill, HideSelection = false };
            tree.BeforeExpand += (_, e) =>
            {
                if (e.Node is not { Tag: ManifestTreeNode node } treeNode || treeNode.Nodes.Count != 1 || treeNode.Nodes[0].Tag != Placeholder)
                    return;
                tree.BeginUpdate();
                treeNode.Nodes.Clear();
                foreach (var child in node.Folders)
                    treeNode.Nodes.Add(Make(child));
                tree.EndUpdate();
            };
            tree.AfterSelect += (_, e) =>
            {
                if (e.Node?.Tag is ManifestTreeNode node)
                    selected(node);
            };
            return tree;
        }

        public static void Fill(TreeView tree, ManifestTreeNode root)
        {
            tree.BeginUpdate();
            tree.Nodes.Clear();
            foreach (var folder in root.Folders)
                tree.Nodes.Add(Make(folder));
            tree.EndUpdate();
        }

        private static TreeNode Make(ManifestTreeNode node)
        {
            var item = new TreeNode($"{node.Name}  ({node.FileCount:N0}, {Format.Bytes(node.TotalSize)})") { Tag = node };
            if (node.Folders.Any())
                item.Nodes.Add(new TreeNode("...") { Tag = Placeholder });
            return item;
        }
    }

    /// <summary>Preview windows for text, images and binary headers.</summary>
    internal static class PreviewDialogs
    {
        public static void ShowText(IWin32Window owner, string title, string text, string subtitle)
        {
            using var form = new Form { Text = title, Size = new Size(960, 640), StartPosition = FormStartPosition.CenterParent, MinimizeBox = false };
            var box = new TextBox
            {
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
                Font = new System.Drawing.Font(FontFamily.GenericMonospace, 9f), Text = text.ReplaceLineEndings("\r\n"),
            };
            form.Controls.Add(box);
            if (!string.IsNullOrEmpty(subtitle))
                form.Controls.Add(new Label { Dock = DockStyle.Top, AutoEllipsis = true, Height = 22, Text = subtitle, Padding = new Padding(4) });
            form.ShowDialog(owner);
        }

        public static void ShowFile(IWin32Window owner, string title, string filePath, string url, string? md5)
        {
            var ext = Path.GetExtension(filePath).ToLowerInvariant();
            var info = new FileInfo(filePath);
            var meta = $"{filePath}  •  {Format.Bytes(info.Length)}" + (string.IsNullOrEmpty(md5) ? "" : $"  •  MD5 {md5}");
            if (ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" && TryLoadImage(filePath) is { } image)
            {
                using var form = new Form { Text = title, Size = new Size(960, 680), StartPosition = FormStartPosition.CenterParent, MinimizeBox = false };
                form.Controls.Add(new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, Image = image });
                form.Controls.Add(new Label { Dock = DockStyle.Top, AutoEllipsis = true, Height = 22, Text = meta, Padding = new Padding(4) });
                form.FormClosed += (_, _) => image.Dispose();
                form.ShowDialog(owner);
                return;
            }
            if (ext is ".json" or ".txt" or ".md" or ".html" or ".xml" or ".lua" or ".ini" or ".cfg" or ".csv")
            {
                using var stream = File.OpenRead(filePath);
                var buffer = new byte[(int)Math.Min(stream.Length, 256 * 1024)];
                var read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
                var text = Encoding.UTF8.GetString(buffer, 0, read);
                ShowText(owner, title, ext == ".json" && stream.Length <= buffer.Length ? Json.Pretty(text) : text, meta);
                return;
            }
            ShowText(owner, title, HexHeader(filePath, info.Length, url, md5), "");
        }

        private static Image? TryLoadImage(string path)
        {
            try
            {
                // Load from memory so the file is not kept open.
                return Image.FromStream(new MemoryStream(File.ReadAllBytes(path)));
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        private static string HexHeader(string filePath, long length, string url, string? md5)
        {
            var buffer = new byte[Math.Min(length, 2048)];
            using (var stream = File.OpenRead(filePath))
                stream.ReadExactly(buffer);
            var sb = new StringBuilder();
            sb.AppendLine($"File: {filePath}");
            sb.AppendLine($"Size: {Format.Bytes(length)} ({length:N0} bytes)");
            if (!string.IsNullOrEmpty(md5)) sb.AppendLine($"MD5:  {md5}");
            if (!string.IsNullOrEmpty(url)) sb.AppendLine($"URL:  {url}");
            sb.AppendLine();
            sb.AppendLine($"First {buffer.Length} bytes (hex + ASCII):");
            for (var offset = 0; offset < buffer.Length; offset += 16)
            {
                sb.Append(CultureInfo.InvariantCulture, $"{offset:X8}  ");
                for (var i = 0; i < 16; i++)
                    sb.Append(offset + i < buffer.Length ? buffer[offset + i].ToString("X2", CultureInfo.InvariantCulture) + " " : "   ");
                sb.Append(" |");
                for (var i = 0; i < 16 && offset + i < buffer.Length; i++)
                    sb.Append(buffer[offset + i] is >= 32 and <= 126 ? (char)buffer[offset + i] : '.');
                sb.AppendLine("|");
            }
            return sb.ToString();
        }
    }

    internal static class Json
    {
        public static string Pretty(string raw)
        {
            try
            {
                using var document = System.Text.Json.JsonDocument.Parse(raw);
                return System.Text.Json.JsonSerializer.Serialize(document.RootElement, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
            }
            catch (System.Text.Json.JsonException)
            {
                return raw;
            }
        }
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using AnimeStudio.Endfield;
using AnimeStudio.Il2Cpp;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.GUI
{
    /// <summary>
    /// Every logical file of the Endfield VFS (Persistent over StreamingAssets): blocks, files, a decoded preview
    /// (tables, Lua, MemoryPack JsonData and lip sync, CompressData, text) and decoded export. Unity bundles open in
    /// the main asset list.
    /// </summary>
    internal sealed class EndfieldDataBrowserForm : Form
    {
        private sealed record VfsFile(EndfieldVfsCatalogEntry Entry, EndfieldVfsBlockType Block, EndfieldVfsChunkInfo Chunk, EndfieldVfsFileInfo File);

        private readonly MainForm _main;
        private readonly string _gameFolder;
        private readonly ListBox _blocks = new() { Dock = DockStyle.Fill, IntegralHeight = false };
        private readonly TextBox _filter = new() { Dock = DockStyle.Fill, PlaceholderText = "Filter by path (Enter)" };
        private readonly ListView _files = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, VirtualMode = true, HideSelection = false };
        private readonly TextBox _preview = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new System.Drawing.Font(FontFamily.GenericMonospace, 9.5f) };
        private readonly Button _openBundle = new() { Text = "Open chunk in asset list", AutoSize = true, Enabled = false };
        private readonly Button _export = new() { Text = "Export selected (decoded)...", AutoSize = true, Enabled = false };
        private readonly Button _cancel = new() { Text = "Cancel", AutoSize = true, Enabled = false };
        private readonly ProgressBar _progress = new() { Width = 220 };
        private readonly Label _status = new() { AutoSize = false, Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        private EndfieldVfsLoader? _loader;
        private readonly Dictionary<string, List<VfsFile>> _byBlock = new(StringComparer.Ordinal);
        private List<VfsFile> _shown = new();
        private CancellationTokenSource? _previewCts;
        private CancellationTokenSource? _exportCts;
        private MemoryPackDataDecoder? _memoryPack;
        private string? _memoryPackError;

        public EndfieldDataBrowserForm(MainForm main, string gameFolder)
        {
            _main = main;
            _gameFolder = gameFolder;
            Text = "Endfield game data - " + gameFolder;
            Size = new Size(1500, 900);
            StartPosition = FormStartPosition.CenterParent;

            _files.Columns.Add("Path", 640);
            _files.Columns.Add("Size", 110, HorizontalAlignment.Right);
            _files.Columns.Add("Chunk", 290);
            _files.RetrieveVirtualItem += (_, e) =>
            {
                var f = _shown[e.ItemIndex];
                e.Item = new ListViewItem(new[] { f.File.FileName, f.File.Length.ToString("N0"), f.Chunk.FileName });
            };
            _files.SelectedIndexChanged += async (_, _) => await PreviewSelectedAsync();
            _blocks.SelectedIndexChanged += (_, _) => ShowBlock();
            _filter.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    ShowBlock();
                }
            };
            _openBundle.Click += (_, _) => OpenSelectedChunk();
            _export.Click += async (_, _) => await ExportSelectedAsync();
            _cancel.Click += (_, _) => _exportCts?.Cancel();

            var middle = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2 };
            middle.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            middle.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            middle.Controls.Add(_filter, 0, 0);
            middle.Controls.Add(_files, 0, 1);

            var inner = new SplitContainer { Dock = DockStyle.Fill };
            inner.Panel1.Controls.Add(_blocks);
            inner.Panel2.Controls.Add(middle);
            var outer = new SplitContainer { Dock = DockStyle.Fill };
            outer.Panel1.Controls.Add(inner);
            outer.Panel2.Controls.Add(_preview);

            var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 36, ColumnCount = 5 };
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bottom.Controls.Add(_openBundle, 0, 0);
            bottom.Controls.Add(_export, 1, 0);
            bottom.Controls.Add(_cancel, 2, 0);
            bottom.Controls.Add(_progress, 3, 0);
            bottom.Controls.Add(_status, 4, 0);
            Controls.Add(outer);
            Controls.Add(bottom);

            // Splitter distances only stick once the containers have their real size.
            Load += (_, _) =>
            {
                outer.SplitterDistance = ClientSize.Width * 11 / 20;
                inner.SplitterDistance = 230;
                _files.Columns[0].Width = Math.Max(300, outer.SplitterDistance - 230 - 420);
            };
            Shown += async (_, _) => await LoadCatalogAsync();
            FormClosing += (_, _) =>
            {
                _previewCts?.Cancel();
                _exportCts?.Cancel();
            };
        }

        /// <summary>Endfield_Data/Persistent is primary and StreamingAssets the fallback, as the game loads them.</summary>
        public static (string Primary, string? Fallback)? FindVfsRoots(string folder)
        {
            var input = EndfieldVfsInput.Find(folder);
            return input == null ? null : (input.Primary, input.Fallback);
        }

        private async Task LoadCatalogAsync()
        {
            var roots = FindVfsRoots(_gameFolder);
            if (roots == null)
            {
                _status.Text = $"No VFS folder under {_gameFolder}. Open the game folder: the one that contains Endfield_Data.";
                return;
            }
            _status.Text = "Reading block metadata...";
            UseWaitCursor = true;
            try
            {
                var (loader, catalog) = await Task.Run(() =>
                {
                    var l = new EndfieldVfsLoader(roots.Value.Primary, roots.Value.Fallback);
                    return (l, l.DiscoverCatalog());
                });
                _loader = loader;
                foreach (var entry in catalog)
                {
                    var info = entry.CanonicalInfo;
                    if (info == null)
                        continue;
                    var name = info.BlockType == EndfieldVfsBlockType.Raw ? $"Unknown_{info.BlockTypeValue}_{entry.HashDirectory}" : info.BlockType.ToString();
                    _byBlock[name] = info.Chunks.SelectMany(c => c.Files.Select(f => new VfsFile(entry, info.BlockType, c, f))).OrderBy(f => f.File.FileName, StringComparer.Ordinal).ToList();
                }
                _blocks.BeginUpdate();
                foreach (var (name, files) in _byBlock.OrderByDescending(b => b.Value.Count))
                    _blocks.Items.Add($"{name} ({files.Count:N0})");
                _blocks.EndUpdate();
                _status.Text = $"{_byBlock.Values.Sum(f => f.Count):N0} files in {_byBlock.Count} blocks. Select a block, then a file to preview it.";
                if (_blocks.Items.Count > 0)
                    _blocks.SelectedIndex = 0;
            }
            catch (Exception e) when (e is IOException or EndfieldVfsException or UnauthorizedAccessException)
            {
                _status.Text = "Could not read the VFS: " + e.Message;
            }
            finally
            {
                UseWaitCursor = false;
            }
        }

        private string? SelectedBlock => _blocks.SelectedItem is string s ? s[..s.LastIndexOf(" (", StringComparison.Ordinal)] : null;

        private void ShowBlock()
        {
            if (SelectedBlock is not { } block || !_byBlock.TryGetValue(block, out var files))
                return;
            var filter = _filter.Text.Trim();
            _shown = filter.Length == 0 ? files : files.Where(f => f.File.FileName.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
            _files.VirtualListSize = 0;
            _files.VirtualListSize = _shown.Count;
            _status.Text = $"{block}: {_shown.Count:N0} files{(filter.Length > 0 ? $" matching '{filter}'" : "")}.";
        }

        private List<VfsFile> SelectedFiles() => _files.SelectedIndices.Cast<int>().Select(i => _shown[i]).ToList();

        private async Task PreviewSelectedAsync()
        {
            var selected = SelectedFiles();
            _export.Enabled = selected.Count > 0 && _exportCts == null;
            _openBundle.Enabled = selected.Count > 0 && selected.All(f => IsBundle(f.Block));
            if (selected.Count != 1 || _loader == null)
                return;
            _previewCts?.Cancel();
            var cts = _previewCts = new CancellationTokenSource();
            var file = selected[0];
            _preview.Text = "Decoding...";
            try
            {
                var text = await Task.Run(() => Preview(file, cts.Token), cts.Token);
                if (!cts.IsCancellationRequested)
                    _preview.Text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                _preview.Text = $"{file.File.FileName} could not be decoded: {e.GetType().Name}: {e.Message}";
            }
        }

        private static bool IsBundle(EndfieldVfsBlockType block) => block is EndfieldVfsBlockType.Bundle or EndfieldVfsBlockType.InitialBundle;

        private static bool IsMemoryPackBlock(EndfieldVfsBlockType block)
            => block is EndfieldVfsBlockType.JsonData or EndfieldVfsBlockType.JsonLipChinese or EndfieldVfsBlockType.JsonLipEnglish or EndfieldVfsBlockType.JsonLipJapanese or EndfieldVfsBlockType.JsonLipKorean;

        private const long MaxPreviewBytes = 256L << 20;

        private byte[] Read(VfsFile f, bool verifyMd5 = false)
        {
            using var output = new MemoryStream(checked((int)f.File.Length));
            _loader!.ExtractFileFromPath(_loader.ResolveChunkPath(f.Entry, f.Chunk), f.Chunk, f.File, output, verifyMd5);
            return output.ToArray();
        }

        private string Preview(VfsFile f, CancellationToken token)
        {
            var header = $"{f.Block}  {f.File.FileName}\r\n{f.File.Length:N0} bytes in chunk {f.Chunk.FileName}\r\n\r\n";
            if (IsBundle(f.Block))
                return header + "Unity asset bundle. Use \"Open chunk in asset list\" to browse, preview and export its assets.";
            if (f.Block is EndfieldVfsBlockType.Video or EndfieldVfsBlockType.AuditVideo)
                return header + "CRI USM video. Export converts it to MP4 with ffmpeg (ANIMESTUDIO_FFMPEG, next to the app or on PATH), or writes the demuxed video and audio streams without it.";
            if (f.File.Length > MaxPreviewBytes)
                return header + $"Too large to preview ({f.File.Length / (1 << 20):N0} MB). Export it instead"
                    + (f.Block.ToString().Contains("Audio") ? "; Wwise packages are split into BNK and WEM files by the CLI vfs-extract command." : ".");

            var data = Read(f);
            token.ThrowIfCancellationRequested();
            var (text, _, _) = Decode(f, data, preview: true);
            return header + text;
        }

        /// <summary>The decoded text of a file, the extension it exports with, and whether decoding succeeded.</summary>
        private (string Text, string Extension, bool Decoded) Decode(VfsFile f, byte[] data, bool preview = false)
        {
            if (IsStructuredBinary(f))
            {
                using var json = new StringWriter();
                WriteStructuredBinary(f, data, json, preview);
                return (json.ToString(), ".json", true);
            }
            switch (f.Block)
            {
                case EndfieldVfsBlockType.Table:
                    var table = EndfieldSparkBuffer.ParseBytes(data);
                    return (table.Data.ToString(Formatting.Indented), ".json", true);
                case EndfieldVfsBlockType.Lua:
                    return (EndfieldDumpProcessors.DecodeLuaText(data, Path.GetFileName(f.File.FileName)), "", true);
                case EndfieldVfsBlockType.ExtendData:
                case EndfieldVfsBlockType.InitialExtendData:
                    if (f.File.FileName.EndsWith("CompressData.bin", StringComparison.OrdinalIgnoreCase))
                    {
                        var document = EndfieldCompressData.Decode(data);
                        return (new JArray(document.Records.Select(r => r.Json)).ToString(Formatting.Indented), ".json", true);
                    }
                    break;
            }

            if (IsMemoryPackBlock(f.Block))
            {
                if (MemoryPackDataDecoder.IsTextJson(data))
                    return (Encoding.UTF8.GetString(data), "", true);
                lock (_decodeGate)
                    return DecodeMemoryPack(f, data);
            }

            if (LooksLikeText(data))
                return (Encoding.UTF8.GetString(data), "", true);
            return (HexDump(data), "", false);
        }

        private static bool IsStructuredBinary(VfsFile file) =>
            file.Block == EndfieldVfsBlockType.BundleManifest ||
            (file.Block is EndfieldVfsBlockType.ExtendData or EndfieldVfsBlockType.InitialExtendData &&
                Path.GetFileName(file.File.FileName).ToLowerInvariant() is "facbonetrs.bin" or "stringpathhash.bin" or "initstringpathhash.bin");

        private static void WriteStructuredBinary(VfsFile file, byte[] data, TextWriter writer, bool preview)
        {
            if (file.Block == EndfieldVfsBlockType.BundleManifest)
                EndfieldBundleManifest.WriteJson(data, writer, includeRecords: !preview);
            else if (Path.GetFileName(file.File.FileName).Equals("FacBoneTRS.bin", StringComparison.OrdinalIgnoreCase))
                EndfieldFacBoneTrs.WriteJson(data, writer, includeFrames: !preview);
            else if (preview)
                writer.Write("String path hash index. Export the selected file to write its hash and path rows to JSON.");
            else
                EndfieldPathHashIndex.WriteJson(data, writer);
        }

        /// <summary>Preview and export share one decoder, whose learned roots are not thread-safe.</summary>
        private readonly object _decodeGate = new();

        private (string Text, string Extension, bool Decoded) DecodeMemoryPack(VfsFile f, byte[] data)
        {
            {
                var decoder = MemoryPack();
                if (decoder == null)
                    return ($"MemoryPack binary. {_memoryPackError}\r\n\r\n" + HexDump(data), "", false);
                var directory = MemoryPackDirectory(f.File.FileName);
                if (directory != null)
                {
                    var siblings = _byBlock[SelectedBlockName(f)].Where(s => MemoryPackDirectory(s.File.FileName) == directory).ToList();
                    var step = Math.Max(1, siblings.Count / 12);
                    decoder.LearnRoot(directory, siblings.Where((_, i) => i % step == 0).Take(12).Select(s => (Func<byte[]>)(() => Read(s))).ToList());
                }
                var result = decoder.DecodeFile(f.File.FileName, directory ?? "", data);
                if (result.Exact)
                    return (MemoryPackDataDecoder.Document(result).ToString(Formatting.Indented), ".json".Equals(Path.GetExtension(f.File.FileName), StringComparison.OrdinalIgnoreCase) ? "" : ".json", true);
                return ($"MemoryPack decoding failed ({result.Root}): {result.Error}\r\n\r\n" + HexDump(data), "", false);
            }
        }

        private string SelectedBlockName(VfsFile f) => _byBlock.First(b => b.Value.Count > 0 && b.Value[0].Entry == f.Entry).Key;

        /// <summary>JsonData roots are per top-level folder under Data/Json (lip sync: LipSync).</summary>
        private static string? MemoryPackDirectory(string path)
        {
            var parts = path.Replace('\\', '/').Split('/');
            var json = Array.FindIndex(parts, p => p.Equals("Json", StringComparison.OrdinalIgnoreCase));
            return json >= 0 && json + 1 < parts.Length ? parts[json + 1] : null;
        }

        private MemoryPackDataDecoder? MemoryPack()
        {
            if (_memoryPack != null || _memoryPackError != null)
                return _memoryPack;
            var session = Il2CppSession.Current;
            if (session?.SchemaPath == null)
            {
                _memoryPackError = "Decoding needs the MemoryPack schema: run Endfield > Dump managed code (Cpp2IL), then reopen this window.";
                return null;
            }
            var pool = new List<string>();
            var poolFiles = _byBlock.TryGetValue(nameof(EndfieldVfsBlockType.JsonData), out var jsonData)
                ? jsonData.Where(f => MemoryPackStringPool.PoolIndex(Path.GetFileName(f.File.FileName)) != null)
                    .OrderBy(f => MemoryPackStringPool.PoolIndex(Path.GetFileName(f.File.FileName))).ToList()
                : new List<VfsFile>();
            if (poolFiles.Count == 0)
            {
                _memoryPackError = "The JsonData block has no StringPool files.";
                return null;
            }
            foreach (var file in poolFiles)
                MemoryPackStringPool.Append(Read(file), pool, file.File.FileName);
            _memoryPack = new MemoryPackDataDecoder(new MemoryPackDecoder(session.SchemaAsync().GetAwaiter().GetResult(), pool));
            return _memoryPack;
        }

        private static bool LooksLikeText(byte[] data)
        {
            var n = Math.Min(data.Length, 4096);
            if (n == 0)
                return true;
            var control = 0;
            for (var i = 0; i < n; i++)
            {
                var b = data[i];
                if (b == 0)
                    return false;
                if (b < 9 || (b > 13 && b < 32))
                    control++;
            }
            return control * 50 < n;
        }

        private static string HexDump(byte[] data, int max = 1024)
        {
            var sb = new StringBuilder();
            for (var i = 0; i < Math.Min(data.Length, max); i += 16)
            {
                var line = data.AsSpan(i, Math.Min(16, data.Length - i));
                sb.Append(i.ToString("X8")).Append("  ");
                foreach (var b in line)
                    sb.Append(b.ToString("X2")).Append(' ');
                sb.Append(' ', (16 - line.Length) * 3 + 1);
                foreach (var b in line)
                    sb.Append(b is >= 32 and < 127 ? (char)b : '.');
                sb.Append("\r\n");
            }
            if (data.Length > max)
                sb.Append($"... {data.Length - max:N0} more bytes");
            return sb.ToString();
        }

        private void OpenSelectedChunk()
        {
            if (_loader == null)
                return;
            if (Studio.Game == null || !Studio.Game.Type.ToString().StartsWith("ArknightsEndfield", StringComparison.Ordinal))
            {
                MessageBox.Show(this, "Select \"Arknights Endfield\" in Options > Specify Game first, so the chunk is decrypted correctly.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var chunks = SelectedFiles().Select(f => _loader.ResolveChunkPath(f.Entry, f.Chunk)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            _main.LoadPaths(null, chunks);
            _main.Activate();
        }

        private void ExportVideo(string root, string relative, string chunkPath, VfsFile file)
        {
            var basePath = Path.ChangeExtension(relative, null)!;
            var staging = EndfieldDumpProcessors.ResolveContainedPath(root, basePath + $".{Guid.NewGuid():N}.partial", rejectReparsePoints: true);
            var input = staging + ".usm";
            IReadOnlyList<string> converted = Array.Empty<string>();
            try
            {
                using (var raw = new FileStream(input, FileMode.CreateNew, FileAccess.Write))
                    _loader!.ExtractFileFromPath(chunkPath, file.Chunk, file.File, raw, verifyMd5: true);
                converted = EndfieldUsmConverter.ConvertFile(input, staging);
                var targets = converted.Select(path => EndfieldDumpProcessors.ResolveContainedPath(root,
                    basePath + path[staging.Length..], rejectReparsePoints: true)).ToArray();
                for (var i = 0; i < targets.Length; i++)
                    File.Move(converted[i], targets[i], overwrite: true);
            }
            finally
            {
                File.Delete(input);
                foreach (var path in converted)
                    File.Delete(path);
            }
        }

        private async Task ExportSelectedAsync()
        {
            var selected = SelectedFiles();
            if (selected.Count == 0 || _loader == null)
                return;
            using var dialog = new FolderBrowserDialog { Description = "Export the selected files (decoded where possible) to" };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            var root = dialog.SelectedPath;
            _exportCts = new CancellationTokenSource();
            var token = _exportCts.Token;
            _export.Enabled = false;
            _cancel.Enabled = true;
            _progress.Maximum = selected.Count;
            _progress.Value = 0;
            int decoded = 0, raw = 0, failed = 0;
            var errors = new List<string>();
            try
            {
                await Task.Run(() =>
                {
                    foreach (var f in selected)
                    {
                        token.ThrowIfCancellationRequested();
                        try
                        {
                            var relative = Path.Combine(f.Block.ToString(), f.File.FileName);
                            string Resolve(string name) => EndfieldDumpProcessors.ResolveContainedPath(root, name, rejectReparsePoints: true);
                            var target = Resolve(relative);
                            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                            var chunkPath = _loader.ResolveChunkPath(f.Entry, f.Chunk);
                            if ((f.Block is EndfieldVfsBlockType.Video or EndfieldVfsBlockType.AuditVideo) &&
                                Path.GetExtension(relative).Equals(".usm", StringComparison.OrdinalIgnoreCase))
                            {
                                ExportVideo(root, relative, chunkPath, f);
                                decoded++;
                            }
                            else if (IsStructuredBinary(f) && f.File.Length <= MaxPreviewBytes)
                            {
                                var jsonPath = Resolve(relative + ".json");
                                var temporary = jsonPath + $".{Guid.NewGuid():N}.partial";
                                try
                                {
                                    var data = Read(f, verifyMd5: true);
                                    using (var writer = new StreamWriter(temporary, false, new UTF8Encoding(false)))
                                        WriteStructuredBinary(f, data, writer, preview: false);
                                    File.Move(temporary, jsonPath, overwrite: true);
                                }
                                finally
                                {
                                    File.Delete(temporary);
                                }
                                decoded++;
                            }
                            else if (f.File.Length > MaxPreviewBytes || IsBundle(f.Block))
                            {
                                var temporary = target + $".{Guid.NewGuid():N}.partial";
                                try
                                {
                                    using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                                        _loader.ExtractFileFromPath(chunkPath, f.Chunk, f.File, output, verifyMd5: true);
                                    File.Move(temporary, Resolve(relative), overwrite: true);
                                }
                                finally
                                {
                                    File.Delete(temporary);
                                }
                                raw++;
                            }
                            else
                            {
                                var data = Read(f, verifyMd5: true);
                                var (text, extension, ok) = Decode(f, data);
                                if (ok)
                                {
                                    File.WriteAllText(Resolve(relative + extension), text, new UTF8Encoding(false));
                                    decoded++;
                                }
                                else
                                {
                                    File.WriteAllBytes(target, data);
                                    raw++;
                                }
                            }
                        }
                        catch (Exception e) when (e is not OperationCanceledException)
                        {
                            failed++;
                            lock (errors)
                                errors.Add($"{f.File.FileName}: {e.Message}");
                        }
                        BeginInvoke(() =>
                        {
                            _progress.Value = Math.Min(_progress.Maximum, _progress.Value + 1);
                            _status.Text = $"Exported {_progress.Value:N0} of {selected.Count:N0}...";
                        });
                    }
                }, token);
                _status.Text = $"Exported {selected.Count:N0} files to {root}: {decoded:N0} decoded, {raw:N0} raw, {failed:N0} failed.";
            }
            catch (OperationCanceledException)
            {
                _status.Text = $"Export cancelled after {decoded + raw + failed:N0} of {selected.Count:N0} files.";
            }
            finally
            {
                _exportCts.Dispose();
                _exportCts = null;
                _cancel.Enabled = false;
                _export.Enabled = SelectedFiles().Count > 0;
            }
            if (errors.Count > 0)
                File.WriteAllLines(Path.Combine(root, "export-failures.txt"), errors);
        }
    }
}

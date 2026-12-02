using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime;
using System.Text;
using System.Threading;
using static AnimeStudio.ImportHelper;

namespace AnimeStudio
{
    public class AssetsManager
    {
        public Game Game;
        public bool Silent = false;
        public bool SkipProcess = false;
        public bool ResolveDependencies = false;

        /// <summary>
        /// With dependency resolution and CAB maps: load only the selected files, and load each dependency bundle the
        /// first time a PPtr points into it, instead of the whole transitive dependency closure up front (for Endfield
        /// that closure is most of the game, tens of gigabytes held in memory per chunk).
        /// </summary>
        public bool LoadDependenciesOnDemand = false;
        private readonly HashSet<string> onDemandTried = new(StringComparer.OrdinalIgnoreCase);
        private bool loadingOnDemand;
        /// <summary>Dependency bundles (CAB names) loaded on demand since the last <see cref="Clear"/>.</summary>
        public int OnDemandDependencyCount { get; private set; }
        /// <summary>The serialized files that were loaded on demand: dependencies, never export selections.</summary>
        public HashSet<SerializedFile> OnDemandFiles { get; } = new();
        /// <summary>
        /// Load only the i-th of n contiguous ranges of the bundles in a selected block file (an Endfield chunk holds ~100k),
        /// so n processes can convert one chunk side by side, each loading only its share; bundles outside the range still
        /// load on demand when referenced. <see cref="BlockSliceApplied"/> tells whether an input was split this way.
        /// </summary>
        public (int Index, int Count) BlockSlice { get; set; } = (0, 1);

        /// <summary>
        /// The bundles [First, End) of range <paramref name="index"/> of <paramref name="count"/>, balanced by bytes rather than
        /// by bundle count (a bundle runs to the next offset, the last one to <paramref name="fileLength"/>), so ranges with a
        /// few large texture bundles don't take far longer than the rest. Every bundle is in exactly one range.
        /// </summary>
        public static (int First, int End) ByteBalancedRange(IReadOnlyList<long> sortedOffsets, long fileLength, int index, int count)
        {
            var n = sortedOffsets.Count;
            if (n == 0 || count <= 1)
                return (0, n);
            var start = sortedOffsets[0];
            var total = Math.Max(1, fileLength - start);
            int Boundary(int k)
            {
                if (k <= 0) return 0;
                if (k >= count) return n;
                var target = start + total * k / count;
                // The first bundle that starts at or after this share of the bytes.
                var lo = 0;
                var hi = n;
                while (lo < hi)
                {
                    var mid = (lo + hi) / 2;
                    if (sortedOffsets[mid] < target) lo = mid + 1; else hi = mid;
                }
                return lo;
            }
            return (Boundary(index), Boundary(index + 1));
        }
        /// <summary>Every bundle offset of one block file (for example from the Endfield VFS metadata), which <see cref="BlockSlice"/> splits.</summary>
        public (string Path, long[] Offsets) BlockOffsets { get; set; }
        public bool BlockSliceApplied { get; private set; }
        // Explicit serialized dependency files (e.g. the selected player's
        // built-in Unity resources). They are parsed with each input batch,
        // independently of filter_data, but do not select export outputs.
        public string[] DependencyFiles = Array.Empty<string>();
        public string SpecifyUnityVersion;
        /// <summary>
        /// Invoked after each bundle/CAB group is loaded from a multi-bundle block.
        /// Used by map builders to process + release streams before the next bundle
        /// so peak RAM stays proportional to one bundle instead of the whole .block.
        /// </summary>
        public Action AfterBundleLoaded;

        /// <summary>Number of cached resource streams (for map-builder flush decisions).</summary>
        public int ResourceFileCount => resourceFileReaders.Count;
        public CancellationTokenSource tokenSource = new CancellationTokenSource();
        public List<SerializedFile> assetsFileList = new List<SerializedFile>();
        private const long CompactingGcThresholdBytes = 512L * 1024 * 1024;
        // Managed heap size measured just after the last compaction, so repeated
        // Clear() calls only pay for a new one once the heap has actually grown
        // again rather than on every call that happens to sit above the
        // threshold.
        private long lastCompactedTotalBytes;
        internal long CompactingGcCount;

        internal Dictionary<string, int> assetsFileIndexCache = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        internal Dictionary<string, BinaryReader> resourceFileReaders = new Dictionary<string, BinaryReader>(StringComparer.OrdinalIgnoreCase);

        internal List<string> importFiles = new List<string>();
        internal HashSet<string> importFilesHash = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal HashSet<string> noexistFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal HashSet<string> assetsFileListHash = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public class AssetFilterDataItem
        {
            public String Source { get; set; }
            public ClassIDType Type { get; set; }
            public String Name { get; set; }
            public long PathID { get; set; }
            public long Offset { get; set; } = -1;
        }

        public class AssetFilterData
        {
            public List<AssetFilterDataItem> Items { get; set; }
        }

        public class AssetFilterDataItemEqualityComparer : IEqualityComparer<AssetFilterDataItem>
        {
            public bool Equals(AssetFilterDataItem d1, AssetFilterDataItem d2)
            {
                if (ReferenceEquals(d1, d2))
                    return true;

                if (d2 is null || d1 is null)
                    return false;

                return d1.Type == d2.Type && d1.PathID == d2.PathID && d1.Name.Equals(d2.Name, StringComparison.OrdinalIgnoreCase);
            }

            public int GetHashCode(AssetFilterDataItem d) => HashCode.Combine(d.Name, d.PathID, d.Type);
        }

        public AssetFilterData FilterData = new AssetFilterData { Items = new List<AssetFilterDataItem>() };
        // Null keeps broad-import diagnostics. Explicit CLI type selections do
        // not turn unrelated opaque class IDs into failures of the requested types.
        public ISet<ClassIDType> RequestedObjectTypes;

        public void SetFilterData(IEnumerable<AssetFilterDataItem> items)
        {
            var selected = items?.ToList();
            FilterData.Items.Clear();
            if (selected != null) FilterData.Items.AddRange(selected);
            // A different selection can have the same number of rows.
            FilterDataIndexCount = -1;
        }

        public Dictionary<string, List<long>> OffsetData = new();
        private int FilterDataIndexCount = -1;
        private Dictionary<string, HashSet<long>> FilterDataOffsetsBySourceKey = new(StringComparer.OrdinalIgnoreCase);

        public void LoadFiles(params string[] files)
        {
            LoadFiles(files, mergeSplitAssets: true);
        }

        /// <param name="mergeSplitAssets">
        /// When false, skips <see cref="ImportHelper.MergeSplitAssets"/> / split-file filtering.
        /// Map builders already do that once up front; repeating it per file re-scans huge directories (HSR).
        /// </param>
        public void LoadFiles(string[] files, bool mergeSplitAssets)
        {
            if (Silent)
            {
                Logger.Silent = true;
                Progress.Silent = true;
            }
          
            if (Game?.Type == GameType.AFKJourney)
            {
                files = OrderFilesForLoading(files);
            }

            string[] toReadFile;
            if (mergeSplitAssets)
            {
                var path = Path.GetDirectoryName(Path.GetFullPath(files[0]));
                MergeSplitAssets(path);
                toReadFile = ProcessingSplitFiles(files.ToList());
            }
            else
            {
                toReadFile = files;
            }

            if (ResolveDependencies && !LoadDependenciesOnDemand)
                toReadFile = AssetsHelper.ProcessDependencies(toReadFile, DependencyRootOffsets(toReadFile));
            Load(toReadFile);

            if (Silent)
            {
                Logger.Silent = false;
                Progress.Silent = false;
            }
        }

        public void LoadPreparedFiles(params string[] files)
        {
            LoadFiles(files, mergeSplitAssets: false);
        }

        public bool EnsureAnimatorAvatarLoaded(Animator animator)
        {
            if (Game?.Type.IsZZZ() != true || animator?.m_Avatar == null)
                return false;

            var avatarPointer = animator.m_Avatar;
            if (avatarPointer.IsNull || avatarPointer.m_FileID <= 0)
                return false;

            var sourceFile = animator.assetsFile;
            if (sourceFile == null || avatarPointer.m_FileID > sourceFile.m_Externals.Count)
                return false;

            var cabName = sourceFile.m_Externals[avatarPointer.m_FileID - 1].fileName;
            var loadedAvatarFile = assetsFileList.FirstOrDefault(file =>
                string.Equals(file.fileName, cabName, StringComparison.OrdinalIgnoreCase));
            if (loadedAvatarFile?.ObjectsDic.TryGetValue(avatarPointer.m_PathID, out var loadedObject) == true
                && loadedObject is Avatar)
            {
                return true;
            }

            if (!AssetsHelper.TryGetCABLocation(cabName, out var fullPath, out var offset)
                || !File.Exists(fullPath))
            {
                Logger.Warning($"Could not locate ZZZ Animator Avatar dependency '{cabName}' pathID={avatarPointer.m_PathID} for '{animator.Name}'. Load a CAB map that covers the character assets.");
                return false;
            }

            AssetsHelper.AddCABOffset(cabName, fullPath, offset);
            LoadFiles(new[] { fullPath }, mergeSplitAssets: false);

            loadedAvatarFile = assetsFileList.FirstOrDefault(file =>
                string.Equals(file.fileName, cabName, StringComparison.OrdinalIgnoreCase));
            return loadedAvatarFile?.ObjectsDic.TryGetValue(avatarPointer.m_PathID, out loadedObject) == true
                && loadedObject is Avatar;
        }

        public void LoadFolder(string path)
        {
            if (Silent)
            {
                Logger.Silent = true;
                Progress.Silent = true;
            }

            MergeSplitAssets(path, true);
            var files = Directory.GetFiles(path, "*.*", SearchOption.AllDirectories).ToList();
            if (Game?.Type == GameType.AFKJourney)
            {
                files = OrderFilesForLoading(files).ToList();
            }
            var toReadFile = ProcessingSplitFiles(files);
            Load(toReadFile);

            if (Silent)
            {
                Logger.Silent = false;
                Progress.Silent = false;
            }
        }

        private void Load(string[] files)
        {
            foreach (var file in files)
            {
                Logger.Verbose($"caching {file} path and name to filter out duplicates");
                importFiles.Add(file);
                importFilesHash.Add(Path.GetFileName(file));
            }

            foreach (var dependency in DependencyFiles)
            {
                var fullPath = Path.GetFullPath(dependency);
                if (!File.Exists(fullPath)) throw new FileNotFoundException("Serialized dependency file is missing", fullPath);
                var name = Path.GetFileName(fullPath);
                if (importFilesHash.Add(name)) importFiles.Add(fullPath);
                else if (!importFiles.Any(path => string.Equals(Path.GetFullPath(path), fullPath, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException($"Ambiguous serialized dependency filename: {name}");
            }

            Progress.Reset();
            //use a for loop because list size can change
            LoadTiming.Reset();
            for (var i = 0; i < importFiles.Count; i++)
            {
                LoadFile(importFiles[i]);
                Progress.Report(i + 1, importFiles.Count);
                if (tokenSource.IsCancellationRequested)
                {
                    Logger.Info("Loading files has been aborted !!");
                    break;
                }
            }

            importFiles.Clear();
            importFilesHash.Clear();
            noexistFiles.Clear();
            assetsFileListHash.Clear();
            AssetsHelper.ClearOffsets();

            if (!SkipProcess)
            {
                using (LoadTiming.Measure(LoadTiming.Id.ReadAssets)) ReadAssets();
                using (LoadTiming.Measure(LoadTiming.Id.ProcessAssets)) ProcessAssets();
            }
        }

        private static string[] OrderFilesForLoading(IEnumerable<string> files)
        {
            return files
                .OrderBy(file => GetLoadPriority(Path.GetFileName(file)))
                .ThenBy(file => new FileInfo(file).Length)
                .ThenBy(file => file, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static int GetLoadPriority(string fileName)
        {
            return fileName.ToLowerInvariant() switch
            {
                "globalgamemanagers" => 0,
                "data.unity3d" => 1,
                _ => 2,
            };
        }

        private void LoadFile(string fullName)
        {
            if (Game?.Type == GameType.AFKJourney && AFKJourneyUtils.IsLpakPath(fullName))
            {
                if (LoadAfkJourneyLpakFile(fullName))
                {
                    return;
                }
            }

            FileReader reader;
            using (LoadTiming.Measure(LoadTiming.Id.OpenTopLevelFile))
            {
                reader = new FileReader(fullName);
            }
            using (LoadTiming.Measure(LoadTiming.Id.PreProcessing))
            {
                reader = reader.PreProcessing(Game);
            }
            LoadFile(reader);
        }

        private bool LoadAfkJourneyLpakFile(string fullName)
        {
            var chunks = AFKJourneyUtils.ScanLpakUnityFsChunks(fullName);
            if (chunks.Count == 0)
            {
                Logger.Warning($"AFK Journey lpak {fullName} did not contain valid UnityFS chunks. Falling back to normal loading.");
                return false;
            }

            Logger.Info($"Loading AFK Journey lpak {fullName} ({chunks.Count} UnityFS chunks)");
            try
            {
                using var stream = File.Open(fullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                Progress.Reset();
                for (var i = 0; i < chunks.Count; i++)
                {
                    var chunk = chunks[i];
                    var chunkPath = AFKJourneyUtils.GetLpakChunkVirtualPath(fullName, chunk);
                    Logger.Verbose($"Loading AFK Journey lpak chunk {i + 1}/{chunks.Count} at 0x{chunk.Offset:X8}, size 0x{chunk.Size:X8}");
                    var chunkStream = new BoundedStream(stream, chunk.Offset, chunk.Size, leaveOpen: true);
                    var reader = new FileReader(chunkPath, chunkStream);
                    LoadGameBlockFile(reader, fullName, chunk.Offset, false);
                    Progress.Report(i + 1, chunks.Count);
                }
            }
            catch (Exception e)
            {
                Logger.Error($"Error while reading AFK Journey lpak {fullName}", e);
            }

            return true;
        }

        private void LoadFile(FileReader reader)
        {
            OffsetData.Clear();
            if (FilterData.Items.Count > 0 && !DependencyFiles.Any(path =>
                string.Equals(Path.GetFullPath(path), reader.FullPath, StringComparison.OrdinalIgnoreCase)))
            {
                bool matched;
                List<long> offsets;
                using (LoadTiming.Measure(LoadTiming.Id.FilterOffsets))
                {
                    matched = TryGetFilterOffsets(reader, out offsets);
                }
                if (!matched)
                {
                    Logger.Verbose($"Skipping {reader.FullPath}; no filter_data or dependency offsets matched");
                    reader.Dispose();
                    return;
                }

                OffsetData[reader.FileName] = offsets;
            }

            switch (reader.FileType)
            {
                case FileType.AssetsFile:
                    LoadAssetsFile(reader);
                    break;
                case FileType.BundleFile:
                    LoadGameBlockFile(reader);
                    break;
                case FileType.WebFile:
                    LoadWebFile(reader);
                    break;
                case FileType.GZipFile:
                    LoadFile(DecompressGZip(reader));
                    break;
                case FileType.BrotliFile:
                    LoadFile(DecompressBrotli(reader));
                    break;
                case FileType.ZipFile:
                    LoadZipFile(reader);
                    break;
                case FileType.BlockFile:
                case FileType.BlkFile:
                    LoadBlockFile(reader);
                    break;
                case FileType.MhyFile:
                    LoadGameBlockFile(reader);
                    break;
            }
        }

        private void LoadAssetsFile(FileReader reader)
        {
            if (!assetsFileListHash.Contains(reader.FileName))
            {
                Logger.Info($"Loading {reader.FullPath}");
                try
                {
                    var assetsFile = new SerializedFile(reader, this);
                    CheckStrippedVersion(assetsFile);
                    assetsFileList.Add(assetsFile);
                    AddIndexCache(assetsFile.fileName, assetsFileList.Count - 1);
                    assetsFileListHash.Add(assetsFile.fileName);

                    // External lookup does recursive Directory.GetFiles scans. Skip it when
                    // dependencies are not being resolved (map builds, single-file loads) —
                    // HSR-style CAB externals are almost never real on-disk files and the
                    // repeated full-directory scans dominate both CPU and temporary allocations.
                    if (ResolveDependencies && !LoadDependenciesOnDemand)
                    {
                        foreach (var sharedFile in assetsFile.m_Externals)
                        {
                            Logger.Verbose($"{assetsFile.fileName} needs external file {sharedFile.fileName}, attempting to look it up...");
                            var sharedFileName = sharedFile.fileName;

                            if (!importFilesHash.Contains(sharedFileName))
                            {
                                var sharedFilePath = Path.Combine(Path.GetDirectoryName(reader.FullPath), sharedFileName);
                                if (!noexistFiles.Contains(sharedFilePath))
                                {
                                    if (!File.Exists(sharedFilePath))
                                    {
                                        var findFiles = Directory.GetFiles(Path.GetDirectoryName(reader.FullPath), sharedFileName, SearchOption.AllDirectories);
                                        if (findFiles.Length > 0)
                                        {
                                            Logger.Verbose($"Found {findFiles.Length} matching files, picking first file {findFiles[0]} !!");
                                            sharedFilePath = findFiles[0];
                                        }
                                    }
                                    if (File.Exists(sharedFilePath))
                                    {
                                        importFiles.Add(sharedFilePath);
                                        importFilesHash.Add(sharedFileName);
                                    }
                                    else
                                    {
                                        Logger.Verbose("Nothing was found, caching into non existant files to avoid repeated searching !!");
                                        noexistFiles.Add(sharedFilePath);
                                    }
                                }
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    Logger.Error($"Error while reading assets file {reader.FullPath}", e);
                    reader.Dispose();
                }
            }
            else
            {
                Logger.Info($"Skipping {reader.FullPath}");
                reader.Dispose();
            }
        }

        private void LoadAssetsFromMemory(FileReader reader, string originalPath, string unityVersion = null, long originalOffset = 0)
        {
            unityVersion = ResolveUnityVersionHint(originalPath, unityVersion);
            Logger.Verbose($"Loading asset file {reader.FileName} with version {unityVersion} from {originalPath} at offset 0x{originalOffset:X8}");
            if (!assetsFileListHash.Contains(reader.FileName))
            {
                try
                {
                    SerializedFile assetsFile;
                    using (LoadTiming.Measure(LoadTiming.Id.SerializedFileCtor))
                    {
                        assetsFile = new SerializedFile(reader, this);
                    }
                    assetsFile.originalPath = originalPath;
                    assetsFile.offset = originalOffset;
                    if (!string.IsNullOrEmpty(unityVersion) && (assetsFile.header.m_Version < SerializedFileFormatVersion.Unknown_7 || assetsFile.IsVersionStripped || assetsFile.unityVersion == "0.0.0"))
                    {
                        assetsFile.SetVersion(unityVersion);
                    }
                    CheckStrippedVersion(assetsFile);
                    assetsFileList.Add(assetsFile);
                    AddIndexCache(assetsFile.fileName, assetsFileList.Count - 1);
                    assetsFileListHash.Add(assetsFile.fileName);
                }
                catch (Exception e)
                {
                    Logger.Error($"Error while reading assets file {reader.FullPath} from {Path.GetFileName(originalPath)}", e);
                    // Only retain the reader if we actually cache it; otherwise free its stream.
                    if (!resourceFileReaders.TryAdd(reader.FileName, reader))
                    {
                        reader.Dispose();
                    }
                }
            }
            else
            {
                Logger.Info($"Skipping {originalPath} ({reader.FileName})");
                // Duplicate CAB name inside the same block (or already loaded) — the stream was
                // freshly allocated by BundleFile.ReadFiles and would otherwise leak until GC.
                reader.Dispose();
            }
        }

        private string ResolveUnityVersionHint(string originalPath, string unityVersion)
        {
            if (!string.IsNullOrEmpty(unityVersion) && unityVersion != "0.0.0")
            {
                return unityVersion;
            }

            if (!string.IsNullOrEmpty(SpecifyUnityVersion))
            {
                return SpecifyUnityVersion;
            }

            if (Game?.Type != GameType.AFKJourney || string.IsNullOrEmpty(originalPath))
            {
                return unityVersion;
            }

            try
            {
                var directory = Path.GetDirectoryName(Path.GetFullPath(originalPath));
                while (!string.IsNullOrEmpty(directory))
                {
                    var globalGameManagersPath = Path.Combine(directory, "globalgamemanagers");
                    if (File.Exists(globalGameManagersPath))
                    {
                        using var versionReader = new FileReader(globalGameManagersPath);
                        var versionFile = new SerializedFile(versionReader, this);
                        if (!string.IsNullOrEmpty(versionFile.unityVersion) && versionFile.unityVersion != "0.0.0")
                        {
                            Logger.Verbose($"Resolved AFK Journey Unity version {versionFile.unityVersion} from {globalGameManagersPath}");
                            return versionFile.unityVersion;
                        }
                    }

                    directory = Path.GetDirectoryName(directory);
                }
            }
            catch (Exception ex)
            {
                Logger.Verbose($"Failed to resolve AFK Journey Unity version from install root: {ex.Message}");
            }

            return unityVersion;
        }

        private void LoadWebFile(FileReader reader)
        {
            Logger.Info("Loading " + reader.FullPath);
            try
            {
                var webFile = new WebFile(reader);
                foreach (var file in webFile.fileList)
                {
                    var dummyPath = Path.Combine(Path.GetDirectoryName(reader.FullPath), file.fileName);
                    var subReader = new FileReader(dummyPath, file.stream);
                    switch (subReader.FileType)
                    {
                        case FileType.AssetsFile:
                            LoadAssetsFromMemory(subReader, reader.FullPath);
                            break;
                        case FileType.BundleFile:
                            LoadGameBlockFile(subReader, reader.FullPath);
                            break;
                        case FileType.WebFile:
                            LoadWebFile(subReader);
                            break;
                        case FileType.ResourceFile:
                            Logger.Verbose("Caching resource stream");
                            if (!resourceFileReaders.TryAdd(file.fileName, subReader))
                            {
                                subReader.Dispose();
                            }
                            break;
                    }
                }
            }
            catch (Exception e)
            {
                Logger.Error($"Error while reading web file {reader.FullPath}", e);
            }
            finally
            {
                reader.Dispose();
            }
        }

        private void LoadZipFile(FileReader reader)
        {
            Logger.Info("Loading " + reader.FileName);
            try
            {
                using (ZipArchive archive = new ZipArchive(reader.BaseStream, ZipArchiveMode.Read))
                {
                    List<string> splitFiles = new List<string>();
                    Logger.Verbose("Register all files before parsing the assets so that the external references can be found and find split files");
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        if (entry.Name.Contains(".split"))
                        {
                            string baseName = Path.GetFileNameWithoutExtension(entry.Name);
                            string basePath = Path.Combine(Path.GetDirectoryName(entry.FullName), baseName);
                            if (!splitFiles.Contains(basePath))
                            {
                                splitFiles.Add(basePath);
                                importFilesHash.Add(baseName);
                            }
                        }
                        else
                        {
                            importFilesHash.Add(entry.Name);
                        }
                    }

                    Logger.Verbose("Merge split files and load the result");
                    foreach (string basePath in splitFiles)
                    {
                        try
                        {
                            Stream splitStream = new MemoryStream();
                            int i = 0;
                            while (true)
                            {
                                string path = $"{basePath}.split{i++}";
                                ZipArchiveEntry entry = archive.GetEntry(path);
                                if (entry == null)
                                    break;
                                using (Stream entryStream = entry.Open())
                                {
                                    entryStream.CopyTo(splitStream);
                                }
                            }
                            splitStream.Seek(0, SeekOrigin.Begin);
                            FileReader entryReader = new FileReader(basePath, splitStream);
                            entryReader = entryReader.PreProcessing(Game);
                            LoadFile(entryReader);
                        }
                        catch (Exception e)
                        {
                            Logger.Error($"Error while reading zip split file {basePath}", e);
                        }
                    }

                    Logger.Verbose("Load all entries");
                    Logger.Verbose($"Found {archive.Entries.Count} entries"); 
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        try
                        {
                            string dummyPath = Path.Combine(Path.GetDirectoryName(reader.FullPath), reader.FileName, entry.FullName);
                            Logger.Verbose("Create a new stream to store the deflated stream in and keep the data for later extraction");
                            Stream streamReader = new MemoryStream();
                            using (Stream entryStream = entry.Open())
                            {
                                entryStream.CopyTo(streamReader);
                            }
                            streamReader.Position = 0;

                            FileReader entryReader = new FileReader(dummyPath, streamReader);
                            entryReader = entryReader.PreProcessing(Game);
                            LoadFile(entryReader);
                            if (entryReader.FileType == FileType.ResourceFile)
                            {
                                entryReader.Position = 0;
                                Logger.Verbose("Caching resource file");
                                if (!resourceFileReaders.TryAdd(entry.Name, entryReader))
                                {
                                    entryReader.Dispose();
                                }
                            }
                        }
                        catch (Exception e)
                        {
                            Logger.Error($"Error while reading zip entry {entry.FullName}", e);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Logger.Error($"Error while reading zip file {reader.FileName}", e);
            }
            finally
            {
                reader.Dispose();
            }
        }
        private void LoadBlockFile(FileReader reader)
        {
            Logger.Info("Loading " + reader.FullPath);
            try
            {
                dynamic stream;

                switch (reader.FileType)
                {
                    case FileType.BlkFile:
                        stream = BlkUtils.Decrypt(reader, (Blk)Game);
                        break;
                    default:
                        stream = new OffsetStream(reader.BaseStream, 0);
                        break;
                }

                Progress.Reset();
                using (stream)
                {
                    var total = stream.Length;

                    OffsetData.TryGetValue(reader.FileName, out var manualOffsets);
                    bool isManualOffsets = (manualOffsets != null && manualOffsets.Count > 0) && Game.Type.IsArknightsEndfieldGroup();
                    IEnumerable<long> offsetsEnumerable = isManualOffsets
                        ? manualOffsets
                        : stream.GetOffsets(reader.FullPath);

                    // --export_slice on a block file: only this process' contiguous share of its bundles.
                    // The bundle offsets must be known up front (from the loaded CAB map); a scanned file finds each bundle
                    // only by reading the one before it, so it is not split and the export list is sliced instead.
                    var known = BlockOffsets.Offsets != null && string.Equals(Path.GetFullPath(BlockOffsets.Path), Path.GetFullPath(reader.FullPath), StringComparison.OrdinalIgnoreCase)
                        ? BlockOffsets.Offsets
                        : AssetsHelper.TryGet(reader.FullPath, out var mapped) ? mapped : null;
                    var sliced = BlockSlice.Count > 1 && !isManualOffsets && !loadingOnDemand && stream is OffsetStream && known != null;
                    var dependencyFrom = int.MaxValue;
                    if (sliced)
                    {
                        var all = known!.Distinct().OrderBy(o => o).ToList();
                        var (first, end) = ByteBalancedRange(all, ((OffsetStream)stream).Length + ((OffsetStream)stream).Offset, BlockSlice.Index, BlockSlice.Count);
                        var share = all.GetRange(first, end - first);
                        // Bundles no CAB map lists (ones the current metadata no longer names) can't be loaded on demand,
                        // yet a whole-file load would have them: every share loads them too, as dependencies only.
                        var mappedOffsets = AssetsHelper.MappedOffsets(reader.FullPath);
                        var unmapped = mappedOffsets.Count == 0 ? new List<long>()
                            : all.Where((o, i) => (i < first || i >= end) && !mappedOffsets.Contains(o)).ToList();
                        dependencyFrom = share.Count;
                        offsetsEnumerable = share.Concat(unmapped).ToList();
                        manualOffsets = null;
                        BlockSliceApplied = true;
                        Logger.Info($"Loading bundles {first}-{end} of {all.Count} in {reader.FileName}, and {unmapped.Count} unmapped bundles as dependencies");
                    }
                    var dependencyFileStart = -1;

                    int idx = 0;
                    int? manualTotal = (manualOffsets != null && manualOffsets.Count > 0) ? manualOffsets.Count : (int?)null;
                    using var blockLoopScope = LoadTiming.Measure(LoadTiming.Id.BlockOffsetLoop);
                    foreach (var offset in offsetsEnumerable)
                    {
                        var name = offset.ToString("X8");
                        Logger.Verbose($"Loading Block {name}");
                        // Listed up front, so each bundle's offset is applied here rather than by the enumerator.
                        if (sliced)
                            ((OffsetStream)stream).Offset = offset;
                        if (idx == dependencyFrom)
                            dependencyFileStart = assetsFileList.Count;

                        var dummyPath = Path.Combine(Path.GetDirectoryName(reader.FullPath), name);
                        FileReader subReader;
                        using (LoadTiming.Measure(LoadTiming.Id.SubReaderCtor))
                        {
                            subReader = new FileReader(dummyPath, stream, true);
                        }
                        if (isManualOffsets)
                            subReader.Position = offset;
                        LoadGameBlockFile(subReader, reader.FullPath, offset, false);

                        if (manualTotal.HasValue)
                            Progress.Report(idx + 1, manualTotal.Value);
                        else
                            Progress.Report((int)offset, (int)total);
                        idx++;
                    }
                    if (dependencyFileStart >= 0)
                        for (var i = dependencyFileStart; i < assetsFileList.Count; i++)
                            OnDemandFiles.Add(assetsFileList[i]);
                }
                
            }
            catch (Exception e)
            {
                Logger.Error($"Error while reading block file {reader.FileName}", e);
            }
            finally
            {
                reader.Dispose();
            }
        }

        private Dictionary<string, HashSet<long>> DependencyRootOffsets(string[] files)
        {
            // A negative offset is an explicit whole-file selection. Keep the
            // existing broad behavior rather than silently narrowing it.
            if (FilterData.Items.Count == 0 || FilterData.Items.Any(item => item.Offset < 0)) return null;
            EnsureFilterDataIndex();
            var result = new Dictionary<string, HashSet<long>>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in files)
            {
                var fullPath = Path.GetFullPath(file);
                var selected = new HashSet<long>();
                foreach (var key in new[] { file, fullPath, Path.GetFileName(file) })
                    if (FilterDataOffsetsBySourceKey.TryGetValue(key, out var offsets)) selected.UnionWith(offsets);
                result[fullPath] = selected;
            }
            return result;
        }

        private void EnsureFilterDataIndex()
        {
            if (FilterDataIndexCount == FilterData.Items.Count)
            {
                return;
            }

            FilterDataOffsetsBySourceKey = new Dictionary<string, HashSet<long>>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in FilterData.Items)
            {
                if (string.IsNullOrEmpty(item.Source))
                {
                    continue;
                }

                var offsets = new HashSet<long>();
                if (item.Offset >= 0)
                {
                    offsets.Add(item.Offset);
                }
                else if (AssetsHelper.TryGet(item.Source, out var dependencyOffsets) && dependencyOffsets.Length > 0)
                {
                    foreach (var off in dependencyOffsets)
                    {
                        offsets.Add(off);
                    }
                }

                if (offsets.Count == 0)
                {
                    continue;
                }

                AddFilterOffsets(item.Source, offsets);
                AddFilterOffsets(Path.GetFileName(item.Source), offsets);
            }

            FilterDataIndexCount = FilterData.Items.Count;
        }

        private void AddFilterOffsets(string key, IEnumerable<long> offsets)
        {
            if (string.IsNullOrEmpty(key))
            {
                return;
            }

            if (!FilterDataOffsetsBySourceKey.TryGetValue(key, out var cachedOffsets))
            {
                cachedOffsets = new HashSet<long>();
                FilterDataOffsetsBySourceKey[key] = cachedOffsets;
            }

            foreach (var offset in offsets)
            {
                cachedOffsets.Add(offset);
            }
        }

        private bool TryGetFilterOffsets(FileReader reader, out List<long> offsets)
        {
            EnsureFilterDataIndex();

            var set = new HashSet<long>();
            if (AssetsHelper.TryGet(reader.FullPath, out var dependencyOffsets) && dependencyOffsets.Length > 0)
            {
                foreach (var off in dependencyOffsets)
                {
                    set.Add(off);
                }
            }

            foreach (var key in new[] { reader.FullPath, reader.FileName, Path.GetFileName(reader.FullPath) })
            {
                if (string.IsNullOrEmpty(key))
                {
                    continue;
                }

                if (!FilterDataOffsetsBySourceKey.TryGetValue(key, out var keyedOffsets))
                {
                    continue;
                }

                foreach (var offset in keyedOffsets)
                {
                    set.Add(offset);
                }
            }

            offsets = set.ToList();
            return offsets.Count > 0;
        }
        private void LoadGameBlockFile(FileReader reader, string originalPath = null, long originalOffset = 0, bool log = true)
        {
            if (log)
            {
                Logger.Info("Loading " + reader.FullPath);
            }
            try
            {
                dynamic file = null;

                using var containerScope = LoadTiming.Measure(LoadTiming.Id.ContainerFileCtor);
                switch (reader.FileType)
                {
                    case FileType.ENCRFile:
                    case FileType.BundleFile:
                        file = new BundleFile(reader, Game);
                        break;
                    case FileType.Blb3File:
                        file = new Blb3File(reader, reader.FullPath);
                        break;
                    case FileType.MhyFile:
                        file = new MhyFile(reader, (Mhy)Game);
                        break;
                    case FileType.HygFile:
                        file = new HygFile(reader, reader.FullPath);
                        break;
                    case FileType.VFSFile:
                        file = new VFSFile(reader, reader.FullPath, Game.Type);
                        break;
                }

                if (file == null)
                    throw new Exception("Unsupported game block file type");

                Logger.Verbose($"file total size: {file.m_Header.size:X8}");
                containerScope.Dispose();
                using var innerScope = LoadTiming.Measure(LoadTiming.Id.InnerFileLoop);
                foreach (var innerFile in file.fileList)
                {
                    var dummyPath = Path.Combine(Path.GetDirectoryName(reader.FullPath), innerFile.fileName);
                    var cabReader = new FileReader(dummyPath, innerFile.stream);
                    if (cabReader.FileType == FileType.AssetsFile)
                    {
                        using (LoadTiming.Measure(LoadTiming.Id.AssetsFromMemory))
                        {
                            LoadAssetsFromMemory(cabReader, originalPath ?? reader.FullPath, file.m_Header.unityRevision, originalOffset);
                        }
                    }
                    else
                    {
                        Logger.Verbose("Caching resource stream");
                        // Dispose immediately on name collision — TryAdd would otherwise drop the
                        // new stream with no owner while the previous one stays cached.
                        if (!resourceFileReaders.TryAdd(innerFile.fileName, cabReader))
                        {
                            cabReader.Dispose();
                        }
                    }
                }
            }
            catch (InvalidCastException)
            {
                string name = "";
                switch (reader.FileType)
                {
                    case FileType.ENCRFile:
                    case FileType.BundleFile:
                        name = nameof(Mr0k);
                        break;
                    case FileType.Blb3File:
                        name = nameof(Blb3File);
                        break;
                    case FileType.MhyFile:
                        name = nameof(Mhy);
                        break;
                    case FileType.HygFile:
                        name = nameof(HygFile);
                        break;
                    case FileType.VFSFile:
                        name = nameof(VFSFile);
                        break;
                }
                Logger.Error($"Game type mismatch, Expected {name} but got {Game.Name} ({Game.GetType().Name}) !!");
            }
            catch (Exception e)
            {
                var str = $"Error while reading file {reader.FullPath}";
                if (originalPath != null)
                {
                    str += $" from {Path.GetFileName(originalPath)}";
                }
                Logger.Error(str, e);
            }
            finally
            {
                reader.Dispose();
                // Notify map builders after each bundle so they can flush entries and free streams.
                AfterBundleLoaded?.Invoke();
            }
        }

        public void CheckStrippedVersion(SerializedFile assetsFile)
        {
            if (Game != null && Game.Type.IsAzurPromiliaCBT2() && assetsFile.IsVersionStripped)
            {
                SpecifyUnityVersion = "2022.3.62f3";
            }

            if (Game?.Type == GameType.AFKJourney && !assetsFile.IsVersionStripped && string.IsNullOrEmpty(SpecifyUnityVersion) && !string.IsNullOrEmpty(assetsFile.unityVersion) && assetsFile.unityVersion != "0.0.0")
            {
                SpecifyUnityVersion = assetsFile.unityVersion;
            }

            if (assetsFile.IsVersionStripped && string.IsNullOrEmpty(SpecifyUnityVersion))
            {
                throw new Exception("The Unity version has been stripped, please set the version in the options");
            }
            if (!string.IsNullOrEmpty(SpecifyUnityVersion))
            {
                assetsFile.SetVersion(SpecifyUnityVersion);
            }
        }

        /// <summary>
        /// Dispose loaded asset/resource streams but keep <see cref="assetsFileListHash"/>
        /// so subsequent bundles in the same block still skip already-seen CAB names.
        /// </summary>
        public void ClearLoadedAssets()
        {
            Logger.Verbose("Cleaning loaded assets...");

            foreach (var assetsFile in assetsFileList)
            {
                assetsFile.Objects.Clear();
                assetsFile.ObjectsDic.Clear();
                assetsFile.reader.Close();
            }
            assetsFileList.Clear();

            foreach (var resourceFileReader in resourceFileReaders)
            {
                resourceFileReader.Value.Close();
            }
            resourceFileReaders.Clear();

            assetsFileIndexCache.Clear();
        }

        /// <summary>Records a loaded file's index; a file loaded on demand replaces the "not loaded" (-1) a failed lookup cached.</summary>
        private void AddIndexCache(string fileName, int index)
        {
            if (assetsFileIndexCache.TryAdd(fileName, index))
                return;
            if (assetsFileIndexCache[fileName] >= 0)
                throw new ArgumentException($"An assets file named {fileName} is already loaded.");
            assetsFileIndexCache[fileName] = index;
        }

        /// <summary>
        /// Loads the bundle that holds a serialized file (CAB) the first time a PPtr points into it, when
        /// <see cref="LoadDependenciesOnDemand"/> is set: only that bundle is read, and only its objects are read and
        /// processed. Returns true when the file is loaded afterwards.
        /// </summary>
        internal bool TryLoadDependency(string cabName)
        {
            if (!ResolveDependencies || !LoadDependenciesOnDemand || loadingOnDemand || string.IsNullOrEmpty(cabName))
                return false;
            if (!onDemandTried.Add(cabName))
                return false;
            if (!AssetsHelper.TryGetCABLocation(cabName, out var fullPath, out var offset) || !File.Exists(fullPath))
                return false;
            loadingOnDemand = true;
            var silent = (Logger.Silent, Progress.Silent);
            try
            {
                (Logger.Silent, Progress.Silent) = (true, true);
                var firstFile = assetsFileList.Count;
                AssetsHelper.AddCABOffset(cabName, fullPath, offset);
                importFiles.Add(fullPath);
                importFilesHash.Add(Path.GetFileName(fullPath));
                LoadFile(fullPath);
                importFiles.Clear();
                importFilesHash.Clear();
                noexistFiles.Clear();
                AssetsHelper.ClearOffsets();
                if (assetsFileList.Count == firstFile)
                    return false;
                OnDemandDependencyCount++;
                for (var i = firstFile; i < assetsFileList.Count; i++)
                    OnDemandFiles.Add(assetsFileList[i]);
                if (!SkipProcess)
                {
                    ReadAssets(firstFile);
                    ProcessAssets(firstFile);
                }
                return assetsFileIndexCache.TryGetValue(cabName, out var index) && index >= 0;
            }
            finally
            {
                (Logger.Silent, Progress.Silent) = silent;
                loadingOnDemand = false;
            }
        }

        public void Clear()
        {
            Logger.Verbose("Cleaning up...");

            // Whether this call actually drops loaded state. The compacting GC
            // below is only worth its cost when it does.
            var releasedLoadedState = assetsFileList.Count > 0 || resourceFileReaders.Count > 0;

            ClearLoadedAssets();
            OffsetData.Clear();
            onDemandTried.Clear();
            OnDemandDependencyCount = 0;
            OnDemandFiles.Clear();
            BlockSliceApplied = false;
            assetsFileListHash.Clear();

            tokenSource.Dispose();
            tokenSource = new CancellationTokenSource();

            // A blocking, compacting gen2 collection costs ~150 ms once the heap
            // is multi-GB. Callers invoke Clear() once per input file -- for an
            // Endfield source that is ~966 calls, and only the handful that
            // matched the filter ever loaded anything. Because the heap stays
            // above the threshold after the first real load, the unconditional
            // form charged a full compacting GC to every later no-op call:
            // measured 145.3s of a 165s export across 966 calls. Compact only
            // after actually releasing loaded state; peak memory is still bounded
            // because every real load is still followed by a collection.
            // Callers invoke Clear() once per input file -- ~966 times for an
            // Endfield source. A blocking, compacting gen2 collection costs
            // 30-150 ms once the heap is multi-GB, and the unconditional form
            // charged one to every call that sat above the threshold: measured
            // 147.1s of a 166s export. Compact only when this call actually
            // released loaded state and the heap has grown by a further
            // threshold since the last compaction. Peak managed memory is still
            // bounded -- it can only exceed the post-compaction level by
            // CompactingGcThresholdBytes before the next collection runs.
            var totalBytes = GC.GetTotalMemory(false);
            if (releasedLoadedState
                && totalBytes >= CompactingGcThresholdBytes
                && totalBytes >= lastCompactedTotalBytes + CompactingGcThresholdBytes)
            {
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
                lastCompactedTotalBytes = GC.GetTotalMemory(false);
                CompactingGcCount++;
            }
        }

        private void ReadAssets(int firstFile = 0)
        {
            Logger.Info("Read assets...");

            var files = assetsFileList.Skip(firstFile).ToList();
            var progressCount = files.Sum(x => x.m_Objects.Count);
            int i = 0;
            Progress.Reset();
            foreach (var assetsFile in files)
            {
                foreach (var objectInfo in assetsFile.m_Objects)
                {
                    if (tokenSource.IsCancellationRequested)
                    {
                        Logger.Info("Reading assets has been cancelled !!");
                        return;
                    }
                    var objectReader = new ObjectReader(assetsFile.reader, assetsFile, objectInfo, Game,
                        RequestedObjectTypes == null || RequestedObjectTypes.Contains((ClassIDType)objectInfo.classID));
                    Object obj;
                    try
                    {
                        obj = objectReader.type switch
                        {
                            ClassIDType.Animation when ClassIDType.Animation.CanParse() => new Animation(objectReader),
                            ClassIDType.AnimationClip when ClassIDType.AnimationClip.CanParse() => new AnimationClip(objectReader),
                            ClassIDType.Animator when ClassIDType.Animator.CanParse() => new Animator(objectReader),
                            // Endfield AnimatorController assets currently serialize fields the handwritten parser
                            // does not understand. Use the generic type-tree object instead of constructing a
                            // partially parsed controller and falling back later.
                            ClassIDType.AnimatorController
                                when ClassIDType.AnimatorController.CanParse()
                                && !(objectReader.Game.Type.IsArknightsEndfieldCB3() || objectReader.Game.Type.IsArknightsEndfield())
                                    => new AnimatorController(objectReader),
                            ClassIDType.AnimatorOverrideController when ClassIDType.AnimatorOverrideController.CanParse() => new AnimatorOverrideController(objectReader),
                            ClassIDType.AssetBundle when ClassIDType.AssetBundle.CanParse() => new AssetBundle(objectReader),
                            ClassIDType.AudioClip when ClassIDType.AudioClip.CanParse() => new AudioClip(objectReader),
                            ClassIDType.Avatar when ClassIDType.Avatar.CanParse() || Game?.Type.IsZZZ() == true => new Avatar(objectReader),
                            ClassIDType.Cubemap when ClassIDType.Cubemap.CanParse() => new Cubemap(objectReader),
                            ClassIDType.Font when ClassIDType.Font.CanParse() => new Font(objectReader),
                            ClassIDType.GameObject when ClassIDType.GameObject.CanParse() => new GameObject(objectReader),
                            ClassIDType.IndexObject when ClassIDType.IndexObject.CanParse() => new IndexObject(objectReader),
                            ClassIDType.Material when ClassIDType.Material.CanParse() => new Material(objectReader),
                            ClassIDType.Mesh when ClassIDType.Mesh.CanParse() => new Mesh(objectReader),
                            ClassIDType.MeshFilter when ClassIDType.MeshFilter.CanParse() => new MeshFilter(objectReader),
                            ClassIDType.MeshRenderer when ClassIDType.MeshRenderer.CanParse() => new MeshRenderer(objectReader),
                            ClassIDType.MiHoYoBinData when ClassIDType.MiHoYoBinData.CanParse() => new MiHoYoBinData(objectReader),
                            ClassIDType.MonoBehaviour when ClassIDType.MonoBehaviour.CanParse() => new MonoBehaviour(objectReader),
                            ClassIDType.MonoScript when ClassIDType.MonoScript.CanParse() => new MonoScript(objectReader),
                            ClassIDType.MovieTexture when ClassIDType.MovieTexture.CanParse() => new MovieTexture(objectReader),
                            ClassIDType.PlayerSettings when ClassIDType.PlayerSettings.CanParse() => new PlayerSettings(objectReader),
                            ClassIDType.RectTransform when ClassIDType.RectTransform.CanParse() => new RectTransform(objectReader),
                            ClassIDType.Shader when ClassIDType.Shader.CanParse() => new Shader(objectReader),
                            ClassIDType.SkinnedMeshRenderer when ClassIDType.SkinnedMeshRenderer.CanParse() => new SkinnedMeshRenderer(objectReader),
                            ClassIDType.Sprite when ClassIDType.Sprite.CanParse() => new Sprite(objectReader),
                            ClassIDType.SpriteAtlas when ClassIDType.SpriteAtlas.CanParse() => new SpriteAtlas(objectReader),
                            ClassIDType.TextAsset when ClassIDType.TextAsset.CanParse() => new TextAsset(objectReader),
                            ClassIDType.Texture2D when ClassIDType.Texture2D.CanParse() => new Texture2D(objectReader),
                            ClassIDType.Transform when ClassIDType.Transform.CanParse() => new Transform(objectReader),
                            ClassIDType.VideoClip when ClassIDType.VideoClip.CanParse() => new VideoClip(objectReader),
                            ClassIDType.ResourceManager when ClassIDType.ResourceManager.CanParse() => new ResourceManager(objectReader),
                            ClassIDType.NapAssetBundleIndexAsset when ClassIDType.NapAssetBundleIndexAsset.CanParse() => new NapAssetBundleIndexAsset(objectReader),
                            _ => new Object(objectReader),
                        };
                    }
                    catch (Exception e)
                    {
                        try
                        {
                            if (objectReader.serializedType?.m_Type == null)
                            {
                                throw;
                            }

                            obj = new Object(objectReader);
                            Logger.Warning(
                                $"Falling back to generic type-tree export for {objectReader.type} " +
                                $"at PathID {objectInfo.m_PathID} in {assetsFile.fileName}: {e.GetType().Name}: {e.Message}"
                            );
                            Logger.Verbose($"Generic type-tree fallback detail: {e}");
                        }
                        catch (Exception fallbackException)
                        {
                            var sb = new StringBuilder();
                            sb.AppendLine("Unable to load object")
                                .AppendLine($"Assets {assetsFile.fileName}")
                                .AppendLine($"Path {assetsFile.originalPath}")
                                .AppendLine($"Type {objectReader.type}")
                                .AppendLine($"PathID {objectInfo.m_PathID}")
                                .AppendLine($"Primary error: {e}")
                                .Append($"Fallback error: {fallbackException}");
                            Logger.Error(sb.ToString());
                            continue;
                        }
                    }

                    assetsFile.AddObject(obj);

                    Progress.Report(++i, progressCount);
                }
            }
        }

        /// <summary>
        /// A packed sprite that already references an atlas moves to the parent atlas only when that
        /// reference resolves to a loaded variant atlas (upstream Escartem/AnimeStudio#144).
        /// </summary>
        internal static bool ShouldReplaceSpriteAtlas(bool oldAtlasLoaded, bool oldAtlasIsVariant) => oldAtlasLoaded && oldAtlasIsVariant;

        private void ProcessAssets(int firstFile = 0)
        {
            Logger.Info("Process Assets...");
            var files = assetsFileList.Skip(firstFile).ToList();

            var separateMeshes = new Dictionary<string, PPtr<Mesh>>();
            var avatars = new List<GameObject>();
            var fileID = 0;

            if (Game.Type.IsZZZGroup())
            {   
                // TODO: Refactor this to decrease the number of meshes. Possibly do this after we build the hierarchy to discover unused meshes (which are likely to be SeparateMeshes...)
                // TODO: Somehow RE the behavior used to swap meshes to determine exact mappings instead of guessing by name...
                foreach (var assetsFile in files)
                {
                    foreach (var obj in assetsFile.Objects)
                    {
                        if (tokenSource.IsCancellationRequested)
                        {
                            Logger.Info("Processing assets has been cancelled !!");
                            return;
                        }
                        if (obj.type == ClassIDType.Mesh)
                        {
                            var pptr = new PPtr<Mesh>(0, obj.m_PathID, assetsFile);
                            if (pptr.TryGet(out var mesh))
                            {
                                if (separateMeshes.ContainsKey(obj.Name))
                                {
                                    // Logger.Warning($"Found possible duplicate SeparateMesh: {obj.Name}, {mesh.Name}");
                                }
                                else
                                {
                                    Logger.Verbose($"Found SeparateMesh {mesh.Name}");
                                    separateMeshes.Add(obj.Name, pptr);
                                }
                            }
                            else
                            {
                                throw new Exception($"Invalid PPtr for {obj.Name}");
                            }
                        }
                    }
                    fileID++;
                }
                Logger.Info($"Found {separateMeshes.Count} SeparateMeshes");
            }
            
            foreach (var assetsFile in files)
            {
                foreach (var obj in assetsFile.Objects)
                {
                    if (tokenSource.IsCancellationRequested)
                    {
                        Logger.Info("Processing assets has been cancelled !!");
                        return;
                    }
                    if (obj is GameObject m_GameObject)
                    {
                        Logger.Verbose($"GameObject with {m_GameObject.m_PathID} in file {m_GameObject.assetsFile.fileName} has {m_GameObject.m_Components.Count} components, Attempting to fetch them...");
                        foreach (var pptr in m_GameObject.m_Components)
                        {
                            if (pptr.TryGet(out var m_Component))
                            {
                                switch (m_Component)
                                {
                                    case Transform m_Transform:
                                        Logger.Verbose($"Fetched Transform component with {m_Transform.m_PathID} in file {m_Transform.assetsFile.fileName}, assigning to GameObject components...");
                                        m_GameObject.m_Transform = m_Transform;
                                            break;
                                    case MeshRenderer m_MeshRenderer:
                                        Logger.Verbose($"Fetched MeshRenderer component with {m_MeshRenderer.m_PathID} in file {m_MeshRenderer.assetsFile.fileName}, assigning to GameObject components...");
                                        m_GameObject.m_MeshRenderer = m_MeshRenderer;
                                            break;
                                    case MeshFilter m_MeshFilter:
                                        Logger.Verbose($"Fetched MeshFilter component with {m_MeshFilter.m_PathID} in file {m_MeshFilter.assetsFile.fileName}, assigning to GameObject components...");
                                        m_GameObject.m_MeshFilter = m_MeshFilter;
                                            break;
                                    case SkinnedMeshRenderer m_SkinnedMeshRenderer:
                                        Logger.Verbose($"Fetched SkinnedMeshRenderer component with {m_SkinnedMeshRenderer.m_PathID} in file {m_SkinnedMeshRenderer.assetsFile.fileName}, assigning to GameObject components...");
                                        m_GameObject.m_SkinnedMeshRenderer = m_SkinnedMeshRenderer;
                                            break;
                                    case Animator m_Animator:
                                        Logger.Verbose($"Fetched Animator component with {m_Animator.m_PathID} in file {m_Animator.assetsFile.fileName}, assigning to GameObject components...");
                                        m_GameObject.m_Animator = m_Animator;
                                            break;
                                    case Animation m_Animation:
                                        Logger.Verbose($"Fetched Animation component with {m_Animation.m_PathID} in file {m_Animation.assetsFile.fileName}, assigning to GameObject components...");
                                        m_GameObject.m_Animation = m_Animation;
                                            break;
                                }
                            }
                        }
                        if (Game.Type.IsZZZGroup() && (m_GameObject.m_Animator != null || m_GameObject.Name.StartsWith("Avatar_") || m_GameObject.Name.EndsWith("_Model")))
                        {
                            avatars.Add(m_GameObject);
                        }
                    }
                    else if (obj is SpriteAtlas m_SpriteAtlas)
                    {
                        if (m_SpriteAtlas.m_RenderDataMap.Count > 0)
                        {
                            Logger.Verbose($"SpriteAtlas with {m_SpriteAtlas.m_PathID} in file {m_SpriteAtlas.assetsFile.fileName} has {m_SpriteAtlas.m_PackedSprites.Count} packed sprites, Attempting to fetch them...");
                            foreach (var m_PackedSprite in m_SpriteAtlas.m_PackedSprites)
                            {
                                if (m_PackedSprite.TryGet(out var m_Sprite))
                                {
                                    if (m_Sprite.m_SpriteAtlas.IsNull)
                                    {
                                        Logger.Verbose($"Fetched Sprite with {m_Sprite.m_PathID} in file {m_Sprite.assetsFile.fileName}, assigning to parent SpriteAtlas...");
                                        m_Sprite.m_SpriteAtlas.Set(m_SpriteAtlas);
                                    }
                                    else
                                    {
                                        // The sprite may point at an atlas in a bundle that is not loaded; keep that reference.
                                        var oldAtlasLoaded = m_Sprite.m_SpriteAtlas.TryGet(out var m_SpriteAtlaOld);
                                        if (ShouldReplaceSpriteAtlas(oldAtlasLoaded, m_SpriteAtlaOld?.m_IsVariant == true))
                                        {
                                            Logger.Verbose($"Fetched Sprite with {m_Sprite.m_PathID} in file {m_Sprite.assetsFile.fileName} has a variant of the origianl SpriteAtlas, disposing of the variant and assinging to the parent SpriteAtlas...");
                                            m_Sprite.m_SpriteAtlas.Set(m_SpriteAtlas);
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }

            if (Game.Type.IsZZZGroup())
            {
                Logger.Info($"Found {avatars.Count} Avatars");
                foreach (var avatar in avatars)
                {
                    var rootName = avatar.Name;
                    Logger.Verbose($"Attempting to process SeparateMesh for {rootName}");


                    if (avatar.m_Transform != null)
                    {
                        foreach (var childPtr in avatar.m_Transform.m_Children)
                        {
                            if (childPtr.TryGet(out var child) && child.m_GameObject.TryGet(out var childGO))
                            {
                                var childName = childGO.Name;
                                foreach (var i in childGO.m_Components)
                                {
                                    if (i.TryGet<MonoBehaviour>(out var comp))
                                    {
                                        if(comp.Name == "NapLodController")
                                        {
                                            // Safely decode raw bytes to string
                                            var raw = comp.GetRawData();
                                            string Path = raw != null ? System.Text.Encoding.UTF8.GetString(raw) : string.Empty;
                                            if (string.IsNullOrEmpty(Path))
                                                continue;

                                            int assetIndex = Path.IndexOf("Assets", StringComparison.Ordinal);

                                            string trimmed;
                                            if (assetIndex != -1)
                                            {
                                                // Return the substring starting from the found index
                                                trimmed = Path.Substring(assetIndex);
                                            }
                                            else if (Path.Length > 40)
                                            {
                                                // only take substring if long enough
                                                trimmed = Path.Substring(40);
                                            }
                                            else
                                            {
                                                // too short to be useful
                                                Logger.Verbose($"NapLodController path too short ({Path.Length}), skipping");
                                                continue;
                                            }

                                            trimmed = trimmed?.Trim();
                                            if (string.IsNullOrEmpty(trimmed))
                                                continue;

                                            // ensure ".mesh" exists before taking substring
                                            int meshIndex = trimmed.IndexOf(".mesh", StringComparison.OrdinalIgnoreCase);
                                            if (meshIndex <= 0)
                                            {
                                                Logger.Verbose($".mesh not found in '{trimmed}', skipping");
                                                continue;
                                            }

                                            trimmed = trimmed.Substring(0, meshIndex);

                                            // safely get last token after '/', if present
                                            int lastSlash = trimmed.LastIndexOf('/');
                                            if (lastSlash >= 0 && lastSlash < trimmed.Length - 1)
                                                trimmed = trimmed.Substring(lastSlash + 1);

                                            trimmed = trimmed.Trim();
                                            if (string.IsNullOrEmpty(trimmed))
                                                continue;


                                            if (separateMeshes.TryGetValue(trimmed, out var meshPPtr))
                                            {
                                                Logger.Verbose($"Trying to attach {trimmed} to {childName}");
                                                if (childGO.m_SkinnedMeshRenderer != null && childGO.m_SkinnedMeshRenderer.m_Mesh.IsNull)
                                                {
                                                    Logger.Info($"Attached {trimmed} to {childName}");
                                                    childGO.m_SkinnedMeshRenderer.m_Mesh = meshPPtr;
                                                }
                                                else if (childGO.m_MeshFilter != null && childGO.m_MeshFilter.m_Mesh.IsNull)
                                                {
                                                    Logger.Info($"Attached {trimmed} to {childName}");
                                                    childGO.m_MeshFilter.m_Mesh = meshPPtr;
                                                }
                                            }
                                            else if (separateMeshes.TryGetValue(childName, out meshPPtr))
                                            {
                                                Logger.Verbose($"Trying to attach {childName} to {childName}");
                                                if (childGO.m_SkinnedMeshRenderer != null && childGO.m_SkinnedMeshRenderer.m_Mesh.IsNull)
                                                {
                                                    Logger.Info($"Attached {childName} to {childName}");
                                                    childGO.m_SkinnedMeshRenderer.m_Mesh = meshPPtr;
                                                }
                                                else if (childGO.m_MeshFilter != null && childGO.m_MeshFilter.m_Mesh.IsNull)
                                                {
                                                    Logger.Info($"Attached {childName} to {childName}");
                                                    childGO.m_MeshFilter.m_Mesh = meshPPtr;
                                                }
                                            }

                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}

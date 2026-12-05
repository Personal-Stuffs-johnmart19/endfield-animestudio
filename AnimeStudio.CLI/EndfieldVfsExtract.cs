using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AnimeStudio.Endfield;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    /// <summary>
    /// <c>vfs-extract</c>: extracts every logical file of every VFS block found on disk in one run.
    ///
    /// Blocks come from the physical catalog (every hash directory under the primary and fallback
    /// roots), not from the list of known block types, so a block type this build does not know is
    /// still extracted (as raw bytes) and reported as unknown instead of being skipped.
    ///
    /// Per block type the payload is decoded where AnimeStudio has a decoder: SparkBuffer tables to
    /// JSON, encrypted Lua to source, USM video to MP4 (or elementary streams without ffmpeg), AKPK
    /// audio packages to their WEM/BNK/PLUG members and ExtendData CompressData.bin to JSON records.
    /// Everything else is written byte-exact at its VFS path. A file whose decoder fails is still
    /// written raw, and the decoder error is recorded.
    ///
    /// The run is resumable: <c>_extract/ledger.jsonl</c> records each finished file, and a later run
    /// skips a file whose ledger row is complete and whose outputs still exist. Failures go to
    /// <c>_extract/failures.jsonl</c> and per-block coverage to <c>_extract/summary.json</c>.
    /// </summary>
    internal static class EndfieldVfsExtract
    {
        public const string StateDirectoryName = "_extract";
        private const string LedgerName = "ledger.jsonl";
        private const string FailuresName = "failures.jsonl";
        private const string SummaryName = "summary.json";

        internal sealed class Options
        {
            public string Primary { get; set; }
            public string Fallback { get; set; }
            /// <summary>Read-only folders of downloaded chunks (the missing-file cache), searched after Primary and Fallback.</summary>
            public IReadOnlyList<string> Supplements { get; set; } = Array.Empty<string>();
            public MissingFilesOptions Online { get; } = new();
            public string Output { get; set; } = "./vfs_extract";
            public bool VerifyMd5 { get; set; }
            public bool KeepContainers { get; set; }
            /// <summary>Continue an output extracted by an older resume format or from different inputs (the ledger still verifies each file).</summary>
            public bool AdoptExisting { get; set; }
            public int Jobs { get; set; } = Math.Min(8, Environment.ProcessorCount);
            public HashSet<string> BlockHashes { get; } = new(StringComparer.OrdinalIgnoreCase);
            public List<Regex> FilePatterns { get; } = new();
            public List<Regex> AssetPatterns { get; } = new();
            /// <summary>
            /// Block types whose raw files are not written: a later step reads them from the VFS chunks in memory
            /// (<see cref="DeferredFormat"/> in the ledger). They still count as raw files of the block.
            /// </summary>
            public HashSet<string> DeferredBlockTypes { get; } = new(StringComparer.Ordinal);
        }

        internal enum FileStatus { Decoded, Raw, Failed, Missing }

        /// <summary>The ledger format of a raw file left in the chunks for a decoder that reads it in memory.</summary>
        internal const string DeferredFormat = "deferred";

        internal sealed class BlockCoverage
        {
            public string HashDirectory { get; init; }
            public string BlockType { get; init; }
            public int BlockTypeValue { get; init; }
            public bool KnownBlockType { get; init; }
            public string Decoder { get; init; }
            public int Files;
            public int Decoded;
            public int Raw;
            public int Failed;
            public int Missing;
            public int DecodeFailures;
            public int DecryptionFailures;
            public int Resumed;
            public string BlockError { get; set; }
            public ConcurrentDictionary<string, int> Formats { get; } = new(StringComparer.Ordinal);
        }

        public static int Run(string[] args)
        {
            var options = Parse(args);
            if (options.Online.Online)
            {
                var primary = Path.GetFullPath(options.Primary);
                var data = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(primary)) ?? primary;
                // A *_Data parent is the player data folder (version detection, write protection); otherwise only the inputs are.
                var dataDirectory = Path.GetFileName(data).EndsWith("_Data", StringComparison.OrdinalIgnoreCase) ? data : primary;
                var roots = EndfieldMissingFiles.Prepare(data, new EndfieldVfsInput(dataDirectory, primary, options.Fallback), options.Online, Console.Out);
                options.Supplements = roots.Supplements;
            }
            var summary = Extract(options, Console.Out);
            var failed = summary.Sum(block => block.Failed + block.Missing + block.DecodeFailures + (block.BlockError == null ? 0 : 1));
            return failed == 0 ? 0 : 2;
        }

        internal static Options Parse(string[] args)
        {
            var options = new Options();
            for (var i = 1; i < args.Length; i++)
            {
                var token = args[i];
                string Next()
                {
                    if (i + 1 >= args.Length)
                        throw new ArgumentException($"{token} requires a value");
                    return args[++i];
                }
                if (options.Online.TryParse(args, ref i))
                    continue;
                switch (token)
                {
                    case "-s":
                    case "--streaming-assets":
                        options.Primary = Next();
                        break;
                    case "--fallback-assets":
                        options.Fallback = Next();
                        break;
                    case "-o":
                    case "--output":
                        options.Output = Next();
                        break;
                    case "--verify-md5":
                        options.VerifyMd5 = true;
                        break;
                    case "--keep-containers":
                        options.KeepContainers = true;
                        break;
                    case "--adopt-existing":
                        options.AdoptExisting = true;
                        break;
                    case "-j":
                    case "--jobs":
                        var jobs = Next();
                        if (!int.TryParse(jobs, out var parsed) || parsed < 1 || parsed > 64)
                            throw new ArgumentException($"--jobs must be between 1 and 64: {jobs}");
                        options.Jobs = parsed;
                        break;
                    case "--block-hash":
                        var hash = Next();
                        if (hash.Length != 8 || !hash.All(Uri.IsHexDigit))
                            throw new ArgumentException($"--block-hash must be an 8-digit hex directory name: {hash}");
                        options.BlockHashes.Add(hash);
                        break;
                    case "--file-regex":
                        options.FilePatterns.Add(new Regex(Next(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
                        break;
                    case "--asset-path-regex":
                        options.AssetPatterns.Add(new Regex(Next(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)));
                        break;
                    default:
                        throw new ArgumentException($"unexpected argument: {token}");
                }
            }
            if (string.IsNullOrEmpty(options.Primary))
                throw new ArgumentException("--streaming-assets is required");
            return options;
        }

        /// <summary>The decoder for one file of a block: ExtendData files each have their own format.</summary>
        internal static string FileDecoder(string blockDecoder, string fileName) => blockDecoder == "compress-data"
            ? Path.GetFileName(fileName).ToLowerInvariant() switch
            {
                "compressdata.bin" => "compress-data",
                "stringpathhash.bin" or "initstringpathhash.bin" => "path-hash-index",
                "facbonetrs.bin" => "fac-bone-trs",
                _ => "raw",
            }
            : blockDecoder;

        /// <summary>Which decoder a block type uses; "raw" means byte-exact extraction only.</summary>
        internal static string DecoderFor(byte blockTypeValue)
        {
            if (!EndfieldVfsBlockTypes.IsKnown(blockTypeValue))
                return "raw";
            return (EndfieldVfsBlockType)blockTypeValue switch
            {
                EndfieldVfsBlockType.Table => "sparkbuffer-json",
                EndfieldVfsBlockType.Lua => "lua",
                EndfieldVfsBlockType.Video or EndfieldVfsBlockType.AuditVideo => "usm",
                EndfieldVfsBlockType.InitialAudio or EndfieldVfsBlockType.Audio or EndfieldVfsBlockType.AuditAudio
                    or EndfieldVfsBlockType.HotfixAudio or EndfieldVfsBlockType.AudioChinese
                    or EndfieldVfsBlockType.AudioEnglish or EndfieldVfsBlockType.AudioJapanese
                    or EndfieldVfsBlockType.AudioKorean => "akpk",
                EndfieldVfsBlockType.ExtendData or EndfieldVfsBlockType.InitialExtendData => "compress-data",
                EndfieldVfsBlockType.BundleManifest => "bundle-manifest",
                _ => "raw",
            };
        }

        internal static List<BlockCoverage> Extract(Options options, TextWriter log, Action<int, int> progress = null)
        {
            var output = Path.GetFullPath(options.Output);
            var stateDirectory = Path.Combine(output, StateDirectoryName);
            var loader = new EndfieldVfsLoader(options.Primary, options.Fallback, options.Supplements);
            var catalog = loader.DiscoverCatalog();
            var selected = catalog.Where(entry => options.BlockHashes.Count == 0 || options.BlockHashes.Contains(entry.HashDirectory)).ToList();
            var absent = options.BlockHashes.Except(selected.Select(entry => entry.HashDirectory), StringComparer.OrdinalIgnoreCase).ToArray();
            if (absent.Length > 0)
                throw new InvalidDataException($"Requested VFS block directories are missing: {string.Join(", ", absent)}.");
            if (selected.Count == 0)
                throw new InvalidDataException("No VFS blocks were found in the input directories.");
            var bundlePaths = options.AssetPatterns.Count == 0 ? null : ResolveBundlePaths(loader, catalog, options, log);
            if (bundlePaths != null)
            {
                selected.RemoveAll(entry => !IsBundle(entry) || !entry.CanonicalInfo.Chunks.SelectMany(c => c.Files).Any(file => MatchesFile(file.FileName)));
                if (selected.Count == 0)
                    throw new InvalidDataException("The matched asset bundles are outside the requested VFS blocks or file filter.");
            }

            bool MatchesFile(string name)
            {
                if (string.IsNullOrEmpty(name) || name.EndsWith('/') || name.EndsWith('\\'))
                    return false;
                var path = name.Replace('\\', '/');
                return (bundlePaths == null || bundlePaths.Contains(path)) &&
                    (options.FilePatterns.Count == 0 || options.FilePatterns.Any(pattern => pattern.IsMatch(path)));
            }

            Directory.CreateDirectory(stateDirectory);
            using var runLock = new FileStream(Path.Combine(stateDirectory, "run.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
            var ledgerPath = Path.Combine(stateDirectory, LedgerName);
            BindLedger(Path.Combine(stateDirectory, "input-identity.txt"), ledgerPath, loader, catalog, options);
            var completed = LoadLedger(ledgerPath, output);
            var coverage = new List<BlockCoverage>();
            var writeLock = new object();
            var failuresPath = Path.Combine(stateDirectory, FailuresName);
            using var ledger = OpenLedger(ledgerPath);
            using var failures = new StreamWriter(failuresPath + ".partial", false, new UTF8Encoding(false));

            foreach (var entry in selected)
            {
                progress?.Invoke(coverage.Count, selected.Count);
                var info = entry.CanonicalInfo;
                var typeValue = info?.BlockTypeValue ?? (byte)0;
                var block = new BlockCoverage
                {
                    HashDirectory = entry.HashDirectory,
                    BlockType = info == null ? "Unreadable" : EndfieldVfsBlockTypes.GetName(typeValue),
                    BlockTypeValue = typeValue,
                    KnownBlockType = info != null && EndfieldVfsBlockTypes.IsKnown(typeValue),
                    Decoder = info == null ? "none" : DecoderFor(typeValue),
                };
                coverage.Add(block);
                if (info == null)
                {
                    block.BlockError = entry.PrimaryError ?? entry.FallbackError ?? $"no readable block metadata ({entry.State})";
                    WriteJson(failures, writeLock, new JObject
                    {
                        ["recordType"] = "block",
                        ["hashDirectory"] = entry.HashDirectory,
                        ["error"] = block.BlockError,
                    });
                    log.WriteLine($"{entry.HashDirectory}: block metadata unreadable: {block.BlockError}");
                    continue;
                }

                var blockOutput = Path.Combine(output, SafeBlockDirectory(block));
                log.WriteLine($"{entry.HashDirectory} {block.BlockType}: {info.Chunks.Sum(c => c.Files.Count)} catalogued files, decoder {block.Decoder}");
                var chunksDone = 0;
                var updateEvery = Math.Max(1, info.Chunks.Count / 20);
                foreach (var chunk in info.Chunks)
                {
                    string chunkPath = null;
                    string chunkError = null;
                    try
                    {
                        chunkPath = loader.ResolveChunkPath(entry, chunk);
                    }
                    catch (EndfieldVfsException e)
                    {
                        chunkError = e.Message;
                    }

                    Parallel.ForEach(
                        chunk.Files.Where(file => MatchesFile(file.FileName)),
                        new ParallelOptions { MaxDegreeOfParallelism = options.Jobs },
                        file =>
                        {
                            Interlocked.Increment(ref block.Files);
                            var key = $"{entry.HashDirectory}/{file.FileName}";
                            var fileDecoder = FileDecoder(block.Decoder, file.FileName);
                            // A file kept raw before its decoder existed is decoded now; finished files are otherwise reused.
                            // A game update that changes a file changes its data MD5 (rows from older ledgers: its chunk, named by
                            // content MD5, or its length); such a file is extracted again instead of keeping the old output.
                            var dataMd5 = file.FileDataMd5.ToString("X32");
                            // A deferred file is reused only while it stays deferred: --keep-raw writes it, and the reverse records it again.
                            var defer = fileDecoder == "raw" && options.DeferredBlockTypes.Contains(block.BlockType);
                            if (completed.TryGetValue(key, out var done) && done.Outputs.All(IsComplete) && (done.Decoded || fileDecoder == "raw")
                                && (done.Format == DeferredFormat) == defer
                                && (done.DataMd5 != null ? string.Equals(done.DataMd5, dataMd5, StringComparison.OrdinalIgnoreCase)
                                    : string.Equals(done.Chunk, chunk.FileName, StringComparison.OrdinalIgnoreCase) && done.Length == file.Length))
                            {
                                Interlocked.Increment(ref block.Resumed);
                                if (done.Decoded)
                                    Interlocked.Increment(ref block.Decoded);
                                else
                                    Interlocked.Increment(ref block.Raw);
                                block.Formats.AddOrUpdate(done.Format, 1, (_, n) => n + 1);
                                return;
                            }

                            var row = new JObject
                            {
                                ["key"] = key,
                                ["blockType"] = block.BlockType,
                                ["chunk"] = chunk.FileName,
                                ["length"] = file.Length,
                                ["dataMd5"] = dataMd5,
                            };
                            if (chunkPath == null)
                            {
                                Interlocked.Increment(ref block.Missing);
                                row["status"] = "missing";
                                row["error"] = chunkError;
                                WriteJson(failures, writeLock, row);
                                WriteJson(ledger, writeLock, row);
                                return;
                            }

                            var result = defer
                                ? new ExtractResult(FileStatus.Raw, DeferredFormat, Array.Empty<string>(), null)
                                : ExtractOne(loader, chunkPath, chunk, file, fileDecoder, blockOutput, options);
                            block.Formats.AddOrUpdate(result.Format, 1, (_, n) => n + 1);
                            row["status"] = result.Status.ToString().ToLowerInvariant();
                            row["format"] = result.Format;
                            row["decoder"] = fileDecoder;
                            row["outputs"] = new JArray(result.Outputs.Select(path => Path.GetRelativePath(output, path).Replace('\\', '/')));
                            var outputFiles = result.Outputs.Select(path => new FileInfo(path)).ToArray();
                            row["outputLengths"] = new JArray(outputFiles.Select(file => file.Length));
                            row["outputWriteTicks"] = new JArray(outputFiles.Select(file => file.LastWriteTimeUtc.Ticks));
                            if (result.Error != null)
                                row["error"] = result.Error;
                            switch (result.Status)
                            {
                                case FileStatus.Decoded:
                                    Interlocked.Increment(ref block.Decoded);
                                    break;
                                case FileStatus.Raw:
                                    Interlocked.Increment(ref block.Raw);
                                    break;
                                default:
                                    Interlocked.Increment(ref block.Failed);
                                    break;
                            }
                            if (result.Error != null)
                            {
                                if (result.Status == FileStatus.Raw)
                                    Interlocked.Increment(ref block.DecodeFailures);
                                if (result.DecryptionFailure)
                                {
                                    Interlocked.Increment(ref block.DecryptionFailures);
                                    row["errorKind"] = "decryption";
                                }
                                WriteJson(failures, writeLock, row);
                            }
                            WriteJson(ledger, writeLock, row);
                        });
                    chunksDone++;
                    if (chunksDone < info.Chunks.Count && chunksDone % updateEvery == 0)
                        log.WriteLine($"  {block.BlockType} chunk {chunksDone:N0}/{info.Chunks.Count:N0}: decoded {block.Decoded:N0}, raw {block.Raw:N0}, failed {block.Failed:N0}, missing {block.Missing:N0}");
                }
                log.WriteLine($"  decoded={block.Decoded} raw={block.Raw} failed={block.Failed} missing={block.Missing} resumed={block.Resumed}");
            }

            failures.Close();
            File.Move(failuresPath + ".partial", failuresPath, overwrite: true);
            WriteSummary(Path.Combine(stateDirectory, SummaryName), options, coverage);
            progress?.Invoke(coverage.Count, selected.Count);
            log.WriteLine($"Done: {coverage.Count} blocks; summary -> {Path.Combine(stateDirectory, SummaryName)}");
            return coverage;
        }

        private static bool IsBundle(EndfieldVfsCatalogEntry entry) =>
            entry.CanonicalInfo?.BlockType is EndfieldVfsBlockType.Bundle or EndfieldVfsBlockType.InitialBundle;

        private static HashSet<string> ResolveBundlePaths(EndfieldVfsLoader loader, IReadOnlyList<EndfieldVfsCatalogEntry> catalog, Options options, TextWriter log) =>
            ResolveBundlePaths(loader, catalog, path => options.AssetPatterns.Any(pattern => pattern.IsMatch(path)), options.VerifyMd5, log);

        internal static HashSet<string> ResolveBundlePaths(EndfieldVfsLoader loader, IReadOnlyList<EndfieldVfsCatalogEntry> catalog,
            Func<string, bool> matches, bool verify, TextWriter log)
        {
            var manifests = catalog.Where(entry => entry.CanonicalInfo?.BlockType == EndfieldVfsBlockType.BundleManifest)
                .SelectMany(entry => entry.CanonicalInfo.Chunks.SelectMany(chunk => chunk.Files
                    .Where(file => string.Equals(Path.GetFileName(file.FileName), "manifest.hgmmap", StringComparison.OrdinalIgnoreCase))
                    .Select(file => (Entry: entry, Chunk: chunk, File: file)))).ToArray();
            if (manifests.Length != 1)
                throw new InvalidDataException($"Asset path selection requires one readable manifest.hgmmap in the VFS catalogue. Found {manifests.Length}.");
            var (entry, manifestChunk, manifestFile) = manifests[0];
            if (manifestFile.Length <= 0 || manifestFile.Length > int.MaxValue)
                throw new InvalidDataException("The bundle manifest length is outside the supported range.");
            using var bytes = new MemoryStream((int)manifestFile.Length);
            loader.ExtractFileFromPath(loader.ResolveChunkPath(entry, manifestChunk), manifestChunk, manifestFile, bytes, verify);
            var (bundles, count) = EndfieldBundleManifest.FindBundles(bytes.ToArray(), matches);
            if (count == 0)
                throw new InvalidDataException("No Unity asset paths matched the requested expressions in manifest.hgmmap.");

            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var bundleBlock in catalog.Where(IsBundle))
            foreach (var file in bundleBlock.CanonicalInfo.Chunks.SelectMany(chunk => chunk.Files))
            {
                var path = file.FileName.Replace('\\', '/');
                var folderEnd = path.LastIndexOf('/');
                if (folderEnd < 1)
                    continue;
                var bundle = path[(path.LastIndexOf('/', folderEnd - 1) + 1)..];
                if (bundles.Contains(bundle))
                {
                    found.Add(bundle);
                    paths.Add(path);
                }
            }
            var missing = bundles.Except(found, StringComparer.OrdinalIgnoreCase).ToArray();
            if (missing.Length > 0)
                throw new InvalidDataException($"{missing.Length} selected bundle names are absent from the VFS catalogue, including {string.Join(", ", missing.Take(4))}.");
            log.WriteLine($"Matched {count} Unity asset paths in {bundles.Count} bundles.");
            return paths;
        }

        internal readonly record struct ExtractResult(FileStatus Status, string Format, IReadOnlyList<string> Outputs, string Error, bool DecryptionFailure = false);

        private static ExtractResult ExtractOne(
            EndfieldVfsLoader loader,
            string chunkPath,
            EndfieldVfsChunkInfo chunk,
            EndfieldVfsFileInfo file,
            string decoder,
            string blockOutput,
            Options options)
        {
            byte[] data;
            try
            {
                if (decoder == "usm" && file.FileName.EndsWith(".usm", StringComparison.OrdinalIgnoreCase))
                    return ExtractVideo(loader, chunkPath, chunk, file, blockOutput, options);
                if (decoder == "raw" || file.Length > int.MaxValue)
                {
                    var rawPath = EndfieldDumpProcessors.ResolveContainedPath(blockOutput, file.FileName);
                    var format = WriteRawStreaming(loader, chunkPath, chunk, file, rawPath, options.VerifyMd5);
                    var reason = decoder == "raw" ? null : $"{decoder}: file exceeds the decoder's input limit";
                    return new ExtractResult(FileStatus.Raw, format, new[] { rawPath }, reason);
                }

                using var buffer = new MemoryStream((int)file.Length);
                loader.ExtractFileFromPath(chunkPath, chunk, file, buffer, options.VerifyMd5);
                data = buffer.ToArray();
            }
            catch (Exception e) when (e is EndfieldVfsException or IOException or UnauthorizedAccessException or InvalidDataException or CryptographicException)
            {
                return new ExtractResult(FileStatus.Failed, "unread", Array.Empty<string>(), e.Message, e is CryptographicException);
            }

            try
            {
                var outputs = Decode(decoder, data, file.FileName, blockOutput, options.KeepContainers);
                return new ExtractResult(FileStatus.Decoded, decoder, outputs, null);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // Keep the payload even when its decoder rejects it, and record why.
                try
                {
                    var rawPath = EndfieldDumpProcessors.ResolveContainedPath(blockOutput, file.FileName);
                    WriteAllBytesAtomic(rawPath, data);
                    return new ExtractResult(FileStatus.Raw, SniffFormat(data), new[] { rawPath }, $"{decoder}: {e.Message}", e is CryptographicException);
                }
                catch (Exception writeError) when (writeError is IOException or UnauthorizedAccessException)
                {
                    return new ExtractResult(FileStatus.Failed, decoder, Array.Empty<string>(), $"{decoder}: {e.Message}; raw write: {writeError.Message}", e is CryptographicException);
                }
            }
        }

        private static ExtractResult ExtractVideo(EndfieldVfsLoader loader, string chunkPath, EndfieldVfsChunkInfo chunk,
            EndfieldVfsFileInfo file, string blockOutput, Options options)
        {
            var rawPath = EndfieldDumpProcessors.ResolveContainedPath(blockOutput, file.FileName);
            var format = WriteRawStreaming(loader, chunkPath, chunk, file, rawPath, options.VerifyMd5);
            try
            {
                var outputs = EndfieldUsmConverter.ConvertFile(rawPath, Path.ChangeExtension(rawPath, null)).ToList();
                if (options.KeepContainers)
                    outputs.Add(rawPath);
                else
                    File.Delete(rawPath);
                return new ExtractResult(FileStatus.Decoded, "usm", outputs, null);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                return new ExtractResult(FileStatus.Raw, format, new[] { rawPath }, $"usm: {e.Message}", e is CryptographicException);
            }
        }

        internal static IReadOnlyList<string> Decode(string decoder, byte[] data, string fileName, string blockOutput, bool keepContainers)
        {
            var outputs = new List<string>();
            switch (decoder)
            {
                case "sparkbuffer-json":
                    outputs.Add(EndfieldDumpProcessors.ProcessTableFile(data, blockOutput));
                    break;
                case "lua":
                    outputs.Add(EndfieldDumpProcessors.ProcessLuaFile(data, fileName, blockOutput));
                    break;
                case "usm":
                    outputs.Add(EndfieldDumpProcessors.ProcessVideoFile(data, fileName, blockOutput));
                    break;
                case "akpk":
                    outputs.AddRange(UnpackAkpk(data, EndfieldDumpProcessors.ResolveContainedPath(blockOutput, fileName + ".unpacked")));
                    break;
                case "compress-data":
                    outputs.AddRange(WriteCompressData(data, EndfieldDumpProcessors.ResolveContainedPath(blockOutput, fileName + ".records")));
                    break;
                case "path-hash-index":
                case "fac-bone-trs":
                case "bundle-manifest":
                    var jsonPath = EndfieldDumpProcessors.ResolveContainedPath(blockOutput, fileName + ".json", rejectReparsePoints: true);
                    Directory.CreateDirectory(Path.GetDirectoryName(jsonPath));
                    var temporary = jsonPath + ".partial";
                    try
                    {
                        using (var writer = new StreamWriter(temporary, false, new UTF8Encoding(false)))
                        {
                            switch (decoder)
                            {
                                case "fac-bone-trs":
                                    EndfieldFacBoneTrs.WriteJson(data, writer);
                                    break;
                                case "bundle-manifest":
                                    EndfieldBundleManifest.WriteJson(data, writer);
                                    break;
                                default:
                                    EndfieldPathHashIndex.WriteJson(data, writer);
                                    break;
                            }
                        }
                        File.Move(temporary, jsonPath, overwrite: true);
                    }
                    finally
                    {
                        File.Delete(temporary);
                    }
                    outputs.Add(jsonPath);
                    break;
                default:
                    throw new InvalidOperationException($"unknown decoder {decoder}");
            }
            if (keepContainers)
            {
                var rawPath = EndfieldDumpProcessors.ResolveContainedPath(blockOutput, fileName);
                WriteAllBytesAtomic(rawPath, data);
                outputs.Add(rawPath);
            }
            return outputs;
        }

        private static IEnumerable<string> UnpackAkpk(byte[] data, string directory)
        {
            var package = EndfieldAkpkPackage.Parse(data);
            Directory.CreateDirectory(directory);
            var outputs = new List<string>();
            foreach (var bank in package.Banks)
            {
                var bankLanguage = string.IsNullOrEmpty(bank.Language) ? string.Empty : $"{bank.Language}_";
                var bankPath = Path.Combine(directory, "banks", $"{bankLanguage}{bank.Id}.bnk");
                WriteAllBytesAtomic(bankPath, package.GetBankData(bank));
                outputs.Add(bankPath);
            }
            foreach (var entry in package.Entries)
            {
                var media = package.GetWemData(entry);
                var extension = media.Length >= 4 && media[0] == (byte)'P' && media[1] == (byte)'L' && media[2] == (byte)'U' && media[3] == (byte)'G' ? ".plug"
                    : ".wem";
                var language = string.IsNullOrEmpty(entry.Language) ? string.Empty : $"{entry.Language}_";
                var path = Path.Combine(directory, $"{language}{entry.Id}{extension}");
                WriteAllBytesAtomic(path, media);
                outputs.Add(path);
            }
            if (outputs.Count == 0)
                throw new InvalidDataException("AKPK package has no banks or media entries");
            return outputs;
        }

        private static IEnumerable<string> WriteCompressData(byte[] data, string directory)
        {
            var document = EndfieldCompressData.Decode(data);
            Directory.CreateDirectory(directory);
            var outputs = new List<string>();
            foreach (var record in document.Records)
            {
                var path = Path.Combine(directory, $"{record.Index:D6}.json");
                var json = record.Json.ToString(Formatting.Indented).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
                WriteAllBytesAtomic(path, new UTF8Encoding(false).GetBytes(json));
                outputs.Add(path);
            }
            return outputs;
        }

        private static string WriteRawStreaming(EndfieldVfsLoader loader, string chunkPath, EndfieldVfsChunkInfo chunk, EndfieldVfsFileInfo file, string path, bool verifyMd5)
        {
            var parent = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(parent))
                Directory.CreateDirectory(parent);
            var temporary = path + ".partial";
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024))
            {
                loader.ExtractFileFromPath(chunkPath, chunk, file, stream, verifyMd5);
            }
            File.Move(temporary, path, overwrite: true);
            var head = new byte[16];
            using var input = File.OpenRead(path);
            var read = input.Read(head, 0, head.Length);
            return SniffFormat(head.AsSpan(0, read));
        }

        private static void WriteAllBytesAtomic(string path, byte[] data)
        {
            var parent = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(parent))
                Directory.CreateDirectory(parent);
            var temporary = path + ".partial";
            File.WriteAllBytes(temporary, data);
            File.Move(temporary, path, overwrite: true);
        }

        /// <summary>Names a payload by its leading signature, for the coverage report.</summary>
        internal static string SniffFormat(ReadOnlySpan<byte> head)
        {
            if (head.Length == 0)
                return "empty";
            if (head.StartsWith("UnityFS"u8))
                return "unityfs";
            if (head.StartsWith("AKPK"u8))
                return "akpk";
            if (head.StartsWith("BKHD"u8))
                return "wwise-bnk";
            if (head.StartsWith("RIFF"u8))
                return "riff";
            if (head.StartsWith("CRID"u8))
                return "usm";
            if (head.StartsWith("\u001bLua"u8))
                return "lua-bytecode";
            var trimmed = head;
            if (trimmed.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }))
                trimmed = trimmed[3..];
            while (trimmed.Length > 0 && (trimmed[0] == (byte)' ' || trimmed[0] == (byte)'\t' || trimmed[0] == (byte)'\r' || trimmed[0] == (byte)'\n'))
                trimmed = trimmed[1..];
            if (trimmed.Length > 0 && (trimmed[0] == (byte)'{' || trimmed[0] == (byte)'['))
                return "json";
            return "binary";
        }

        private static string SafeBlockDirectory(BlockCoverage block) =>
            block.KnownBlockType ? block.BlockType : $"Unknown_{block.BlockTypeValue}_{block.HashDirectory}";

        private static void BindLedger(string path, string ledger, EndfieldVfsLoader loader,
            IReadOnlyList<EndfieldVfsCatalogEntry> catalog, Options options)
        {
            var inputs = new List<string>
            {
                // The inputs only, so an AnimeStudio update keeps the extracted files (the ledger verifies each one).
                "vfs-extract-v3", loader.StreamingAssetsPath, loader.FallbackAssetsPath,
                options.VerifyMd5.ToString(), options.KeepContainers.ToString(),
                EndfieldUsmConverter.ResolveFfmpeg(),
            };
            foreach (var entry in catalog.OrderBy(e => e.HashDirectory, StringComparer.OrdinalIgnoreCase))
            {
                inputs.Add(entry.HashDirectory);
                foreach (var metadata in entry.UpdateMetadataPath == null
                    ? new[] { entry.PrimaryMetadataPath, entry.FallbackMetadataPath }
                    : new[] { entry.PrimaryMetadataPath, entry.FallbackMetadataPath, entry.UpdateMetadataPath })
                {
                    inputs.Add(metadata);
                    if (metadata != null && File.Exists(metadata))
                    {
                        using var file = File.OpenRead(metadata);
                        inputs.Add(Convert.ToHexString(SHA256.HashData(file)));
                    }
                }
            }
            var identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(inputs))));
            if (File.Exists(path))
            {
                if (File.ReadAllText(path) == identity)
                    return;
            }
            else if (!File.Exists(ledger))
            {
                WriteAllBytesAtomic(path, Encoding.UTF8.GetBytes(identity));
                return;
            }
            if (options.AdoptExisting)
            {
                WriteAllBytesAtomic(path, Encoding.UTF8.GetBytes(identity));
                return;
            }
            throw new InvalidDataException("This VFS output was extracted from different inputs or by an AnimeStudio build older than this resume format. " +
                "Choose a fresh output folder, or continue it with --adopt-existing.");
        }

        private static StreamWriter OpenLedger(string path)
        {
            var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
            if (file.Length > 0)
            {
                file.Position = file.Length - 1;
                if (file.ReadByte() != '\n')
                    file.WriteByte((byte)'\n');
            }
            return new StreamWriter(file, new UTF8Encoding(false));
        }

        private sealed record OutputFile(string Path, long Length, long? WriteTicks);
        /// <summary>A finished file: its decode status and outputs, and the chunk and length it was extracted from.</summary>
        private sealed record LedgerFile(bool Decoded, string Format, OutputFile[] Outputs, string Chunk, long? Length, string DataMd5);

        private static bool IsComplete(OutputFile output)
        {
            var file = new FileInfo(output.Path);
            return file.Exists && file.Length == output.Length &&
                (output.WriteTicks == null || file.LastWriteTimeUtc.Ticks == output.WriteTicks);
        }

        private static Dictionary<string, LedgerFile> LoadLedger(string ledgerPath, string root)
        {
            var completed = new Dictionary<string, LedgerFile>(StringComparer.Ordinal);
            if (!File.Exists(ledgerPath))
                return completed;
            foreach (var line in File.ReadLines(ledgerPath))
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                JObject row;
                try
                {
                    row = JObject.Parse(line);
                }
                catch (JsonException)
                {
                    // A run killed mid-write can leave a torn last line; that file is simply redone.
                    continue;
                }
                var key = (string)row["key"];
                var status = (string)row["status"];
                if (key == null)
                    continue;
                completed.Remove(key);
                if ((status == "decoded" || status == "raw") && row["error"] == null && row["outputs"] is JArray outputs &&
                    row["outputLengths"] is JArray sizes && (outputs.Count > 0 || (string)row["format"] == DeferredFormat) && outputs.Count == sizes.Count)
                {
                    try
                    {
                        var ticks = row["outputWriteTicks"] as JArray;
                        var outputFiles = outputs.Select((path, i) => new OutputFile(
                            EndfieldDumpProcessors.ResolveContainedPath(root, (string)path, rejectReparsePoints: true),
                            (long)sizes[i], ticks?.Count == outputs.Count ? (long?)ticks[i] : null)).ToArray();
                        completed[key] = new LedgerFile(status == "decoded", (string)row["format"] ?? "unknown", outputFiles, (string)row["chunk"], (long?)row["length"], (string)row["dataMd5"]);
                    }
                    catch (Exception e) when (e is EndfieldVfsException or ArgumentException or FormatException or OverflowException)
                    {
                        // Re-extract an entry whose output information is unusable.
                    }
                }
            }
            return completed;
        }

        private static void WriteJson(StreamWriter writer, object writeLock, JObject row)
        {
            lock (writeLock)
            {
                writer.WriteLine(row.ToString(Formatting.None));
                writer.Flush();
            }
        }

        private static void WriteSummary(string path, Options options, List<BlockCoverage> coverage)
        {
            var blocks = new JArray(coverage.Select(block => new JObject
            {
                ["hashDirectory"] = block.HashDirectory,
                ["blockType"] = block.BlockType,
                ["blockTypeValue"] = block.BlockTypeValue,
                ["knownBlockType"] = block.KnownBlockType,
                ["decoder"] = block.Decoder,
                ["files"] = block.Files,
                ["decoded"] = block.Decoded,
                ["raw"] = block.Raw,
                ["failed"] = block.Failed,
                ["decodeFailures"] = block.DecodeFailures,
                ["decryptionFailures"] = block.DecryptionFailures,
                ["missing"] = block.Missing,
                ["resumed"] = block.Resumed,
                ["blockError"] = block.BlockError,
                ["formats"] = new JObject(block.Formats.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => new JProperty(kv.Key, kv.Value))),
            }));
            var summary = new JObject
            {
                ["format"] = "animestudio-endfield-vfs-extract",
                ["schemaVersion"] = 2,
                ["primaryAssets"] = options.Primary,
                ["fallbackAssets"] = options.Fallback,
                ["blockCount"] = coverage.Count,
                ["unknownBlockCount"] = coverage.Count(block => !block.KnownBlockType),
                ["files"] = coverage.Sum(block => block.Files),
                ["decoded"] = coverage.Sum(block => block.Decoded),
                ["raw"] = coverage.Sum(block => block.Raw),
                ["failed"] = coverage.Sum(block => block.Failed),
                ["decodeFailures"] = coverage.Sum(block => block.DecodeFailures),
                ["decryptionFailures"] = coverage.Sum(block => block.DecryptionFailures),
                ["missing"] = coverage.Sum(block => block.Missing),
                ["resumed"] = coverage.Sum(block => block.Resumed),
                ["blocks"] = blocks,
            };
            var temporary = path + ".partial";
            File.WriteAllText(temporary, summary.ToString(Formatting.Indented).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n", new UTF8Encoding(false));
            File.Move(temporary, path, overwrite: true);
        }

        internal static void PrintHelp()
        {
            Console.WriteLine(string.Join(Environment.NewLine,
                "Usage: AnimeStudio.CLI.exe vfs-extract [OPTIONS] --streaming-assets <PRIMARY_ASSETS>",
                "",
                "Extract every logical file of every VFS block on disk (known or not) in one resumable run.",
                "Tables become JSON, Lua is decrypted, USM becomes MP4 (elementary streams without ffmpeg),",
                "AKPK audio is split into WEM/BNK members and CompressData.bin into JSON records. Other files",
                "and files whose decoder fails are written byte-exact at their VFS path.",
                "",
                "Options:",
                "  -s, --streaming-assets <PRIMARY_ASSETS>   Primary VFS root (Persistent may be supplied here).",
                "      --fallback-assets <FALLBACK_ASSETS>   Optional fallback VFS root (StreamingAssets).",
                "  -o, --output <OUTPUT>                     [default: ./vfs_extract]",
                "      --verify-md5                          Verify chunk ContentMd5 and file DataMd5.",
                "      --keep-containers                     Also keep decoded containers (.pck, tables, ...) raw.",
                "      --adopt-existing                      Continue an output from an older resume format or different inputs.",
                "  -j, --jobs <JOBS>                         Files decoded in parallel per chunk. [default: min(8, CPUs)]",
                "      --block-hash <8-HEX-DIRECTORY>        Repeatable: only these block directories.",
                "      --file-regex <REGEX>                  Repeatable: match logical VFS paths (forward slashes).",
                "      --asset-path-regex <REGEX>            Repeatable: match Unity asset paths and extract their bundles.",
                "",
                "Chunks missing locally (the build being extracted, looked up on the official public CDN):",
                MissingFilesOptions.HelpLines.TrimEnd(),
                "",
                "State: <OUTPUT>/_extract/ledger.jsonl (resume), failures.jsonl, summary.json.",
                "Exit code 2 when any file or block failed."));
        }
    }
}

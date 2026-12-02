#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;


namespace AnimeStudio.Endfield
{
    /// <summary>
    /// The input of a tree decoder (FlatBuffers, terrain, irradiance volumes, MemoryPack): relative file paths ('/'
    /// separated) and a way to read each one. It is either an extracted folder or a VFS block read in memory, so the
    /// decoders work without a raw copy of the block on disk. Files are listed in the order a recursive folder listing
    /// sorted by full Windows path gives, so both sources produce the same output order.
    /// </summary>
    public sealed class EndfieldFileTree
    {
        private readonly Func<string, byte[]> read;
        private readonly Func<string, long> length;
        private readonly HashSet<string> contained;

        private EndfieldFileTree(IEnumerable<string> files, Func<string, byte[]> read, Func<string, long> length, string description)
        {
            Files = files.OrderBy(OrderKey, StringComparer.Ordinal).ToList();
            contained = new HashSet<string>(Files, StringComparer.OrdinalIgnoreCase);
            this.read = read;
            this.length = length;
            Description = description;
        }

        /// <summary>Relative paths with '/' separators.</summary>
        public IReadOnlyList<string> Files { get; }

        /// <summary>Where the files come from, for messages.</summary>
        public string Description { get; }

        public bool Contains(string relative) => contained.Contains(Normalize(relative));

        public byte[] Read(string relative) => read(Normalize(relative));

        public long Length(string relative) => length(Normalize(relative));

        /// <summary>The files under <paramref name="prefix"/> (a relative folder), relative to it.</summary>
        public EndfieldFileTree Under(string prefix)
        {
            var folder = Normalize(prefix).TrimEnd('/') + "/";
            return new EndfieldFileTree(
                Files.Where(f => f.StartsWith(folder, StringComparison.OrdinalIgnoreCase)).Select(f => f[folder.Length..]),
                relative => read(folder + relative), relative => length(folder + relative), Description + "/" + folder.TrimEnd('/'));
        }

        /// <summary>Every file under a folder (none when it does not exist).</summary>
        public static EndfieldFileTree FromDirectory(string root, string pattern = "*")
        {
            var files = Directory.Exists(root)
                ? Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories).Select(f => Normalize(Path.GetRelativePath(root, f)))
                : Enumerable.Empty<string>();
            return new EndfieldFileTree(files, relative => File.ReadAllBytes(Path.Combine(root, relative)),
                relative => new FileInfo(Path.Combine(root, relative)).Length, root);
        }

        /// <summary>
        /// The logical files of one VFS block, read and decrypted from their chunks on demand. A name listed twice keeps
        /// its last entry, as extraction (which writes each in chunk order) does. With <paramref name="verifyMd5"/> each
        /// file's data MD5 is checked when it is read; chunk MD5s are the vfs/index steps' job.
        /// </summary>
        public static EndfieldFileTree FromVfsBlock(EndfieldVfsLoader loader, EndfieldVfsCatalogEntry entry, bool verifyMd5)
        {
            var info = entry.CanonicalInfo ?? throw new InvalidDataException($"Block {entry.HashDirectory} has no readable metadata.");
            var files = new Dictionary<string, (EndfieldVfsChunkInfo Chunk, EndfieldVfsFileInfo File)>(StringComparer.OrdinalIgnoreCase);
            foreach (var chunk in info.Chunks)
                foreach (var file in chunk.Files)
                    if (!string.IsNullOrEmpty(file.FileName) && !file.FileName.EndsWith('/') && !file.FileName.EndsWith('\\'))
                        files[Normalize(file.FileName)] = (chunk, file);
            var chunkPaths = new Dictionary<EndfieldVfsChunkInfo, string>(ReferenceEqualityComparer.Instance);
            var sync = new object();
            byte[] Read(string relative)
            {
                if (!files.TryGetValue(relative, out var item))
                    throw new FileNotFoundException($"{relative} is not in VFS block {entry.HashDirectory}.");
                string? path;
                lock (sync)
                    if (!chunkPaths.TryGetValue(item.Chunk, out path))
                        chunkPaths[item.Chunk] = path = loader.ResolveChunkPath(entry, item.Chunk);
                if (item.File.Length > Array.MaxLength)
                    throw new InvalidDataException($"{relative} is too large to read into memory.");
                using var buffer = new MemoryStream((int)item.File.Length);
                loader.ExtractFileFromPath(path, item.Chunk, item.File, buffer);
                var data = buffer.ToArray();
                if (verifyMd5 && !EndfieldVfsLoader.DigestMatches(item.File.FileDataMd5, MD5.HashData(data)))
                    throw new InvalidDataException($"The data MD5 of {relative} in block {entry.HashDirectory} does not match its metadata.");
                return data;
            }
            return new EndfieldFileTree(files.Keys, Read, relative => files[relative].File.Length, $"VFS block {entry.HashDirectory}");
        }

        /// <summary>
        /// Runs <paramref name="process"/> over <paramref name="files"/> on all hardware threads, a batch at a time, and
        /// yields the results in the listing order, so a decoder's results file and summary do not depend on scheduling.
        /// </summary>
        public static IEnumerable<T> ProcessInOrder<T>(IReadOnlyList<string> files, Func<string, T> process, Action<int, int>? progress,
            System.Threading.CancellationToken cancellationToken)
        {
            const int Batch = 1024;
            var outcomes = new T[Math.Min(Batch, files.Count)];
            var options = new System.Threading.Tasks.ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = Environment.ProcessorCount };
            for (var start = 0; start < files.Count; start += Batch)
            {
                progress?.Invoke(start, files.Count);
                var count = Math.Min(Batch, files.Count - start);
                var first = start;
                System.Threading.Tasks.Parallel.For(0, count, options, j => outcomes[j] = process(files[first + j]));
                for (var j = 0; j < count; j++)
                    yield return outcomes[j];
            }
        }

        private static string Normalize(string path) => path.Replace('\\', '/').TrimStart('/');

        /// <summary>The sort key of a recursive folder listing on Windows (full paths sorted ordinally).</summary>
        private static string OrderKey(string relative) => relative.Replace('/', '\\');
    }
}

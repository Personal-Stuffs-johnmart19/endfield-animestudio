#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AnimeStudio.Endfield
{
    /// <summary>How a block's local metadata relates to the metadata of the selected build's resource release.</summary>
    public enum EndfieldVfsBlockState
    {
        /// <summary>Both list the same chunks.</summary>
        Same,
        /// <summary>Both exist and list different chunks: the local files are another resource release.</summary>
        Differs,
        /// <summary>The release has the block and the local files do not.</summary>
        ReleaseOnly,
        /// <summary>The local files have the block and the release does not update it.</summary>
        LocalOnly,
    }

    /// <summary>One block compared with the release.</summary>
    /// <param name="HashDirectory">Block hash directory.</param>
    /// <param name="BlockType">Block type name.</param>
    /// <param name="State">Comparison result.</param>
    /// <param name="LocalChunks">Chunks the local metadata lists.</param>
    /// <param name="ReleaseChunks">Chunks the release metadata lists.</param>
    /// <param name="OnlyLocal">Chunks only the local metadata lists.</param>
    /// <param name="OnlyRelease">Chunks only the release metadata lists.</param>
    /// <param name="ReleaseBytes">Total length of the chunks only the release lists.</param>
    /// <param name="Adopted">Whether the cache already holds the release metadata of the block (it is in use).</param>
    public sealed record EndfieldVfsBlockComparison(string HashDirectory, string BlockType, EndfieldVfsBlockState State,
        int LocalChunks, int ReleaseChunks, int OnlyLocal, int OnlyRelease, long ReleaseBytes, bool Adopted);

    /// <summary>A chunk file on disk that extraction does not read: no metadata in use names it, or another copy is read.</summary>
    /// <param name="Path">Full path.</param>
    /// <param name="Length">Size in bytes.</param>
    /// <param name="InCache">Whether it is in a supplement (the missing-file cache) rather than the local input.</param>
    public sealed record EndfieldVfsUnusedChunk(string Path, long Length, bool InCache);

    /// <summary>
    /// Compares local block metadata with a release's metadata (a folder holding <c>VFS/&lt;block&gt;/&lt;block&gt;.blc</c>),
    /// and finds chunk files no metadata in use lists. Read-only: nothing is changed or deleted.
    /// </summary>
    public static class EndfieldVfsReleaseCheck
    {
        /// <summary>Compares the local metadata (and any metadata already adopted into the supplements) with the release's.</summary>
        public static IReadOnlyList<EndfieldVfsBlockComparison> Compare(EndfieldVfsInput input, string releaseFolder)
        {
            ArgumentNullException.ThrowIfNull(input);
            ArgumentNullException.ThrowIfNull(releaseFolder);
            var local = new EndfieldVfsLoader(input.Primary, input.Fallback).DiscoverCatalog()
                .ToDictionary(e => e.HashDirectory, StringComparer.OrdinalIgnoreCase);
            var inUse = input.CreateLoader().DiscoverCatalog().ToDictionary(e => e.HashDirectory, StringComparer.OrdinalIgnoreCase);
            var release = new EndfieldVfsLoader(releaseFolder).DiscoverCatalog()
                .Where(e => e.CanonicalInfo != null)
                .ToDictionary(e => e.HashDirectory, StringComparer.OrdinalIgnoreCase);
            var result = new List<EndfieldVfsBlockComparison>();
            foreach (var hash in local.Keys.Union(release.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(h => h, StringComparer.OrdinalIgnoreCase))
            {
                var localInfo = local.TryGetValue(hash, out var l) ? l.CanonicalInfo : null;
                var releaseInfo = release.TryGetValue(hash, out var r) ? r.CanonicalInfo : null;
                var adopted = inUse.TryGetValue(hash, out var used) && used.UpdateMetadataPath != null;
                var typeValue = (releaseInfo ?? localInfo)?.BlockTypeValue;
                var type = typeValue is { } t ? EndfieldVfsBlockTypes.GetName(t) : "Unknown";
                if (releaseInfo == null)
                {
                    if (localInfo != null)
                        result.Add(new EndfieldVfsBlockComparison(hash, type, EndfieldVfsBlockState.LocalOnly, localInfo.Chunks.Count, 0, 0, 0, 0, adopted));
                    continue;
                }
                var releaseChunks = releaseInfo.Chunks.ToDictionary(c => c.FileName, StringComparer.OrdinalIgnoreCase);
                if (localInfo == null)
                {
                    result.Add(new EndfieldVfsBlockComparison(hash, type, EndfieldVfsBlockState.ReleaseOnly, 0, releaseChunks.Count, 0, releaseChunks.Count,
                        releaseChunks.Values.Sum(c => c.Length), adopted));
                    continue;
                }
                var localNames = localInfo.Chunks.Select(c => c.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var onlyLocal = localNames.Count(n => !releaseChunks.ContainsKey(n));
                var onlyRelease = releaseChunks.Values.Where(c => !localNames.Contains(c.FileName)).ToList();
                result.Add(new EndfieldVfsBlockComparison(hash, type, onlyLocal == 0 && onlyRelease.Count == 0 ? EndfieldVfsBlockState.Same : EndfieldVfsBlockState.Differs,
                    localNames.Count, releaseChunks.Count, onlyLocal, onlyRelease.Count, onlyRelease.Sum(c => c.Length), adopted));
            }
            return result;
        }

        /// <summary>
        /// Chunk files in the input folders and supplements that extraction of this input does not read: the metadata in
        /// use does not name them, or it names them but reads another copy (an update layer's, or a local one over a cached
        /// one). The cache is shared by every folder of the same build, so a cached file unused here may serve another.
        /// </summary>
        public static IReadOnlyList<EndfieldVfsUnusedChunk> FindUnusedChunks(EndfieldVfsInput input)
        {
            ArgumentNullException.ThrowIfNull(input);
            var read = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var blocks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var catalogued = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var loader = input.CreateLoader();
            foreach (var entry in loader.DiscoverCatalog())
            {
                catalogued.Add(entry.HashDirectory);
                blocks.Add(entry.HashDirectory);
                // Without readable metadata nothing can be called unused.
                if (entry.CanonicalInfo == null)
                {
                    blocks.Remove(entry.HashDirectory);
                    continue;
                }
                foreach (var chunk in entry.CanonicalInfo.Chunks)
                {
                    try
                    {
                        read.Add(Path.GetFullPath(loader.ResolveChunkPath(entry, chunk)));
                    }
                    catch (EndfieldVfsChunkNotFoundException)
                    {
                        // Missing: nothing on disk is read for it.
                    }
                }
            }
            var unused = new List<EndfieldVfsUnusedChunk>();
            void Scan(string? assets, bool inCache)
            {
                var vfs = assets == null ? null : Path.Combine(assets, EndfieldVfsLoader.VfsDirectoryName);
                if (vfs == null || !Directory.Exists(vfs))
                    return;
                foreach (var directory in Directory.EnumerateDirectories(vfs))
                {
                    var hash = Path.GetFileName(directory);
                    // A cached block folder that no metadata catalogues (its adopted metadata was removed) is all unused.
                    var orphan = inCache && !catalogued.Contains(hash);
                    if (!orphan && !blocks.Contains(hash))
                        continue;
                    foreach (var file in Directory.EnumerateFiles(directory, "*.chk"))
                        if (!read.Contains(Path.GetFullPath(file)))
                            unused.Add(new EndfieldVfsUnusedChunk(file, new FileInfo(file).Length, inCache));
                }
            }
            Scan(input.Primary, false);
            if (!string.Equals(input.Fallback, input.Primary, StringComparison.OrdinalIgnoreCase))
                Scan(input.Fallback, false);
            foreach (var supplement in input.Supplements)
                Scan(supplement, true);
            return unused;
        }
    }
}

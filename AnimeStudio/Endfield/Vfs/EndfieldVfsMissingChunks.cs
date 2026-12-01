#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AnimeStudio.Endfield
{
    /// <summary>
    /// A chunk that the local block metadata lists but that is in none of the input folders.
    /// </summary>
    /// <param name="RelativePath">Slash separated path below the assets folder: <c>VFS/&lt;block hash&gt;/&lt;chunk&gt;.chk</c>.</param>
    /// <param name="Layer">The folder whose metadata lists it: <c>Persistent</c>, <c>StreamingAssets</c> or the input folder name.</param>
    /// <param name="Length">Chunk length recorded by the metadata.</param>
    /// <param name="BlockType">Block type name.</param>
    /// <param name="HashDirectory">Block hash directory.</param>
    /// <param name="ChunkFile">Chunk file name.</param>
    public sealed record EndfieldVfsMissingChunk(string RelativePath, string Layer, long Length, string BlockType, string HashDirectory, string ChunkFile)
    {
        /// <summary>The block's own metadata file is missing (its length is then unknown and <see cref="Length"/> is 0).</summary>
        public bool IsMetadata => ChunkFile.EndsWith(".blc", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Finds chunks that the local block metadata lists but that no input folder (or supplement) holds.</summary>
    public static class EndfieldVfsMissingChunks
    {
        /// <summary>Missing chunks of every block the input catalogues, in block and chunk order.</summary>
        public static IReadOnlyList<EndfieldVfsMissingChunk> Find(EndfieldVfsInput input)
        {
            ArgumentNullException.ThrowIfNull(input);
            var loader = input.CreateLoader();
            return Find(loader, loader.DiscoverCatalog(), input);
        }

        /// <summary>Missing chunks of the given catalog entries.</summary>
        public static IReadOnlyList<EndfieldVfsMissingChunk> Find(EndfieldVfsLoader loader, IEnumerable<EndfieldVfsCatalogEntry> catalog, EndfieldVfsInput input)
        {
            ArgumentNullException.ThrowIfNull(loader);
            ArgumentNullException.ThrowIfNull(catalog);
            ArgumentNullException.ThrowIfNull(input);
            var missing = new List<EndfieldVfsMissingChunk>();
            foreach (var entry in catalog.OrderBy(e => e.HashDirectory, StringComparer.OrdinalIgnoreCase))
            {
                if (entry.CanonicalInfo is not { } info)
                {
                    // A block folder without any metadata file: the metadata itself is missing.
                    if (entry.PrimaryMetadataPath == null && entry.FallbackMetadataPath == null && entry.UpdateMetadataPath == null &&
                        (entry.PrimaryDirectoryPresent || entry.FallbackDirectoryPresent))
                        missing.Add(new EndfieldVfsMissingChunk($"{EndfieldVfsLoader.VfsDirectoryName}/{entry.HashDirectory}/{entry.HashDirectory}.blc",
                            LayerName(entry.PrimaryDirectoryPresent || input.Fallback == null ? input.Primary : input.Fallback), 0, "Unknown",
                            entry.HashDirectory, entry.HashDirectory + ".blc"));
                    continue;
                }
                // Metadata from a resource release (the cached update layer) names hot-update files.
                var layer = entry.UpdateMetadataPath != null ? "Persistent"
                    : LayerName(entry.CanonicalIsPrimary || input.Fallback == null ? input.Primary : input.Fallback);
                var blockType = EndfieldVfsBlockTypes.GetName(info.BlockTypeValue);
                foreach (var chunk in info.Chunks)
                {
                    try
                    {
                        loader.ResolveChunkPath(entry, chunk);
                    }
                    catch (EndfieldVfsChunkNotFoundException)
                    {
                        missing.Add(new EndfieldVfsMissingChunk($"{EndfieldVfsLoader.VfsDirectoryName}/{entry.HashDirectory}/{chunk.FileName}",
                            layer, chunk.Length, blockType, entry.HashDirectory, chunk.FileName));
                    }
                }
            }
            return missing;
        }

        private static string LayerName(string folder) => Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
    }
}

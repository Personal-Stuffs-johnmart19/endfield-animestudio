#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AnimeStudio.Endfield
{
    /// <summary>A versioned VFS snapshot or an extracted game directory.</summary>
    public sealed record EndfieldVfsInput(string DataDirectory, string Primary, string? Fallback)
    {
        /// <summary>Read-only folders of separately downloaded chunks (each holding VFS), searched after Primary and Fallback.</summary>
        public IReadOnlyList<string> Supplements { get; init; } = Array.Empty<string>();

        /// <summary>A loader over these folders, including the supplements.</summary>
        public EndfieldVfsLoader CreateLoader() => new(Primary, Fallback, Supplements);

        public static EndfieldVfsInput? Find(string? folder)
        {
            if (folder == null || !Directory.Exists(folder)) return null;
            folder = Path.GetFullPath(folder);
            if (Directory.Exists(Path.Combine(folder, "VFS")))
                return new EndfieldVfsInput(folder, folder, null);

            var direct = FindDataDirectory(folder);
            if (direct != null) return direct;

            var data = Directory.EnumerateDirectories(folder, "*_Data", SearchOption.TopDirectoryOnly)
                .Select(FindDataDirectory).OfType<EndfieldVfsInput>().ToArray();
            if (data.Length > 1)
                throw new InvalidDataException("The input contains several Unity data directories with VFS content. Open one version directory at a time.");
            return data.SingleOrDefault();
        }

        private static EndfieldVfsInput? FindDataDirectory(string folder)
        {
            var persistent = Path.Combine(folder, "Persistent");
            var streaming = Path.Combine(folder, "StreamingAssets");
            var hasPersistent = Directory.Exists(Path.Combine(persistent, "VFS"));
            var hasStreaming = Directory.Exists(Path.Combine(streaming, "VFS"));
            if (hasPersistent) return new EndfieldVfsInput(folder, persistent, hasStreaming ? streaming : null);
            return hasStreaming ? new EndfieldVfsInput(folder, streaming, null) : null;
        }
    }
}

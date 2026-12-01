#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.Endfield
{
    /// <summary>
    /// Finds the game version of a local Endfield install, extracted package or decompile output without any network
    /// access. The version is the player's bundle version (Application.version, for example 1.7.2) stored in
    /// <c>*_Data/globalgamemanagers</c>; a decompile output resolves to the game folder recorded in its saved task.
    /// </summary>
    public static class EndfieldGameVersion
    {
        public sealed record Detected(string Version, string Source, string File);

        private static readonly Regex VersionText = new(@"^\d{1,3}\.\d{1,3}\.\d{1,4}(?:\.\d{1,6})?$", RegexOptions.CultureInvariant);
        private const int PlayerSettingsClassId = 129;

        /// <summary>The detected version of a game folder, *_Data folder, globalgamemanagers file or decompile output, or null.</summary>
        public static Detected? Detect(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return null;
            try
            {
                path = Path.GetFullPath(path.Trim());
                if (File.Exists(path))
                    return Path.GetFileName(path).Equals("globalgamemanagers", StringComparison.OrdinalIgnoreCase) ? FromGameManagers(path)
                        : Detect(Path.GetDirectoryName(path));
                if (!Directory.Exists(path))
                    return null;
                if (FindGameManagers(path) is { } managers && FromGameManagers(managers) is { } detected)
                    return detected;
                return FromDecompileOutput(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException or Newtonsoft.Json.JsonException)
            {
                return null;
            }
        }

        /// <summary>
        /// A decompile output: the version recorded by its report, else the source game folder when its GameAssembly.dll
        /// still has the dumped hash (the same build), else the saved repository label, else a version in the folder name.
        /// </summary>
        private static Detected? FromDecompileOutput(string output)
        {
            var reportPath = Path.Combine(output, "decompile-report.json");
            if (File.Exists(reportPath) && (string?)JObject.Parse(File.ReadAllText(reportPath))["gameVersion"] is { Length: > 0 } recorded)
                return new Detected(recorded, "decompile report", reportPath);

            var manifestPath = Path.Combine(output, "il2cpp", "dump-manifest.json");
            if (File.Exists(manifestPath))
            {
                var manifest = JObject.Parse(File.ReadAllText(manifestPath));
                if ((string?)manifest["BinaryPath"] is { Length: > 0 } binary && (string?)manifest["BinarySha256"] is { Length: > 0 } hash &&
                    File.Exists(binary) && Sha256(binary).Equals(hash, StringComparison.OrdinalIgnoreCase) &&
                    Detect(Path.GetDirectoryName(binary)) is { } game)
                    return game with { Source = "game folder with the dumped GameAssembly.dll" };
            }

            if (File.Exists(EndfieldDecompileTask.ReceiptPath(output)) &&
                EndfieldDecompileTask.Load(output).ResourcesLabel is { Length: > 0 } label)
                return new Detected(label.Trim(), "decompile task label", EndfieldDecompileTask.ReceiptPath(output));

            var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(output));
            var match = Regex.Match(name, @"(?<![\d.])\d{1,3}\.\d{1,3}\.\d{1,4}(?![\d.])", RegexOptions.CultureInvariant);
            return match.Success && (Directory.Exists(Path.Combine(output, "_decompile")) || File.Exists(reportPath))
                ? new Detected(match.Value, "folder name", output) : null;
        }

        private static string Sha256(string file)
        {
            using var stream = File.OpenRead(file);
            return Convert.ToHexString(SHA256.HashData(stream));
        }

        private static string? FindGameManagers(string folder)
        {
            var direct = Path.Combine(folder, "globalgamemanagers");
            if (File.Exists(direct))
                return direct;
            return Directory.EnumerateDirectories(folder, "*_Data")
                .Select(data => Path.Combine(data, "globalgamemanagers"))
                .FirstOrDefault(File.Exists);
        }

        /// <summary>Reads the bundle version string from the PlayerSettings object of a globalgamemanagers file.</summary>
        public static Detected? FromGameManagers(string file)
        {
            var assets = new AssetsManager { Game = GameManager.GetGame(GameType.ArknightsEndfield) };
            using var reader = new FileReader(file);
            var serialized = new SerializedFile(reader, assets);
            var settings = serialized.m_Objects.FirstOrDefault(o => o.classID == PlayerSettingsClassId);
            if (settings == null || settings.byteSize == 0 || settings.byteStart + settings.byteSize > reader.Length)
                return null;
            reader.Position = settings.byteStart;
            var data = reader.ReadBytes((int)settings.byteSize);
            var bigEndian = serialized.header.m_Endianess != 0;
            return FirstVersionString(data, bigEndian) is { } version ? new Detected(version, "PlayerSettings bundle version", file) : null;
        }

        /// <summary>The first length-prefixed, 4-byte aligned string in the data that looks like a version (1.7.2).</summary>
        internal static string? FirstVersionString(ReadOnlySpan<byte> data, bool bigEndian)
        {
            for (var offset = 0; offset + 4 <= data.Length; offset += 4)
            {
                var length = bigEndian ? BinaryPrimitives.ReadInt32BigEndian(data[offset..]) : BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);
                if (length is < 5 or > 24 || offset + 4 + length > data.Length)
                    continue;
                var bytes = data.Slice(offset + 4, length);
                if (bytes.IndexOfAnyExceptInRange((byte)'.', (byte)'9') >= 0)
                    continue;
                var text = Encoding.ASCII.GetString(bytes);
                if (VersionText.IsMatch(text))
                    return text;
            }
            return null;
        }
    }
}

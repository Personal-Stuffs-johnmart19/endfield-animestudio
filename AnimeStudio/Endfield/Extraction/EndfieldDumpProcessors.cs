using System;
using System.ComponentModel;
using System.Threading;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace AnimeStudio.Endfield
{
    public static class EndfieldDumpProcessors
    {
        private static int ffmpegMissingReported;

        public static string ProcessTableFile(byte[] data, string output)
        {
            var parseResult = EndfieldSparkBuffer.ParseBytes(data);
            var outputPath = ResolveContainedPath(output, Path.Combine("Table", $"{parseResult.Name}.json"));
            CreateParentDirectory(outputPath);

            var json = NormalizeJsonNumberExponents(parseResult.Data.ToString(Formatting.Indented))
                .Replace("\r\n", "\n", StringComparison.Ordinal);
            File.WriteAllText(outputPath, json, new UTF8Encoding(false));
            return outputPath;
        }

        public static string ProcessVideoFile(byte[] data, string fileName, string output)
        {
            var outputName = fileName.EndsWith(".usm", StringComparison.Ordinal)
                ? $"{fileName[..^".usm".Length]}.mp4"
                : fileName;
            var outputPath = ResolveContainedPath(output, outputName);
            CreateParentDirectory(outputPath);

            if (fileName.EndsWith(".usm", StringComparison.Ordinal))
            {
                try
                {
                    EndfieldUsmConverter.ConvertBytesToMp4(data, outputPath);
                }
                catch (Exception e) when (e is EndfieldFfmpegMissingException or Win32Exception)
                {
                    // ffmpeg is optional: without it keep the decoded elementary streams instead of
                    // failing the file; they remux losslessly later.
                    if (Interlocked.Exchange(ref ffmpegMissingReported, 1) == 0)
                    {
                        Logger.Warning($"{EndfieldUsmConverter.FfmpegMissingMessage} Writing USM elementary streams instead of MP4 ({e.Message}).");
                    }
                    var streams = EndfieldUsmConverter.DemuxToElementaryStreams(data, outputPath[..^".mp4".Length]);
                    return streams[0];
                }
            }
            else
            {
                File.WriteAllBytes(outputPath, data);
            }

            return outputPath;
        }
        /// <summary>The decrypted Lua source (or plain UTF-8 document) as ProcessLuaFile writes it, for previews.</summary>
        public static string DecodeLuaText(byte[] data, string fileName)
        {
            var decoded = EndfieldLuaDecoder.Decode(data, fileName);
            var bytes = decoded.WrapperVariant == EndfieldLuaWrapperVariant.PlainUtf8 ? decoded.DecodedBytes : NormalizeLuaNewlines(decoded.DecodedBytes);
            return Encoding.UTF8.GetString(bytes);
        }

        public static string ProcessLuaFile(byte[] data, string fileName, string output)
        {
            var decoded = EndfieldLuaDecoder.Decode(data, fileName);
            var isPlainText = decoded.WrapperVariant == EndfieldLuaWrapperVariant.PlainUtf8;
            var outputName = isPlainText ? fileName : LuaOutputName(fileName);
            var outputPath = ResolveContainedPath(output, Path.Combine("Lua", outputName));
            CreateParentDirectory(outputPath);

            var outputBytes = isPlainText ? decoded.DecodedBytes : NormalizeLuaNewlines(decoded.DecodedBytes);
            File.WriteAllBytes(outputPath, outputBytes);
            return outputPath;
        }

        private static string LuaOutputName(string fileName)
        {
            if (fileName.EndsWith(".lua", StringComparison.Ordinal))
            {
                return fileName;
            }

            const string encryptedSuffix = ".lua.enc";
            while (fileName.EndsWith(encryptedSuffix, StringComparison.Ordinal))
            {
                fileName = fileName[..^encryptedSuffix.Length];
            }
            return $"{fileName}.lua";
        }

        private static byte[] NormalizeLuaNewlines(byte[] data)
        {
            using var output = new MemoryStream(data.Length);
            var seenNonWhitespace = false;
            var lastWasEmpty = false;

            foreach (var b in data)
            {
                if (b == 0x0d)
                {
                    continue;
                }

                if (b == 0x0a)
                {
                    if (seenNonWhitespace)
                    {
                        output.WriteByte(0x0a);
                        lastWasEmpty = false;
                    }
                    else if (!lastWasEmpty)
                    {
                        output.WriteByte(0x0a);
                        lastWasEmpty = true;
                    }
                    seenNonWhitespace = false;
                    continue;
                }

                if (b != 0x20 && b != 0x09)
                {
                    seenNonWhitespace = true;
                }

                output.WriteByte(b);
                lastWasEmpty = false;
            }

            return output.ToArray();
        }

        private static string NormalizeJsonNumberExponents(string json)
        {
            var output = new StringBuilder(json.Length);
            var inString = false;
            var escaped = false;

            for (var i = 0; i < json.Length;)
            {
                var ch = json[i];
                if (inString)
                {
                    output.Append(ch);
                    if (escaped)
                    {
                        escaped = false;
                    }
                    else if (ch == '\\')
                    {
                        escaped = true;
                    }
                    else if (ch == '"')
                    {
                        inString = false;
                    }
                    i++;
                    continue;
                }

                if (ch == '"')
                {
                    inString = true;
                    output.Append(ch);
                    i++;
                    continue;
                }

                if (ch == '-' || IsDigit(ch))
                {
                    var tokenStart = i;
                    if (json[i] == '-')
                    {
                        i++;
                    }

                    while (i < json.Length && IsDigit(json[i]))
                    {
                        i++;
                    }

                    if (i < json.Length && json[i] == '.')
                    {
                        i++;
                        while (i < json.Length && IsDigit(json[i]))
                        {
                            i++;
                        }
                    }

                    if (i < json.Length && (json[i] == 'e' || json[i] == 'E'))
                    {
                        var exponentStart = i;
                        i++;
                        var sign = '\0';
                        if (i < json.Length && (json[i] == '+' || json[i] == '-'))
                        {
                            sign = json[i];
                            i++;
                        }

                        var exponentDigitsStart = i;
                        while (i < json.Length && IsDigit(json[i]))
                        {
                            i++;
                        }

                        output.Append(json, tokenStart, exponentStart - tokenStart);
                        output.Append('e');
                        if (sign == '-')
                        {
                            output.Append('-');
                        }

                        var firstSignificantDigit = exponentDigitsStart;
                        while (firstSignificantDigit < i - 1 && json[firstSignificantDigit] == '0')
                        {
                            firstSignificantDigit++;
                        }
                        output.Append(json, firstSignificantDigit, i - firstSignificantDigit);
                        continue;
                    }

                    output.Append(json, tokenStart, i - tokenStart);
                    continue;
                }

                output.Append(ch);
                i++;
            }

            return output.ToString();
        }

        private static bool IsDigit(char value) => value is >= '0' and <= '9';

        public static string ResolveContainedPath(string output, string relativePath, bool rejectReparsePoints = false)
        {
            if (string.IsNullOrEmpty(output))
            {
                throw new ArgumentException("output root is required", nameof(output));
            }
            if (string.IsNullOrEmpty(relativePath))
            {
                throw new ArgumentException("relative output path is required", nameof(relativePath));
            }

            if (Path.IsPathRooted(relativePath) || (OperatingSystem.IsWindows() && relativePath.Contains(':')))
                throw new EndfieldVfsException($"output path must be relative: {relativePath}");
            var root = Path.GetFullPath(output);
            var candidate = Path.GetFullPath(Path.Combine(root, relativePath));
            var rootPrefix = root.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                || root.EndsWith(Path.AltDirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? root
                : root + Path.DirectorySeparatorChar;
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!candidate.StartsWith(rootPrefix, comparison) || candidate.Length == rootPrefix.Length)
            {
                throw new EndfieldVfsException($"output path escapes root: {relativePath}");
            }
            if (rejectReparsePoints)
            {
                // The selected root is trusted, but existing folders/files below it can redirect writes.
                for (var current = candidate; !string.Equals(Path.TrimEndingDirectorySeparator(current), Path.TrimEndingDirectorySeparator(root), comparison);
                     current = Path.GetDirectoryName(current)!)
                {
                    try
                    {
                        if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                            throw new EndfieldVfsException($"output path contains a symbolic link or junction: {relativePath}");
                    }
                    catch (FileNotFoundException) { }
                    catch (DirectoryNotFoundException) { }
                }
            }
            return candidate;
        }

        private static void CreateParentDirectory(string outputPath)
        {
            var parent = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }
        }
    }
}

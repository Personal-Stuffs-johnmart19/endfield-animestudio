using System.Security.Cryptography;

namespace AnimeStudio.Packages;

/// <summary>Hash helpers. MD5 is what the launcher manifests publish; it is used for integrity only.</summary>
public static class Hashing
{
    /// <summary>Lower-case hex MD5 of a buffer.</summary>
    public static string Md5Hex(ReadOnlySpan<byte> data) => Convert.ToHexString(MD5.HashData(data)).ToLowerInvariant();

    /// <summary>Lower-case hex MD5 of a file, streamed.</summary>
    public static async Task<string> Md5HexAsync(string path, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan | FileOptions.Asynchronous);
        var buffer = new byte[1 << 20];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            md5.AppendData(buffer, 0, read);
            progress?.Report(read);
        }
        return Convert.ToHexString(md5.GetHashAndReset()).ToLowerInvariant();
    }

    /// <summary>Lower-case hex SHA-256 of a file, streamed (offered for local receipts).</summary>
    public static async Task<string> Sha256HexAsync(string path, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan | FileOptions.Asynchronous);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}

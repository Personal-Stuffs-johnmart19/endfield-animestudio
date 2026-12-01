using System.Security.Cryptography;
using System.Text;

namespace AnimeStudio.Packages.Crypto;

/// <summary>
/// Decoders for the launcher's download manifests. The manifests are served publicly and their content is
/// what the official launcher reads to decide which files to fetch. The constants are community-documented
/// values; only decoding is implemented, nothing is re-encrypted or sent anywhere.
/// </summary>
public static class ManifestCodecs
{
    // AES-256-CBC key and IV for game_files and verify_files.
    private static readonly byte[] LauncherKey = Convert.FromHexString("c0f30e1ce763bbc21cc355a34303ac50399444bff68c4a22af398c0a166ee143");
    private static readonly byte[] LauncherIv = Convert.FromHexString("33467861192750649501937264608400");

    // Repeating byte-offset key for resource indexes (index_main.json, index_initial.json).
    private static readonly byte[] ResourceIndexKey = Encoding.ASCII.GetBytes("Assets/Beyond/DynamicAssets/Gameplay/UI/Fonts/");

    /// <summary>Decrypts <c>game_files</c> or <c>verify_files</c> (AES-256-CBC, PKCS7).</summary>
    public static byte[] DecryptLauncherManifest(byte[] encrypted)
    {
        ArgumentNullException.ThrowIfNull(encrypted);
        if (encrypted.Length == 0 || encrypted.Length % 16 != 0)
            throw new InvalidDataException("Launcher manifest length is not a multiple of the AES block size.");
        using var aes = Aes.Create();
        aes.Key = LauncherKey;
        return aes.DecryptCbc(encrypted, LauncherIv, PaddingMode.PKCS7);
    }

    /// <summary>Encrypts a manifest; used by tests to build fixtures.</summary>
    internal static byte[] EncryptLauncherManifest(byte[] plain)
    {
        using var aes = Aes.Create();
        aes.Key = LauncherKey;
        return aes.EncryptCbc(plain, LauncherIv, PaddingMode.PKCS7);
    }

    /// <summary>Decodes a resource index: Base64 text whose bytes are offset by a repeating key.</summary>
    public static byte[] DecodeResourceIndex(byte[] encoded)
    {
        ArgumentNullException.ThrowIfNull(encoded);
        var raw = Convert.FromBase64String(Encoding.ASCII.GetString(encoded).Trim());
        for (var i = 0; i < raw.Length; i++) raw[i] = unchecked((byte)(raw[i] - ResourceIndexKey[i % ResourceIndexKey.Length]));
        return raw;
    }

    /// <summary>Inverse of <see cref="DecodeResourceIndex"/>; used by tests.</summary>
    internal static byte[] EncodeResourceIndex(byte[] plain)
    {
        var raw = (byte[])plain.Clone();
        for (var i = 0; i < raw.Length; i++) raw[i] = unchecked((byte)(raw[i] + ResourceIndexKey[i % ResourceIndexKey.Length]));
        return Encoding.ASCII.GetBytes(Convert.ToBase64String(raw));
    }
}

using System.Security.Cryptography;
using System.Text;

namespace TNO.Core.Live;

/// <summary>
/// LiveIngestKey static class, generates and verifies the keys capture devices use to stream live audio.
/// Only the hash of a key is stored.
/// </summary>
public static class LiveIngestKey
{
    /// <summary>
    /// The HTTP header a capture device sends its key in.
    /// </summary>
    public const string HeaderName = "X-Live-Ingest-Key";

    /// <summary>
    /// Generate a new random key (32 bytes, base64url without padding).
    /// </summary>
    /// <returns></returns>
    public static string Generate()
    {
        return Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
    }

    /// <summary>
    /// Hash the key (SHA-256, base64) for storage and lookup.
    /// </summary>
    /// <param name="key"></param>
    /// <returns></returns>
    public static string Hash(string key)
    {
        if (String.IsNullOrWhiteSpace(key)) throw new ArgumentException("Parameter is required", nameof(key));
        return Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(key.Trim())));
    }

    /// <summary>
    /// Determine whether the key matches the stored hash, in constant time.
    /// </summary>
    /// <param name="key"></param>
    /// <param name="hash"></param>
    /// <returns></returns>
    public static bool Verify(string? key, string? hash)
    {
        if (String.IsNullOrWhiteSpace(key) || String.IsNullOrWhiteSpace(hash)) return false;
        var computed = Encoding.ASCII.GetBytes(Hash(key));
        var expected = Encoding.ASCII.GetBytes(hash);
        return CryptographicOperations.FixedTimeEquals(computed, expected);
    }

    private static string Base64UrlEncode(byte[] bytes)
    {
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}

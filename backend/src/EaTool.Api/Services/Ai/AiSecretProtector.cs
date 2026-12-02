using System.Security.Cryptography;
using System.Text;

namespace EaTool.Api.Services.Ai;

/// <summary>
/// Encrypts and decrypts AI provider API keys at rest in PostgreSQL using AES-256-GCM
/// with a deterministic key derived via HKDF-SHA256 from Jwt:Secret so keys survive container restarts.
/// </summary>
public sealed class AiSecretProtector
{
    private const string DevJwtSecretFallback = "collaborative-ea-tool-super-secret-jwt-signing-key-2026-min-32-bytes!";
    private const string Prefix = "v1:";
    private static readonly byte[] HkdfSalt = Encoding.UTF8.GetBytes("Urbanist.AiSecretProtector.Salt.v1");
    private static readonly byte[] HkdfInfo = Encoding.UTF8.GetBytes("Urbanist.AiProviderApiKey.Aes256Gcm");

    private readonly byte[] _key;

    public AiSecretProtector(IConfiguration configuration)
    {
        var masterSecret = configuration["Jwt:Secret"];
        if (string.IsNullOrWhiteSpace(masterSecret))
        {
            masterSecret = DevJwtSecretFallback;
        }

        _key = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            Encoding.UTF8.GetBytes(masterSecret),
            outputLength: 32,
            salt: HkdfSalt,
            info: HkdfInfo);
    }

    public string Protect(string plainText)
    {
        if (string.IsNullOrEmpty(plainText))
        {
            return string.Empty;
        }

        var plainBytes = Encoding.UTF8.GetBytes(plainText);
        var nonce = new byte[AesGcm.NonceByteSizes.MaxSize]; // 12 bytes
        RandomNumberGenerator.Fill(nonce);

        var cipherBytes = new byte[plainBytes.Length];
        var tag = new byte[AesGcm.TagByteSizes.MaxSize]; // 16 bytes

        using var aes = new AesGcm(_key, AesGcm.TagByteSizes.MaxSize);
        aes.Encrypt(nonce, plainBytes, cipherBytes, tag);

        var combined = new byte[nonce.Length + tag.Length + cipherBytes.Length];
        Buffer.BlockCopy(nonce, 0, combined, 0, nonce.Length);
        Buffer.BlockCopy(tag, 0, combined, nonce.Length, tag.Length);
        Buffer.BlockCopy(cipherBytes, 0, combined, nonce.Length + tag.Length, cipherBytes.Length);

        return Prefix + Convert.ToBase64String(combined);
    }

    public string Unprotect(string protectedText)
    {
        if (string.IsNullOrWhiteSpace(protectedText))
        {
            return string.Empty;
        }

        if (!protectedText.StartsWith(Prefix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Ungültiges Verschlüsselungsformat für gespeicherten API-Key.");
        }

        var combined = Convert.FromBase64String(protectedText[Prefix.Length..]);
        var nonceSize = AesGcm.NonceByteSizes.MaxSize;
        var tagSize = AesGcm.TagByteSizes.MaxSize;
        if (combined.Length < nonceSize + tagSize)
        {
            throw new InvalidOperationException("Beschädigter verschlüsselter API-Key.");
        }

        var nonce = combined.AsSpan(0, nonceSize);
        var tag = combined.AsSpan(nonceSize, tagSize);
        var cipher = combined.AsSpan(nonceSize + tagSize);
        var plainBytes = new byte[cipher.Length];

        using var aes = new AesGcm(_key, tagSize);
        aes.Decrypt(nonce, cipher, tag, plainBytes);

        return Encoding.UTF8.GetString(plainBytes);
    }

    public static string BuildKeyHint(string apiKey)
    {
        var trimmed = (apiKey ?? string.Empty).Trim();
        if (trimmed.Length <= 8)
        {
            return "••••";
        }

        var prefix = trimmed.Length >= 12 ? trimmed[..4] : string.Empty;
        var suffix = trimmed[^4..];
        return string.IsNullOrEmpty(prefix) ? $"••••{suffix}" : $"{prefix}••••{suffix}";
    }
}

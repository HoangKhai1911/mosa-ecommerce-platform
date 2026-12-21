using System.Security.Cryptography;
using System.Text;

namespace Ecom.Infrastructure.Security;

public interface ISecretProtector
{
    string Protect(string plaintext);
    string Unprotect(string protectedValue);
}

/// <summary>
/// AES-256-GCM. Stored format: base64(nonce[12] | tag[16] | ciphertext). The key comes from configuration
/// (Security:SecretsKey, base64 of 32 random bytes), never from the database it protects.
/// </summary>
public sealed class AesGcmSecretProtector : ISecretProtector
{
    private const int NonceSize = 12, TagSize = 16;
    private readonly byte[] _key;

    public AesGcmSecretProtector(byte[] key)
    {
        if (key.Length != 32) throw new ArgumentException("Secrets key must be 32 bytes (base64 of 32 random bytes)");
        _key = key;
    }

    public static byte[] ParseKey(string base64)
    {
        try { return Convert.FromBase64String(base64); }
        catch (FormatException) { throw new InvalidOperationException("Security:SecretsKey is not valid base64"); }
    }

    public string Protect(string plaintext)
    {
        var data = Encoding.UTF8.GetBytes(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var tag = new byte[TagSize];
        var cipher = new byte[data.Length];
        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, data, cipher, tag);
        return Convert.ToBase64String(nonce.Concat(tag).Concat(cipher).ToArray());
    }

    public string Unprotect(string protectedValue)
    {
        var all = Convert.FromBase64String(protectedValue);
        if (all.Length < NonceSize + TagSize) throw new CryptographicException("Ciphertext too short");
        var nonce = all[..NonceSize];
        var tag = all[NonceSize..(NonceSize + TagSize)];
        var cipher = all[(NonceSize + TagSize)..];
        var plain = new byte[cipher.Length];
        using var aes = new AesGcm(_key, TagSize);
        aes.Decrypt(nonce, cipher, tag, plain); // throws if tampered or the key is wrong
        return Encoding.UTF8.GetString(plain);
    }
}

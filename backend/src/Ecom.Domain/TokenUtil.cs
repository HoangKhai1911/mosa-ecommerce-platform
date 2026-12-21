using System.Security.Cryptography;
using System.Text;

namespace Ecom.Domain;

public static class TokenUtil
{
    /// <summary>SHA-256 hex digest. Tokens are high-entropy random values, so a fast unsalted hash is sufficient.</summary>
    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    /// <summary>Returns the raw token (give it to the user once) and its hash (store only the hash).</summary>
    public static (string Token, string Hash) Generate()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        var token = Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return (token, Hash(token));
    }
}

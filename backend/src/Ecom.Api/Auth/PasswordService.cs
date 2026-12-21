using Microsoft.AspNetCore.Identity;

namespace Ecom.Api.Auth;

public interface IPasswordService
{
    string Hash(string password);
    /// <summary>Pass a null hash for unknown accounts: the work is still done (timing equalisation) and false is returned.</summary>
    bool Verify(string? hash, string password);
}

/// <summary>PBKDF2 via ASP.NET Core Identity's PasswordHasher (versioned format, rehash-friendly).</summary>
public sealed class PasswordService : IPasswordService
{
    private readonly PasswordHasher<object> _hasher = new();
    private readonly string _dummyHash;

    public PasswordService() => _dummyHash = _hasher.HashPassword(new object(), "dummy-password-for-timing");

    public string Hash(string password) => _hasher.HashPassword(new object(), password);

    public bool Verify(string? hash, string password)
    {
        var result = _hasher.VerifyHashedPassword(new object(), hash ?? _dummyHash, password);
        return hash is not null && result != PasswordVerificationResult.Failed;
    }
}

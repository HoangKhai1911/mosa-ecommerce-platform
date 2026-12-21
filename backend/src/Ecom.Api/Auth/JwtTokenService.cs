using System.Text;
using Ecom.Domain;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Ecom.Api.Auth;

public interface IJwtTokenService
{
    string CreateAccessToken(Guid userId, UserType userType, Guid? tenantId, bool mustChangePassword = false);
}

public sealed class JwtTokenService : IJwtTokenService
{
    private readonly JwtSettings _settings;
    private readonly SigningCredentials _credentials;

    public JwtTokenService(JwtSettings settings)
    {
        _settings = settings;
        _credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(settings.Secret)), SecurityAlgorithms.HmacSha256);
    }

    public string CreateAccessToken(Guid userId, UserType userType, Guid? tenantId, bool mustChangePassword = false)
    {
        var claims = new Dictionary<string, object>
        {
            ["sub"] = userId.ToString(),
            ["utype"] = userType.ToString(),
        };
        if (tenantId.HasValue) claims["tid"] = tenantId.Value.ToString();
        if (mustChangePassword) claims["mcp"] = "1"; // the API refuses everything except changing the password

        var descriptor = new SecurityTokenDescriptor
        {
            Claims = claims,
            Issuer = _settings.Issuer,
            Audience = _settings.Audience,
            Expires = DateTime.UtcNow.AddMinutes(_settings.AccessMinutes),
            SigningCredentials = _credentials,
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}

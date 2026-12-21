namespace Ecom.Api.Auth;

public sealed class JwtSettings
{
    public string Secret { get; set; } = "";
    public string Issuer { get; set; } = "ecom";
    public string Audience { get; set; } = "ecom";
    public int AccessMinutes { get; set; } = 15;
}

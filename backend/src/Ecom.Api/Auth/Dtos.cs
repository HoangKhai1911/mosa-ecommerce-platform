using System.ComponentModel.DataAnnotations;
using Ecom.Domain;

namespace Ecom.Api.Auth;

public sealed class RegisterTenantRequest
{
    [Required, EmailAddress, MaxLength(254)] public string Email { get; init; } = "";
    [Required, MinLength(12), MaxLength(128)] public string Password { get; init; } = "";
    [RegularExpression(@"^(\+84|0)\d{9,10}$", ErrorMessage = "Invalid phone number")] public string? Phone { get; init; }
    public BusinessType BusinessType { get; init; }
    [Required, MinLength(2), MaxLength(200)] public string LegalName { get; init; } = "";
    [MaxLength(100)] public string? BrandName { get; init; }
    // Vietnamese tax code: 10 digits, or 10 digits + '-' + 3 digits for a dependent unit.
    [Required, RegularExpression(@"^\d{10}(-\d{3})?$", ErrorMessage = "Invalid tax code")] public string TaxCode { get; init; } = "";
    [Required, RegularExpression(@"^[a-z0-9][a-z0-9-]{1,28}[a-z0-9]$", ErrorMessage = "Slug: 3-30 chars of a-z, 0-9 and hyphens")]
    public string Slug { get; init; } = "";
}

public sealed class LoginRequest
{
    [Required, EmailAddress, MaxLength(254)] public string Email { get; init; } = "";
    [Required, MaxLength(128)] public string Password { get; init; } = "";
    /// <summary>When the account belongs to several stores, the client sends the chosen tenant.</summary>
    public Guid? TenantId { get; init; }
    /// <summary>Which sign-in page was used: "business" (store owners), "staff" or "platform". Omitted by old clients: no restriction.</summary>
    [RegularExpression("^(business|staff|platform)$")] public string? Portal { get; init; }
}

public sealed class ChangePasswordRequest
{
    [Required, MaxLength(128)] public string CurrentPassword { get; init; } = "";
    [Required, MinLength(12), MaxLength(128)] public string NewPassword { get; init; } = "";
}

public sealed class RefreshRequest
{
    [Required, MinLength(20), MaxLength(200)] public string RefreshToken { get; init; } = "";
}

public sealed record TenantSummary(Guid Id, string Slug, string Name, TenantStatus Status);

public sealed record LoginResult(
    string? AccessToken, string? RefreshToken, bool NeedsTenantSelection,
    TenantSummary? Tenant, IReadOnlyList<TenantSummary>? Tenants, bool MustChangePassword = false);

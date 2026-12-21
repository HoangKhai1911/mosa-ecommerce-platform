using System.Security.Claims;
using Ecom.Domain;

namespace Ecom.Api.Common;

/// <summary>Reads the verified JWT claims: sub (user id), utype (UserType name), tid (tenant id).</summary>
public static class ClaimsExtensions
{
    public static Guid UserId(this ClaimsPrincipal p) =>
        Guid.TryParse(p.FindFirst("sub")?.Value, out var id) ? id : throw new AppException(401, "Invalid token");

    public static Guid? TenantId(this ClaimsPrincipal p) =>
        Guid.TryParse(p.FindFirst("tid")?.Value, out var id) ? id : null;

    /// <summary>The tenant id of the caller. Tenant-scoped endpoints must use this, never an id from the request.</summary>
    public static Guid RequireTenantId(this ClaimsPrincipal p) =>
        p.TenantId() ?? throw new AppException(403, "No tenant context");

    /// <summary>True while the account still uses a temporary password set by the store owner.</summary>
    public static bool MustChangePassword(this ClaimsPrincipal p) => p.FindFirst("mcp")?.Value == "1";

    public static bool IsPlatformAdmin(this ClaimsPrincipal p) =>
        p.FindFirst("utype")?.Value == nameof(UserType.PlatformAdmin);
}

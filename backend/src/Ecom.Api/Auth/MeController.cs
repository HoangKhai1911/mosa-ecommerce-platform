using Ecom.Api.Common;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Auth;

public sealed record MeDto(Guid UserId, string Email, string UserType, Guid? TenantId, string? TenantSlug, string? TenantName,
    string? TenantStatus, IReadOnlyList<string> Permissions, bool EmailVerified = true, bool MustChangePassword = false);

/// <summary>
/// What the signed-in user may see. The browser uses it only to decide which menus to show;
/// every endpoint still enforces its own permission on the server.
/// </summary>
[ApiController]
[Route("api")]
[Authorize]
public sealed class MeController : ControllerBase
{
    private readonly ITenantDb _db;
    private readonly IPermissionService _perms;

    public MeController(ITenantDb db, IPermissionService perms)
    {
        _db = db;
        _perms = perms;
    }

    [HttpGet("me")]
    public async Task<IActionResult> Me(CancellationToken ct)
    {
        var userId = User.UserId();
        var tenantId = User.TenantId();
        var u = await _db.UnscopedAsync(ctx => ctx.Users.AsNoTracking().Where(x => x.Id == userId).Select(x => new { x.Email, Verified = x.EmailVerifiedAt != null }).FirstOrDefaultAsync(ct), ct);
        if (u is null) return Unauthorized();
        var email = u.Email;

        var userType = User.FindFirst("utype")?.Value ?? "";
        string? slug = null, name = null, status = null;
        var permissions = new List<string>();
        if (tenantId is { } tid)
        {
            var t = await _db.InTenantAsync(tid, ctx => ctx.Tenants.AsNoTracking().Where(x => x.Id == tid)
                .Select(x => new { x.Slug, x.Name, Status = x.Status.ToString() }).FirstOrDefaultAsync(ct), ct);
            slug = t?.Slug; name = t?.Name; status = t?.Status;
            if (userType != nameof(UserType.Customer)) permissions = (await _perms.ForMemberAsync(userId, tid, ct)).OrderBy(x => x).ToList();
        }
        else if (User.IsPlatformAdmin())
        {
            permissions.Add(Permissions.PlatformTenantReview);
        }
        return Ok(new MeDto(userId, email, userType, tenantId, slug, name, status, permissions, u.Verified, User.MustChangePassword()));
    }
}

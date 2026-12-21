using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Auth;

public interface IPermissionService
{
    Task<HashSet<string>> ForMemberAsync(Guid userId, Guid tenantId, CancellationToken ct = default);
}

public sealed class PermissionService : IPermissionService
{
    private readonly ITenantDb _db;

    public PermissionService(ITenantDb db) => _db = db;

    /// <summary>Current permissions of the user in the tenant. Read from the database each time so revocation is immediate.</summary>
    public async Task<HashSet<string>> ForMemberAsync(Guid userId, Guid tenantId, CancellationToken ct = default)
    {
        var (codes, isOwner) = await _db.InTenantAsync(tenantId, async ctx =>
        {
            var active = ctx.Memberships.Where(m => m.UserId == userId && m.TenantId == tenantId && m.Status == MembershipStatus.Active);
            var owner = await active.AnyAsync(m => m.Role.IsSystem, ct);
            var list = await active.SelectMany(m => m.Role.Permissions.Select(p => p.PermissionCode)).ToListAsync(ct);
            return (list, owner);
        }, ct);
        var granted = codes.ToHashSet();
        // The owner role holds every tenant permission, including ones added after the store was created.
        if (isOwner) granted.UnionWith(Permissions.Tenant);
        return granted;
    }
}

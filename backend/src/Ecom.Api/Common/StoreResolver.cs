using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Common;

/// <summary>Public storefront entry point: turns the store slug into a tenant id, only for operational stores.</summary>
public sealed class StoreResolver
{
    private readonly ITenantDb _db;
    public StoreResolver(ITenantDb db) => _db = db;

    public async Task<Guid> ResolveAsync(string slug, CancellationToken ct = default)
    {
        var id = await _db.InSystemAsync(ctx => ctx.Tenants
            .Where(t => t.Slug == slug && t.Status == TenantStatus.Active)
            .Select(t => (Guid?)t.Id).FirstOrDefaultAsync(ct), ct);
        return id ?? throw new AppException(404, "Store not found");
    }

    /// <summary>Public display name of an active store (the same name the back office shows).</summary>
    public async Task<string> DisplayNameAsync(string slug, CancellationToken ct = default)
    {
        var name = await _db.InSystemAsync(ctx => ctx.Tenants
            .Where(t => t.Slug == slug && t.Status == TenantStatus.Active)
            .Select(t => t.Name).FirstOrDefaultAsync(ct), ct);
        return name ?? throw new AppException(404, "Store not found");
    }
}

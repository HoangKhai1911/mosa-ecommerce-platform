using Ecom.Api.Common;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Tenants;

public sealed class TenantsService
{
    private readonly ITenantDb _db;

    public TenantsService(ITenantDb db) => _db = db;

    /// <summary>The caller's own tenant and company profile. Deliberately excludes bank account and other sensitive fields.</summary>
    public async Task<object> GetMineAsync(Guid tenantId, CancellationToken ct = default)
    {
        var tenant = await _db.InTenantAsync(tenantId, ctx =>
            ctx.Tenants.Where(t => t.Id == tenantId).Select(t => new
            {
                t.Id, t.Slug, t.Name, Status = t.Status.ToString(), t.CreatedAt,
                CompanyProfile = t.CompanyProfile == null ? null : new
                {
                    BusinessType = t.CompanyProfile.BusinessType.ToString(),
                    t.CompanyProfile.LegalName, t.CompanyProfile.BrandName, t.CompanyProfile.TaxCode, t.CompanyProfile.Version,
                },
            }).FirstOrDefaultAsync(ct), ct);
        return tenant ?? throw new AppException(404, "Store not found");
    }

    /// <summary>Platform admin overview of all stores, newest first. Optional status filter and name/slug/tax code search.</summary>
    public Task<IReadOnlyList<object>> ListAllAsync(TenantStatus? status, string? q, CancellationToken ct = default) =>
        _db.InSystemAsync<IReadOnlyList<object>>(async ctx =>
        {
            var query = ctx.Tenants.AsNoTracking().AsQueryable();
            if (status is not null) query = query.Where(t => t.Status == status);
            if (!string.IsNullOrWhiteSpace(q))
            {
                var like = Paging.LikeContains(q.Trim());
                query = query.Where(t => EF.Functions.Like(t.Name, like, "\\") || EF.Functions.Like(t.Slug, like, "\\")
                    || (t.CompanyProfile != null && EF.Functions.Like(t.CompanyProfile.TaxCode, like, "\\")));
            }
            var rows = await query.OrderByDescending(t => t.CreatedAt).Take(200).Select(t => new
            {
                t.Id, t.Slug, t.Name, Status = t.Status.ToString(), t.CreatedAt,
                LegalName = t.CompanyProfile == null ? null : t.CompanyProfile.LegalName,
                TaxCode = t.CompanyProfile == null ? null : t.CompanyProfile.TaxCode,
            }).ToListAsync(ct);
            return rows.Cast<object>().ToList();
        }, ct);

    /// <summary>Every status change goes through here: validity check plus an audit record in the same transaction.</summary>
    /// <param name="onlyFrom">When set, the store must currently be in this status (used by reactivate).</param>
    /// <param name="exceptFrom">When set, the change is refused from this status (the review route must not reactivate a suspended store).</param>
    public Task<object> TransitionAsync(Guid tenantId, TenantStatus to, Guid actorId, string? reason, CancellationToken ct = default,
        TenantStatus? onlyFrom = null, TenantStatus? exceptFrom = null) =>
        _db.InSystemAsync<object>(async ctx =>
        {
            var tenant = await ctx.Tenants.FirstOrDefaultAsync(t => t.Id == tenantId, ct)
                         ?? throw new AppException(404, "Store not found");

            if ((onlyFrom is { } need && tenant.Status != need) || (exceptFrom is { } no && tenant.Status == no))
                throw new AppException(400, $"Cannot change status from \"{tenant.Status}\" to \"{to}\" this way");
            if (!TenantStateMachine.CanTransition(tenant.Status, to))
                throw new AppException(400, $"Cannot change status from \"{tenant.Status}\" to \"{to}\"");
            if (to is TenantStatus.NeedsInfo or TenantStatus.Rejected or TenantStatus.Suspended or TenantStatus.Terminating && string.IsNullOrWhiteSpace(reason))
                throw new AppException(400, "A reason is required");

            var from = tenant.Status;
            tenant.Status = to;
            if (to == TenantStatus.Approved) tenant.ApprovedAt = DateTime.UtcNow;
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actorId, "tenant.status_changed",
                new { from = from.ToString(), to = to.ToString(), reason }));
            return new { id = tenant.Id, status = tenant.Status.ToString() };
        }, ct);
}

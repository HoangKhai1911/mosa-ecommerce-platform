namespace Ecom.Infrastructure;

/// <summary>
/// Security scope pushed into SQL Server SESSION_CONTEXT every time the context opens a connection.
/// None   = no tenant, no bypass: Row-Level Security hides every tenant row.
/// Tenant = only rows of that tenant are visible/writable.
/// System = bypass flag; reserved for platform-level flows (registration, login, admin actions).
/// </summary>
public sealed record TenantScope(Guid? TenantId, bool Bypass)
{
    public static readonly TenantScope None = new(null, false);
    public static readonly TenantScope System = new(null, true);
    public static TenantScope ForTenant(Guid tenantId) => new(tenantId, false);
}

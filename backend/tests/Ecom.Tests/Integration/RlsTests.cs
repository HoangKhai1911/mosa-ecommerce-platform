using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Ecom.Tests.Integration;

/// <summary>Proves tenant isolation is enforced by SQL Server Row-Level Security, not just application code.</summary>
public sealed class RlsTests : IAsyncLifetime
{
    private readonly ITenantDb _db = TestSupport.CreateDb();
    private readonly string _stamp = Guid.NewGuid().ToString("N")[..8];
    private Guid _a;
    private Guid _b;

    private Task<Guid> MakeTenantAsync(string name) =>
        _db.InSystemAsync(ctx =>
        {
            var tenant = new Tenant { Slug = $"{name}-{_stamp}", Name = name };
            ctx.Tenants.Add(tenant);
            ctx.Roles.Add(new Role { TenantId = tenant.Id, Name = $"role-{name}" });
            return Task.FromResult(tenant.Id);
        });

    public async Task InitializeAsync()
    {
        _a = await MakeTenantAsync("a");
        _b = await MakeTenantAsync("b");
    }

    public Task DisposeAsync() =>
        _db.InSystemAsync(async ctx =>
        {
            await ctx.Tenants.Where(t => t.Id == _a || t.Id == _b).ExecuteDeleteAsync();
            return true;
        });

    [IntegrationFact]
    public async Task Tenant_sees_only_its_own_roles()
    {
        var roles = await _db.InTenantAsync(_a, ctx => ctx.Roles.ToListAsync());
        Assert.Single(roles);
        Assert.All(roles, r => Assert.Equal(_a, r.TenantId));
    }

    [IntegrationFact]
    public async Task Without_a_scope_no_tenant_rows_are_visible()
    {
        Assert.Equal(0, await _db.UnscopedAsync(ctx => ctx.Roles.CountAsync()));
        Assert.Equal(0, await _db.UnscopedAsync(ctx => ctx.Tenants.CountAsync()));
    }

    [IntegrationFact]
    public async Task Tenant_cannot_read_another_tenant_by_id()
    {
        var other = await _db.InTenantAsync(_a, ctx => ctx.Tenants.FirstOrDefaultAsync(t => t.Id == _b));
        Assert.Null(other);
    }

    [IntegrationFact]
    public async Task Tenant_cannot_insert_rows_for_another_tenant()
    {
        await Assert.ThrowsAnyAsync<Exception>(() =>
            _db.InTenantAsync(_a, ctx =>
            {
                ctx.Roles.Add(new Role { TenantId = _b, Name = "forged" });
                return Task.FromResult(true);
            }));
    }

    [IntegrationFact]
    public async Task Tenant_cannot_update_or_delete_another_tenants_rows()
    {
        var updated = await _db.InTenantAsync(_a, ctx =>
            ctx.Roles.Where(r => r.TenantId == _b).ExecuteUpdateAsync(s => s.SetProperty(r => r.Name, "hacked")));
        var deleted = await _db.InTenantAsync(_a, ctx => ctx.Roles.Where(r => r.TenantId == _b).ExecuteDeleteAsync());
        Assert.Equal(0, updated);
        Assert.Equal(0, deleted);
    }

    [IntegrationFact]
    public async Task Scope_does_not_leak_between_consecutive_calls_on_pooled_connections()
    {
        // Run many alternating calls so pooled connections are reused; each must see only its own tenant.
        for (var i = 0; i < 20; i++)
        {
            var tenant = i % 2 == 0 ? _a : _b;
            var roles = await _db.InTenantAsync(tenant, ctx => ctx.Roles.ToListAsync());
            Assert.All(roles, r => Assert.Equal(tenant, r.TenantId));
            Assert.Equal(0, await _db.UnscopedAsync(ctx => ctx.Roles.CountAsync()));
        }
    }

    [LeastPrivilegeFact]
    public async Task Audit_log_is_append_only_for_the_application_login()
    {
        var logId = await _db.InTenantAsync(_a, ctx =>
        {
            var log = AuditLog.Create(_a, null, "test.append");
            ctx.AuditLogs.Add(log);
            return Task.FromResult(log.Id);
        });

        await Assert.ThrowsAnyAsync<Exception>(() => _db.InTenantAsync(_a, ctx =>
            ctx.AuditLogs.Where(l => l.Id == logId).ExecuteUpdateAsync(s => s.SetProperty(l => l.Action, "tampered"))));
        await Assert.ThrowsAnyAsync<Exception>(() => _db.InTenantAsync(_a, ctx =>
            ctx.AuditLogs.Where(l => l.Id == logId).ExecuteDeleteAsync()));
    }
}

using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Infrastructure;

/// <summary>
/// The only sanctioned way to touch tenant data. Each call creates a fresh DbContext carrying its security scope,
/// runs the work inside ONE transaction, saves, and commits. If the work throws, the transaction rolls back.
/// Application code must never construct an EcomDbContext directly.
/// </summary>
public interface ITenantDb
{
    /// <summary>Rows of <paramref name="tenantId"/> only. The id must come from the verified JWT, never from client input.</summary>
    Task<T> InTenantAsync<T>(Guid tenantId, Func<EcomDbContext, Task<T>> work, CancellationToken ct = default);

    /// <summary>Bypasses Row-Level Security. Only for platform-level flows; audit every use.</summary>
    Task<T> InSystemAsync<T>(Func<EcomDbContext, Task<T>> work, CancellationToken ct = default);

    /// <summary>No tenant, no bypass. Use for tables without RLS (users, refresh tokens, plans, permissions).</summary>
    Task<T> UnscopedAsync<T>(Func<EcomDbContext, Task<T>> work, CancellationToken ct = default);
}

public sealed class TenantDb : ITenantDb
{
    private readonly IDbContextFactory<EcomDbContext> _factory;

    public TenantDb(IDbContextFactory<EcomDbContext> factory) => _factory = factory;

    public Task<T> InTenantAsync<T>(Guid tenantId, Func<EcomDbContext, Task<T>> work, CancellationToken ct = default) =>
        RunAsync(TenantScope.ForTenant(tenantId), work, ct);

    public Task<T> InSystemAsync<T>(Func<EcomDbContext, Task<T>> work, CancellationToken ct = default) =>
        RunAsync(TenantScope.System, work, ct);

    public Task<T> UnscopedAsync<T>(Func<EcomDbContext, Task<T>> work, CancellationToken ct = default) =>
        RunAsync(TenantScope.None, work, ct);

    private const int MaxAttempts = 4;

    private async Task<T> RunAsync<T>(TenantScope scope, Func<EcomDbContext, Task<T>> work, CancellationToken ct)
    {
        // SQL Server picks one transaction as the "deadlock victim" (error 1205) when two transactions lock rows in opposite
        // order. The victim is rolled back completely, so running the whole unit of work again is safe.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await RunOnceAsync(scope, work, ct);
            }
            catch (Exception e) when (attempt < MaxAttempts && IsDeadlock(e) && !ct.IsCancellationRequested)
            {
                await Task.Delay(Random.Shared.Next(20, 80) * attempt, ct);
            }
        }
    }

    private async Task<T> RunOnceAsync<T>(TenantScope scope, Func<EcomDbContext, Task<T>> work, CancellationToken ct)
    {
        await using var ctx = await _factory.CreateDbContextAsync(ct);
        ctx.Scope = scope; // must be set before the connection opens (BeginTransaction opens it)
        await using var tx = await ctx.Database.BeginTransactionAsync(ct);
        var result = await work(ctx);
        await ctx.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result;
    }

    private static bool IsDeadlock(Exception? e)
    {
        for (; e is not null; e = e.InnerException)
            if (e is SqlException sql && sql.Errors.Cast<SqlError>().Any(x => x.Number == 1205)) return true;
        return false;
    }
}

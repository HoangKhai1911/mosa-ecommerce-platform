using Ecom.Api.Auth;
using Ecom.Api.Common;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Storefront;

/// <summary>
/// Customers are global users (utype Customer) with one CustomerAccount per store. Sessions are always bound to a store:
/// the token carries that store's tenant id, so a customer token never works against another store's data.
/// </summary>
public sealed class CustomersService
{
    private readonly ITenantDb _db;
    private readonly StoreResolver _stores;
    private readonly IPasswordService _passwords;
    private readonly SessionsService _sessions;

    public CustomersService(ITenantDb db, StoreResolver stores, IPasswordService passwords, SessionsService sessions)
    {
        _db = db;
        _stores = stores;
        _passwords = passwords;
        _sessions = sessions;
    }

    public async Task<CustomerAuthResult> RegisterAsync(string storeSlug, CustomerRegisterRequest dto, CancellationToken ct)
    {
        var tenantId = await _stores.ResolveAsync(storeSlug, ct);
        var email = dto.Email.ToLowerInvariant();
        var newHash = _passwords.Hash(dto.Password);
        try
        {
            var (userId, accountId) = await _db.InSystemAsync(async ctx =>
            {
                var user = await ctx.Users.FirstOrDefaultAsync(u => u.Email == email, ct);
                if (user is null)
                {
                    user = new User { Email = email, Phone = dto.Phone, PasswordHash = newHash, UserType = UserType.Customer };
                    ctx.Users.Add(user);
                }
                else
                {
                    // Same shopper joining a second store: they must prove ownership with the existing password.
                    // Generic message, so the endpoint cannot be used to discover registered emails.
                    if (user.UserType != UserType.Customer || !_passwords.Verify(user.PasswordHash, dto.Password)
                        || await ctx.CustomerAccounts.AnyAsync(c => c.UserId == user.Id && c.TenantId == tenantId, ct))
                        throw new AppException(409, "These registration details are already in use");
                }
                var account = new CustomerAccount { TenantId = tenantId, UserId = user.Id, FullName = dto.FullName.Trim(), Phone = dto.Phone };
                ctx.CustomerAccounts.Add(account);
                ctx.AuditLogs.Add(AuditLog.Create(tenantId, user.Id, "customer.registered", new { account.Id }));
                return (user.Id, account.Id);
            }, ct);

            var pair = await _sessions.StartAsync(userId, UserType.Customer, tenantId, ct);
            return new CustomerAuthResult(pair.AccessToken, pair.RefreshToken, accountId, dto.FullName.Trim());
        }
        catch (DbUpdateException e) when (SqlErrors.IsUniqueViolation(e))
        {
            throw new AppException(409, "These registration details are already in use");
        }
    }

    public async Task<CustomerAuthResult> LoginAsync(string storeSlug, CustomerLoginRequest dto, CancellationToken ct)
    {
        var tenantId = await _stores.ResolveAsync(storeSlug, ct);
        var email = dto.Email.ToLowerInvariant();
        var user = await _db.UnscopedAsync(ctx => ctx.Users.FirstOrDefaultAsync(u => u.Email == email, ct), ct);
        if (!_passwords.Verify(user?.PasswordHash, dto.Password) || user is null || user.UserType != UserType.Customer)
            throw new AppException(401, "Invalid email or password");

        var account = await _db.InTenantAsync(tenantId, ctx =>
            ctx.CustomerAccounts.AsNoTracking().FirstOrDefaultAsync(c => c.UserId == user.Id && c.IsActive, ct), ct)
            ?? throw new AppException(401, "Invalid email or password");

        var pair = await _sessions.StartAsync(user.Id, UserType.Customer, tenantId, ct);
        return new CustomerAuthResult(pair.AccessToken, pair.RefreshToken, account.Id, account.FullName);
    }

    /// <summary>Resolves the caller's customer account in the store of the token, or fails with 403.</summary>
    public static async Task<Guid> RequireAccountIdAsync(EcomDbContext ctx, Guid tenantId, Guid userId, CancellationToken ct) =>
        await ctx.CustomerAccounts.Where(c => c.UserId == userId && c.TenantId == tenantId && c.IsActive)
            .Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct) ?? throw new AppException(403, "No active customer account in this store");
}

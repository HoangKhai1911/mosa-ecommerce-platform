using Ecom.Api.Common;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Auth;

public sealed record TokenPair(string AccessToken, string RefreshToken);

public sealed class SessionsService
{
    private static readonly TimeSpan RefreshTtl = TimeSpan.FromDays(14);

    private readonly ITenantDb _db;
    private readonly IJwtTokenService _jwt;

    public SessionsService(ITenantDb db, IJwtTokenService jwt)
    {
        _db = db;
        _jwt = jwt;
    }

    /// <summary>Starts a new session (new token family).</summary>
    public async Task<TokenPair> StartAsync(Guid userId, UserType userType, Guid? tenantId, CancellationToken ct = default, bool mustChangePassword = false)
    {
        var refresh = await _db.InSystemAsync(ctx => Task.FromResult(Issue(ctx, userId, tenantId, Guid.NewGuid())), ct);
        return new TokenPair(_jwt.CreateAccessToken(userId, userType, tenantId, mustChangePassword), refresh);
    }

    /// <summary>
    /// Rotates a refresh token. A token works exactly once; presenting a spent or revoked token is treated as theft
    /// and revokes the whole family. The revocation has to be committed, so failures are returned from the transaction
    /// (null) and thrown only after it commits.
    /// </summary>
    public async Task<TokenPair> RefreshAsync(string rawToken, CancellationToken ct = default)
    {
        var hash = TokenUtil.Hash(rawToken);

        var pair = await _db.InSystemAsync<TokenPair?>(async ctx =>
        {
            var row = await ctx.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
            if (row is null) return null;

            DateTime? now = DateTime.UtcNow;
            Task<int> RevokeFamily() => ctx.RefreshTokens
                .Where(t => t.FamilyId == row.FamilyId && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);

            if (row.UsedAt is not null || row.RevokedAt is not null)
            {
                await RevokeFamily(); // reuse detected
                return null;
            }
            if (row.ExpiresAt < DateTime.UtcNow) return null;

            // Atomic claim: only one concurrent request can flip UsedAt from null.
            var claimed = await ctx.RefreshTokens
                .Where(t => t.Id == row.Id && t.UsedAt == null && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now), ct);
            if (claimed == 0)
            {
                await RevokeFamily();
                return null;
            }

            var user = await ctx.Users.FirstOrDefaultAsync(u => u.Id == row.UserId, ct);
            if (user is null) return null;

            if (row.TenantId is { } tenantId)
            {
                // Staff must still hold an active membership; customers must still have an account in that store.
                var stillAllowed = user.UserType == UserType.Customer
                    ? await ctx.CustomerAccounts.AnyAsync(c => c.UserId == user.Id && c.TenantId == tenantId && c.IsActive, ct)
                    : await ctx.Memberships.AnyAsync(
                        m => m.UserId == user.Id && m.TenantId == tenantId && m.Status == MembershipStatus.Active, ct);
                if (!stillAllowed)
                {
                    await RevokeFamily();
                    return null;
                }
            }

            var next = Issue(ctx, user.Id, row.TenantId, row.FamilyId);
            return new TokenPair(_jwt.CreateAccessToken(user.Id, user.UserType, row.TenantId, user.MustChangePassword), next);
        }, ct);

        return pair ?? throw new AppException(401, "Invalid refresh token");
    }

    /// <summary>Revokes the whole family of the given token. Never reveals whether the token was valid.</summary>
    public Task LogoutAsync(string rawToken, CancellationToken ct = default) =>
        _db.InSystemAsync(async ctx =>
        {
            var hash = TokenUtil.Hash(rawToken);
            var row = await ctx.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
            if (row is not null)
            {
                DateTime? now = DateTime.UtcNow;
                await ctx.RefreshTokens
                    .Where(t => t.FamilyId == row.FamilyId && t.RevokedAt == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
            }
            return true;
        }, ct);

    private static string Issue(EcomDbContext ctx, Guid userId, Guid? tenantId, Guid familyId)
    {
        var (token, hash) = TokenUtil.Generate();
        ctx.RefreshTokens.Add(new RefreshToken
        {
            UserId = userId,
            TenantId = tenantId,
            FamilyId = familyId,
            TokenHash = hash,
            ExpiresAt = DateTime.UtcNow.Add(RefreshTtl),
        });
        return token;
    }
}

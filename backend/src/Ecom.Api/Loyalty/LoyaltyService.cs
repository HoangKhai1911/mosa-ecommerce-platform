using System.ComponentModel.DataAnnotations;
using Ecom.Api.Common;
using Ecom.Api.Storefront;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Loyalty;

public sealed class LoyaltyConfigRequest
{
    public bool IsEnabled { get; init; }
    [Range(100d, 100_000_000d)] public long EarnVndPerPoint { get; init; } = 1000;
    [Range(1d, 1_000_000d)] public long PointValueVnd { get; init; } = 100;
    [Range(0, 100)] public int MaxRedeemPercent { get; init; } = 50;
}

public sealed class TierRequest
{
    [Required, MinLength(1), MaxLength(60)] public string Name { get; init; } = "";
    [Range(0, 100_000_000_000)] public long MinSpendVnd { get; init; }
    [Range(0, 30)] public int DiscountPercent { get; init; }
    public bool FreeShipping { get; init; }
    [Range(100, 500)] public int PointsMultiplierPercent { get; init; } = 100;
}

public sealed class AdjustPointsRequest
{
    /// <summary>Positive to give points, negative to take them away (never below zero).</summary>
    [Range(-1_000_000d, 1_000_000d)] public long Points { get; init; }
    [Required, MinLength(3), MaxLength(300)] public string Note { get; init; } = "";
}

public sealed record LoyaltyConfigDto(bool IsEnabled, long EarnVndPerPoint, long PointValueVnd, int MaxRedeemPercent);
public sealed record TierDto(Guid Id, string Name, long MinSpendVnd, int DiscountPercent, bool FreeShipping, int PointsMultiplierPercent);
public sealed record LoyaltyCustomerRow(Guid AccountId, string FullName, string? Phone, string? TierName, long PointsBalance, long LifetimeSpendVnd);
public sealed record PointsEntryDto(Guid Id, PointsEntryKind Kind, long Points, Guid? OrderId, string? Note, DateTime CreatedAt);
public sealed record NextTierDto(string Name, long MinSpendVnd, long RemainingSpendVnd);
public sealed record MyLoyaltyDto(
    bool ProgramEnabled, string? TierName, int DiscountPercent, bool FreeShipping, int PointsMultiplierPercent,
    long PointsBalance, long PointValueVnd, long LifetimeSpendVnd, NextTierDto? NextTier, IReadOnlyList<PointsEntryDto> History);

public sealed class LoyaltyService
{
    private const int MaxTiers = 10;
    private readonly ITenantDb _db;
    public LoyaltyService(ITenantDb db) => _db = db;

    // ---------------- configuration (staff) ----------------

    public Task<LoyaltyConfigDto> GetConfigAsync(Guid tenantId, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var c = await LoyaltyOps.LoadConfigAsync(ctx, ct) ?? new LoyaltyConfig();
            return new LoyaltyConfigDto(c.IsEnabled, c.EarnVndPerPoint, c.PointValueVnd, c.MaxRedeemPercent);
        }, ct);

    public Task<LoyaltyConfigDto> SetConfigAsync(Guid tenantId, Guid actor, LoyaltyConfigRequest dto, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var c = await ctx.LoyaltyConfigs.FirstOrDefaultAsync(ct);
            if (c is null) ctx.LoyaltyConfigs.Add(c = new LoyaltyConfig { TenantId = tenantId });
            c.IsEnabled = dto.IsEnabled;
            c.EarnVndPerPoint = dto.EarnVndPerPoint;
            c.PointValueVnd = dto.PointValueVnd;
            c.MaxRedeemPercent = dto.MaxRedeemPercent;
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "loyalty.config", dto));
            return new LoyaltyConfigDto(c.IsEnabled, c.EarnVndPerPoint, c.PointValueVnd, c.MaxRedeemPercent);
        }, ct);

    public Task<IReadOnlyList<TierDto>> ListTiersAsync(Guid tenantId, CancellationToken ct) =>
        _db.InTenantAsync<IReadOnlyList<TierDto>>(tenantId, async ctx =>
            (await LoyaltyOps.LoadTiersAsync(ctx, ct)).Select(ToDto).ToList(), ct);

    public Task<TierDto> CreateTierAsync(Guid tenantId, Guid actor, TierRequest dto, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            if (await ctx.VipTiers.CountAsync(ct) >= MaxTiers) throw new AppException(402, $"At most {MaxTiers} tiers per store");
            await EnsureUniqueAsync(ctx, null, dto, ct);
            var t = new VipTier
            {
                TenantId = tenantId, Name = dto.Name.Trim(), MinSpendVnd = dto.MinSpendVnd, DiscountPercent = dto.DiscountPercent,
                FreeShipping = dto.FreeShipping, PointsMultiplierPercent = dto.PointsMultiplierPercent,
            };
            ctx.VipTiers.Add(t);
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "loyalty.tier.create", new { t.Id, t.Name, t.MinSpendVnd }));
            await ctx.SaveChangesAsync(ct); // the recalculation below reads the new tier
            await LoyaltyOps.RecalcAllAsync(ctx, ct);
            return new TierDto(t.Id, t.Name, t.MinSpendVnd, t.DiscountPercent, t.FreeShipping, t.PointsMultiplierPercent);
        }, ct);

    public Task<TierDto> UpdateTierAsync(Guid tenantId, Guid actor, Guid id, TierRequest dto, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var t = await ctx.VipTiers.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new AppException(404, "Tier not found");
            await EnsureUniqueAsync(ctx, id, dto, ct);
            t.Name = dto.Name.Trim();
            t.MinSpendVnd = dto.MinSpendVnd;
            t.DiscountPercent = dto.DiscountPercent;
            t.FreeShipping = dto.FreeShipping;
            t.PointsMultiplierPercent = dto.PointsMultiplierPercent;
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "loyalty.tier.update", new { t.Id, t.Name, t.MinSpendVnd }));
            await ctx.SaveChangesAsync(ct);
            await LoyaltyOps.RecalcAllAsync(ctx, ct);
            return new TierDto(t.Id, t.Name, t.MinSpendVnd, t.DiscountPercent, t.FreeShipping, t.PointsMultiplierPercent);
        }, ct);

    public Task DeleteTierAsync(Guid tenantId, Guid actor, Guid id, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var t = await ctx.VipTiers.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new AppException(404, "Tier not found");
            // Members of the tier fall back to the next lower tier (or none) before the row disappears (FK is restrictive).
            await ctx.CustomerAccounts.Where(a => a.TierId == id).ExecuteUpdateAsync(s => s.SetProperty(a => a.TierId, (Guid?)null), ct);
            ctx.VipTiers.Remove(t);
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "loyalty.tier.delete", new { t.Id, t.Name }));
            await ctx.SaveChangesAsync(ct);
            await LoyaltyOps.RecalcAllAsync(ctx, ct);
            return true;
        }, ct);

    private static async Task EnsureUniqueAsync(EcomDbContext ctx, Guid? selfId, TierRequest dto, CancellationToken ct)
    {
        var name = dto.Name.Trim();
        if (await ctx.VipTiers.AnyAsync(x => x.Id != selfId && x.Name == name, ct)) throw new AppException(409, "A tier with this name already exists");
        if (await ctx.VipTiers.AnyAsync(x => x.Id != selfId && x.MinSpendVnd == dto.MinSpendVnd, ct))
            throw new AppException(409, "Another tier already starts at this spend");
    }

    private static TierDto ToDto(TierRule t) => new(t.Id, t.Name, t.MinSpendVnd, t.DiscountPercent, t.FreeShipping, t.PointsMultiplierPercent);

    // ---------------- customers (staff) ----------------

    public Task<PageResult<LoyaltyCustomerRow>> ListCustomersAsync(Guid tenantId, string? q, int? page, int? pageSize, CancellationToken ct)
    {
        var (p, size) = Paging.Normalize(page, pageSize);
        return _db.InTenantAsync(tenantId, async ctx =>
        {
            var query = ctx.CustomerAccounts.AsNoTracking().Where(a => a.TenantId == tenantId);
            if (!string.IsNullOrWhiteSpace(q))
            {
                var like = Paging.LikeContains(q.Trim());
                var nameLike = Paging.FoldedLike(q);
                query = query.Where(a => EF.Functions.Like(EF.Functions.Collate(a.FullName.Replace("đ", "d").Replace("Đ", "D"), Paging.SearchCollation), nameLike, "\\") || (a.Phone != null && EF.Functions.Like(a.Phone, like, "\\")));
            }
            var total = await query.CountAsync(ct);
            var items = await query.OrderByDescending(a => a.LifetimeSpendVnd).ThenBy(a => a.FullName)
                .Skip((p - 1) * size).Take(size)
                .Select(a => new LoyaltyCustomerRow(a.Id, a.FullName, a.Phone,
                    ctx.VipTiers.Where(t => t.Id == a.TierId).Select(t => t.Name).FirstOrDefault(), a.PointsBalance, a.LifetimeSpendVnd))
                .ToListAsync(ct);
            return new PageResult<LoyaltyCustomerRow>(items, p, size, total);
        }, ct);
    }

    /// <summary>Manual correction (goodwill, mistakes). Needs a reason, is audited and can never push the balance below zero.</summary>
    public Task<long> AdjustAsync(Guid tenantId, Guid actor, Guid accountId, AdjustPointsRequest dto, CancellationToken ct)
    {
        if (dto.Points == 0) throw new AppException(400, "Points must not be 0");
        return _db.InTenantAsync(tenantId, async ctx =>
        {
            var rows = await ctx.CustomerAccounts.Where(a => a.Id == accountId && a.PointsBalance + dto.Points >= 0)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.PointsBalance, a => a.PointsBalance + dto.Points), ct);
            if (rows == 0)
            {
                if (!await ctx.CustomerAccounts.AnyAsync(a => a.Id == accountId, ct)) throw new AppException(404, "Customer not found");
                throw new AppException(409, "The balance cannot go below zero");
            }
            ctx.PointsEntries.Add(new PointsEntry
            {
                TenantId = tenantId, CustomerAccountId = accountId, Kind = PointsEntryKind.Adjust,
                Points = dto.Points, ActorUserId = actor, Note = dto.Note.Trim(),
            });
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "loyalty.adjust", new { accountId, dto.Points, dto.Note }));
            await ctx.SaveChangesAsync(ct);
            return await ctx.CustomerAccounts.AsNoTracking().Where(a => a.Id == accountId).Select(a => a.PointsBalance).FirstAsync(ct);
        }, ct);
    }

    // ---------------- customer view ----------------

    public Task<MyLoyaltyDto> GetMineAsync(Guid tenantId, Guid userId, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var accountId = await CustomersService.RequireAccountIdAsync(ctx, tenantId, userId, ct);
            var cfg = await LoyaltyOps.LoadConfigAsync(ctx, ct);
            var acc = await ctx.CustomerAccounts.AsNoTracking().Where(a => a.Id == accountId)
                .Select(a => new { a.PointsBalance, a.LifetimeSpendVnd }).FirstAsync(ct);
            var tiers = await LoyaltyOps.LoadTiersAsync(ctx, ct);
            var enabled = cfg is { IsEnabled: true };
            var tier = enabled ? await LoyaltyOps.CurrentTierAsync(ctx, accountId, cfg, ct) : null;
            var next = enabled ? LoyaltyRules.NextTier(acc.LifetimeSpendVnd, tiers) : null;
            var history = await ctx.PointsEntries.AsNoTracking().Where(e => e.CustomerAccountId == accountId)
                .OrderByDescending(e => e.CreatedAt).Take(50)
                .Select(e => new PointsEntryDto(e.Id, e.Kind, e.Points, e.OrderId, e.Note, e.CreatedAt)).ToListAsync(ct);
            return new MyLoyaltyDto(enabled, tier?.Name, tier?.DiscountPercent ?? 0, tier?.FreeShipping ?? false,
                tier?.PointsMultiplierPercent ?? 100, acc.PointsBalance, cfg?.PointValueVnd ?? 0, acc.LifetimeSpendVnd,
                next is null ? null : new NextTierDto(next.Name, next.MinSpendVnd, next.MinSpendVnd - acc.LifetimeSpendVnd), history);
        }, ct);
}

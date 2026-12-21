using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Loyalty;

/// <summary>
/// Loyalty side effects of an order status change. Called from OrderWorkflow inside the same transaction, so points,
/// spend and the status can never disagree. Every balance change is a conditional UPDATE (no read-modify-write races).
/// </summary>
public static class LoyaltyOps
{
    public static async Task<List<TierRule>> LoadTiersAsync(EcomDbContext ctx, CancellationToken ct) =>
        await ctx.VipTiers.AsNoTracking().OrderBy(t => t.MinSpendVnd)
            .Select(t => new TierRule(t.Id, t.Name, t.MinSpendVnd, t.DiscountPercent, t.FreeShipping, t.PointsMultiplierPercent))
            .ToListAsync(ct);

    public static Task<LoyaltyConfig?> LoadConfigAsync(EcomDbContext ctx, CancellationToken ct) =>
        ctx.LoyaltyConfigs.AsNoTracking().FirstOrDefaultAsync(ct);

    /// <summary>The customer's tier, but only while the program is on (a disabled program gives no VIP perks).</summary>
    public static async Task<TierRule?> CurrentTierAsync(EcomDbContext ctx, Guid accountId, LoyaltyConfig? cfg, CancellationToken ct)
    {
        if (cfg is not { IsEnabled: true }) return null;
        var tierId = await ctx.CustomerAccounts.AsNoTracking().Where(a => a.Id == accountId).Select(a => a.TierId).FirstOrDefaultAsync(ct);
        if (tierId is null) return null;
        return await ctx.VipTiers.AsNoTracking().Where(t => t.Id == tierId)
            .Select(t => new TierRule(t.Id, t.Name, t.MinSpendVnd, t.DiscountPercent, t.FreeShipping, t.PointsMultiplierPercent))
            .FirstOrDefaultAsync(ct);
    }

    /// <summary>Re-derives the tier of one customer from the lifetime spend.</summary>
    public static async Task RecalcTierAsync(EcomDbContext ctx, Guid accountId, CancellationToken ct)
    {
        var acc = await ctx.CustomerAccounts.AsNoTracking().Where(a => a.Id == accountId)
            .Select(a => new { a.LifetimeSpendVnd, a.TierId }).FirstOrDefaultAsync(ct);
        if (acc is null) return;
        var tier = LoyaltyRules.TierFor(acc.LifetimeSpendVnd, await LoadTiersAsync(ctx, ct));
        Guid? newTierId = tier?.Id;
        if (newTierId != acc.TierId)
            await ctx.CustomerAccounts.Where(a => a.Id == accountId)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.TierId, newTierId), ct);
    }

    /// <summary>Re-derives the tier of every customer of the store (after tiers were created, changed or deleted).</summary>
    public static async Task RecalcAllAsync(EcomDbContext ctx, CancellationToken ct)
    {
        var tiers = await LoadTiersAsync(ctx, ct);
        var accounts = await ctx.CustomerAccounts.AsNoTracking().Select(a => new { a.Id, a.LifetimeSpendVnd, a.TierId }).ToListAsync(ct);
        foreach (var a in accounts)
        {
            var tier = LoyaltyRules.TierFor(a.LifetimeSpendVnd, tiers);
            Guid? newTierId = tier?.Id;
            var accountId = a.Id;
            if (newTierId != a.TierId)
                await ctx.CustomerAccounts.Where(x => x.Id == accountId)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.TierId, newTierId), ct);
        }
    }

    /// <summary>Called by OrderWorkflow after the status claim succeeded, so each transition is seen exactly once.</summary>
    public static async Task OnOrderTransitionAsync(
        EcomDbContext ctx, Guid tenantId, Guid orderId, OrderStatus fromStatus, OrderStatus to, CancellationToken ct)
    {
        if (to is not (OrderStatus.Delivered or OrderStatus.Cancelled or OrderStatus.Refunded)) return;

        var o = await ctx.Orders.AsNoTracking().Where(x => x.Id == orderId)
            .Select(x => new { x.CustomerAccountId, x.TotalVnd, x.ShippingFeeVnd, x.PointsRedeemed, x.PointsEarned })
            .FirstAsync(ct);
        var net = Math.Max(0, o.TotalVnd - o.ShippingFeeVnd); // shipping neither earns points nor counts towards the tier
        var now = DateTime.UtcNow;

        if (to == OrderStatus.Delivered)
        {
            var cfg = await LoadConfigAsync(ctx, ct);
            long points = 0;
            if (cfg is { IsEnabled: true })
            {
                var tier = await CurrentTierAsync(ctx, o.CustomerAccountId, cfg, ct);
                points = LoyaltyRules.EarnPoints(net, cfg.EarnVndPerPoint, tier?.PointsMultiplierPercent ?? 100);
            }
            // Spend is always tracked so the tier is right if the program is switched on later.
            await ctx.CustomerAccounts.Where(a => a.Id == o.CustomerAccountId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(a => a.LifetimeSpendVnd, a => a.LifetimeSpendVnd + net)
                    .SetProperty(a => a.PointsBalance, a => a.PointsBalance + points), ct);
            if (points > 0)
            {
                await ctx.Orders.Where(x => x.Id == orderId).ExecuteUpdateAsync(s => s.SetProperty(x => x.PointsEarned, points), ct);
                ctx.PointsEntries.Add(new PointsEntry
                {
                    TenantId = tenantId, CustomerAccountId = o.CustomerAccountId, Kind = PointsEntryKind.Earn,
                    Points = points, OrderId = orderId, CreatedAt = now,
                });
            }
            await RecalcTierAsync(ctx, o.CustomerAccountId, ct);
            return;
        }

        // Cancelled or Refunded: the points the customer paid with go back to them.
        if (o.PointsRedeemed > 0)
        {
            await ctx.CustomerAccounts.Where(a => a.Id == o.CustomerAccountId)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.PointsBalance, a => a.PointsBalance + o.PointsRedeemed), ct);
            ctx.PointsEntries.Add(new PointsEntry
            {
                TenantId = tenantId, CustomerAccountId = o.CustomerAccountId, Kind = PointsEntryKind.RedeemReturn,
                Points = o.PointsRedeemed, OrderId = orderId, CreatedAt = now,
            });
        }

        // A delivered order that is refunded loses the points and the spend it had granted.
        if (to == OrderStatus.Refunded && fromStatus == OrderStatus.Delivered)
        {
            await ReverseSpendAsync(ctx, o.CustomerAccountId, net, ct);
            var removed = o.PointsEarned > 0 ? await TakePointsAsync(ctx, o.CustomerAccountId, o.PointsEarned, ct) : 0;
            if (removed > 0)
                ctx.PointsEntries.Add(new PointsEntry
                {
                    TenantId = tenantId, CustomerAccountId = o.CustomerAccountId, Kind = PointsEntryKind.EarnReverse,
                    Points = -removed, OrderId = orderId, CreatedAt = now,
                });
            await RecalcTierAsync(ctx, o.CustomerAccountId, ct);
        }
    }

    /// <summary>Removes up to <paramref name="wanted"/> points without going below zero; returns what was really removed.</summary>
    public static async Task<long> TakePointsAsync(EcomDbContext ctx, Guid accountId, long wanted, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var balance = await ctx.CustomerAccounts.AsNoTracking().Where(a => a.Id == accountId).Select(a => a.PointsBalance).FirstAsync(ct);
            var take = Math.Min(balance, wanted);
            if (take <= 0) return 0;
            var rows = await ctx.CustomerAccounts.Where(a => a.Id == accountId && a.PointsBalance >= take)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.PointsBalance, a => a.PointsBalance - take), ct);
            if (rows == 1) return take;
        }
        return 0;
    }

    private static async Task ReverseSpendAsync(EcomDbContext ctx, Guid accountId, long net, CancellationToken ct)
    {
        if (net <= 0) return;
        var rows = await ctx.CustomerAccounts.Where(a => a.Id == accountId && a.LifetimeSpendVnd >= net)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.LifetimeSpendVnd, a => a.LifetimeSpendVnd - net), ct);
        if (rows == 0)
            await ctx.CustomerAccounts.Where(a => a.Id == accountId).ExecuteUpdateAsync(s => s.SetProperty(a => a.LifetimeSpendVnd, 0L), ct);
    }
}

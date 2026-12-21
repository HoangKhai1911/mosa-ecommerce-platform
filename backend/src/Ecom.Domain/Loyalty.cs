namespace Ecom.Domain;

/// <summary>One row per store. Without a row (or with IsEnabled = false) the loyalty program is off.</summary>
public class LoyaltyConfig
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public bool IsEnabled { get; set; }
    /// <summary>Net spend (VND) that earns one point. 1000 means 1 point per 1,000 VND.</summary>
    public long EarnVndPerPoint { get; set; } = 1000;
    /// <summary>Discount (VND) one point is worth when redeemed.</summary>
    public long PointValueVnd { get; set; } = 100;
    /// <summary>At most this percent of an order (after other discounts) may be paid with points.</summary>
    public int MaxRedeemPercent { get; set; } = 50;
}

public class VipTier
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Lifetime net spend (VND) needed to reach this tier.</summary>
    public long MinSpendVnd { get; set; }
    /// <summary>0..30, applied to the order after the coupon.</summary>
    public int DiscountPercent { get; set; }
    public bool FreeShipping { get; set; }
    /// <summary>100 = normal earning, 150 = 1.5x points.</summary>
    public int PointsMultiplierPercent { get; set; } = 100;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Append-only history of every points change. Signed: positive adds, negative removes.</summary>
public class PointsEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid CustomerAccountId { get; set; }
    public PointsEntryKind Kind { get; set; }
    public long Points { get; set; }
    public Guid? OrderId { get; set; }
    public Guid? ActorUserId { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed record TierRule(Guid Id, string Name, long MinSpendVnd, int DiscountPercent, bool FreeShipping, int PointsMultiplierPercent);

public sealed record LoyaltyPrice(
    long SubtotalVnd, long CouponDiscountVnd, long TierDiscountVnd, long PointsRedeemed, long PointsDiscountVnd,
    long MaxRedeemablePoints, long ShippingFeeVnd, long TotalVnd);

/// <summary>Pure loyalty arithmetic. Integer maths only, always rounding down (in the store's favour).</summary>
public static class LoyaltyRules
{
    /// <summary>The highest tier whose threshold the lifetime spend reaches; null when none.</summary>
    public static TierRule? TierFor(long lifetimeSpendVnd, IEnumerable<TierRule> tiers) =>
        tiers.Where(t => t.MinSpendVnd <= lifetimeSpendVnd).OrderByDescending(t => t.MinSpendVnd).FirstOrDefault();

    /// <summary>The next tier above the current spend, for the "x more to reach VIP" message.</summary>
    public static TierRule? NextTier(long lifetimeSpendVnd, IEnumerable<TierRule> tiers) =>
        tiers.Where(t => t.MinSpendVnd > lifetimeSpendVnd).OrderBy(t => t.MinSpendVnd).FirstOrDefault();

    public static long EarnPoints(long netVnd, long earnVndPerPoint, int multiplierPercent)
    {
        if (netVnd <= 0 || earnVndPerPoint <= 0) return 0;
        var basePoints = netVnd / earnVndPerPoint;
        return basePoints * Math.Clamp(multiplierPercent, 100, 1000) / 100;
    }

    /// <summary>
    /// Order of discounts: coupon, then VIP percentage, then points, then shipping (free for tiers with free shipping,
    /// otherwise the usual flat fee / free-over threshold judged on the amount after every discount).
    /// <paramref name="requestedPoints"/> is clamped to what the balance and the cap allow; MaxRedeemablePoints tells the caller the limit.
    /// </summary>
    public static LoyaltyPrice Calculate(
        long subtotalVnd, CouponRule? coupon, TierRule? tier, LoyaltyConfig? cfg, long requestedPoints, long pointsBalance,
        long flatFeeVnd, long? freeThresholdVnd)
    {
        var couponDiscount = coupon is null ? 0 : PricingCalculator.Discount(coupon, subtotalVnd);
        var afterCoupon = subtotalVnd - couponDiscount;
        var tierDiscount = tier is null ? 0 : afterCoupon * Math.Clamp(tier.DiscountPercent, 0, 100) / 100;
        var afterTier = afterCoupon - tierDiscount;

        long maxPoints = 0;
        if (cfg is { IsEnabled: true, PointValueVnd: > 0 })
        {
            var capVnd = afterTier * Math.Clamp(cfg.MaxRedeemPercent, 0, 100) / 100;
            maxPoints = Math.Min(Math.Max(pointsBalance, 0), capVnd / cfg.PointValueVnd);
        }
        var redeem = Math.Clamp(requestedPoints, 0, maxPoints);
        var pointsDiscount = redeem * (cfg?.PointValueVnd ?? 0);
        var afterAll = afterTier - pointsDiscount;

        long shipping = 0;
        if (subtotalVnd > 0 && !(tier?.FreeShipping ?? false))
            shipping = PricingCalculator.ShippingFee(afterAll, flatFeeVnd, freeThresholdVnd);
        return new LoyaltyPrice(subtotalVnd, couponDiscount, tierDiscount, redeem, pointsDiscount, maxPoints, shipping, afterAll + shipping);
    }
}

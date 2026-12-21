using Ecom.Domain;
using Xunit;

namespace Ecom.Tests.Unit;

public class LoyaltyRulesTests
{
    private static TierRule Tier(string name, long min, int pct = 0, bool free = false, int mult = 100) =>
        new(Guid.NewGuid(), name, min, pct, free, mult);

    private static LoyaltyConfig Cfg(bool on = true, long earn = 1000, long value = 100, int cap = 50) =>
        new() { IsEnabled = on, EarnVndPerPoint = earn, PointValueVnd = value, MaxRedeemPercent = cap };

    [Fact]
    public void Tier_is_the_highest_one_reached()
    {
        var tiers = new[] { Tier("Silver", 1_000_000), Tier("Gold", 5_000_000), Tier("Platinum", 20_000_000) };
        Assert.Null(LoyaltyRules.TierFor(999_999, tiers));
        Assert.Equal("Silver", LoyaltyRules.TierFor(1_000_000, tiers)!.Name);
        Assert.Equal("Gold", LoyaltyRules.TierFor(19_999_999, tiers)!.Name);
        Assert.Equal("Platinum", LoyaltyRules.TierFor(50_000_000, tiers)!.Name);
    }

    [Fact]
    public void Next_tier_is_the_first_threshold_above_the_spend()
    {
        var tiers = new[] { Tier("Silver", 1_000_000), Tier("Gold", 5_000_000) };
        Assert.Equal("Silver", LoyaltyRules.NextTier(0, tiers)!.Name);
        Assert.Equal("Gold", LoyaltyRules.NextTier(1_000_000, tiers)!.Name);
        Assert.Null(LoyaltyRules.NextTier(5_000_000, tiers));
    }

    [Theory]
    [InlineData(250_000, 1000, 100, 250)]
    [InlineData(250_000, 1000, 150, 375)]
    [InlineData(999, 1000, 100, 0)]
    [InlineData(0, 1000, 100, 0)]
    [InlineData(100_000, 0, 100, 0)]
    public void Earning_rounds_down(long net, long perPoint, int mult, long expected) =>
        Assert.Equal(expected, LoyaltyRules.EarnPoints(net, perPoint, mult));

    [Fact]
    public void Discounts_apply_in_order_coupon_then_tier_then_points_and_cap_the_points()
    {
        var tier = Tier("Gold", 0, pct: 10, free: true);
        var p = LoyaltyRules.Calculate(200_000, null, tier, Cfg(), requestedPoints: 5_000, pointsBalance: 1_000, flatFeeVnd: 30_000, freeThresholdVnd: null);
        Assert.Equal(20_000, p.TierDiscountVnd);          // 10% of 200,000
        Assert.Equal(900, p.MaxRedeemablePoints);          // 50% of 180,000 = 90,000 VND = 900 points (balance 1,000 is not the limit)
        Assert.Equal(900, p.PointsRedeemed);               // 5,000 requested is clamped
        Assert.Equal(90_000, p.PointsDiscountVnd);
        Assert.Equal(0, p.ShippingFeeVnd);                 // tier has free shipping
        Assert.Equal(90_000, p.TotalVnd);
    }

    [Fact]
    public void Balance_limits_redemption()
    {
        var p = LoyaltyRules.Calculate(200_000, null, null, Cfg(), 500, pointsBalance: 120, 30_000, null);
        Assert.Equal(120, p.PointsRedeemed);
        Assert.Equal(12_000, p.PointsDiscountVnd);
        Assert.Equal(200_000 - 12_000 + 30_000, p.TotalVnd);
    }

    [Fact]
    public void Disabled_program_gives_no_redemption()
    {
        var p = LoyaltyRules.Calculate(200_000, null, null, Cfg(on: false), 500, 1_000, 30_000, null);
        Assert.Equal(0, p.PointsRedeemed);
        Assert.Equal(0, p.MaxRedeemablePoints);
        var none = LoyaltyRules.Calculate(200_000, null, null, null, 500, 1_000, 30_000, null);
        Assert.Equal(0, none.PointsRedeemed);
        Assert.Equal(230_000, none.TotalVnd);
    }

    [Fact]
    public void Free_shipping_threshold_is_judged_after_every_discount()
    {
        var tier = Tier("Silver", 0, pct: 10);
        // 200,000 would reach the 200,000 threshold, but after the 10% VIP discount it is 180,000, so shipping applies.
        var p = LoyaltyRules.Calculate(200_000, null, tier, Cfg(), 0, 0, 30_000, freeThresholdVnd: 200_000);
        Assert.Equal(30_000, p.ShippingFeeVnd);
        Assert.Equal(210_000, p.TotalVnd);
    }

    [Fact]
    public void Coupon_is_taken_first_and_the_tier_percentage_applies_to_the_rest()
    {
        var coupon = new CouponRule(CouponKind.Fixed, 50_000, 0, null, true, null, null, null, 0);
        var tier = Tier("Silver", 0, pct: 10);
        var p = LoyaltyRules.Calculate(200_000, coupon, tier, null, 0, 0, 0, null);
        Assert.Equal(50_000, p.CouponDiscountVnd);
        Assert.Equal(15_000, p.TierDiscountVnd);           // 10% of 150,000
        Assert.Equal(135_000, p.TotalVnd);
    }
}

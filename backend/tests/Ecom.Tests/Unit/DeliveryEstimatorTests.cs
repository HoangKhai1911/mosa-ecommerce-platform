using Ecom.Api.Delivery;
using Xunit;

namespace Ecom.Tests.Unit;

public class DeliveryEstimatorTests
{
    private static readonly ZoneRule Hcm = new("Nội thành TP.HCM", "Hồ Chí Minh, HCM, Sài Gòn", 1, 2);
    private static readonly ZoneRule Quan1 = new("Quận 1", "quận 1", 0, 1);
    private static readonly ZoneRule Everywhere = new("Toàn quốc", "*", 3, 5);

    // 09:00 in Vietnam is 02:00 UTC; 16:00 in Vietnam is 09:00 UTC.
    private static readonly DateTime Morning = new(2026, 12, 1, 2, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Afternoon = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_zone_matches_when_a_keyword_is_in_the_address_ignoring_diacritics_and_case()
    {
        Assert.Same(Hcm, DeliveryEstimator.Match(new[] { Hcm }, "12 Lê Lợi, Q.1, TP. Hồ Chí Minh"));
        Assert.Same(Hcm, DeliveryEstimator.Match(new[] { Hcm }, "12 le loi, ho chi minh"));
        Assert.Same(Hcm, DeliveryEstimator.Match(new[] { Hcm }, "so 5 duong 3/2, TP HCM"));
        Assert.Null(DeliveryEstimator.Match(new[] { Hcm }, "5 Trần Phú, Cần Thơ"));
        Assert.Null(DeliveryEstimator.Match(new[] { Hcm }, null));
    }

    [Fact]
    public void Keywords_match_whole_words_only()
    {
        Assert.Same(Quan1, DeliveryEstimator.Match(new[] { Quan1 }, "5 Nguyễn Huệ, Quận 1, TP.HCM"));
        Assert.Null(DeliveryEstimator.Match(new[] { Quan1 }, "5 Nguyễn Huệ, Quận 12, TP.HCM"));   // 12 is not 1
    }

    [Fact]
    public void The_first_matching_zone_wins_and_a_star_catches_everything_else()
    {
        var zones = new[] { Quan1, Hcm, Everywhere };
        Assert.Same(Quan1, DeliveryEstimator.Match(zones, "Quận 1, Hồ Chí Minh"));
        Assert.Same(Hcm, DeliveryEstimator.Match(zones, "Thủ Đức, Hồ Chí Minh"));
        Assert.Same(Everywhere, DeliveryEstimator.Match(zones, "Đà Nẵng"));
    }

    [Fact]
    public void Without_zones_the_store_has_not_configured_delivery()
    {
        var e = DeliveryEstimator.Estimate(Array.Empty<ZoneRule>(), 15, "Giao 8h-20h", "Hà Nội", Morning);
        Assert.False(e.Configured);
        Assert.False(e.Serviceable);
        Assert.Null(e.Earliest);
        Assert.Equal("Giao 8h-20h", e.Window);
    }

    [Fact]
    public void An_address_outside_every_zone_is_not_serviceable()
    {
        var e = DeliveryEstimator.Estimate(new[] { Hcm }, 15, null, "Cần Thơ", Morning);
        Assert.True(e.Configured);
        Assert.False(e.Serviceable);
        Assert.Null(e.Latest);
    }

    [Fact]
    public void Before_the_cut_off_the_days_count_from_today()
    {
        var e = DeliveryEstimator.Estimate(new[] { Hcm }, 15, null, "Hồ Chí Minh", Morning);
        Assert.True(e.Serviceable);
        Assert.False(e.AfterCutoff);
        Assert.Equal(new DateOnly(2026, 12, 2), e.Earliest);
        Assert.Equal(new DateOnly(2026, 12, 3), e.Latest);
        Assert.Equal("Nội thành TP.HCM", e.Zone);
    }

    [Fact]
    public void After_the_cut_off_the_store_starts_the_next_day()
    {
        var e = DeliveryEstimator.Estimate(new[] { Hcm }, 15, null, "Hồ Chí Minh", Afternoon);
        Assert.True(e.AfterCutoff);
        Assert.Equal(new DateOnly(2026, 12, 3), e.Earliest);
        Assert.Equal(new DateOnly(2026, 12, 4), e.Latest);
    }

    [Fact]
    public void A_same_day_zone_can_deliver_today_and_no_cut_off_means_never_late()
    {
        var today = DeliveryEstimator.Estimate(new[] { Quan1 }, null, null, "Quận 1", Afternoon);
        Assert.False(today.AfterCutoff);
        Assert.Equal(new DateOnly(2026, 12, 1), today.Earliest);
        Assert.Equal(new DateOnly(2026, 12, 2), today.Latest);
    }

    [Fact]
    public void The_vietnam_date_is_used_not_the_utc_date()
    {
        // 18:30 UTC on 1 December is 01:30 on 2 December in Vietnam.
        var late = new DateTime(2026, 12, 1, 18, 30, 0, DateTimeKind.Utc);
        var e = DeliveryEstimator.Estimate(new[] { Quan1 }, 20, null, "Quận 1", late);
        Assert.Equal(new DateOnly(2026, 12, 2), e.Earliest);
    }
}

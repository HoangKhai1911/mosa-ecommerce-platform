using Ecom.Domain;
using Xunit;

namespace Ecom.Tests.Unit;

public class OrderStateMachineTests
{
    [Theory]
    [InlineData(OrderStatus.Pending, OrderStatus.Packed, PaymentMethod.Cod, true)]
    [InlineData(OrderStatus.Pending, OrderStatus.Packed, PaymentMethod.Online, false)] // online must be paid first
    [InlineData(OrderStatus.Pending, OrderStatus.Paid, PaymentMethod.Online, true)]
    [InlineData(OrderStatus.Pending, OrderStatus.Paid, PaymentMethod.Cod, false)]
    [InlineData(OrderStatus.Pending, OrderStatus.Cancelled, PaymentMethod.Cod, true)]
    [InlineData(OrderStatus.Paid, OrderStatus.Packed, PaymentMethod.Online, true)]
    [InlineData(OrderStatus.Paid, OrderStatus.Cancelled, PaymentMethod.Online, false)] // needs a refund
    [InlineData(OrderStatus.Packed, OrderStatus.Shipped, PaymentMethod.Cod, true)]
    [InlineData(OrderStatus.Packed, OrderStatus.Cancelled, PaymentMethod.Cod, true)]
    [InlineData(OrderStatus.Shipped, OrderStatus.Delivered, PaymentMethod.Cod, true)]
    [InlineData(OrderStatus.Shipped, OrderStatus.Cancelled, PaymentMethod.Cod, false)]
    [InlineData(OrderStatus.Delivered, OrderStatus.Cancelled, PaymentMethod.Cod, false)]
    [InlineData(OrderStatus.Cancelled, OrderStatus.Pending, PaymentMethod.Cod, false)]
    [InlineData(OrderStatus.Delivered, OrderStatus.Refunded, PaymentMethod.Online, true)]
    public void Transitions(OrderStatus from, OrderStatus to, PaymentMethod method, bool allowed) =>
        Assert.Equal(allowed, OrderStateMachine.CanTransition(from, to, method));

    [Fact]
    public void Terminal_states_have_no_exits()
    {
        foreach (var from in new[] { OrderStatus.Cancelled, OrderStatus.Refunded })
            foreach (var to in Enum.GetValues<OrderStatus>())
                foreach (var m in Enum.GetValues<PaymentMethod>())
                    Assert.False(OrderStateMachine.CanTransition(from, to, m));
    }

    [Theory]
    [InlineData(OrderStatus.Pending, true)]
    [InlineData(OrderStatus.Paid, true)]
    [InlineData(OrderStatus.Packed, true)]
    [InlineData(OrderStatus.Shipped, false)]
    [InlineData(OrderStatus.Delivered, false)]
    [InlineData(OrderStatus.Cancelled, false)]
    public void Reservation_is_held_only_before_shipping(OrderStatus s, bool holds) =>
        Assert.Equal(holds, OrderStateMachine.HoldsReservation(s));
}

public class PricingTests
{
    private static CouponRule Percent(long v, long min = 0, long? max = null) =>
        new(CouponKind.Percent, v, min, max, true, null, null, null, 0);

    [Fact]
    public void Percent_discount_is_floored_in_integer_vnd() =>
        Assert.Equal(3333, PricingCalculator.Discount(Percent(10), 33_339)); // 3333.9 -> 3333

    [Fact]
    public void Percent_discount_respects_the_cap() =>
        Assert.Equal(50_000, PricingCalculator.Discount(Percent(50, max: 50_000), 1_000_000));

    [Fact]
    public void Fixed_discount_never_exceeds_the_subtotal() =>
        Assert.Equal(20_000, PricingCalculator.Discount(new(CouponKind.Fixed, 100_000, 0, null, true, null, null, null, 0), 20_000));

    [Fact]
    public void Free_shipping_applies_after_discount()
    {
        // 120k subtotal with a 30k coupon is 90k, below the 100k free-shipping threshold.
        var p = PricingCalculator.Calculate(120_000, new(CouponKind.Fixed, 30_000, 0, null, true, null, null, null, 0), 25_000, 100_000);
        Assert.Equal(new PriceBreakdown(120_000, 30_000, 25_000, 115_000), p);
        var free = PricingCalculator.Calculate(150_000, null, 25_000, 100_000);
        Assert.Equal(0, free.ShippingFeeVnd);
        Assert.Equal(150_000, free.TotalVnd);
    }

    [Fact]
    public void Empty_cart_costs_nothing() =>
        Assert.Equal(0, PricingCalculator.Calculate(0, null, 25_000, null).TotalVnd);

    [Fact]
    public void Coupon_checks()
    {
        var now = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal(CouponRejection.None, PricingCalculator.Check(Percent(10), 1000, now));
        Assert.Equal(CouponRejection.Inactive, PricingCalculator.Check(Percent(10) with { IsActive = false }, 1000, now));
        Assert.Equal(CouponRejection.NotStarted, PricingCalculator.Check(Percent(10) with { StartsAt = now.AddDays(1) }, 1000, now));
        Assert.Equal(CouponRejection.Expired, PricingCalculator.Check(Percent(10) with { EndsAt = now }, 1000, now));
        Assert.Equal(CouponRejection.UsageLimitReached, PricingCalculator.Check(Percent(10) with { UsageLimit = 5, UsedCount = 5 }, 1000, now));
        Assert.Equal(CouponRejection.BelowMinimum, PricingCalculator.Check(Percent(10, min: 5000), 1000, now));
    }
}

public class SlugAndNumberTests
{
    [Theory]
    [InlineData("Áo Thun Nam Đẹp", "ao-thun-nam-dep")]
    [InlineData("  Giày  --  Sneaker!! ", "giay-sneaker")]
    [InlineData("Đồ chơi 3D", "do-choi-3d")]
    [InlineData("!!!", "")]
    public void Slugs_strip_vietnamese_diacritics(string input, string expected) =>
        Assert.Equal(expected, Slugs.From(input));

    [Fact]
    public void Slugs_are_length_limited_without_trailing_hyphen() =>
        Assert.DoesNotContain("--", Slugs.From(new string('a', 79) + " bbb", 80));

    [Fact]
    public void Order_numbers_have_the_expected_shape_and_are_unique()
    {
        var now = new DateTime(2026, 11, 27, 0, 0, 0, DateTimeKind.Utc);
        var numbers = Enumerable.Range(0, 500).Select(_ => OrderNumber.Generate(now)).ToList();
        Assert.All(numbers, n => Assert.Matches(@"^OD261127-[A-HJ-NP-Z2-9]{6}$", n));
        Assert.Equal(numbers.Count, numbers.Distinct().Count());
    }
}

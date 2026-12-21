using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Ecom.Domain;

public static class OrderStateMachine
{
    public static bool CanTransition(OrderStatus from, OrderStatus to, PaymentMethod method) => (from, to) switch
    {
        (OrderStatus.Pending, OrderStatus.Paid) => method == PaymentMethod.Online,
        // COD is paid on delivery, so staff can pack it without a prior payment.
        (OrderStatus.Pending, OrderStatus.Packed) => method == PaymentMethod.Cod,
        (OrderStatus.Pending, OrderStatus.Cancelled) => true,
        (OrderStatus.Paid, OrderStatus.Packed) => true,
        // Cancelling a paid order needs a refund; the payment module (phase 2B) owns Paid -> Refunded.
        (OrderStatus.Packed, OrderStatus.Shipped) => true,
        (OrderStatus.Packed, OrderStatus.Cancelled) => true,
        (OrderStatus.Shipped, OrderStatus.Delivered) => true,
        (OrderStatus.Paid, OrderStatus.Refunded) => true,
        (OrderStatus.Delivered, OrderStatus.Refunded) => true,
        _ => false,
    };

    /// <summary>Does an order in this status still hold reserved (not yet shipped) stock?</summary>
    public static bool HoldsReservation(OrderStatus s) =>
        s is OrderStatus.Pending or OrderStatus.Paid or OrderStatus.Packed;
}

public sealed record CouponRule(
    CouponKind Kind, long Value, long MinSubtotalVnd, long? MaxDiscountVnd,
    bool IsActive, DateTime? StartsAt, DateTime? EndsAt, int? UsageLimit, int UsedCount);

public enum CouponRejection { None, Inactive, NotStarted, Expired, UsageLimitReached, BelowMinimum }

public sealed record PriceBreakdown(long SubtotalVnd, long DiscountVnd, long ShippingFeeVnd, long TotalVnd);

public static class PricingCalculator
{
    public static CouponRejection Check(CouponRule rule, long subtotalVnd, DateTime nowUtc)
    {
        if (!rule.IsActive) return CouponRejection.Inactive;
        if (rule.StartsAt is { } s && nowUtc < s) return CouponRejection.NotStarted;
        if (rule.EndsAt is { } e && nowUtc >= e) return CouponRejection.Expired;
        if (rule.UsageLimit is { } limit && rule.UsedCount >= limit) return CouponRejection.UsageLimitReached;
        if (subtotalVnd < rule.MinSubtotalVnd) return CouponRejection.BelowMinimum;
        return CouponRejection.None;
    }

    /// <summary>Integer arithmetic only: percentages are floored.</summary>
    public static long Discount(CouponRule rule, long subtotalVnd)
    {
        long d = rule.Kind == CouponKind.Percent
            ? subtotalVnd * Math.Clamp(rule.Value, 0, 100) / 100
            : rule.Value;
        if (rule.MaxDiscountVnd is { } max) d = Math.Min(d, max);
        return Math.Clamp(d, 0, subtotalVnd);
    }

    public static long ShippingFee(long subtotalAfterDiscountVnd, long flatFeeVnd, long? freeThresholdVnd) =>
        freeThresholdVnd is { } t && subtotalAfterDiscountVnd >= t ? 0 : flatFeeVnd;

    public static PriceBreakdown Calculate(long subtotalVnd, CouponRule? coupon, long flatFeeVnd, long? freeThresholdVnd)
    {
        var discount = coupon is null ? 0 : Discount(coupon, subtotalVnd);
        var shipping = subtotalVnd == 0 ? 0 : ShippingFee(subtotalVnd - discount, flatFeeVnd, freeThresholdVnd);
        return new PriceBreakdown(subtotalVnd, discount, shipping, subtotalVnd - discount + shipping);
    }
}

public static class Slugs
{
    public static string From(string input, int maxLength = 80)
    {
        var formD = input.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var ch in formD)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            var c = ch switch { 'đ' => 'd', 'Đ' => 'd', _ => char.ToLowerInvariant(ch) };
            sb.Append(c is >= 'a' and <= 'z' or >= '0' and <= '9' ? c : '-');
        }
        var slug = string.Join('-', sb.ToString().Split('-', StringSplitOptions.RemoveEmptyEntries));
        if (slug.Length > maxLength) slug = slug[..maxLength].TrimEnd('-');
        return slug;
    }
}

public static class OrderNumber
{
    // No 0/O/1/I so numbers can be read over the phone.
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static string Generate(DateTime nowUtc)
    {
        Span<byte> bytes = stackalloc byte[6];
        RandomNumberGenerator.Fill(bytes);
        var sb = new StringBuilder("OD").Append(nowUtc.ToString("yyMMdd", CultureInfo.InvariantCulture)).Append('-');
        foreach (var b in bytes) sb.Append(Alphabet[b % Alphabet.Length]);
        return sb.ToString();
    }
}

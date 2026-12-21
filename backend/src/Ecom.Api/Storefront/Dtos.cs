using System.ComponentModel.DataAnnotations;
using Ecom.Domain;

namespace Ecom.Api.Storefront;

public sealed class CustomerRegisterRequest
{
    [Required, EmailAddress, MaxLength(254)] public string Email { get; init; } = "";
    [Required, MinLength(12), MaxLength(128)] public string Password { get; init; } = "";
    [Required, MinLength(2), MaxLength(120)] public string FullName { get; init; } = "";
    [RegularExpression(@"^(\+84|0)\d{9,10}$", ErrorMessage = "Invalid phone number")] public string? Phone { get; init; }
}

public sealed class CustomerLoginRequest
{
    [Required, EmailAddress, MaxLength(254)] public string Email { get; init; } = "";
    [Required, MaxLength(128)] public string Password { get; init; } = "";
}

public sealed class SetCartItemRequest
{
    public Guid VariantId { get; init; }
    /// <summary>0 removes the line (when <see cref="Add"/> is false).</summary>
    [Range(0, 99)] public int Quantity { get; init; }
    /// <summary>
    /// true: add <see cref="Quantity"/> to what the cart already holds (the product page's "Add to cart").
    /// false (default): set the line to exactly <see cref="Quantity"/> (the cart page's stepper).
    /// </summary>
    public bool Add { get; init; }
}

public sealed class QuoteRequest
{
    [MaxLength(40)] public string? CouponCode { get; init; }
    /// <summary>Loyalty points the customer wants to pay with (clamped to what is allowed; see maxRedeemablePoints).</summary>
    [Range(0d, 100_000_000d)] public long PointsToRedeem { get; init; }
}

public sealed class PlaceOrderRequest
{
    [Required, MinLength(2), MaxLength(120)] public string ShipName { get; init; } = "";
    [Required, RegularExpression(@"^(\+84|0)\d{9,10}$", ErrorMessage = "Invalid phone number")] public string ShipPhone { get; init; } = "";
    [Required, MinLength(5), MaxLength(500)] public string ShipAddress { get; init; } = "";
    [MaxLength(1000)] public string? Note { get; init; }
    public PaymentMethod PaymentMethod { get; init; } = PaymentMethod.Cod;
    [MaxLength(40)] public string? CouponCode { get; init; }
    /// <summary>Points to pay with. Unlike the quote this is strict: asking for more than allowed is rejected.</summary>
    [Range(0d, 100_000_000d)] public long PointsToRedeem { get; init; }
}

public sealed record CustomerAuthResult(string AccessToken, string RefreshToken, Guid CustomerId, string FullName);

public sealed record ProductCard(Guid Id, string Slug, string Name, long? MinPriceVnd, bool InStock, Guid? ImageId = null, double Rating = 0, int ReviewCount = 0);
public sealed record VariantView(Guid Id, string Sku, string Name, long PriceVnd, long? CompareAtPriceVnd, int Available);
public sealed record ProductDetail(Guid Id, string Slug, string Name, string? Description, string? CategorySlug, IReadOnlyList<VariantView> Variants, IReadOnlyList<Guid>? Images = null);

public sealed record CartLine(Guid VariantId, string Sku, string ProductName, string VariantName, long UnitPriceVnd, int Quantity, long LineTotalVnd, int Available, bool Purchasable);
public sealed record CartView(IReadOnlyList<CartLine> Lines, long SubtotalVnd);
public sealed record QuoteView(IReadOnlyList<CartLine> Lines, long SubtotalVnd, long DiscountVnd, long ShippingFeeVnd, long TotalVnd,
    string? CouponCode, string? CouponProblem, bool CanCheckout,
    long TierDiscountVnd = 0, string? TierName = null, long PointsToRedeem = 0, long PointsDiscountVnd = 0,
    long MaxRedeemablePoints = 0, long PointsBalance = 0);

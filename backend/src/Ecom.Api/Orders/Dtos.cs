using System.ComponentModel.DataAnnotations;
using Ecom.Domain;

namespace Ecom.Api.Orders;

public sealed record OrderItemDto(Guid VariantId, string Sku, string ProductName, string VariantName, long UnitPriceVnd, int Quantity, long LineTotalVnd);

public sealed record OrderDto(
    Guid Id, string Number, OrderStatus Status, PaymentMethod PaymentMethod,
    long SubtotalVnd, long DiscountVnd, long ShippingFeeVnd, long TotalVnd, string? CouponCode,
    string ShipName, string ShipPhone, string ShipAddress, string? Note,
    DateTime? ReservedUntil, DateTime CreatedAt, IReadOnlyList<OrderItemDto> Items,
    long TierDiscountVnd = 0, long PointsRedeemed = 0, long PointsDiscountVnd = 0, long PointsEarned = 0);

public sealed record OrderRow(Guid Id, string Number, OrderStatus Status, PaymentMethod PaymentMethod, long TotalVnd, string ShipName, DateTime CreatedAt);

public sealed class TransitionOrderRequest
{
    public OrderStatus Status { get; init; }
}

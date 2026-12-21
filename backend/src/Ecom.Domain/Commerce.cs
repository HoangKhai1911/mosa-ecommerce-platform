namespace Ecom.Domain;

// Phase 2 entities. Every table below carries TenantId and is protected by Row-Level Security.
// Money is stored as whole VND (long). Foreign keys are Restrict unless noted, to avoid multiple cascade paths.

public class StoreSettings
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public long ShippingFlatFeeVnd { get; set; } = 30000;
    public long? FreeShippingThresholdVnd { get; set; }
    /// <summary>How long stock stays reserved for an unpaid online order.</summary>
    public int ReservationMinutes { get; set; } = 30;
    /// <summary>How long stock stays reserved for a COD order that staff have not yet packed.</summary>
    public int CodHoldHours { get; set; } = 48;
    /// <summary>Orders placed from this hour (Vietnam time, 0-23) are prepared the next day. Null means no cut-off.</summary>
    public int? DeliveryCutoffHour { get; set; }
    /// <summary>When couriers deliver, for example "Giao từ 8h đến 20h hằng ngày". Shown as is.</summary>
    public string? DeliveryWindow { get; set; }
}

public class Category
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid? ParentId { get; set; }
    public string Name { get; set; } = "";
    public string Slug { get; set; } = "";
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Product
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid? CategoryId { get; set; }
    public string Name { get; set; } = "";
    public string Slug { get; set; } = "";
    public string? Description { get; set; }
    public ProductStatus Status { get; set; } = ProductStatus.Draft;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public List<Variant> Variants { get; set; } = new();
}

public class Variant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid ProductId { get; set; }
    public string Sku { get; set; } = "";
    public string Name { get; set; } = "";
    public long PriceVnd { get; set; }
    public long? CompareAtPriceVnd { get; set; }
    public int WeightGrams { get; set; }
    public bool IsActive { get; set; } = true;
    public Product? Product { get; set; }
}

/// <summary>A photo of a product. The file lives in the file store under FileKey.</summary>
public class ProductImage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid ProductId { get; set; }
    public string FileKey { get; set; } = "";
    public string ContentType { get; set; } = "";
    public int SizeBytes { get; set; }
    public int SortOrder { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class Warehouse
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Name { get; set; } = "";
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Optional: the physical store/branch this warehouse belongs to.</summary>
    public Guid? BranchId { get; set; }
}

/// <summary>A physical location of the business (store, showroom, office). Informational; warehouses can belong to one.</summary>
public class Branch
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Name { get; set; } = "";
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class InventoryLevel
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid VariantId { get; set; }
    public Guid WarehouseId { get; set; }
    public int OnHand { get; set; }
    public int Reserved { get; set; }
    /// <summary>Sellable quantity. Invariant enforced by the database: 0 &lt;= Reserved &lt;= OnHand.</summary>
    public int Available => OnHand - Reserved;
}

public class StockMovement
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid VariantId { get; set; }
    public Guid WarehouseId { get; set; }
    public StockMovementKind Kind { get; set; }
    /// <summary>Signed change of the quantity the kind refers to (Adjust/Ship: on-hand, Reserve/Release: reserved).</summary>
    public int Quantity { get; set; }
    public Guid? OrderId { get; set; }
    public Guid? ActorUserId { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class CustomerAccount
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public string FullName { get; set; } = "";
    public string? Phone { get; set; }
    public bool IsActive { get; set; } = true;
    // Phase 2C: loyalty state (changed only by atomic UPDATEs in LoyaltyOps / checkout).
    /// <summary>Net merchandise value of delivered orders minus refunds; decides the VIP tier.</summary>
    public long LifetimeSpendVnd { get; set; }
    public long PointsBalance { get; set; }
    public Guid? TierId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class CartItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid CustomerAccountId { get; set; }
    public Guid VariantId { get; set; }
    public int Quantity { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class Coupon
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Code { get; set; } = "";
    public CouponKind Kind { get; set; }
    /// <summary>Percent: 1..100. Fixed: VND amount.</summary>
    public long Value { get; set; }
    public long MinSubtotalVnd { get; set; }
    public long? MaxDiscountVnd { get; set; }
    public int? UsageLimit { get; set; }
    public int UsedCount { get; set; }
    public DateTime? StartsAt { get; set; }
    public DateTime? EndsAt { get; set; }
    public bool IsActive { get; set; } = true;

    public CouponRule ToRule() => new(Kind, Value, MinSubtotalVnd, MaxDiscountVnd, IsActive, StartsAt, EndsAt, UsageLimit, UsedCount);
}

public class Order
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Number { get; set; } = "";
    public Guid CustomerAccountId { get; set; }
    public OrderStatus Status { get; set; } = OrderStatus.Pending;
    public PaymentMethod PaymentMethod { get; set; }
    public long SubtotalVnd { get; set; }
    public long DiscountVnd { get; set; }
    public long ShippingFeeVnd { get; set; }
    public long TotalVnd { get; set; }
    // Phase 2C snapshots: DiscountVnd stays the coupon part; the VIP and points parts are kept separately.
    public long TierDiscountVnd { get; set; }
    public long PointsRedeemed { get; set; }
    public long PointsDiscountVnd { get; set; }
    /// <summary>Points granted when the order was delivered (needed to reverse them exactly on a refund).</summary>
    public long PointsEarned { get; set; }
    public Guid? CouponId { get; set; }
    public string? CouponCode { get; set; }
    public string ShipName { get; set; } = "";
    public string ShipPhone { get; set; } = "";
    public string ShipAddress { get; set; } = "";
    public string? Note { get; set; }
    /// <summary>When the stock reservation lapses if the order is still unpaid/unpacked. Null once stock is no longer held.</summary>
    public DateTime? ReservedUntil { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public List<OrderItem> Items { get; set; } = new();
}

public class OrderItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid OrderId { get; set; }
    public Guid VariantId { get; set; }
    // Snapshots: later catalog edits must not rewrite history.
    public string ProductName { get; set; } = "";
    public string VariantName { get; set; } = "";
    public string Sku { get; set; } = "";
    public long UnitPriceVnd { get; set; }
    public int Quantity { get; set; }
    public long LineTotalVnd { get; set; }
}

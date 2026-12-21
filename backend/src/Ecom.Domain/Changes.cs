namespace Ecom.Domain;

public enum ChangeStatus { Pending, Approved, Rejected, Cancelled }

/// <summary>
/// A change a staff member wants to make but may not apply alone. Nothing happens to the catalogue, stock or coupons
/// until an approver accepts it; the approver's click applies <see cref="Payload"/> with the same code the direct edit uses.
/// </summary>
public class ChangeRequest
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    /// <summary>One of <see cref="ChangeKinds"/>.</summary>
    public string Kind { get; set; } = "";
    /// <summary>The product, variant or coupon the change is about (empty for a new product or coupon).</summary>
    public Guid? TargetId { get; set; }
    /// <summary>The product that owns the variant, for variant changes.</summary>
    public Guid? ParentId { get; set; }
    /// <summary>What the change is about, in words (product name, SKU, coupon code), so the list reads without joins.</summary>
    public string Title { get; set; } = "";
    /// <summary>The request body the direct edit would take, as JSON.</summary>
    public string Payload { get; set; } = "{}";
    /// <summary>The current values of the fields the payload changes (JSON), so the approver sees before and after.</summary>
    public string? Snapshot { get; set; }
    public string? Reason { get; set; }
    public ChangeStatus Status { get; set; } = ChangeStatus.Pending;
    public Guid RequestedBy { get; set; }
    public DateTime RequestedAt { get; set; } = DateTime.UtcNow;
    public Guid? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
}

/// <summary>The kinds of change that go through approval, and the permissions each one needs.</summary>
public static class ChangeKinds
{
    public const string ProductCreate = "product.create";
    public const string ProductUpdate = "product.update";
    public const string VariantAdd = "variant.add";
    public const string VariantUpdate = "variant.update";
    public const string StockAdjust = "stock.adjust";
    public const string CouponCreate = "coupon.create";
    public const string CouponActivate = "coupon.activate";
    public const string CouponDeactivate = "coupon.deactivate";

    public static readonly IReadOnlyList<string> All = new[]
    {
        ProductCreate, ProductUpdate, VariantAdd, VariantUpdate, StockAdjust,
        CouponCreate, CouponActivate, CouponDeactivate,
    };

    public static bool IsKnown(string? kind) => kind is not null && All.Contains(kind);

    private static bool IsCoupon(string kind) => kind.StartsWith("coupon.", StringComparison.Ordinal);

    /// <summary>What a person must be allowed to look at before they may propose a change to it.</summary>
    public static string ReadPermission(string kind) => IsCoupon(kind) ? "promotion.read" : "product.read";

    /// <summary>What the approver must hold: approval never lets someone do more than they could do by editing directly.</summary>
    public static string WritePermission(string kind) => IsCoupon(kind) ? Permissions.PromotionManage : "product.write";
}

public static class ChangeRules
{
    /// <summary>Same separation of duties as refunds: nobody approves or rejects their own request.</summary>
    public static bool CanDecide(Guid requestedBy, Guid actor) => requestedBy != actor;
}

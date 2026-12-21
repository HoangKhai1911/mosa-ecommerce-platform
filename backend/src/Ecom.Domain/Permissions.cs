namespace Ecom.Domain;

/// <summary>Permission catalog (single source of truth). Seeding writes these codes to the permissions table.</summary>
public static class Permissions
{
    // Constants are needed for use in attributes.
    public const string CompanyRead = "company.read";
    public const string CompanyWrite = "company.write";
    public const string RoleManage = "role.manage";
    public const string StaffManage = "staff.manage";
    public const string PromotionManage = "promotion.manage";
    public const string PlatformTenantReview = "platform.tenant.review";
    public const string PlatformTenantSuspend = "platform.tenant.suspend";

    public static readonly IReadOnlyList<string> Tenant = new[]
    {
        CompanyRead, CompanyWrite,
        "product.read", "product.write",
        "order.read", "order.update",
        "refund.request", "refund.approve", "refund.execute",
        "payment.read", "payment.config", "settlement.read",
        "chat.reply", "ai.configure",
        "loyalty.read", "loyalty.manage", "loyalty.adjust", "customer.segment.read",
        StaffManage, RoleManage,
        "branch.manage", "warehouse.manage",
        "data.export", "data.import",
        "report.read", "audit.read",
        PromotionManage, "promotion.read",
        "change.request", "change.approve",
    };

    public static readonly IReadOnlyList<string> Platform = new[]
    {
        PlatformTenantReview,
        PlatformTenantSuspend,
        "platform.plan.manage",
        "platform.audit.read",
        "platform.loyalty.feature.manage",
    };
}

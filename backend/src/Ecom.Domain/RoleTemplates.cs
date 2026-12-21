namespace Ecom.Domain;

/// <summary>
/// Ready-made staff roles created with every store, so the owner only has to pick one when adding a person.
/// None of them can change the catalogue, stock or coupons directly: they look and propose, and the owner approves.
/// Names are the canonical English text; the web app shows them in the reader's language.
/// </summary>
public static class RoleTemplates
{
    public sealed record Template(string Name, IReadOnlyList<string> Permissions);

    public const string CustomerSupport = "Customer support";
    public const string SalesAndWarehouse = "Sales & warehouse";
    public const string StoreManager = "Store manager";

    public static readonly IReadOnlyList<Template> All = new[]
    {
        // Answers customers: chat, complaints, review replies. Reads orders and products to help them.
        new Template(CustomerSupport, new[]
        {
            "chat.reply", "order.read", "product.read", "loyalty.read",
        }),
        // Fulfils orders and keeps the catalogue honest by proposing stock, price and coupon changes.
        new Template(SalesAndWarehouse, new[]
        {
            "order.read", "order.update", "product.read", "promotion.read", "change.request",
        }),
        // Runs the day: everything above plus reports, audit trail and refund requests (the owner approves them).
        new Template(StoreManager, new[]
        {
            "chat.reply", "order.read", "order.update", "product.read", "promotion.read", "change.request",
            "loyalty.read", "customer.segment.read", "report.read", "audit.read", "payment.read", "refund.request",
        }),
    };
}

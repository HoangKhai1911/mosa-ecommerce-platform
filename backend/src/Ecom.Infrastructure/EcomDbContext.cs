using System.Text.RegularExpressions;
using Ecom.Domain;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Infrastructure;

public class EcomDbContext : DbContext
{
    public EcomDbContext(DbContextOptions<EcomDbContext> options) : base(options) { }

    /// <summary>Must be assigned BEFORE the first database call, because it is read when the connection opens.</summary>
    public TenantScope Scope { get; set; } = TenantScope.None;

    public DbSet<User> Users => Set<User>();
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<CompanyProfile> CompanyProfiles => Set<CompanyProfile>();
    public DbSet<KybDocument> KybDocuments => Set<KybDocument>();
    public DbSet<Plan> Plans => Set<Plan>();
    public DbSet<Subscription> Subscriptions => Set<Subscription>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<SupportAccessGrant> SupportAccessGrants => Set<SupportAccessGrant>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<UserToken> UserTokens => Set<UserToken>();
    public DbSet<Invitation> Invitations => Set<Invitation>();
    public DbSet<StoreSettings> StoreSettings => Set<StoreSettings>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Variant> Variants => Set<Variant>();
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<ProductImage> ProductImages => Set<ProductImage>();
    public DbSet<RegistrationInvite> RegistrationInvites => Set<RegistrationInvite>();
    public DbSet<InventoryLevel> InventoryLevels => Set<InventoryLevel>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<CustomerAccount> CustomerAccounts => Set<CustomerAccount>();
    public DbSet<CartItem> CartItems => Set<CartItem>();
    public DbSet<Coupon> Coupons => Set<Coupon>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<PaymentGatewayConfig> PaymentGatewayConfigs => Set<PaymentGatewayConfig>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<Refund> Refunds => Set<Refund>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<LoyaltyConfig> LoyaltyConfigs => Set<LoyaltyConfig>();
    public DbSet<VipTier> VipTiers => Set<VipTier>();
    public DbSet<PointsEntry> PointsEntries => Set<PointsEntry>();
    public DbSet<AiConfig> AiConfigs => Set<AiConfig>();
    public DbSet<ChatConversation> ChatConversations => Set<ChatConversation>();
    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();
    public DbSet<DeliveryZone> DeliveryZones => Set<DeliveryZone>();
    public DbSet<Complaint> Complaints => Set<Complaint>();
    public DbSet<ProductReview> ProductReviews => Set<ProductReview>();
    public DbSet<ReviewMedia> ReviewMedia => Set<ReviewMedia>();
    public DbSet<ChangeRequest> ChangeRequests => Set<ChangeRequest>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.ToTable("users");
            e.Property(x => x.Email).HasMaxLength(254).IsRequired();
            e.Property(x => x.Phone).HasMaxLength(20);
            e.Property(x => x.FullName).HasMaxLength(120);
            e.Property(x => x.UserType).HasConversion<string>().HasMaxLength(30);
            e.HasIndex(x => x.Email).IsUnique();
        });

        b.Entity<Tenant>(e =>
        {
            e.ToTable("tenants");
            e.Property(x => x.Slug).HasMaxLength(63).IsRequired();
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
            e.HasIndex(x => x.Slug).IsUnique();
            e.HasOne(x => x.CompanyProfile).WithOne().HasForeignKey<CompanyProfile>(x => x.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Permission>(e =>
        {
            e.ToTable("permissions");
            e.HasKey(x => x.Code);
            e.Property(x => x.Code).HasMaxLength(100);
        });

        b.Entity<Role>(e =>
        {
            e.ToTable("roles");
            e.Property(x => x.Name).HasMaxLength(60).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<RolePermission>(e =>
        {
            e.ToTable("role_permissions");
            e.HasKey(x => new { x.RoleId, x.PermissionCode });
            e.Property(x => x.PermissionCode).HasMaxLength(100);
            e.HasIndex(x => x.TenantId);
            e.HasOne<Role>().WithMany(r => r.Permissions).HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Permission>().WithMany().HasForeignKey(x => x.PermissionCode).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Membership>(e =>
        {
            e.ToTable("memberships");
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
            e.HasIndex(x => new { x.UserId, x.TenantId }).IsUnique();
            e.HasIndex(x => x.TenantId);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Tenant).WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
            // Restrict: a role in use cannot be deleted. (SQL Server forbids multiple cascade paths.)
            e.HasOne(x => x.Role).WithMany(r => r.Memberships).HasForeignKey(x => x.RoleId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<CompanyProfile>(e =>
        {
            e.ToTable("company_profiles");
            e.Property(x => x.BusinessType).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.LegalName).HasMaxLength(200).IsRequired();
            e.Property(x => x.BrandName).HasMaxLength(100);
            e.Property(x => x.TaxCode).HasMaxLength(20).IsRequired();
            e.HasIndex(x => x.TaxCode).IsUnique();
        });

        b.Entity<KybDocument>(e =>
        {
            e.ToTable("kyb_documents");
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.FileName).HasMaxLength(200);
            e.Property(x => x.ContentType).HasMaxLength(100);
            e.Property(x => x.ReviewNote).HasMaxLength(500);
            e.HasIndex(x => x.TenantId);
            // TenantId is a plain column (RLS key); only the profile owns the cascade, avoiding multiple cascade paths.
            e.HasOne<CompanyProfile>().WithMany().HasForeignKey(x => x.ProfileId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Plan>(e =>
        {
            e.ToTable("plans");
            e.Property(x => x.Code).HasMaxLength(50).IsRequired();
            e.HasIndex(x => x.Code).IsUnique();
        });

        b.Entity<Subscription>(e =>
        {
            e.ToTable("subscriptions");
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
            e.HasIndex(x => x.TenantId);
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Plan>().WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Invoice>(e =>
        {
            e.ToTable("invoices");
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
            e.HasIndex(x => x.TenantId);
            e.HasOne<Subscription>().WithMany().HasForeignKey(x => x.SubscriptionId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<SupportAccessGrant>(e =>
        {
            e.ToTable("support_access_grants");
            e.HasIndex(x => x.TenantId);
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<AuditLog>(e =>
        {
            e.ToTable("audit_logs");
            e.Property(x => x.Action).HasMaxLength(100).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.CreatedAt });
            e.HasIndex(x => new { x.TenantId, x.ActorId, x.CreatedAt });   // "what did this person do", per team member
        });

        b.Entity<RefreshToken>(e =>
        {
            e.ToTable("refresh_tokens");
            e.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.FamilyId);
            e.HasIndex(x => x.UserId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<UserToken>(e =>
        {
            e.ToTable("user_tokens");
            e.Property(x => x.Purpose).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => new { x.UserId, x.Purpose, x.CreatedAt });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Invitation>(e =>
        {
            e.ToTable("invitations");
            e.Property(x => x.Email).HasMaxLength(254).IsRequired();
            e.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.Email });
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Role>().WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Restrict);
        });

        // ---- Phase 2: commerce core. TenantId is a plain RLS key column (no FK to tenants) so no cascade paths exist. ----
        b.Entity<StoreSettings>(e =>
        {
            e.ToTable("store_settings");
            e.Property(x => x.DeliveryWindow).HasMaxLength(200);
            e.HasIndex(x => x.TenantId).IsUnique();
        });

        b.Entity<Category>(e =>
        {
            e.ToTable("categories");
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.Slug).HasMaxLength(100).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.Slug }).IsUnique();
            e.HasOne<Category>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Product>(e =>
        {
            e.ToTable("products");
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.Slug).HasMaxLength(100).IsRequired();
            e.Property(x => x.Description).HasMaxLength(8000);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => new { x.TenantId, x.Slug }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.Status });
            e.HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Variant>(e =>
        {
            e.ToTable("variants", t => t.HasCheckConstraint("ck_variants_price", "[price_vnd] >= 0"));
            e.Property(x => x.Sku).HasMaxLength(64).IsRequired();
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.Sku }).IsUnique();
            e.HasIndex(x => x.ProductId);
            e.HasOne(x => x.Product).WithMany(p => p.Variants).HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Warehouse>(e =>
        {
            e.ToTable("warehouses");
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            // At most one default warehouse per tenant.
            e.HasIndex(x => x.TenantId).IsUnique().HasFilter("[is_default] = 1").HasDatabaseName("ux_warehouses_default");
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ProductImage>(e =>
        {
            e.ToTable("product_images");
            e.Property(x => x.FileKey).HasMaxLength(200).IsRequired();
            e.Property(x => x.ContentType).HasMaxLength(60).IsRequired();
            e.HasIndex(x => x.ProductId);
        });

        b.Entity<RegistrationInvite>(e =>
        {
            e.ToTable("registration_invites");
            e.Property(x => x.Email).HasMaxLength(254).IsRequired();
            e.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.Email);
        });

        b.Entity<Branch>(e =>
        {
            e.ToTable("branches");
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.Address).HasMaxLength(300);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
        });

        b.Entity<InventoryLevel>(e =>
        {
            // The database itself refuses overselling: reserved can never exceed on-hand or go negative.
            e.ToTable("inventory_levels", t => t.HasCheckConstraint("ck_inventory_bounds", "[reserved] >= 0 AND [reserved] <= [on_hand]"));
            e.Ignore(x => x.Available);
            e.HasIndex(x => new { x.VariantId, x.WarehouseId }).IsUnique();
            e.HasOne<Variant>().WithMany().HasForeignKey(x => x.VariantId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<StockMovement>(e =>
        {
            e.ToTable("stock_movements");
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Note).HasMaxLength(500);
            e.HasIndex(x => new { x.TenantId, x.VariantId, x.CreatedAt });
            e.HasIndex(x => x.OrderId);
        });

        b.Entity<CustomerAccount>(e =>
        {
            e.ToTable("customer_accounts", t =>
            {
                t.HasCheckConstraint("ck_customer_points", "[points_balance] >= 0");
                t.HasCheckConstraint("ck_customer_spend", "[lifetime_spend_vnd] >= 0");
            });
            e.HasIndex(x => x.TierId);
            e.HasOne<VipTier>().WithMany().HasForeignKey(x => x.TierId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.FullName).HasMaxLength(120).IsRequired();
            e.Property(x => x.Phone).HasMaxLength(20);
            e.HasIndex(x => new { x.TenantId, x.UserId }).IsUnique();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<CartItem>(e =>
        {
            e.ToTable("cart_items", t => t.HasCheckConstraint("ck_cart_qty", "[quantity] > 0"));
            e.HasIndex(x => new { x.CustomerAccountId, x.VariantId }).IsUnique();
            e.HasOne<CustomerAccount>().WithMany().HasForeignKey(x => x.CustomerAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Variant>().WithMany().HasForeignKey(x => x.VariantId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Coupon>(e =>
        {
            e.ToTable("coupons");
            e.Property(x => x.Code).HasMaxLength(40).IsRequired();
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        });

        b.Entity<Order>(e =>
        {
            e.ToTable("orders");
            e.Property(x => x.Number).HasMaxLength(20).IsRequired();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.PaymentMethod).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.CouponCode).HasMaxLength(40);
            e.Property(x => x.ShipName).HasMaxLength(120).IsRequired();
            e.Property(x => x.ShipPhone).HasMaxLength(20).IsRequired();
            e.Property(x => x.ShipAddress).HasMaxLength(500).IsRequired();
            e.Property(x => x.Note).HasMaxLength(1000);
            e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.Status, x.CreatedAt });
            e.HasIndex(x => new { x.CustomerAccountId, x.CreatedAt });
            e.HasIndex(x => x.ReservedUntil);
            e.HasOne<CustomerAccount>().WithMany().HasForeignKey(x => x.CustomerAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Coupon>().WithMany().HasForeignKey(x => x.CouponId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<OrderItem>(e =>
        {
            e.ToTable("order_items");
            e.Property(x => x.ProductName).HasMaxLength(200).IsRequired();
            e.Property(x => x.VariantName).HasMaxLength(200).IsRequired();
            e.Property(x => x.Sku).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.OrderId);
            e.HasOne<Order>().WithMany(o => o.Items).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Variant>().WithMany().HasForeignKey(x => x.VariantId).OnDelete(DeleteBehavior.Restrict);
        });

        // ---- Phase 2B: payments ----
        b.Entity<PaymentGatewayConfig>(e =>
        {
            e.ToTable("payment_gateway_configs");
            e.Property(x => x.Provider).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.MerchantCode).HasMaxLength(100).IsRequired();
            e.Property(x => x.CredentialsEnc).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.Provider }).IsUnique();
        });

        b.Entity<Payment>(e =>
        {
            e.ToTable("payments", t => t.HasCheckConstraint("ck_payments_refunded", "[refunded_vnd] >= 0 AND [refunded_vnd] <= [amount_vnd]"));
            e.Property(x => x.Provider).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.TxnRef).HasMaxLength(64).IsRequired();
            e.Property(x => x.ProviderTransactionId).HasMaxLength(64);
            e.Property(x => x.ProviderPayDate).HasMaxLength(20);
            e.Property(x => x.ProviderCode).HasMaxLength(20);
            e.Property(x => x.Note).HasMaxLength(500);
            e.HasIndex(x => new { x.TenantId, x.TxnRef }).IsUnique();
            e.HasIndex(x => x.OrderId);
            e.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Refund>(e =>
        {
            e.ToTable("refunds", t => t.HasCheckConstraint("ck_refunds_amount", "[amount_vnd] > 0"));
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Reason).HasMaxLength(500).IsRequired();
            e.Property(x => x.ReviewNote).HasMaxLength(500);
            e.Property(x => x.ProviderRefundId).HasMaxLength(64);
            e.Property(x => x.ErrorMessage).HasMaxLength(500);
            e.HasIndex(x => new { x.TenantId, x.Status });
            e.HasIndex(x => x.PaymentId);
            e.HasOne<Payment>().WithMany().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<LedgerEntry>(e =>
        {
            e.ToTable("ledger_entries");
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Provider).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => new { x.TenantId, x.CreatedAt });
            // A payment is booked once, a refund is booked once.
            e.HasIndex(x => x.PaymentId).IsUnique().HasFilter("[kind] = 'Payment'").HasDatabaseName("ux_ledger_payment_once");
            e.HasIndex(x => x.RefundId).IsUnique().HasFilter("[refund_id] IS NOT NULL").HasDatabaseName("ux_ledger_refund_once");
        });

        b.Entity<LoyaltyConfig>(e =>
        {
            e.ToTable("loyalty_configs");
            e.HasIndex(x => x.TenantId).IsUnique();
        });

        b.Entity<VipTier>(e =>
        {
            e.ToTable("vip_tiers", t => t.HasCheckConstraint("ck_vip_tier_values",
                "[min_spend_vnd] >= 0 AND [discount_percent] BETWEEN 0 AND 30 AND [points_multiplier_percent] BETWEEN 100 AND 500"));
            e.Property(x => x.Name).HasMaxLength(60).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.MinSpendVnd }).IsUnique();
        });

        b.Entity<PointsEntry>(e =>
        {
            e.ToTable("points_entries");
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Note).HasMaxLength(300);
            e.HasIndex(x => new { x.CustomerAccountId, x.CreatedAt });
            // Order-driven changes happen once per order and kind (a double delivery/cancel can never book twice).
            e.HasIndex(x => new { x.OrderId, x.Kind }).IsUnique().HasFilter("[order_id] IS NOT NULL").HasDatabaseName("ux_points_order_kind");
            e.HasOne<CustomerAccount>().WithMany().HasForeignKey(x => x.CustomerAccountId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<AiConfig>(e =>
        {
            e.ToTable("ai_configs");
            e.Property(x => x.AssistantName).HasMaxLength(60).IsRequired();
            e.Property(x => x.Instructions).HasMaxLength(2000);
            e.HasIndex(x => x.TenantId).IsUnique();
        });

        b.Entity<ChatConversation>(e =>
        {
            e.ToTable("chat_conversations");
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.SecretHash).HasMaxLength(64).IsRequired();
            e.Property(x => x.HandoffReason).HasMaxLength(300);
            e.HasIndex(x => new { x.TenantId, x.Status, x.LastMessageAt });
            e.HasIndex(x => x.CustomerAccountId);
        });

        b.Entity<ChatMessage>(e =>
        {
            e.ToTable("chat_messages");
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Text).HasMaxLength(4000).IsRequired();
            e.HasIndex(x => new { x.ConversationId, x.CreatedAt });
            e.HasIndex(x => new { x.TenantId, x.Role, x.CreatedAt });
            e.HasOne<ChatConversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<DeliveryZone>(e =>
        {
            e.ToTable("delivery_zones");
            e.Property(x => x.Name).HasMaxLength(80).IsRequired();
            e.Property(x => x.Keywords).HasMaxLength(500).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.SortOrder });
        });

        b.Entity<Complaint>(e =>
        {
            e.ToTable("complaints");
            e.Property(x => x.Number).HasMaxLength(24).IsRequired();
            e.Property(x => x.OrderNumber).HasMaxLength(30);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Desired).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Description).HasMaxLength(1500).IsRequired();
            e.Property(x => x.StaffNote).HasMaxLength(1000);
            e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.Status, x.CreatedAt });
            e.HasIndex(x => new { x.CustomerAccountId, x.CreatedAt });
        });

        b.Entity<ProductReview>(e =>
        {
            e.ToTable("product_reviews", t => t.HasCheckConstraint("ck_review_rating", "[rating] BETWEEN 1 AND 5"));
            e.Property(x => x.Comment).HasMaxLength(2000);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.ReplyText).HasMaxLength(1000);
            e.HasIndex(x => x.OrderItemId).IsUnique();          // one review per purchased order line
            e.HasIndex(x => new { x.ProductId, x.Status, x.CreatedAt });
            e.HasIndex(x => new { x.TenantId, x.CreatedAt });
            e.HasIndex(x => x.CustomerAccountId);
        });

        b.Entity<ReviewMedia>(e =>
        {
            e.ToTable("review_media");
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.FileKey).HasMaxLength(200).IsRequired();
            e.Property(x => x.ContentType).HasMaxLength(60).IsRequired();
            e.HasIndex(x => x.ReviewId);
        });

        b.Entity<ChangeRequest>(e =>
        {
            e.ToTable("change_requests");
            e.Property(x => x.Kind).HasMaxLength(30).IsRequired();
            e.Property(x => x.Title).HasMaxLength(300).IsRequired();
            e.Property(x => x.Payload).IsRequired();
            e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.DecisionNote).HasMaxLength(500);
            e.HasIndex(x => new { x.TenantId, x.Status, x.RequestedAt });
            e.HasIndex(x => new { x.TenantId, x.RequestedBy, x.RequestedAt });
        });

        // snake_case column names, so the SQL in rls-core.sql can reference tenant_id directly.
        foreach (var entityType in b.Model.GetEntityTypes())
            foreach (var property in entityType.GetProperties())
                property.SetColumnName(Snake(property.Name));
    }

    private static string Snake(string name) =>
        Regex.Replace(name, "(?<!^)([A-Z])", "_$1").ToLowerInvariant();
}

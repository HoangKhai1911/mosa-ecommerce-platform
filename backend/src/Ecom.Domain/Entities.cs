using System.Text.Json;

namespace Ecom.Domain;

// Tables that carry TenantId are protected by SQL Server Row-Level Security (see Sql/rls-core.sql).

public class User
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Email { get; set; } = "";
    public string? Phone { get; set; }
    public string PasswordHash { get; set; } = "";
    public UserType UserType { get; set; }
    public string? TotpSecretEnc { get; set; }
    public bool TotpEnabled { get; set; }
    public DateTime? EmailVerifiedAt { get; set; }
    /// <summary>Set when an owner created the account with a temporary password; cleared when the person chooses their own.</summary>
    /// <summary>Shown name of a shopper, copied into a store account the first time they open that store.</summary>
    public string? FullName { get; set; }
    public bool MustChangePassword { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>An emailed, single-use link that lets one email address register a business. Opening it proves the address is theirs.</summary>
public class RegistrationInvite
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Email { get; set; } = "";
    public string TokenHash { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class Tenant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Slug { get; set; } = "";
    public string Name { get; set; } = "";
    public TenantStatus Status { get; set; } = TenantStatus.Draft;
    public Guid? PlanId { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public CompanyProfile? CompanyProfile { get; set; }
}

public class Permission
{
    public string Code { get; set; } = "";
    public string? Description { get; set; }
}

public class Role
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Name { get; set; } = "";
    public bool IsSystem { get; set; }
    public List<RolePermission> Permissions { get; set; } = new();
    public List<Membership> Memberships { get; set; } = new();
}

public class RolePermission
{
    public Guid RoleId { get; set; }
    public Guid TenantId { get; set; }
    public string PermissionCode { get; set; } = "";
}

public class Membership
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public Guid TenantId { get; set; }
    public Guid RoleId { get; set; }
    public MembershipStatus Status { get; set; } = MembershipStatus.Active;
    public User User { get; set; } = null!;
    public Tenant Tenant { get; set; } = null!;
    public Role Role { get; set; } = null!;
}

public class CompanyProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public BusinessType BusinessType { get; set; }
    public string LegalName { get; set; } = "";
    public string? BrandName { get; set; }
    public string TaxCode { get; set; } = "";
    public string? RepName { get; set; }
    public string? BankAccountEnc { get; set; }
    public int Version { get; set; } = 1;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class KybDocument
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid ProfileId { get; set; }
    public string DocType { get; set; } = "";
    public string StorageKey { get; set; } = "";
    public KybDocStatus Status { get; set; } = KybDocStatus.Pending;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long SizeBytes { get; set; }
    /// <summary>The reviewer's note, shown to the store owner (for example why a document was rejected).</summary>
    public string? ReviewNote { get; set; }
}

public class Plan
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public long PriceVnd { get; set; }
    public string Quotas { get; set; } = "{}"; // JSON text
}

public class Subscription
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid PlanId { get; set; }
    public SubscriptionStatus Status { get; set; } = SubscriptionStatus.Trialing;
    public DateTime PeriodEnd { get; set; }
}

public class Invoice
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid SubscriptionId { get; set; }
    public long AmountVnd { get; set; }
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Open;
    public DateTime DueAt { get; set; }
    /// <summary>The plan this invoice pays for. It becomes the store's plan when the invoice is marked paid.</summary>
    public Guid? PlanId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? PaidAt { get; set; }
}

public class SupportAccessGrant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid AdminId { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}

/// <summary>Append-only. No foreign keys, so the trail survives tenant deletion. The app login is denied UPDATE/DELETE.</summary>
public class AuditLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? TenantId { get; set; }
    public Guid? ActorId { get; set; }
    public string Action { get; set; } = "";
    public string Detail { get; set; } = "{}";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public static AuditLog Create(Guid? tenantId, Guid? actorId, string action, object? detail = null) => new()
    {
        TenantId = tenantId,
        ActorId = actorId,
        Action = action,
        Detail = JsonSerializer.Serialize(detail ?? new { }),
    };
}

/// <summary>Opaque refresh token stored hashed. Rotated on every use; reuse of a spent token revokes the family.</summary>
public class RefreshToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public Guid? TenantId { get; set; }
    public Guid FamilyId { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>One-time emailed token (password reset, email verification). Only the SHA-256 hash is stored.</summary>
public class UserToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public UserTokenPurpose Purpose { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class Invitation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Email { get; set; } = "";
    public Guid RoleId { get; set; }
    public string TokenHash { get; set; } = "";
    public Guid InvitedBy { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? AcceptedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

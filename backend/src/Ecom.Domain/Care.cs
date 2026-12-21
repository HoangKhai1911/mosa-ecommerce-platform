namespace Ecom.Domain;

public enum ComplaintKind { Defective, WrongItem, MissingItem, Late, Other }
public enum ComplaintResolution { Exchange, Refund, Apology, Other }
public enum ComplaintStatus { New, InProgress, Resolved, Rejected }

/// <summary>
/// Where a store delivers and how long it takes. A zone matches when one of its keywords appears in the shipping address
/// (compared without diacritics, whole words only); the keyword "*" matches every address.
/// </summary>
public class DeliveryZone
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Comma separated place names, for example "Hồ Chí Minh, HCM, Sài Gòn".</summary>
    public string Keywords { get; set; } = "";
    public int MinDays { get; set; }
    public int MaxDays { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>A customer complaint, usually taken by the assistant. Staff work it through New, InProgress and Resolved or Rejected.</summary>
public class Complaint
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    /// <summary>Short code the customer can quote, for example KN250101-AB3CD.</summary>
    public string Number { get; set; } = "";
    public Guid CustomerAccountId { get; set; }
    public Guid? OrderId { get; set; }
    /// <summary>Snapshot of the order number, so the complaint stays readable.</summary>
    public string? OrderNumber { get; set; }
    public Guid? ConversationId { get; set; }
    public ComplaintKind Kind { get; set; }
    public ComplaintResolution Desired { get; set; }
    public string Description { get; set; } = "";
    public ComplaintStatus Status { get; set; } = ComplaintStatus.New;
    /// <summary>The staff's answer to the customer; shown to the customer when they ask about the complaint.</summary>
    public string? StaffNote { get; set; }
    public Guid? HandledBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ResolvedAt { get; set; }
}

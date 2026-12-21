namespace Ecom.Domain;

// Phase 2B entities. Money flow A1: each tenant connects its OWN merchant account; the platform never holds customer funds.
// All tables carry TenantId and are protected by Row-Level Security.

public class PaymentGatewayConfig
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public PaymentProvider Provider { get; set; }
    /// <summary>VNPay: vnp_TmnCode. MoMo: partnerCode. Not secret.</summary>
    public string MerchantCode { get; set; } = "";
    /// <summary>AES-GCM encrypted JSON of the secrets (never returned by the API).</summary>
    public string CredentialsEnc { get; set; } = "";
    public bool IsSandbox { get; set; } = true;
    public bool IsActive { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class Payment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid OrderId { get; set; }
    public PaymentProvider Provider { get; set; }
    public PaymentStatus Status { get; set; } = PaymentStatus.Pending;
    public long AmountVnd { get; set; }
    /// <summary>Money already refunded or currently being refunded. Invariant (CHECK): 0 &lt;= RefundedVnd &lt;= AmountVnd.</summary>
    public long RefundedVnd { get; set; }
    /// <summary>Our reference sent to the gateway (vnp_TxnRef / MoMo orderId). Unique per tenant, one per attempt.</summary>
    public string TxnRef { get; set; } = "";
    public string? ProviderTransactionId { get; set; }
    /// <summary>VNPay: vnp_PayDate (yyyyMMddHHmmss, GMT+7), needed later for refunds.</summary>
    public string? ProviderPayDate { get; set; }
    public string? ProviderCode { get; set; }
    /// <summary>Money arrived but the order could not take it (already cancelled/paid). Staff must refund or review.</summary>
    public bool NeedsAttention { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? PaidAt { get; set; }
}

public class Refund
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid PaymentId { get; set; }
    public Guid OrderId { get; set; }
    public long AmountVnd { get; set; }
    public string Reason { get; set; } = "";
    public RefundStatus Status { get; set; } = RefundStatus.Requested;
    public Guid RequestedBy { get; set; }
    public Guid? ReviewedBy { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewNote { get; set; }
    public string? ProviderRefundId { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
}

/// <summary>Append-only record of money that really moved through a tenant's gateway. Positive = received, negative = refunded.</summary>
public class LedgerEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public LedgerKind Kind { get; set; }
    public long AmountVnd { get; set; }
    public Guid PaymentId { get; set; }
    public Guid? RefundId { get; set; }
    public Guid OrderId { get; set; }
    public PaymentProvider Provider { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public static class RefundRules
{
    /// <summary>Four-eyes principle: the person who asked for a refund cannot approve it.</summary>
    public static bool CanApprove(Guid requestedBy, Guid reviewer) => requestedBy != reviewer;

    public static bool CanTransition(RefundStatus from, RefundStatus to) => (from, to) switch
    {
        (RefundStatus.Requested, RefundStatus.Approved) => true,
        (RefundStatus.Requested, RefundStatus.Rejected) => true,
        (RefundStatus.Approved, RefundStatus.Processing) => true,
        (RefundStatus.Processing, RefundStatus.Succeeded) => true,
        (RefundStatus.Processing, RefundStatus.Failed) => true,
        (RefundStatus.Failed, RefundStatus.Processing) => true, // retry after a gateway error
        _ => false,
    };

    /// <summary>Order statuses in which money may be refunded.</summary>
    public static bool OrderAllowsRefund(OrderStatus s) => s is OrderStatus.Paid or OrderStatus.Delivered or OrderStatus.Cancelled;
}

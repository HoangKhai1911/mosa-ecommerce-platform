using System.ComponentModel.DataAnnotations;
using Ecom.Domain;

namespace Ecom.Api.Payments;

public sealed class PaymentsOptions
{
    /// <summary>Public base URL of this API as the gateway sees it (use a tunnel such as ngrok for local IPN testing).</summary>
    public string PublicApiUrl { get; set; } = "http://localhost:3001";
    /// <summary>Where the customer's browser lands after paying.</summary>
    public string FrontendUrl { get; set; } = "http://localhost:3000";
}

public sealed class SaveGatewayRequest
{
    [Required, RegularExpression(@"^[A-Za-z0-9_-]{2,100}$", ErrorMessage = "Merchant code: letters, digits, - _")] public string MerchantCode { get; init; } = "";
    /// <summary>MoMo only (accessKey).</summary>
    [MaxLength(200)] public string? AccessKey { get; init; }
    /// <summary>VNPay: hash secret. MoMo: secretKey. Omit on update to keep the stored one.</summary>
    [MaxLength(300)] public string? SecretKey { get; init; }
    public bool IsSandbox { get; init; } = true;
    public bool IsActive { get; init; }
}

public sealed record GatewayConfigDto(PaymentProvider Provider, string MerchantCode, bool IsSandbox, bool IsActive, bool HasSecret, DateTime UpdatedAt);

public sealed class StartPaymentRequest
{
    public PaymentProvider Provider { get; init; }
}

public sealed record StartPaymentResult(Guid PaymentId, string RedirectUrl);

public sealed record PaymentDto(Guid Id, Guid OrderId, PaymentProvider Provider, PaymentStatus Status, long AmountVnd, long RefundedVnd,
    string TxnRef, string? ProviderTransactionId, string? ProviderCode, bool NeedsAttention, string? Note, DateTime CreatedAt, DateTime? PaidAt);

public sealed class CreateRefundRequest
{
    public Guid PaymentId { get; init; }
    [Range(1, 100_000_000_000)] public long AmountVnd { get; init; }
    [Required, MinLength(3), MaxLength(500)] public string Reason { get; init; } = "";
}

public sealed class ReviewRefundRequest
{
    [MaxLength(500)] public string? Note { get; init; }
}

public sealed class ResolveRefundRequest
{
    /// <summary>What you found in the gateway's merchant portal: did the refund actually go through?</summary>
    public bool Succeeded { get; init; }
    [MaxLength(500)] public string? Note { get; init; }
}

public sealed record RefundDto(Guid Id, Guid PaymentId, Guid OrderId, long AmountVnd, string Reason, RefundStatus Status,
    Guid RequestedBy, Guid? ReviewedBy, string? ReviewNote, string? ProviderRefundId, string? ErrorMessage, DateTime CreatedAt, DateTime? CompletedAt);

public sealed record LedgerSummary(long ReceivedVnd, long RefundedVnd, long NetVnd, IReadOnlyList<LedgerByProvider> ByProvider);
public sealed record LedgerByProvider(PaymentProvider Provider, long ReceivedVnd, long RefundedVnd);

/// <summary>Cash on delivery never passes through a gateway, so it is not in the ledger. This shows it beside the ledger: collected = delivered orders, to collect = orders still on their way.</summary>
public sealed record CodSummary(long CollectedVnd, int CollectedOrders, long ToCollectVnd, int ToCollectOrders);

public enum CallbackOutcomeKind { Ok, InvalidSignature, NotFound, AmountMismatch, AlreadyProcessed }
public sealed record CallbackOutcome(CallbackOutcomeKind Kind, string? OrderNumber, bool Paid);

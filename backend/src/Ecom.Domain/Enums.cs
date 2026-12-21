namespace Ecom.Domain;

public enum UserType { PlatformAdmin, TenantUser, Customer }

public enum TenantStatus
{
    Draft, Submitted, UnderReview, NeedsInfo, Approved,
    Active, Suspended, Terminating, Closed, Rejected
}

public enum UserTokenPurpose { PasswordReset, EmailVerify }
public enum MembershipStatus { Active, Invited, Disabled }
public enum BusinessType { Enterprise, Household, Individual }
public enum KybDocStatus { Pending, Accepted, Rejected }
public enum SubscriptionStatus { Trialing, Active, PastDue, Canceled }
public enum InvoiceStatus { Open, Paid, Void }

// ---- Phase 2: commerce core ----
public enum ProductStatus { Draft, Active, Archived }
public enum OrderStatus { Pending, Paid, Packed, Shipped, Delivered, Cancelled, Refunded }
public enum PaymentMethod { Cod, Online }
public enum CouponKind { Percent, Fixed }
public enum StockMovementKind { Adjust, Reserve, Release, Ship, TransferOut, TransferIn }

// ---- Phase 2B: payments ----
public enum PaymentProvider { VnPay, MoMo }
public enum PaymentStatus { Pending, Succeeded, Failed }
public enum RefundStatus { Requested, Approved, Rejected, Processing, Succeeded, Failed }
public enum LedgerKind { Payment, Refund }

// ---- Phase 2C: loyalty ----
public enum PointsEntryKind { Earn, Redeem, RedeemReturn, EarnReverse, Adjust }

// ---- Phase 4: AI customer-care assistant ----
/// <summary>Ai: the assistant answers. NeedsHuman: handoff requested, waiting for staff. Human: staff took over. Closed: finished.</summary>
public enum ConversationStatus { Ai, NeedsHuman, Human, Closed }
public enum ChatRole { Customer, Assistant, Staff }

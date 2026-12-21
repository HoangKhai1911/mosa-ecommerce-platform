export type Page<T> = { items: T[]; page: number; pageSize: number; total: number };

export type TenantSummary = { id: string; slug: string; name: string; status: string };
export type LoginResult = {
  accessToken: string | null;
  refreshToken: string | null;
  needsTenantSelection: boolean;
  tenant: TenantSummary | null;
  tenants: TenantSummary[] | null;
  mustChangePassword?: boolean;
};
export type CustomerAuth = { accessToken: string; refreshToken: string; customerId: string; fullName: string };

export type Me = {
  userId: string;
  email: string;
  userType: string; // "PlatformAdmin" | "TenantStaff" | "Customer" (as issued by the API)
  tenantId: string | null;
  tenantSlug: string | null;
  tenantName: string | null;
  tenantStatus: string | null;
  permissions: string[];
  emailVerified?: boolean;
  mustChangePassword?: boolean;
};

export type ProductCard = { id: string; slug: string; name: string; minPriceVnd: number | null; inStock: boolean; imageId?: string | null; rating?: number; reviewCount?: number };
export type VariantView = { id: string; sku: string; name: string; priceVnd: number; compareAtPriceVnd: number | null; available: number };
export type ProductDetail = { id: string; slug: string; name: string; description: string | null; categorySlug: string | null; variants: VariantView[]; images?: string[] };
export type StoreCategory = { slug: string; name: string; parentSlug: string | null };

export type CartLine = {
  variantId: string; sku: string; productName: string; variantName: string;
  unitPriceVnd: number; quantity: number; lineTotalVnd: number; available: number; purchasable: boolean;
};
export type CartView = { lines: CartLine[]; subtotalVnd: number };
export type QuoteView = {
  lines: CartLine[]; subtotalVnd: number; discountVnd: number; shippingFeeVnd: number; totalVnd: number;
  couponCode: string | null; couponProblem: string | null; canCheckout: boolean;
  tierDiscountVnd: number; tierName: string | null; pointsToRedeem: number; pointsDiscountVnd: number;
  maxRedeemablePoints: number; pointsBalance: number;
};

export type OrderItem = { variantId: string; sku: string; productName: string; variantName: string; unitPriceVnd: number; quantity: number; lineTotalVnd: number };
export type Order = {
  id: string; number: string; status: string; paymentMethod: string;
  subtotalVnd: number; discountVnd: number; shippingFeeVnd: number; totalVnd: number; couponCode: string | null;
  shipName: string; shipPhone: string; shipAddress: string; note: string | null;
  reservedUntil: string | null; createdAt: string; items: OrderItem[];
  tierDiscountVnd: number; pointsRedeemed: number; pointsDiscountVnd: number; pointsEarned: number;
};
export type OrderRow = { id: string; number: string; status: string; paymentMethod: string; totalVnd: number; shipName: string; createdAt: string };

export type PointsEntry = { id: string; kind: string; points: number; orderId: string | null; note: string | null; createdAt: string };
export type MyLoyalty = {
  programEnabled: boolean; tierName: string | null; discountPercent: number; freeShipping: boolean; pointsMultiplierPercent: number;
  pointsBalance: number; pointValueVnd: number; lifetimeSpendVnd: number;
  nextTier: { name: string; minSpendVnd: number; remainingSpendVnd: number } | null;
  history: PointsEntry[];
};
export type PaymentMethods = { cod: boolean; online: string[] };

// ---- staff side ----
export type ProductRow = { id: string; slug: string; name: string; status: string; variantCount: number; minPriceVnd: number | null };
export type VariantDto = { id: string; sku: string; name: string; priceVnd: number; compareAtPriceVnd: number | null; weightGrams: number; isActive: boolean };
export type ProductDto = { id: string; slug: string; name: string; description: string | null; categoryId: string | null; status: string; variants: VariantDto[] };
export type CategoryDto = { id: string; parentId: string | null; name: string; slug: string; sortOrder: number; isActive: boolean };
export type StockRow = { variantId: string; sku: string; productName: string; variantName: string; onHand: number; reserved: number; available: number };
export type Coupon = {
  id: string; code: string; kind: string; value: number; minSubtotalVnd: number; maxDiscountVnd: number | null;
  usageLimit: number | null; usedCount: number; startsAt: string | null; endsAt: string | null; isActive: boolean;
};
/** A change a staff member proposed. `payload` is the body the direct edit would send; `snapshot` holds the values it replaces. */
export type ChangeRow = {
  id: string; kind: string; targetId: string | null; parentId: string | null; title: string;
  payload: Record<string, unknown>; snapshot: Record<string, unknown> | null; reason: string | null;
  status: "pending" | "approved" | "rejected" | "cancelled"; requestedBy: string; requestedAt: string;
  decidedBy: string | null; decidedAt: string | null; decisionNote: string | null;
};
export type StoreSettings = { shippingFlatFeeVnd: number; freeShippingThresholdVnd: number | null; reservationMinutes: number; codHoldHours: number };
export type LoyaltyConfig = { isEnabled: boolean; earnVndPerPoint: number; pointValueVnd: number; maxRedeemPercent: number };
export type Tier = { id: string; name: string; minSpendVnd: number; discountPercent: number; freeShipping: boolean; pointsMultiplierPercent: number };
export type LoyaltyCustomer = { accountId: string; fullName: string; phone: string | null; tierName: string | null; pointsBalance: number; lifetimeSpendVnd: number };
export type Gateway = { provider: string; merchantCode: string; isSandbox: boolean; isActive: boolean; hasSecret: boolean; updatedAt: string };
export type Payment = {
  id: string; orderId: string; provider: string; status: string; amountVnd: number; refundedVnd: number; txnRef: string;
  providerTransactionId: string | null; providerCode: string | null; needsAttention: boolean; note: string | null; createdAt: string; paidAt: string | null;
};
export type Refund = {
  id: string; paymentId: string; orderId: string; amountVnd: number; reason: string; status: string; requestedBy: string;
  reviewedBy: string | null; reviewNote: string | null; providerRefundId: string | null; errorMessage: string | null; createdAt: string; completedAt: string | null;
};
export type CodSummary = { collectedVnd: number; collectedOrders: number; toCollectVnd: number; toCollectOrders: number };
export type Ledger = { receivedVnd: number; refundedVnd: number; netVnd: number; byProvider: { provider: string; receivedVnd: number; refundedVnd: number }[] };
export type StaffMember = {
  membershipId: string; userId: string; email: string; phone: string | null; status: string; role: { id: string; name: string; isSystem: boolean };
  /** Last successful sign-in to this store, last audited action of any kind, and audited actions this week (sign-ins not counted). */
  lastSignInAt: string | null; lastActiveAt: string | null; actionsLast7Days: number;
};
export type RoleRow = { id: string; name: string; isSystem: boolean; permissions: string[]; members: number };
export type AdminTenant = { id: string; slug: string; name: string; status: string; createdAt: string; legalName: string | null; taxCode: string | null };
export type TenantMe = {
  id: string; slug: string; name: string; status: string; createdAt: string;
  companyProfile: { businessType: string; legalName: string; brandName: string | null; taxCode: string; version: number } | null;
};

// ---- assistant ----
export type ChatMsg = { id: string; role: "customer" | "assistant" | "staff"; text: string; createdAt: string };
export type ChatReply = { conversationId: string; secret: string | null; status: string; reply: string | null };
export type ChatThread = { conversationId: string; status: string; messages: ChatMsg[] };
/** The signed-in customer's latest open conversation, or null: lets the chat reopen where it was left, also on another device. */
export type ChatLatest = { thread: ChatThread | null };
/** The signed-in customer's conversations with the team (the "Staff" tab), oldest first. */
export type ChatStaffHistory = { conversations: ChatThread[] };
export type ChatPublicStatus = { assistantName: string; allowAnonymous: boolean; storeName?: string | null };
export type AiConfig = { assistantName: string; instructions: string | null; allowAnonymous: boolean; providerConfigured: boolean };
export type ConversationRow = { id: string; status: string; customerName: string | null; handoffReason: string | null; lastMessageAt: string; preview: string };

// ---- Reports and audit ----
export type DailyPoint = { date: string; orders: number; revenueVnd: number };
export type SalesReport = {
  from: string; to: string; orders: number; revenueVnd: number; averageOrderVnd: number; newCustomers: number;
  daily: DailyPoint[];
  byStatus: { status: string; count: number }[];
  topProducts: { name: string; quantity: number; revenueVnd: number }[];
  byMethod: { method: string; orders: number; revenueVnd: number }[];
};
export type CustomerReport = {
  totalCustomers: number; pointsOutstanding: number;
  tiers: { tier: string; customers: number }[];
  top: { accountId: string; fullName: string; tierName: string | null; lifetimeSpendVnd: number; pointsBalance: number }[];
};
export type AuditRow = { id: string; action: string; actor: string | null; detail: string; createdAt: string; actorId?: string | null };

export type Branch = { id: string; name: string; address: string | null; phone: string | null; isActive: boolean; warehouses: number };
export type Warehouse = { id: string; name: string; isDefault: boolean; isActive: boolean; branchId: string | null; branchName: string | null; onHand: number; reserved: number };
export type ImportResult = { applied: boolean; productsCreated: number; variantsCreated: number; variantsUpdated: number; errors: { row: number; message: string }[];
  /** Products that were saved but will not be listed on the marketplace (no valid platform category). */
  warnings?: { row: number; message: string }[] | null };
export type PlatformCategoryDto = { slug: string; name: string; group: string; order: number };

// ---- plans, billing, KYB ----
export type PlanQuotas = { products: number; staff: number; aiTokensPerMonth: number; loyaltyTiers: number };
export type PlanRow = { id: string; code: string; name: string; priceVnd: number; quotas: PlanQuotas };
export type BillingView = {
  subscription: { planCode: string; planName: string; status: string; periodEnd: string; daysLeft: number; expired: boolean } | null;
  quotas: PlanQuotas | null;
  usage: { products: number; staff: number };
  invoices: { id: string; planName: string; amountVnd: number; status: string; createdAt: string; dueAt: string; paidAt: string | null }[];
};
export type AdminInvoice = { id: string; tenantId: string; storeName: string; planName: string; amountVnd: number; status: string; createdAt: string; paidAt: string | null };
export type KybDoc = { id: string; docType: string; fileName: string; contentType: string; sizeBytes: number; status: string; reviewNote: string | null; createdAt: string };

// ---- marketplace front page ----
/** A marketplace product with who sells it: brand, registered business name, orders the store has delivered, and a short description. */
export type MarketCard = ProductCard & {
  storeSlug: string; storeName: string; snippet?: string | null; brand?: string | null; legalName?: string | null; storeOrdersSold?: number;
};
export type MarketStore = { slug: string; name: string; ordersSold?: number };

// ---- reviews ----
export type ReviewMedia = { id: string; kind: "image" | "video" };
export type Review = {
  id: string; rating: number; comment: string | null; author: string; variant: string | null; createdAt: string;
  media: ReviewMedia[]; replyText: string | null; repliedAt: string | null;
};
export type ReviewSummary = { average: number; count: number; histogram: number[] };
export type ReviewList = { summary: ReviewSummary; items: Review[]; page: number; pageSize: number; total: number };
export type ReviewableItem = { orderItemId: string; orderNumber: string; variantName: string; deliveredAt: string };
export type MyReviewState = { reviewable: ReviewableItem[]; mine: Review[] };
/** Public facts about a store (also what GET /store/{slug} returns). */
export type StoreProfile = { slug: string; name: string; brand: string | null; legalName: string | null; ordersSold: number; rating: number; reviewCount: number };
export type StaffReview = {
  id: string; productName: string; productSlug: string; customer: string; rating: number; comment: string | null; variant: string | null;
  createdAt: string; status: "visible" | "hidden"; media: ReviewMedia[]; replyText: string | null; repliedAt: string | null;
};
export type ChatCards = { store: StoreProfile; items: ProductCard[] };
export type ShopperSession = { accessToken: string; refreshToken: string; fullName: string };
export type ShopperProfile = { email: string; fullName: string; phone: string | null; emailVerified: boolean; lastShipping: { name: string; phone: string; address: string } | null };
export type ProductImageRow = { id: string; sortOrder: number };

// ---- delivery times and complaints ----
export type DeliveryZone = { id: string; name: string; keywords: string; minDays: number; maxDays: number; sortOrder: number; isActive: boolean };
export type DeliveryConfig = { cutoffHour: number | null; window: string | null; zones: DeliveryZone[] };
export type DeliveryEstimate = {
  configured: boolean; serviceable: boolean; zone: string | null; minDays: number | null; maxDays: number | null;
  earliest: string | null; latest: string | null; afterCutoff: boolean; cutoffHour: number | null; window: string | null;
};
export type ComplaintRow = { id: string; number: string; orderNumber: string | null; kind: string; status: string; customer: string; phone: string | null; createdAt: string };
export type Complaint = {
  id: string; number: string; orderNumber: string | null; kind: string; desired: string; description: string;
  status: string; staffNote: string | null; createdAt: string; updatedAt: string;
};
export type ComplaintDetail = { complaint: Complaint; customer: string; phone: string | null; conversationId: string | null; orderId: string | null };

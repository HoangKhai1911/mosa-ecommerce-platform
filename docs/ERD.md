# ERD (mã nguồn Mermaid)

Dán từng khối vào https://mermaid.live (xuất PNG/SVG) hoặc dùng plugin Mermaid của VS Code, GitHub, Notion.
Nhóm 1 đã có trong `apps/api/prisma/schema.prisma`. Nhóm 2 và 3 là thiết kế, sẽ hiện thực ở GĐ2, GĐ2B, GĐ2C, GĐ4.
Quy ước: mọi bảng nghiệp vụ có `tenant_id` và được bảo vệ bằng RLS; số tiền là số nguyên VND (bigint).

## Nhóm 1. Danh tính, đa tenant, thẩm định doanh nghiệp, thuê bao

```mermaid
erDiagram
  USERS ||--o{ MEMBERSHIPS : has
  TENANTS ||--o{ MEMBERSHIPS : has
  ROLES ||--o{ MEMBERSHIPS : assigned
  TENANTS ||--o{ ROLES : defines
  ROLES ||--o{ ROLE_PERMISSIONS : grants
  PERMISSIONS ||--o{ ROLE_PERMISSIONS : in
  TENANTS ||--|| COMPANY_PROFILES : owns
  COMPANY_PROFILES ||--o{ KYB_DOCUMENTS : attaches
  PLANS ||--o{ SUBSCRIPTIONS : priced
  TENANTS ||--o{ SUBSCRIPTIONS : subscribes
  SUBSCRIPTIONS ||--o{ INVOICES : bills
  TENANTS ||--o{ SUPPORT_ACCESS_GRANTS : grants
  TENANTS ||--o{ AUDIT_LOGS : records
  USERS { uuid id PK
    string email UK
    string phone
    string user_type
    string password_hash
    bool totp_enabled }
  TENANTS { uuid id PK
    string slug UK
    string name
    string status
    uuid plan_id FK
    timestamp approved_at }
  MEMBERSHIPS { uuid id PK
    uuid user_id FK
    uuid tenant_id FK
    uuid role_id FK
    string status }
  ROLES { uuid id PK
    uuid tenant_id FK
    string name
    bool is_system }
  PERMISSIONS { string code PK
    string description }
  ROLE_PERMISSIONS { uuid role_id FK
    uuid tenant_id FK
    string permission_code FK }
  COMPANY_PROFILES { uuid id PK
    uuid tenant_id FK
    string business_type
    string legal_name
    string tax_code UK
    string rep_name
    text bank_account_enc
    int version }
  KYB_DOCUMENTS { uuid id PK
    uuid tenant_id FK
    uuid profile_id FK
    string doc_type
    string storage_key
    string status }
  PLANS { uuid id PK
    string code UK
    bigint price_vnd
    jsonb quotas }
  SUBSCRIPTIONS { uuid id PK
    uuid tenant_id FK
    uuid plan_id FK
    string status
    timestamp period_end }
  INVOICES { uuid id PK
    uuid tenant_id FK
    uuid subscription_id FK
    bigint amount_vnd
    string status
    timestamp due_at }
  SUPPORT_ACCESS_GRANTS { uuid id PK
    uuid tenant_id FK
    uuid admin_id FK
    timestamp expires_at
    timestamp revoked_at }
  AUDIT_LOGS { uuid id PK
    uuid tenant_id
    uuid actor_id
    string action
    jsonb detail
    timestamp created_at }
```

## Nhóm 2. Thương mại, thanh toán, sổ cái, hoàn tiền, đổi trả

```mermaid
erDiagram
  PRODUCTS ||--o{ VARIANTS : has
  VARIANTS ||--o{ INVENTORY : stocked
  WAREHOUSES ||--o{ INVENTORY : holds
  USERS ||--o{ ORDERS : places
  ORDERS ||--o{ ORDER_ITEMS : contains
  VARIANTS ||--o{ ORDER_ITEMS : sold
  ORDERS ||--o{ PAYMENTS : paid_by
  PAYMENTS ||--o{ LEDGER_ENTRIES : posts
  ORDERS ||--o{ REFUND_REQUESTS : refunds
  PAYMENTS ||--o{ REFUND_REQUESTS : from
  ORDERS ||--o{ RETURN_REQUESTS : returns
  RETURN_REQUESTS ||--o| REFUND_REQUESTS : triggers
  PRODUCTS { uuid id PK
    uuid tenant_id FK
    string name
    string status
    bigint floor_price_vnd }
  VARIANTS { uuid id PK
    uuid product_id FK
    string sku UK
    bigint price_vnd }
  WAREHOUSES { uuid id PK
    uuid tenant_id FK
    string name }
  INVENTORY { uuid variant_id FK
    uuid warehouse_id FK
    int on_hand
    int reserved }
  ORDERS { uuid id PK
    uuid tenant_id FK
    uuid customer_id FK
    string status
    bigint total_vnd
    timestamp reserved_until }
  ORDER_ITEMS { uuid id PK
    uuid order_id FK
    uuid variant_id FK
    int qty
    bigint unit_price_vnd }
  PAYMENTS { uuid id PK
    uuid tenant_id FK
    uuid order_id FK
    string provider
    string status
    bigint amount_vnd
    string idempotency_key UK
    jsonb raw_payload }
  LEDGER_ENTRIES { uuid id PK
    uuid tenant_id FK
    uuid payment_id FK
    string entry_type
    bigint amount_vnd
    string gateway_ref
    timestamp created_at }
  REFUND_REQUESTS { uuid id PK
    uuid tenant_id FK
    uuid order_id FK
    uuid payment_id FK
    string source
    bigint amount_vnd
    string status
    uuid requested_by FK
    uuid approved_by FK }
  RETURN_REQUESTS { uuid id PK
    uuid tenant_id FK
    uuid order_id FK
    string reason
    string status }
```

## Nhóm 3. Khách hàng thân thiết (VIP) và trợ lý AI

```mermaid
erDiagram
  LOYALTY_PROGRAMS ||--o{ LOYALTY_TIERS : defines
  LOYALTY_TIERS ||--o{ CUSTOMER_MEMBERSHIPS : ranks
  USERS ||--o{ CUSTOMER_MEMBERSHIPS : joins
  CUSTOMER_MEMBERSHIPS ||--o{ TIER_HISTORY : logs
  USERS ||--o{ POINTS_LEDGER : earns
  ORDERS ||--o{ POINTS_LEDGER : references
  ORDERS ||--o| ORDER_BENEFIT_SNAPSHOTS : snapshots
  USERS ||--o{ CONVERSATIONS : opens
  CONVERSATIONS ||--o{ MESSAGES : has
  KB_DOCUMENTS ||--o{ KB_CHUNKS : split_into
  CONVERSATIONS ||--o{ AI_TOOL_CALLS : triggers
  LOYALTY_PROGRAMS { uuid id PK
    uuid tenant_id FK
    bool enabled
    string point_name }
  LOYALTY_TIERS { uuid id PK
    uuid program_id FK
    string name
    int rank
    bigint min_spend_vnd
    jsonb benefits }
  CUSTOMER_MEMBERSHIPS { uuid id PK
    uuid tenant_id FK
    uuid customer_id FK
    uuid tier_id FK
    string source
    timestamp tier_expires_at }
  TIER_HISTORY { uuid id PK
    uuid membership_id FK
    uuid from_tier_id
    uuid to_tier_id
    string reason }
  POINTS_LEDGER { uuid id PK
    uuid tenant_id FK
    uuid customer_id FK
    string entry_type
    int points
    uuid order_id FK
    string idempotency_key UK
    timestamp expires_at }
  ORDER_BENEFIT_SNAPSHOTS { uuid order_id PK
    uuid tier_id
    jsonb applied_benefits }
  CONVERSATIONS { uuid id PK
    uuid tenant_id FK
    uuid customer_id FK
    string status
    int priority
    uuid assigned_staff_id FK }
  MESSAGES { uuid id PK
    uuid conversation_id FK
    string sender_type
    text content
    int rating
    timestamp created_at }
  AI_TOOL_CALLS { uuid id PK
    uuid conversation_id FK
    string tool_name
    jsonb args
    string result_status }
  KB_DOCUMENTS { uuid id PK
    uuid tenant_id FK
    string source_type
    string status }
  KB_CHUNKS { uuid id PK
    uuid document_id FK
    uuid tenant_id FK
    text content
    vector embedding }
```

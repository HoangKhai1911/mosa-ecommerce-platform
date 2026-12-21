# ERD: phase 2 (commerce core)

All tables carry `tenant_id` and are protected by Row-Level Security. Money is whole VND (`bigint`).
`tenant_id` is a plain RLS key column (no foreign key to `tenants`), and every foreign key below is `NO ACTION`, so SQL Server never sees multiple cascade paths.

```mermaid
erDiagram
    CATEGORIES ||--o{ CATEGORIES : "parent"
    CATEGORIES ||--o{ PRODUCTS : contains
    PRODUCTS ||--|{ VARIANTS : has
    VARIANTS ||--o{ INVENTORY_LEVELS : "stock in"
    WAREHOUSES ||--o{ INVENTORY_LEVELS : holds
    VARIANTS ||--o{ CART_ITEMS : "added as"
    USERS ||--o{ CUSTOMER_ACCOUNTS : "is customer of store"
    CUSTOMER_ACCOUNTS ||--o{ CART_ITEMS : owns
    CUSTOMER_ACCOUNTS ||--o{ ORDERS : places
    COUPONS ||--o{ ORDERS : "applied to"
    ORDERS ||--|{ ORDER_ITEMS : contains
    VARIANTS ||--o{ ORDER_ITEMS : "sold as (snapshot)"

    INVENTORY_LEVELS {
        guid variant_id
        guid warehouse_id
        int on_hand "CHECK reserved between 0 and on_hand"
        int reserved
    }
    STOCK_MOVEMENTS {
        guid variant_id
        string kind "Adjust, Reserve, Release, Ship"
        int quantity
        guid order_id "nullable, no FK"
    }
    ORDERS {
        string number "unique per tenant"
        string status "Pending, Paid, Packed, Shipped, Delivered, Cancelled, Refunded"
        string payment_method "Cod, Online"
        bigint total_vnd
        datetime reserved_until "stock hold deadline"
    }
    STORE_SETTINGS {
        bigint shipping_flat_fee_vnd
        bigint free_shipping_threshold_vnd
        int cod_hold_hours
    }
```

Product reviews (batch 30), both tables carry `tenant_id` and the row-level security policy:
```mermaid
erDiagram
    PRODUCT_REVIEWS ||--o{ REVIEW_MEDIA : has
    ORDER_ITEMS ||--o| PRODUCT_REVIEWS : "reviewed once"
    PRODUCT_REVIEWS {
        guid order_item_id "unique: one review per order line"
        guid product_id
        guid customer_account_id
        int rating "CHECK 1..5"
        string comment "max 2000"
        string status "Visible, Hidden"
        string reply_text "public answer of the store"
    }
    REVIEW_MEDIA {
        string kind "Image, Video"
        string file_key "server generated"
        string content_type "read from the bytes"
        int duration_ms "video only, at most 15.5 s"
        int sort_order
    }
```

Key constraints: unique `(tenant_id, slug)` on categories/products, `(tenant_id, sku)` on variants, `(tenant_id, code)` on coupons,
`(tenant_id, number)` on orders, `(variant_id, warehouse_id)` on inventory, one default warehouse per tenant (filtered unique index), `order_item_id` on product reviews.

## Stock reservation (anti-oversell)
```mermaid
sequenceDiagram
    participant C as Customer
    participant API as Checkout (1 transaction)
    participant DB as inventory_levels
    C->>API: POST /checkout
    API->>DB: UPDATE reserved += q WHERE on_hand - reserved >= q
    alt 1 row updated
        API->>API: insert order + items, clear cart, commit
        API-->>C: 200 order (Pending, reserved_until = now + hold)
    else 0 rows
        API-->>C: 409 not enough stock (everything rolled back)
    end
    Note over DB: Cancel / expiry: reserved -= q. Ship: on_hand -= q and reserved -= q
```

Change requests (batch 31), carries `tenant_id` and the row-level security policy:

| Table | Columns | Notes |
|---|---|---|
| `change_requests` | `id`, `tenant_id`, `kind`, `target_id?`, `parent_id?`, `title`, `payload` (JSON), `snapshot` (JSON?), `reason?`, `status` (`Pending`/`Approved`/`Rejected`/`Cancelled`), `requested_by`, `requested_at`, `decided_by?`, `decided_at?`, `decision_note?` | One row per proposal. Indexes on (`tenant_id`, `status`, `requested_at`) and (`tenant_id`, `requested_by`, `requested_at`). `requested_by` and `decided_by` are user ids without a foreign key, so removing a team member never loses the history |

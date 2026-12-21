-- Batch 30: product reviews (star rating, comment, up to 6 photos or one video of at most 15 seconds).
-- Run once in SSMS against your database (LVTN), then run `dotnet run --project src/Ecom.Api -- setup` once so the
-- two new tables get their row-level-security policy. Safe to re-run. A fresh database does not need this script.
-- Do not skip the setup step: until it runs, product_reviews and review_media have NO row-level security and one
-- store's reviews show up in another store's dashboard. Run docs/check-rls.sql afterwards: it must return no rows.

IF OBJECT_ID('dbo.product_reviews', 'U') IS NULL
CREATE TABLE dbo.product_reviews (
    id uniqueidentifier NOT NULL CONSTRAINT PK_product_reviews PRIMARY KEY,
    tenant_id uniqueidentifier NOT NULL,
    product_id uniqueidentifier NOT NULL,
    order_item_id uniqueidentifier NOT NULL,
    customer_account_id uniqueidentifier NOT NULL,
    rating int NOT NULL,
    comment nvarchar(2000) NULL,
    status nvarchar(12) NOT NULL,
    reply_text nvarchar(1000) NULL,
    replied_at datetime2 NULL,
    replied_by uniqueidentifier NULL,
    created_at datetime2 NOT NULL,
    CONSTRAINT ck_review_rating CHECK ([rating] BETWEEN 1 AND 5)
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_product_reviews_order_item_id')
    CREATE UNIQUE INDEX IX_product_reviews_order_item_id ON dbo.product_reviews (order_item_id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_product_reviews_product_id_status_created_at')
    CREATE INDEX IX_product_reviews_product_id_status_created_at ON dbo.product_reviews (product_id, status, created_at);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_product_reviews_tenant_id_created_at')
    CREATE INDEX IX_product_reviews_tenant_id_created_at ON dbo.product_reviews (tenant_id, created_at);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_product_reviews_customer_account_id')
    CREATE INDEX IX_product_reviews_customer_account_id ON dbo.product_reviews (customer_account_id);

IF OBJECT_ID('dbo.review_media', 'U') IS NULL
CREATE TABLE dbo.review_media (
    id uniqueidentifier NOT NULL CONSTRAINT PK_review_media PRIMARY KEY,
    tenant_id uniqueidentifier NOT NULL,
    review_id uniqueidentifier NOT NULL,
    kind nvarchar(10) NOT NULL,
    file_key nvarchar(200) NOT NULL,
    content_type nvarchar(60) NOT NULL,
    size_bytes int NOT NULL,
    duration_ms int NULL,
    sort_order int NOT NULL,
    created_at datetime2 NOT NULL
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_review_media_review_id')
    CREATE INDEX IX_review_media_review_id ON dbo.review_media (review_id);
GO

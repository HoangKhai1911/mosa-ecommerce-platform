-- Batch 14: product images. Run in SSMS against LVTN, then run `dotnet run --project src/Ecom.Api -- setup` once to add the row-level-security policy for the new table.
IF OBJECT_ID(N'dbo.product_images') IS NULL
CREATE TABLE dbo.product_images (
    id           uniqueidentifier NOT NULL PRIMARY KEY,
    tenant_id    uniqueidentifier NOT NULL,
    product_id   uniqueidentifier NOT NULL,
    file_key     nvarchar(200)    NOT NULL,
    content_type nvarchar(60)     NOT NULL,
    size_bytes   int              NOT NULL,
    sort_order   int              NOT NULL,
    created_at   datetime2        NOT NULL
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_product_images_product_id')
    CREATE INDEX IX_product_images_product_id ON dbo.product_images(product_id);

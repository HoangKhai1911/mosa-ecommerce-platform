-- Batch 29: delivery zones, delivery cut-off and complaints.
-- Run once in SSMS against your database (LVTN), then run `dotnet run --project src/Ecom.Api -- setup` once so the
-- two new tables get their row-level-security policy. Safe to re-run. A fresh database does not need this script.

IF COL_LENGTH('dbo.store_settings', 'delivery_cutoff_hour') IS NULL
    ALTER TABLE dbo.store_settings ADD delivery_cutoff_hour int NULL;
IF COL_LENGTH('dbo.store_settings', 'delivery_window') IS NULL
    ALTER TABLE dbo.store_settings ADD delivery_window nvarchar(200) NULL;
GO

IF OBJECT_ID('dbo.delivery_zones', 'U') IS NULL
CREATE TABLE dbo.delivery_zones (
    id uniqueidentifier NOT NULL CONSTRAINT PK_delivery_zones PRIMARY KEY,
    tenant_id uniqueidentifier NOT NULL,
    name nvarchar(80) NOT NULL,
    keywords nvarchar(500) NOT NULL,
    min_days int NOT NULL,
    max_days int NOT NULL,
    sort_order int NOT NULL,
    is_active bit NOT NULL
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_delivery_zones_tenant_id_sort_order')
    CREATE INDEX IX_delivery_zones_tenant_id_sort_order ON dbo.delivery_zones (tenant_id, sort_order);

IF OBJECT_ID('dbo.complaints', 'U') IS NULL
CREATE TABLE dbo.complaints (
    id uniqueidentifier NOT NULL CONSTRAINT PK_complaints PRIMARY KEY,
    tenant_id uniqueidentifier NOT NULL,
    number nvarchar(24) NOT NULL,
    customer_account_id uniqueidentifier NOT NULL,
    order_id uniqueidentifier NULL,
    order_number nvarchar(30) NULL,
    conversation_id uniqueidentifier NULL,
    kind nvarchar(20) NOT NULL,
    desired nvarchar(20) NOT NULL,
    description nvarchar(1500) NOT NULL,
    status nvarchar(20) NOT NULL,
    staff_note nvarchar(1000) NULL,
    handled_by uniqueidentifier NULL,
    created_at datetime2 NOT NULL,
    updated_at datetime2 NOT NULL,
    resolved_at datetime2 NULL
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_complaints_tenant_id_number')
    CREATE UNIQUE INDEX IX_complaints_tenant_id_number ON dbo.complaints (tenant_id, number);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_complaints_tenant_id_status_created_at')
    CREATE INDEX IX_complaints_tenant_id_status_created_at ON dbo.complaints (tenant_id, status, created_at);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_complaints_customer_account_id_created_at')
    CREATE INDEX IX_complaints_customer_account_id_created_at ON dbo.complaints (customer_account_id, created_at);
GO

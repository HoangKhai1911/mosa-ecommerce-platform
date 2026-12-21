-- Phase 2C schema upgrade for a database created by phase 2 / 2B (EnsureCreated cannot add tables or columns later).
-- Run once in SSMS against your database (for example LVTN) with an owner / Windows-auth login, then run:
--     dotnet run --project src/Ecom.Api -- setup
-- `setup` re-creates the Row-Level Security policy so that the three new tables are protected too.
-- Safe to re-run. Your existing data is kept. (A fresh database does not need this script.)

-- 1. New columns -------------------------------------------------------------------------------------------------------
IF COL_LENGTH('dbo.customer_accounts', 'lifetime_spend_vnd') IS NULL
    ALTER TABLE dbo.customer_accounts ADD lifetime_spend_vnd bigint NOT NULL CONSTRAINT df_ca_spend DEFAULT 0;
IF COL_LENGTH('dbo.customer_accounts', 'points_balance') IS NULL
    ALTER TABLE dbo.customer_accounts ADD points_balance bigint NOT NULL CONSTRAINT df_ca_points DEFAULT 0;
IF COL_LENGTH('dbo.customer_accounts', 'tier_id') IS NULL
    ALTER TABLE dbo.customer_accounts ADD tier_id uniqueidentifier NULL;

IF COL_LENGTH('dbo.orders', 'tier_discount_vnd') IS NULL
    ALTER TABLE dbo.orders ADD tier_discount_vnd bigint NOT NULL CONSTRAINT df_o_tier DEFAULT 0;
IF COL_LENGTH('dbo.orders', 'points_redeemed') IS NULL
    ALTER TABLE dbo.orders ADD points_redeemed bigint NOT NULL CONSTRAINT df_o_pred DEFAULT 0;
IF COL_LENGTH('dbo.orders', 'points_discount_vnd') IS NULL
    ALTER TABLE dbo.orders ADD points_discount_vnd bigint NOT NULL CONSTRAINT df_o_pdisc DEFAULT 0;
IF COL_LENGTH('dbo.orders', 'points_earned') IS NULL
    ALTER TABLE dbo.orders ADD points_earned bigint NOT NULL CONSTRAINT df_o_pearn DEFAULT 0;
GO

-- 2. New tables --------------------------------------------------------------------------------------------------------
IF OBJECT_ID('dbo.loyalty_configs', 'U') IS NULL
CREATE TABLE dbo.loyalty_configs (
    id uniqueidentifier NOT NULL CONSTRAINT PK_loyalty_configs PRIMARY KEY,
    tenant_id uniqueidentifier NOT NULL,
    is_enabled bit NOT NULL,
    earn_vnd_per_point bigint NOT NULL,
    point_value_vnd bigint NOT NULL,
    max_redeem_percent int NOT NULL
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_loyalty_configs_tenant_id')
    CREATE UNIQUE INDEX IX_loyalty_configs_tenant_id ON dbo.loyalty_configs (tenant_id);

IF OBJECT_ID('dbo.vip_tiers', 'U') IS NULL
CREATE TABLE dbo.vip_tiers (
    id uniqueidentifier NOT NULL CONSTRAINT PK_vip_tiers PRIMARY KEY,
    tenant_id uniqueidentifier NOT NULL,
    name nvarchar(60) NOT NULL,
    min_spend_vnd bigint NOT NULL,
    discount_percent int NOT NULL,
    free_shipping bit NOT NULL,
    points_multiplier_percent int NOT NULL,
    created_at datetime2 NOT NULL,
    CONSTRAINT ck_vip_tier_values CHECK ([min_spend_vnd] >= 0 AND [discount_percent] BETWEEN 0 AND 30 AND [points_multiplier_percent] BETWEEN 100 AND 500)
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_vip_tiers_tenant_id_name')
    CREATE UNIQUE INDEX IX_vip_tiers_tenant_id_name ON dbo.vip_tiers (tenant_id, name);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_vip_tiers_tenant_id_min_spend_vnd')
    CREATE UNIQUE INDEX IX_vip_tiers_tenant_id_min_spend_vnd ON dbo.vip_tiers (tenant_id, min_spend_vnd);

IF OBJECT_ID('dbo.points_entries', 'U') IS NULL
CREATE TABLE dbo.points_entries (
    id uniqueidentifier NOT NULL CONSTRAINT PK_points_entries PRIMARY KEY,
    tenant_id uniqueidentifier NOT NULL,
    customer_account_id uniqueidentifier NOT NULL,
    kind nvarchar(20) NOT NULL,
    points bigint NOT NULL,
    order_id uniqueidentifier NULL,
    actor_user_id uniqueidentifier NULL,
    note nvarchar(300) NULL,
    created_at datetime2 NOT NULL,
    CONSTRAINT FK_points_entries_customer_accounts FOREIGN KEY (customer_account_id) REFERENCES dbo.customer_accounts (id)
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_points_entries_customer_account_id_created_at')
    CREATE INDEX IX_points_entries_customer_account_id_created_at ON dbo.points_entries (customer_account_id, created_at);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'ux_points_order_kind')
    CREATE UNIQUE INDEX ux_points_order_kind ON dbo.points_entries (order_id, kind) WHERE [order_id] IS NOT NULL;
GO

-- 3. Constraints that reference the new objects --------------------------------------------------------------------------
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_customer_accounts_vip_tiers_tier_id')
    ALTER TABLE dbo.customer_accounts ADD CONSTRAINT FK_customer_accounts_vip_tiers_tier_id FOREIGN KEY (tier_id) REFERENCES dbo.vip_tiers (id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_customer_accounts_tier_id')
    CREATE INDEX IX_customer_accounts_tier_id ON dbo.customer_accounts (tier_id);
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = 'ck_customer_points')
    ALTER TABLE dbo.customer_accounts ADD CONSTRAINT ck_customer_points CHECK ([points_balance] >= 0);
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = 'ck_customer_spend')
    ALTER TABLE dbo.customer_accounts ADD CONSTRAINT ck_customer_spend CHECK ([lifetime_spend_vnd] >= 0);
GO

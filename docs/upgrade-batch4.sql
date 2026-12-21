-- Batch 4 schema upgrade (branches, warehouse status, stock transfers) for a database created earlier.
-- Run once in SSMS against your database. Safe to re-run. A fresh database does not need this script.
-- AFTER this script, run once from backend/:  dotnet run --project src/Ecom.Api -- setup
-- (`setup` re-creates the Row-Level Security policy so the new table `branches` is tenant-isolated.)

IF OBJECT_ID('dbo.branches', 'U') IS NULL
CREATE TABLE dbo.branches (
    id uniqueidentifier NOT NULL CONSTRAINT PK_branches PRIMARY KEY,
    tenant_id uniqueidentifier NOT NULL,
    name nvarchar(120) NOT NULL,
    address nvarchar(300) NULL,
    phone nvarchar(30) NULL,
    is_active bit NOT NULL,
    created_at datetime2 NOT NULL
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_branches_tenant_id_name')
    CREATE UNIQUE INDEX IX_branches_tenant_id_name ON dbo.branches (tenant_id, name);

IF COL_LENGTH('dbo.warehouses', 'is_active') IS NULL
    ALTER TABLE dbo.warehouses ADD is_active bit NOT NULL CONSTRAINT DF_warehouses_is_active DEFAULT 1;
IF COL_LENGTH('dbo.warehouses', 'branch_id') IS NULL
    ALTER TABLE dbo.warehouses ADD branch_id uniqueidentifier NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_warehouses_branches_branch_id')
    ALTER TABLE dbo.warehouses ADD CONSTRAINT FK_warehouses_branches_branch_id FOREIGN KEY (branch_id) REFERENCES dbo.branches (id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_warehouses_branch_id')
    CREATE INDEX IX_warehouses_branch_id ON dbo.warehouses (branch_id);
GO

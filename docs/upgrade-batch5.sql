-- Batch 5 schema upgrade (subscription invoices and KYB document files) for a database created earlier.
-- Run once in SSMS against your database. Safe to re-run. A fresh database does not need this script.
-- No `setup` run is needed: the tables already exist and are already tenant-isolated.

IF COL_LENGTH('dbo.invoices', 'plan_id') IS NULL ALTER TABLE dbo.invoices ADD plan_id uniqueidentifier NULL;
IF COL_LENGTH('dbo.invoices', 'created_at') IS NULL ALTER TABLE dbo.invoices ADD created_at datetime2 NOT NULL CONSTRAINT DF_invoices_created_at DEFAULT SYSUTCDATETIME();
IF COL_LENGTH('dbo.invoices', 'paid_at') IS NULL ALTER TABLE dbo.invoices ADD paid_at datetime2 NULL;

IF COL_LENGTH('dbo.kyb_documents', 'file_name') IS NULL ALTER TABLE dbo.kyb_documents ADD file_name nvarchar(200) NOT NULL CONSTRAINT DF_kyb_file_name DEFAULT N'';
IF COL_LENGTH('dbo.kyb_documents', 'content_type') IS NULL ALTER TABLE dbo.kyb_documents ADD content_type nvarchar(100) NOT NULL CONSTRAINT DF_kyb_content_type DEFAULT N'';
IF COL_LENGTH('dbo.kyb_documents', 'size_bytes') IS NULL ALTER TABLE dbo.kyb_documents ADD size_bytes bigint NOT NULL CONSTRAINT DF_kyb_size_bytes DEFAULT 0;
IF COL_LENGTH('dbo.kyb_documents', 'review_note') IS NULL ALTER TABLE dbo.kyb_documents ADD review_note nvarchar(500) NULL;
GO

-- Existing stores have no plan yet: put them on the Trial plan for 30 days (no-op when the plan is missing).
-- Row-level security would hide other tenants' rows from this script, so switch it off for this session only.
EXEC sys.sp_set_session_context @key = N'bypass_rls', @value = N'on', @read_only = 0;
DECLARE @trial uniqueidentifier = (SELECT TOP 1 id FROM dbo.plans WHERE code = N'trial');
IF @trial IS NOT NULL
BEGIN
    INSERT INTO dbo.subscriptions (id, tenant_id, plan_id, status, period_end)
    SELECT NEWID(), t.id, @trial, N'Trialing', DATEADD(DAY, 30, SYSUTCDATETIME())
    FROM dbo.tenants t
    WHERE t.plan_id IS NULL AND NOT EXISTS (SELECT 1 FROM dbo.subscriptions s WHERE s.tenant_id = t.id);
    UPDATE dbo.tenants SET plan_id = @trial WHERE plan_id IS NULL;
END
GO

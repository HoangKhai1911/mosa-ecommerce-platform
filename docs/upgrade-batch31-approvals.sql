-- Batch 31: staff propose, the store owner approves, and the owner can see what every team member did.
--  1. new table change_requests (the proposals), plus an index on audit_logs (tenant, actor, time) for the per-person history;
--  2. three new permission codes (promotion.read, change.request, change.approve);
--  3. three ready-made staff roles in every existing store: "Customer support", "Sales & warehouse", "Store manager";
--  4. the Trial plan now allows 3 team accounts counting the owner (owner + 2 staff) instead of 2.
-- Run once in SSMS, as the owner login, against your database (LVTN). Safe to re-run: nothing is added twice and a role
-- you already edited is not touched. A fresh database does not need this script.
-- THEN run `dotnet run --project src/Ecom.Api -- setup` once (or start-demo.ps1 -Setup) so change_requests gets its
-- row-level-security policy, and run docs/check-rls.sql: it must return no rows. Until setup has run, one store's
-- proposals would be visible to another store.
SET XACT_ABORT ON;
EXEC sys.sp_set_session_context @key = N'bypass_rls', @value = N'on', @read_only = 0;

IF OBJECT_ID('dbo.change_requests', 'U') IS NULL
CREATE TABLE dbo.change_requests (
    id uniqueidentifier NOT NULL CONSTRAINT PK_change_requests PRIMARY KEY,
    tenant_id uniqueidentifier NOT NULL,
    kind nvarchar(30) NOT NULL,
    target_id uniqueidentifier NULL,
    parent_id uniqueidentifier NULL,
    title nvarchar(300) NOT NULL,
    payload nvarchar(max) NOT NULL,
    snapshot nvarchar(max) NULL,
    reason nvarchar(500) NULL,
    status nvarchar(12) NOT NULL,
    requested_by uniqueidentifier NOT NULL,
    requested_at datetime2 NOT NULL,
    decided_by uniqueidentifier NULL,
    decided_at datetime2 NULL,
    decision_note nvarchar(500) NULL
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_change_requests_tenant_id_status_requested_at')
    CREATE INDEX IX_change_requests_tenant_id_status_requested_at ON dbo.change_requests (tenant_id, status, requested_at);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_change_requests_tenant_id_requested_by_requested_at')
    CREATE INDEX IX_change_requests_tenant_id_requested_by_requested_at ON dbo.change_requests (tenant_id, requested_by, requested_at);

-- Per-person history ("what did this team member do") filters audit_logs by actor.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_audit_logs_tenant_id_actor_id_created_at' AND object_id = OBJECT_ID('dbo.audit_logs'))
    CREATE INDEX IX_audit_logs_tenant_id_actor_id_created_at ON dbo.audit_logs (tenant_id, actor_id, created_at);
GO

-- Permission catalogue (role_permissions has a foreign key to it).
EXEC sys.sp_set_session_context @key = N'bypass_rls', @value = N'on', @read_only = 0;
INSERT INTO dbo.permissions (code)
SELECT v.code FROM (VALUES (N'promotion.read'), (N'change.request'), (N'change.approve')) AS v(code)
WHERE NOT EXISTS (SELECT 1 FROM dbo.permissions p WHERE p.code = v.code);

-- The owner role of every store holds the new permissions too (the API also treats the owner role as holding every permission).
INSERT INTO dbo.role_permissions (role_id, tenant_id, permission_code)
SELECT r.id, r.tenant_id, v.code
FROM dbo.roles r
CROSS JOIN (VALUES (N'promotion.read'), (N'change.request'), (N'change.approve')) AS v(code)
WHERE r.is_system = 1
  AND NOT EXISTS (SELECT 1 FROM dbo.role_permissions rp WHERE rp.role_id = r.id AND rp.permission_code = v.code);

-- Ready-made staff roles. Only roles created by this run receive their permissions, so re-running never undoes an owner's edits.
DECLARE @templates TABLE (name nvarchar(60) NOT NULL, code nvarchar(100) NOT NULL);
INSERT INTO @templates (name, code) VALUES
    (N'Customer support', N'chat.reply'), (N'Customer support', N'order.read'), (N'Customer support', N'product.read'), (N'Customer support', N'loyalty.read'),
    (N'Sales & warehouse', N'order.read'), (N'Sales & warehouse', N'order.update'), (N'Sales & warehouse', N'product.read'),
    (N'Sales & warehouse', N'promotion.read'), (N'Sales & warehouse', N'change.request'),
    (N'Store manager', N'chat.reply'), (N'Store manager', N'order.read'), (N'Store manager', N'order.update'), (N'Store manager', N'product.read'),
    (N'Store manager', N'promotion.read'), (N'Store manager', N'change.request'), (N'Store manager', N'loyalty.read'),
    (N'Store manager', N'customer.segment.read'), (N'Store manager', N'report.read'), (N'Store manager', N'audit.read'),
    (N'Store manager', N'payment.read'), (N'Store manager', N'refund.request');

DECLARE @created TABLE (id uniqueidentifier NOT NULL, tenant_id uniqueidentifier NOT NULL, name nvarchar(60) NOT NULL);
INSERT INTO dbo.roles (id, tenant_id, name, is_system)
OUTPUT inserted.id, inserted.tenant_id, inserted.name INTO @created (id, tenant_id, name)
SELECT NEWID(), t.id, n.name, 0
FROM dbo.tenants t
CROSS JOIN (SELECT DISTINCT name FROM @templates) AS n
WHERE NOT EXISTS (SELECT 1 FROM dbo.roles r WHERE r.tenant_id = t.id AND r.name = n.name);

INSERT INTO dbo.role_permissions (role_id, tenant_id, permission_code)
SELECT c.id, c.tenant_id, x.code FROM @created c JOIN @templates x ON x.name = c.name;
SELECT COUNT(*) AS staff_roles_created FROM @created;

-- Optional: the demo role from the earlier test ("Nhân viên kho (demo)") can now also propose changes and view coupons.
INSERT INTO dbo.role_permissions (role_id, tenant_id, permission_code)
SELECT r.id, r.tenant_id, v.code
FROM dbo.roles r
CROSS JOIN (VALUES (N'change.request'), (N'promotion.read')) AS v(code)
WHERE r.name = N'Nhân viên kho (demo)' AND r.is_system = 0
  AND NOT EXISTS (SELECT 1 FROM dbo.role_permissions rp WHERE rp.role_id = r.id AND rp.permission_code = v.code);
SELECT @@ROWCOUNT AS demo_role_permissions_added;

-- The staff limit counts every active member INCLUDING the owner, so a limit of 2 left room for one staff account only.
-- Trial now allows 3 (owner + 2 staff). Only a Trial plan still at its old default of 2 is changed; a value set by the
-- platform admin on the Plans page is left alone.
UPDATE dbo.plans
SET quotas = JSON_MODIFY(quotas, '$.staff', 3)
WHERE code = N'trial' AND ISJSON(quotas) = 1 AND JSON_VALUE(quotas, '$.staff') = N'2';
SELECT @@ROWCOUNT AS trial_plans_raised_to_3_staff;

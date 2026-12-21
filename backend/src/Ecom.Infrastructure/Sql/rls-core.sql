-- Row-Level Security core. Run with the OWNER connection AFTER the tables exist. Safe to re-run.
-- Batches are separated by lines containing only GO.
-- Policies use SCHEMABINDING = OFF so EF Core migrations can alter tables without dropping the policy first.

IF SCHEMA_ID(N'security') IS NULL EXEC(N'CREATE SCHEMA security');
GO

IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'tenant_policy')
    DROP SECURITY POLICY security.tenant_policy;
GO

DROP FUNCTION IF EXISTS security.fn_tenant;
GO

-- A row is visible/writable when its tenant matches SESSION_CONTEXT('tenant_id') or the bypass flag is 'on'.
-- Both values are set only by TenantSessionInterceptor, never from client input.
CREATE FUNCTION security.fn_tenant(@TenantId uniqueidentifier)
RETURNS TABLE
WITH SCHEMABINDING
AS
RETURN
    SELECT 1 AS allowed
    WHERE @TenantId = TRY_CAST(CAST(SESSION_CONTEXT(N'tenant_id') AS nvarchar(36)) AS uniqueidentifier)
       OR CAST(SESSION_CONTEXT(N'bypass_rls') AS nvarchar(3)) = N'on';
GO

DECLARE @tables TABLE (t sysname, col sysname);
INSERT INTO @tables (t, col) VALUES
    (N'tenants', N'id'),
    (N'memberships', N'tenant_id'),
    (N'roles', N'tenant_id'),
    (N'role_permissions', N'tenant_id'),
    (N'company_profiles', N'tenant_id'),
    (N'kyb_documents', N'tenant_id'),
    (N'subscriptions', N'tenant_id'),
    (N'invoices', N'tenant_id'),
    (N'support_access_grants', N'tenant_id'),
    (N'audit_logs', N'tenant_id'),
    (N'invitations', N'tenant_id'),
    -- phase 2: commerce core
    (N'store_settings', N'tenant_id'),
    (N'categories', N'tenant_id'),
    (N'products', N'tenant_id'),
    (N'variants', N'tenant_id'),
    (N'warehouses', N'tenant_id'),
    (N'branches', N'tenant_id'),
    (N'product_images', N'tenant_id'),
    (N'inventory_levels', N'tenant_id'),
    (N'stock_movements', N'tenant_id'),
    (N'customer_accounts', N'tenant_id'),
    (N'cart_items', N'tenant_id'),
    (N'orders', N'tenant_id'),
    (N'order_items', N'tenant_id'),
    (N'coupons', N'tenant_id'),
    -- phase 2B: payments
    (N'payment_gateway_configs', N'tenant_id'),
    (N'payments', N'tenant_id'),
    (N'refunds', N'tenant_id'),
    (N'ledger_entries', N'tenant_id'),
    -- phase 2C: loyalty
    (N'loyalty_configs', N'tenant_id'),
    (N'vip_tiers', N'tenant_id'),
    (N'points_entries', N'tenant_id'),
    -- phase 4: assistant
    (N'ai_configs', N'tenant_id'),
    (N'chat_conversations', N'tenant_id'),
    (N'chat_messages', N'tenant_id'),
    -- batch 29: delivery and complaints
    (N'delivery_zones', N'tenant_id'),
    (N'complaints', N'tenant_id'),
    -- batch 30: product reviews
    (N'product_reviews', N'tenant_id'),
    (N'review_media', N'tenant_id'),
    -- batch 31: staff proposals the owner approves
    (N'change_requests', N'tenant_id');

DECLARE @sql nvarchar(max) = N'CREATE SECURITY POLICY security.tenant_policy ';

-- FILTER hides rows on SELECT/UPDATE/DELETE; the AFTER blocks stop inserting or moving rows into another tenant.
-- FOR XML PATH instead of STRING_AGG so this also runs at compatibility level < 140 (SQL Server 2016 / old databases).
DECLARE @list nvarchar(max) = STUFF((
    SELECT N', ' + CONCAT(
        N'ADD FILTER PREDICATE security.fn_tenant(', col, N') ON dbo.', t, N', ',
        N'ADD BLOCK PREDICATE security.fn_tenant(', col, N') ON dbo.', t, N' AFTER INSERT, ',
        N'ADD BLOCK PREDICATE security.fn_tenant(', col, N') ON dbo.', t, N' AFTER UPDATE')
    FROM @tables
    FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'), 1, 2, N'');

SET @sql = @sql + @list + N' WITH (STATE = ON, SCHEMABINDING = OFF);';
EXEC sys.sp_executesql @sql;
GO

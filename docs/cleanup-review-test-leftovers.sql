-- Removes what an interrupted run of Integration/ReviewsTests leaves behind: stores named "Cửa hàng Thử" whose slug is
-- "r" + 10 hex characters (with their product, orders and shoppers) and the test shoppers rev-...@example.test.
-- Run in SSMS, as the owner login, against the database that ECOM_TEST_APP_CS points to. Safe to re-run.
-- It touches nothing else: a real store would need that exact name AND that slug shape.
SET XACT_ABORT ON;
EXEC sys.sp_set_session_context @key = N'bypass_rls', @value = N'on', @read_only = 0;

DECLARE @t TABLE (id uniqueidentifier PRIMARY KEY);
INSERT @t SELECT id FROM dbo.tenants
WHERE name = N'Cửa hàng Thử' AND slug LIKE N'r[0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f]';
SELECT COUNT(*) AS leftover_stores FROM @t;

BEGIN TRAN;
DELETE FROM dbo.review_media     WHERE tenant_id IN (SELECT id FROM @t);
DELETE FROM dbo.product_reviews  WHERE tenant_id IN (SELECT id FROM @t);
DELETE FROM dbo.order_items      WHERE tenant_id IN (SELECT id FROM @t);
DELETE FROM dbo.orders           WHERE tenant_id IN (SELECT id FROM @t);
DELETE FROM dbo.variants         WHERE tenant_id IN (SELECT id FROM @t);
DELETE FROM dbo.products         WHERE tenant_id IN (SELECT id FROM @t);
DELETE FROM dbo.categories       WHERE tenant_id IN (SELECT id FROM @t);
DELETE FROM dbo.customer_accounts WHERE tenant_id IN (SELECT id FROM @t);
DELETE FROM dbo.company_profiles WHERE tenant_id IN (SELECT id FROM @t);
DELETE FROM dbo.tenants          WHERE id IN (SELECT id FROM @t);
DELETE FROM dbo.users            WHERE email LIKE N'rev-%@example.test';
COMMIT;

SELECT (SELECT COUNT(*) FROM dbo.tenants WHERE name = N'Cửa hàng Thử') AS stores_left,
       (SELECT COUNT(*) FROM dbo.company_profiles WHERE tax_code = N'0123456789') AS profiles_with_old_tax_code,
       (SELECT COUNT(*) FROM dbo.users WHERE email LIKE N'rev-%@example.test') AS test_users_left;

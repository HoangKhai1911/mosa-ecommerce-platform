-- The assistant (MOSA AI) is now on in every store: a store can no longer switch it off. It can still choose the assistant's name,
-- add its own guidance and decide whether visitors must sign in. The column ai_configs.is_enabled is therefore dropped.
-- Run once in SSMS, as the owner login, against your database, with the application STOPPED, then start the new build.
-- Safe to re-run. Stores without a row in ai_configs keep working: they use the defaults (name "MOSA AI", guests allowed).
-- Not needed on a database created by the new build (the set-up step already has no such column).
SET XACT_ABORT ON;
EXEC sys.sp_set_session_context @key = N'bypass_rls', @value = N'on', @read_only = 0;

-- Before: how many stores had the assistant switched off.
IF COL_LENGTH('dbo.ai_configs', 'is_enabled') IS NOT NULL
    SELECT SUM(CASE WHEN is_enabled = 1 THEN 1 ELSE 0 END) AS stores_with_assistant_on,
           SUM(CASE WHEN is_enabled = 0 THEN 1 ELSE 0 END) AS stores_that_had_it_off
    FROM dbo.ai_configs;

BEGIN TRAN;
-- A default constraint (if one was ever added) must go before the column.
DECLARE @df sysname = (SELECT dc.name FROM sys.default_constraints dc
                       JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
                       WHERE dc.parent_object_id = OBJECT_ID('dbo.ai_configs') AND c.name = 'is_enabled');
IF @df IS NOT NULL EXEC (N'ALTER TABLE dbo.ai_configs DROP CONSTRAINT ' + @df);
IF COL_LENGTH('dbo.ai_configs', 'is_enabled') IS NOT NULL ALTER TABLE dbo.ai_configs DROP COLUMN is_enabled;
COMMIT;

-- After: the settings that remain (a store with allow_anonymous = 0 still asks visitors to sign in).
SELECT t.slug, c.assistant_name, c.allow_anonymous
FROM dbo.ai_configs c JOIN dbo.tenants t ON t.id = c.tenant_id ORDER BY t.slug;

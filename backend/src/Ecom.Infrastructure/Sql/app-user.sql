-- Least-privilege application login. Only run when ConnectionStrings:App (a SQL login) is configured.
-- Run with the OWNER connection AFTER rls-core.sql. {{APP_USER}} is replaced by DbSetup. Safe to re-run.

IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'{{APP_USER}}')
    CREATE USER [{{APP_USER}}] FOR LOGIN [{{APP_USER}}];
GO

GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::dbo TO [{{APP_USER}}];
GRANT SELECT ON SCHEMA::security TO [{{APP_USER}}];
-- The audit trail is append-only for the application. DENY wins over GRANT.
DENY UPDATE, DELETE ON dbo.audit_logs TO [{{APP_USER}}];
GO

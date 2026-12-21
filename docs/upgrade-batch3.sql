-- Batch 3 schema upgrade (password reset and email verification tokens) for a database created earlier.
-- Run once in SSMS against your database. Safe to re-run. A fresh database does not need this script.
-- No `setup` run is needed: user_tokens is not tenant-scoped (like refresh_tokens), and the app login already has
-- schema-wide SELECT/INSERT/UPDATE/DELETE.

IF OBJECT_ID('dbo.user_tokens', 'U') IS NULL
CREATE TABLE dbo.user_tokens (
    id uniqueidentifier NOT NULL CONSTRAINT PK_user_tokens PRIMARY KEY,
    user_id uniqueidentifier NOT NULL,
    purpose nvarchar(20) NOT NULL,
    token_hash nvarchar(64) NOT NULL,
    expires_at datetime2 NOT NULL,
    used_at datetime2 NULL,
    created_at datetime2 NOT NULL,
    CONSTRAINT FK_user_tokens_users FOREIGN KEY (user_id) REFERENCES dbo.users (id) ON DELETE CASCADE
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_user_tokens_token_hash')
    CREATE UNIQUE INDEX IX_user_tokens_token_hash ON dbo.user_tokens (token_hash);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_user_tokens_user_id_purpose_created_at')
    CREATE INDEX IX_user_tokens_user_id_purpose_created_at ON dbo.user_tokens (user_id, purpose, created_at);

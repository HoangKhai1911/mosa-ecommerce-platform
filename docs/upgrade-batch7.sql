-- Batch 8: emailed registration links for new businesses. Run in SSMS against LVTN.
IF OBJECT_ID(N'dbo.registration_invites') IS NULL
CREATE TABLE dbo.registration_invites (
    id         uniqueidentifier NOT NULL PRIMARY KEY,
    email      nvarchar(254)    NOT NULL,
    token_hash nvarchar(64)     NOT NULL,
    expires_at datetime2        NOT NULL,
    used_at    datetime2        NULL,
    created_at datetime2        NOT NULL
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_registration_invites_token_hash')
    CREATE UNIQUE INDEX IX_registration_invites_token_hash ON dbo.registration_invites(token_hash);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_registration_invites_email')
    CREATE INDEX IX_registration_invites_email ON dbo.registration_invites(email);

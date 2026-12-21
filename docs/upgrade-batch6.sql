-- Batch 6 schema upgrade (staff accounts created by the store owner with a temporary password).
-- Run once in SSMS against your database. Safe to re-run. A fresh database does not need this script.
IF COL_LENGTH('dbo.users', 'must_change_password') IS NULL
    ALTER TABLE dbo.users ADD must_change_password bit NOT NULL CONSTRAINT DF_users_must_change_password DEFAULT 0;
GO

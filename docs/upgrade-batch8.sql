-- Batch 12: one shopper account for the whole marketplace. Run in SSMS against LVTN.
IF COL_LENGTH('dbo.users', 'full_name') IS NULL
    ALTER TABLE dbo.users ADD full_name nvarchar(120) NULL;

-- Full backup + verification. Schedule with SQL Server Agent (Express has no Agent: use Windows Task Scheduler + sqlcmd).
-- Run nightly (full) and, if you need point-in-time recovery, switch to FULL recovery and add log backups.
DECLARE @file nvarchar(260) = N'D:\backups\LVTN_' + FORMAT(SYSUTCDATETIME(), 'yyyyMMdd_HHmm') + N'.bak';
BACKUP DATABASE [LVTN] TO DISK = @file WITH COMPRESSION, CHECKSUM, INIT, STATS = 10;
RESTORE VERIFYONLY FROM DISK = @file WITH CHECKSUM;
-- Compression is not available on Express before 2016 SP1 editions; remove COMPRESSION if the statement is rejected.

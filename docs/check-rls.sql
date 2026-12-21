-- Row-level security check. Run in SSMS against the MOSA database (owner login).
-- It lists every table that has a tenant_id column but is NOT covered by security.tenant_policy.
-- An EMPTY result means every tenant table is protected. Any row listed here can be read across stores:
-- run `start-demo.ps1 -Setup` (or `dotnet run --project src/Ecom.Api -- setup` from the backend folder) and run this again.
-- Run it after every docs/upgrade-*.sql and before a demo.
SELECT t.name AS table_without_rls
FROM sys.tables AS t
JOIN sys.columns AS c ON c.object_id = t.object_id AND c.name = N'tenant_id'
WHERE NOT EXISTS (
    SELECT 1
    FROM sys.security_predicates AS sp
    JOIN sys.security_policies AS pol ON pol.object_id = sp.object_id AND pol.name = N'tenant_policy'
    WHERE sp.target_object_id = t.object_id)
ORDER BY t.name;

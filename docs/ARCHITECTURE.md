# Architecture

Modular monolith on ASP.NET Core 8. SQL Server 2022 (Row-Level Security), Redis, Meilisearch, MinIO (S3-compatible).
Next.js (storefront and dashboards) will call the API over HTTPS; it is not built yet.

## Key decisions
| Decision | Choice | Why |
|---|---|---|
| Tenant isolation | SQL Server Row-Level Security (filter + AFTER INSERT/UPDATE block predicates) driven by `SESSION_CONTEXT` | A forgotten `WHERE tenant_id` in code cannot leak data |
| Tenant context | `TenantSessionInterceptor` writes `tenant_id` / `bypass_rls` on every connection open | Overwrites stale values, so connection pooling cannot leak a tenant |
| Data access | `ITenantDb`: one fresh DbContext + one transaction per call, saves on success | No ambient/shared context, no forgotten scope |
| Bypass | `InSystemAsync` only for platform flows (register, login, admin actions) | Narrow and easy to review |
| Application login | `app_user`: no db_owner/sysadmin; `DENY UPDATE, DELETE` on `audit_logs` | Least privilege, append-only audit trail |
| Auth | JWT access token (15 min; claims `sub`, `utype`, `tid`) + opaque hashed refresh tokens (rotated, family revocation on reuse) | Short-lived access, detectable token theft |
| Authorization | Fallback policy = authenticated; `[RequirePermissions]` reads permissions from the DB each request | Secure by default; revocation is immediate |
| Passwords | ASP.NET Core Identity `PasswordHasher` (PBKDF2, versioned) | Maintained, rehash-friendly |
| Money (later) | `long` VND, never floating point | No rounding drift |
| Vector search (later) | SQL Server 2022 has no vector type: use an external store (e.g. Qdrant) or upgrade to SQL Server 2025 / Azure SQL | Decide before the AI phase |

## Request flow (tenant endpoint)
JWT -> authentication -> `[RequirePermissions]` filter (permissions from DB for `sub` in `tid`) -> service ->
`ITenantDb.InTenantAsync(tid, ...)` -> interceptor sets SESSION_CONTEXT -> RLS filters every query.

## Known limits of this design
- Row-Level Security does not apply to members of `sysadmin` / `db_owner` who can alter the policy; the app login must never be one.
- `EnsureCreated` is a development convenience; production needs EF Core migrations (see README).

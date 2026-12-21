> Historical development notes (phases 2 to 5), kept for reference. Some details (database name, sample connection string, phase upgrade steps) are out of date. The current installation guide is the README in the repository root.

# Multi-tenant e-commerce platform with an AI customer-care assistant

Stack: **C# / ASP.NET Core 8**, **EF Core**, **SQL Server**, **Next.js 14**.
Status: working end to end on a development machine (business onboarding, catalog, storefront, orders, back office, platform admin, email). See `docs/BACKLOG.md` for gaps, out-of-scope items and pre-production blockers, and `docs/DEMO.md` for a demo script per role.

## Quick start (.NET 8 SDK + SQL Server 2022 / Express)
Set the owner connection in `backend/src/Ecom.Api/appsettings.Development.json` (already filled with your SQL Express string):
```json
"ConnectionStrings": { "DefaultConnection": "Server=LAPTOP-OGVVJ8C1\\SQLEXPRESS1;Database=MiniERP;Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True;" }
```
```bash
cd backend
dotnet restore && dotnet build
dotnet run --project src/Ecom.Api -- setup      # creates the DB if missing, schema, Row-Level Security, seed data (idempotent)
dotnet run --project src/Ecom.Api               # http://localhost:3001/api/health
```
**Use a NEW, empty database name (for example `EcomDev`), not `MiniERP`.** `setup` refuses to touch a database that already holds
other tables, and (until you create EF migrations) it cannot add the phase 2 tables to a phase 1 database; drop the dev database and re-run `setup`.

Windows authentication usually means a sysadmin login: Row-Level Security still filters rows, but the append-only audit `DENY` is ignored.
For least privilege, also set `ConnectionStrings:App` to a SQL login (enable mixed mode on SQL Express); `setup` creates the login and grants.
Outside Development the API refuses to start without `ConnectionStrings:App`.

## Payments (MoMo, VNPay)
Each store connects its own merchant account (`PUT /api/payment-gateways/{provider}`). Set `Security:SecretsKey` (base64 of 32 random bytes) to encrypt those secrets;
Development uses a built-in key and prints a warning. Gateways call back into `/api/payments/.../ipn/{tenantId}`, so for local tests expose the API with a tunnel
and set `Payments:PublicApiUrl`. See `backend/http/phase2b-payments.http` and `docs/API.md`.

## Tests
```bash
cd backend
dotnet test                                     # unit tests only; integration tests are skipped without the variable below
$env:ECOM_TEST_APP_CS = "<same string as DefaultConnection or App>"     # PowerShell; use `export` on Linux/macOS
dotnet test                                     # now also runs RLS / sessions / roles / commerce integration tests
```
Tests that depend on `DENY` (audit append-only) run only with a SQL-login connection string.

## Before production
- `setup` uses `EnsureCreated` until you generate migrations: `dotnet ef migrations add Initial -p src/Ecom.Infrastructure -s src/Ecom.Api`
  (install once: `dotnet tool install --global dotnet-ef`). After that, `setup` calls `Migrate()` automatically.
- Replace every sample password and `Jwt:Secret`. The API refuses to start in non-Development with the sample secret.
- In production the app must connect with the least-privilege login (`ConnectionStrings:App`, no db_owner, no sysadmin). Never point it at `sa`.

## Layout
```
backend/
  src/Ecom.Domain          entities, permission catalog, tenant state machine, role rules (no dependencies)
  src/Ecom.Infrastructure  EF Core DbContext, tenant-scope interceptor, Row-Level Security script, setup/seed
  src/Ecom.Api             controllers, services, auth, rate limiting
  tests/Ecom.Tests         xUnit unit + integration tests
docs/                      architecture, API, backlog, assumptions, ERD, use cases
  backend/http/phase2-flow.http   end-to-end walkthrough (REST Client / Visual Studio .http)
```

## Security rules already built in
1. Tables with `tenant_id` are protected by SQL Server Row-Level Security (filter + block predicates).
2. All tenant data access goes through `ITenantDb` (`InTenantAsync`, `InSystemAsync`, `UnscopedAsync`); the tenant id comes only from the verified JWT.
3. The tenant scope is written to `SESSION_CONTEXT` on every connection open, so pooled connections cannot carry a previous tenant.
4. Every endpoint requires authentication unless marked `[AllowAnonymous]`; permissions are checked per request with `[RequirePermissions]`.
5. `audit_logs` is append-only for the application login (`DENY UPDATE, DELETE`).


## Phase 2C: VIP and loyalty

See `docs/API.md` (section Phase 2C) and `backend/http/phase2c-loyalty.http`.
**Upgrading an existing database** (created by phase 2/2B): run `docs/upgrade-phase2c.sql` in SSMS, then
`dotnet run --project src/Ecom.Api -- setup` (it re-creates the RLS policy for the three new tables). A fresh database needs nothing.


## Phase 3: web UI

See `frontend/README.md`. Quick start: API on :3001, then `cd frontend && copy .env.example .env.local && npm install && npm run dev`.
New API endpoints used by the UI: `GET /api/me`, `GET /api/admin/tenants` (see `docs/API.md`).

## Phase 4: AI assistant

Upgrade an existing database in this order: `docs/upgrade-phase2c.sql`, then `docs/upgrade-phase4.sql` (both in SSMS), then
`dotnet run --project src/Ecom.Api -- setup` to refresh the RLS policy. Set the provider key with user-secrets or `Ai__ApiKey`.
The assistant is on in every store (a store cannot switch it off); owners set its name, guidance and whether guests may chat under Dashboard > AI assistant; staff answer handed-off chats under Customer chat.
See `docs/API.md` (Phase 4).

## Phase 5: production readiness

`docs/DEPLOY.md` (Docker + Caddy HTTPS, one-shot `migrate`, backups, operations), `docs/SECURITY.md` (pre-launch checklist),
`deploy/` (compose, Caddyfile, env template), `.github/workflows/ci.yml`, `scripts/smoke.sh`, `scripts/backup.sql`.
Not done: EF migrations (need the SDK), httpOnly-cookie BFF, real email sender.


## Email
Set `Mail:Host`, `Mail:Port` (587), `Mail:User`, `Mail:Password`, `Mail:From` (user-secrets or `Mail__*` environment variables) to send real mail through MailKit.
Gmail needs 2-step verification and an App password. Without `Mail:Host` the API only prints each message in its log. User-secrets load only when `ASPNETCORE_ENVIRONMENT=Development`.

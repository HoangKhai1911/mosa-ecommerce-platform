# Deployment guide (Phase 5)

For the thesis demo on a single Windows laptop (no Docker, no domain) see `DEPLOY-LAPTOP.md`.

**Putting MOSA on the internet with its own domain (one VPS, Docker Compose, automatic HTTPS):** follow `HUONG-DAN-TRIEN-KHAI.md` (Vietnamese, step by step; the files are in `deploy/vps/`). The rest of this page is the general reference for a server with separate web/API hosts and an external SQL Server.

Target: one Linux server with Docker, DNS records for the web host and API host pointing at it, and a SQL Server reachable from it
(your own server is fine; SQL Server 2016 SP2 works, compatibility level 130).

## 1. Prepare
1. Create two DNS records: `shop.example.com` (web) and `api.example.com` (API) -> the server's IP. Open ports 80 and 443.
2. Install Docker + Compose plugin.
3. `cp deploy/.env.production.example deploy/.env` and fill every value.
   - `JWT_SECRET`: `openssl rand -base64 48`
   - `SECRETS_KEY`: `openssl rand -base64 32`. **Back it up separately.** Without it the stored gateway credentials cannot be decrypted.
   - `OWNER_CONNECTION_STRING`: a login that may create the schema (used only by `migrate`).
   - `APP_CONNECTION_STRING`: the least-privilege runtime login that `setup` creates. Choose its password now; `setup` creates the login with it.
4. Use `Encrypt=True;TrustServerCertificate=False` when the SQL Server has a valid certificate; otherwise install one first.

## 2. First deploy
```
docker compose -f deploy/docker-compose.prod.yml --env-file deploy/.env build
docker compose -f deploy/docker-compose.prod.yml --env-file deploy/.env --profile tools run --rm migrate
docker compose -f deploy/docker-compose.prod.yml --env-file deploy/.env up -d
./scripts/smoke.sh https://api.example.com https://shop.example.com
```
`migrate` is idempotent (schema, Row-Level Security policy, seed admin). Run it again after every release that touches the database.

## 3. Upgrading an existing database
EF Core migrations were **not** generated (they need the dotnet SDK, which was not available when this was written).
Until you generate them (`dotnet ef migrations add Initial --project src/Ecom.Infrastructure --startup-project src/Ecom.Api`),
schema changes ship as hand-written SQL in `docs/upgrade-*.sql`: run them in order in SSMS, then run `migrate`.
Order so far: `upgrade-phase2c.sql`, `upgrade-phase4.sql`.

## 4. Payment gateways (each store configures its own)
Set `Payments__PublicApiUrl` (already derived from `API_HOST`) so MoMo/VNPay IPN callbacks reach `https://api.example.com/...`.
Production gateway hosts/credentials are entered per store in Dashboard > Payments after the gateway approves the merchant.
Test each gateway in its sandbox first; the signing code is verified against vectors only, not against live sandboxes.

## 5. Operations
- Logs: `docker compose ... logs -f api` (rotated, 5 x 10 MB).
- Health: `/api/health/live` (process) and `/api/health` (database). Point an external uptime monitor at `/api/health`.
- Backups: `scripts/backup.sql` nightly, copy `.bak` files off the server, and **test a restore** at least once.
- Updates: `git pull`, rebuild, run `migrate`, `up -d`. Rollback: redeploy the previous commit; restore the backup only if a SQL upgrade must be undone.
- Rotating `JWT_SECRET` signs everyone out (acceptable). Never rotate `SECRETS_KEY` without re-entering all gateway credentials.

## 6. Local full-stack (development)
`docker compose --profile full up --build` starts SQL Server and the API with sample secrets (development only).

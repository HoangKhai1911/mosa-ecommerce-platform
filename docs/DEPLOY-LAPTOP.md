# Running the demo on one Windows laptop (no Docker)

This is the setup used for the thesis defense. The Docker + Caddy deployment in `DEPLOY.md` remains the reference for a real server
(it needs a domain, public TLS and an external SQL Server, none of which a laptop demo has).

## What runs where
```
Browser ──> http://localhost:3000  (Next.js production server)
                 └─ /proxy-api/* ──> http://127.0.0.1:3001  (ASP.NET Core API, Production mode)
                                          └─ SQL Server Express (existing instance), login app_user
```
- The browser only talks to port 3000, so there is no CORS and only one port to open for a phone on the same Wi-Fi (`-Lan`).
- The API listens on 127.0.0.1 only and runs as the least-privilege SQL login, so Row-Level Security and the append-only
  audit log are enforced as described in the thesis. (A Windows-authentication login is sysadmin and bypasses the audit-log DENY;
  this is why one integration test is reported as *skipped* when the tests run against Windows authentication.)
- Production mode refuses to start with development secrets, so a missing secret is caught before the defense, not during it.

## One-time preparation
1. SQL Server must accept SQL logins: SSMS > server Properties > Security > *SQL Server and Windows Authentication mode*, then restart the SQL Server service.
2. Copy `deploy/laptop/demo.env.example` to `deploy/laptop/demo.env` and fill it in (database name, app password, AI key or leave it empty to inherit `Ai__ApiKey`).
   Give the app login (`APP_DB_USER`) a name that does not exist on the server yet: setup creates a missing login but never changes the password of an existing one, and `start-demo.ps1` stops with a clear message if the login cannot sign in.
3. Close the old dev windows (`dotnet run`, `npm run dev`).
4. In PowerShell, from the repo root:
   ```
   powershell -ExecutionPolicy Bypass -File .\deploy\laptop\start-demo.ps1 -Build -Setup
   ```
   `-Build` publishes the API and builds the web app; `-Setup` is idempotent (checks the schema, applies Row-Level Security, creates `app_user`, seeds reference data).

## Every day
```
.\deploy\laptop\start-demo.ps1          # API window + web window, opens http://localhost:3000
.\deploy\laptop\stop-demo.ps1
.\deploy\laptop\start-demo.ps1 -Lan     # phone on the same Wi-Fi (prints the address)
```
After applying a patch: run `start-demo.ps1 -Build` (the API needs no `-Setup` unless the patch says the database changed).

## Emails
Without `MAIL_HOST` the verification and order-status emails are printed in the API window (`DevMailer`). For a nicer inbox on stage install
[smtp4dev](https://github.com/rnwood/smtp4dev) (`dotnet tool install -g Rnwood.Smtp4dev`, run `smtp4dev --smtpport=2525`), set `MAIL_HOST=localhost` in `demo.env`,
and open `http://localhost:5000`. It works offline.

## Golden snapshot (reset the data in 30 seconds)
```
.\deploy\laptop\snapshot.ps1 -Save       # when the demo data looks right
.\deploy\laptop\stop-demo.ps1
.\deploy\laptop\snapshot.ps1 -Restore    # before each rehearsal and right before the defense
.\deploy\laptop\start-demo.ps1
```
Saves the database (SQL Server's backup folder) and the product photos (`deploy/laptop/snapshots`). Keep a copy of both on a USB stick.

## Preparing clean demo data (once, before the golden snapshot)
Do this in the running app, then take the snapshot. Nothing here needs SQL.
1. Platform admin: suspend (do not delete) every test store except the demo store, so the marketplace lists only demo shops.
2. Store owner: archive the leftover `UITEST` products and coupons, disable the leftover test branch, close the open test chats (Dashboard > Customer chat).
3. Staff: disable test staff accounts. Disabled members do not count toward the plan's staff quota, so the Trial plan keeps its free slots.
4. Check the demo fixtures exist: coupon `WELCOME10` (10%, max 20.000 VND), delivery zone keywords "Quan 1, Quan 3, Thu Duc" on the HCMC zone, loyalty program with the "Bac" tier.
5. Check the Trial plan still has room (products and staff), because the demo creates a product and invites a staff member. The staff limit counts every active member including the owner: Trial allows 3 (owner + 2 staff).

## Before the defense
- Power plan: never sleep on AC; plug the charger in; Windows Update paused; notifications off.
- Internet: the AI assistant needs it (Gemini, 8-10 s per answer). Have a phone hotspot ready. Everything else works offline.
- Suspend (do not delete) the leftover test stores in the platform admin so the marketplace shows only demo stores.
- Rehearse once from a cold start (reboot, `start-demo.ps1`, whole script), then take the snapshot.
- Keep a screen recording of the full demo as the last-resort fallback.

## Not for public hosting
Next.js 14 has open advisories (see `BACKLOG.md`, blockers) and tokens live in localStorage. Keep this setup on localhost / a private Wi-Fi.
If a remote examiner must connect, open it for the session only and close it afterwards: `deploy\laptop\start-public.ps1` puts Caddy and a Cloudflare Tunnel in front of the demo (see `HUONG-DAN-CHAY-CONG-KHAI.md`); `stop-public.ps1` closes it.

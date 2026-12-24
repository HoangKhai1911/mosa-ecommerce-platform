# MOSA – multi-tenant e-commerce platform with a safe AI shopping assistant

MOSA is a multi-tenant SaaS platform for small Vietnamese online shops. Many stores share one application and one database, and each store only ever sees its own data. Each store also gets an AI shopping assistant ("MOSA AI") that answers customers from the store's real catalogue and can place a cash-on-delivery order through chat, under rules enforced by the server.

This repository is the source code of the graduation thesis of **Đỗ Nguyên Hoàng Khai (B2205990)**, Can Tho University, supervised by **Dr. Thai Minh Tuan**.

Vietnamese version of this guide: [README.vi.md](README.vi.md)

A longer step-by-step guide to rebuild and run the whole demo from this source code (Vietnamese): [docs/HUONG-DAN-CHAY-LAI-DEMO.md](docs/HUONG-DAN-CHAY-LAI-DEMO.md). It starts from a Windows PC with nothing installed (tool installation with winget, SQL Server Express setup), opens with a "Quick start" section, shows the expected result of every step and has a full troubleshooting table. The text below is a summary.

## What is inside

| Part | Technology | Where |
| --- | --- | --- |
| Back end | C#, .NET 8, ASP.NET Core, Entity Framework Core 8 | `backend/src/Ecom.Api` (API), `Ecom.Domain`, `Ecom.Infrastructure`; tests in `backend/tests/Ecom.Tests` |
| Database | SQL Server 2022 or Express | shared schema; tenant isolation by Row-Level Security; append-only audit log |
| Web application | Next.js 14, React 18, TypeScript | `frontend/` – storefront, store back office, platform console |
| AI assistant | Gemini or Claude behind an `ILlmClient` adapter | 21 tools (6 for guests); the model reads data through tools, it is not trained on store data |
| Deployment | PowerShell scripts for one Windows laptop; Docker Compose + Caddy for a server | `deploy/laptop/`, `deploy/vps/`, `deploy/docker-compose.prod.yml` |

```
backend/        ASP.NET Core API, solution Ecom.sln, unit and integration tests, .http request samples
frontend/       Next.js web application
deploy/laptop/  PowerShell scripts that run the whole demo on one Windows laptop (no Docker)
deploy/vps/     One VPS with its own domain: Docker Compose, Caddy (automatic HTTPS), helper scripts
deploy/         docker-compose.prod.yml, Caddyfile and .env.production.example (separate web/API hosts)
docs/           Architecture, API, ERD, use cases, security, deployment guides, demo script, SQL upgrade scripts
scripts/        smoke.sh (post-deploy check) and backup.sql
tools/seed/     Optional script that fills demo stores with sample products
docker-compose.yml   Development only: SQL Server and the API in containers with sample secrets
.github/        Continuous-integration workflow (build, set up a database, run all tests)
```

## 1. Requirements

| Tool | Version | Needed for |
| --- | --- | --- |
| Git | any recent | getting the code |
| .NET SDK | 8.x | back end and tests |
| Node.js and npm | Node 22 (recommended) | web application. Node 20 still works but reached end of life on 30 April 2026; Node 24 and 26 have not been tested with this project |
| SQL Server | 2022 or Express, **mixed-mode (SQL and Windows) authentication** | database; the API runs as a least-privilege SQL login |
| Windows PowerShell | 5.1 or newer | only for the one-laptop scripts in `deploy/laptop/` |
| Docker with Compose | recent | only for server deployment |
| API key of Google AI Studio (Gemini) or Anthropic | optional | AI assistant; without a key it answers with its fall-back message and hands the chat to staff |
| SMTP account or smtp4dev | needed to register a store | e-mails (store sign-up link, shopper verification, password resets). The laptop script runs the API in Production mode, which never prints e-mails, so without a mail server nobody receives these links (see 2.6) |

On Windows 10/11 you can install the tools quickly with winget (SQL Server also needs the mixed-mode step in 2.2):

```powershell
winget install --id Git.Git -e
winget install --id Microsoft.DotNet.SDK.8 -e
winget install --id OpenJS.NodeJS.22 -e
winget install --id Microsoft.SQLServer.2022.Express -e
winget install --id Rnwood.Smtp4dev -e
```

Close and reopen PowerShell afterwards so that PATH is refreshed. Do not install Node.js with the `OpenJS.NodeJS.LTS` package: at the time of writing (December 2026) it installs Node.js 26, which has not been tested with this project. Without `winget`, download each tool from its own website (links in section 2.2 of the [detailed guide](docs/HUONG-DAN-CHAY-LAI-DEMO.md), in Vietnamese).

## 2. Quick start on one Windows laptop (recommended for trying the system)

This path needs no Docker. The scripts build the API and the web application, set up the database and start everything.

### 2.1 Get the code

```powershell
git clone https://github.com/hoangkhai1911/mosa-ecommerce-platform.git
cd mosa-ecommerce-platform
```

Put the code in a short path without spaces or accented letters, for example `C:\mosa` (run `mkdir C:\mosa` and `cd C:\mosa` before `git clone`). Without Git, open the project page on GitHub, click **Code**, choose **Download ZIP**, extract it (the folder is called `mosa-ecommerce-platform-main`) and open PowerShell inside that folder.

### 2.2 Prepare SQL Server

1. Install SQL Server if the machine does not have it. The free SQL Server 2022 Express can be installed with the winget command in section 1, or with Microsoft's installer (https://www.microsoft.com/download/details.aspx?id=104781, choose **Basic**).
2. Enable **SQL Server and Windows Authentication mode** and restart the SQL Server service; the API uses a SQL login that the set-up routine creates for it. Quick way without SSMS: open PowerShell as Administrator and run these two commands (change `.\SQLEXPRESS` and the service name if your instance differs):

   ```powershell
   sqlcmd -S .\SQLEXPRESS -E -C -Q "EXEC xp_instance_regwrite N'HKEY_LOCAL_MACHINE', N'Software\Microsoft\MSSQLServer\MSSQLServer', N'LoginMode', REG_DWORD, 2;"
   Restart-Service 'MSSQL$SQLEXPRESS' -Force
   ```

   Or use SQL Server Management Studio: server Properties > Security, choose mixed mode, then restart the service.

3. Choose a database name, for example `EcomDev`. Set-up creates the database if it does not exist. If you create it yourself it must be empty: the set-up routine refuses to touch a database that already holds other tables.

   ```powershell
   sqlcmd -S .\SQLEXPRESS -E -C -Q "CREATE DATABASE EcomDev"     # optional
   ```

### 2.3 Create your configuration file

```powershell
Copy-Item deploy\laptop\demo.env.example deploy\laptop\demo.env
notepad deploy\laptop\demo.env
```

`demo.env` is ignored by git; never commit it. One `KEY=VALUE` per line, no quotes:

| Key | What to put |
| --- | --- |
| `DB_SERVER` | your instance, for example `.\SQLEXPRESS` |
| `DB_NAME` | the database name, for example `EcomDev` |
| `APP_DB_USER`, `APP_DB_PASSWORD` | a **new** login name (for example `mosa_app`) and any password. Avoid `;` and `=` in the password. Set-up creates a missing login but never changes the password of an existing one |
| `JWT_SECRET` | at least 32 characters (command below) |
| `SECRETS_KEY` | Base64 of 32 random bytes (command below) |
| `ADMIN_EMAIL`, `ADMIN_PASSWORD` | the platform administrator that set-up creates (an existing administrator is kept). Use at least 12 characters |
| `AI_PROVIDER`, `AI_API_KEY`, `GEMINI_MODEL`, `GEMINI_FALLBACK_MODEL` | optional; the key comes from Google AI Studio |
| `MAIL_HOST`, `MAIL_PORT`, `MAIL_SSL`, `MAIL_FROM`, `MAIL_USER`, `MAIL_PASSWORD` | optional; see 2.6 |

The example file already contains temporary values for the required keys so that the script can run at once, but those values are public on GitHub. Replace `APP_DB_PASSWORD`, `JWT_SECRET`, `SECRETS_KEY` and `ADMIN_PASSWORD` with your own. To let a store owner register a new store, also set `MAIL_HOST=localhost` and run smtp4dev (section 2.6).

Generate the two secrets:

```powershell
$b = New-Object byte[] 48; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); [Convert]::ToBase64String($b)   # JWT_SECRET
$b = New-Object byte[] 32; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); [Convert]::ToBase64String($b)   # SECRETS_KEY
```

Keep a copy of `SECRETS_KEY`: it encrypts the payment-gateway credentials that stores save, and losing it makes them unreadable. Changing `JWT_SECRET` only signs everyone out.

### 2.4 Build, set up and start

```powershell
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass
.\deploy\laptop\start-demo.ps1 -Build -Setup
```

The first run takes several minutes: it publishes the API, runs `npm ci` and `npm run build` for the web application, creates the schema, applies Row-Level Security, creates the application login and adds reference data. Two windows (API and web) stay open; do not close them while you use the system. When everything answers, the script prints `MOSA is running.` and opens http://localhost:3000.

Next time, start with `.\deploy\laptop\start-demo.ps1` and stop with `.\deploy\laptop\stop-demo.ps1`. Use `-Build` again only after you change the code, and `-Setup` again after you change the database scripts (it is safe to repeat).

The first run takes about 10 to 20 minutes. If the script stops with a red `ERROR:` line, the message states the reason; look it up in section 6 below or in section 11 of the [detailed guide](docs/HUONG-DAN-CHAY-LAI-DEMO.md). To get a newer version of the code, run `git pull`, then `.\deploy\laptop\stop-demo.ps1` and `.\deploy\laptop\start-demo.ps1 -Build -Setup`.

Ports: web 3000 and API 3001, both on this computer only. The browser talks to port 3000 only; the web server forwards `/proxy-api/*` to the API. Add `-Lan` to open the web port to a phone on the same Wi-Fi.

### 2.5 First steps in the application

| Who | Address | Notes |
| --- | --- | --- |
| Platform administrator | http://localhost:3000/platform/login | sign in with `ADMIN_EMAIL` and `ADMIN_PASSWORD` from `demo.env`; lists stores, reviews their documents, changes store status |
| Store owner | http://localhost:3000/business/register (new store), http://localhost:3000/business/login | the sign-up link arrives by e-mail (see 2.6); the owner then works in the back office `/dashboard` |
| Store staff | http://localhost:3000/login?tab=staff | accounts are created by the owner under Staff; the temporary password is shown once |
| Shopper | `/s/<store-slug>` | register or sign in per store; the assistant chat widget is on the storefront |

Suggested walk-through: register a store, add a few products and stock, open the storefront, ask the assistant about a product and let it place a cash-on-delivery order (it shows a server-written summary and orders only after you confirm in the next message), then answer a handed-over chat as staff. The full demo script is in [docs/DEMO.md](docs/DEMO.md). To fill several demo stores with sample products see `tools/seed/HUONG-DAN-SEED.md` (Vietnamese).

### 2.6 Reading e-mails without a real mail account

With `MAIL_HOST` empty no e-mail can be read anywhere: `start-demo.ps1` runs the API in Production mode, where the API only logs a warning that the message was not sent and never prints the link. A store owner then cannot finish the sign-up. Install smtp4dev (a local test inbox) and set four values in `demo.env`:

```powershell
winget install --id Rnwood.Smtp4dev -e     # Windows 10/11; then open a new PowerShell window
smtp4dev --smtpport=2525                   # inbox at http://localhost:5000 (if the command is not found, try Rnwood.Smtp4dev --smtpport=2525)
```

The `dotnet tool install -g Rnwood.Smtp4dev` route needs the .NET 10 SDK, which MOSA itself does not need. With Docker you can run `docker run --rm -it -p 5000:80 -p 2525:25 rnwood/smtp4dev` instead. Keep smtp4dev running while you use the demo.

```
MAIL_HOST=localhost
MAIL_PORT=2525
MAIL_SSL=false
MAIL_FROM=shop@mosa.local
```

For real mail (for example Gmail with 2-step verification and an App password) set `MAIL_HOST=smtp.gmail.com`, `MAIL_PORT=587`, `MAIL_SSL=true`, and `MAIL_USER` / `MAIL_PASSWORD`. Restart the demo after you change `demo.env`.

### 2.7 Other scripts in `deploy/laptop/`

| Script | Purpose |
| --- | --- |
| `start-demo.ps1`, `stop-demo.ps1` | start and stop the API and the web server |
| `start-public.ps1`, `stop-public.ps1`, `restart-public.ps1` | optional: put Caddy and a Cloudflare tunnel in front, to show the demo on a temporary public https address (needs `caddy` and `cloudflared`; demo data only; see [docs/HUONG-DAN-CHAY-CONG-KHAI.md](docs/HUONG-DAN-CHAY-CONG-KHAI.md)) |
| `test-ai.ps1` | checks the AI key and models directly and prints status and timing for each model |
| `sync-local-config.ps1` | copies mail and AI settings from your developer secrets into `demo.env` |
| `snapshot.ps1` | saves or restores a copy of the database and product photos (`-Save`, `-Restore`) |

More detail: [docs/DEPLOY-LAPTOP.md](docs/DEPLOY-LAPTOP.md).

## 3. Developer set-up (any operating system)

### 3.1 Database

1. In `backend/src/Ecom.Api/appsettings.Development.json` set `ConnectionStrings:DefaultConnection` to **your** SQL Server instance and a database name (the file ships with the author's machine name; replace it). For least privilege also set `ConnectionStrings:App` to a SQL login: the set-up routine creates that login and grants it only the rights the API needs. If the application login is a Windows login with system-administrator rights, Row-Level Security still filters rows but the denial of updates and deletes on the audit log is ignored, so use that for development only.
2. Use a new, empty database name. Run:

```bash
cd backend
dotnet restore && dotnet build
dotnet run --project src/Ecom.Api -- setup    # database, schema, Row-Level Security, seed data; safe to repeat
```

The development file also holds a sample administrator in its `Seed` section and a sample signing secret. Change them before you show the system to anyone else.

### 3.2 Back end

```bash
cd backend
dotnet run --project src/Ecom.Api             # API on http://localhost:3001
```

Open http://localhost:3001/api/health. A healthy API answers with status 200 after checking the database. HTTP samples for every area are in `backend/http/`.

### 3.3 Web application

```bash
cd frontend
cp .env.example .env.local      # on Windows: copy; holds NEXT_PUBLIC_API_URL=http://localhost:3001/api
npm install
npm run dev                     # http://localhost:3000
```

Start the API first. The API must allow http://localhost:3000 in `Cors:Origins`, which the development settings already do. `npm run typecheck` checks the TypeScript.

### 3.4 AI key and e-mail for development

Use user-secrets (read only when `ASPNETCORE_ENVIRONMENT=Development`) so that nothing secret enters the repository:

```bash
cd backend/src/Ecom.Api
dotnet user-secrets set "Ai:ApiKey" "<your key>"
dotnet user-secrets set "Mail:Host" "localhost"
```

### 3.5 Tests

```bash
cd backend
dotnet test                                   # unit tests only
export ECOM_TEST_APP_CS="<connection string of the test database>"   # PowerShell: $env:ECOM_TEST_APP_CS = "..."
dotnet test                                   # now also the integration tests
```

The integration tests are skipped until the variable is set. Tests that depend on the denial of updates to the audit log run only if the string uses a SQL login. Use an empty test database that has been through `setup`. The language model is replaced by a fake in all tests, so no AI key is needed. The same steps run in `.github/workflows/ci.yml` on every push.

### 3.6 Development stack in Docker (optional)

`docker compose --profile full up --build` starts SQL Server and the API with sample secrets (development only; the web application is started as in 3.3).

## 4. Deploying on a server

### Option A – one VPS with its own domain (Docker Compose, automatic HTTPS)

Files: `deploy/vps/`. The step-by-step guide (Vietnamese) is [docs/HUONG-DAN-TRIEN-KHAI.md](docs/HUONG-DAN-TRIEN-KHAI.md). In short:

1. Buy a domain, rent an Ubuntu 22.04 or 24.04 VPS and point the domain's DNS at its IP address.
2. On your PC run `deploy\vps\scripts\pack.ps1` to create `mosa-deploy.zip` (it leaves out `node_modules`, builds, photos, `demo.env` and passwords) and upload it to the server, for example to `/opt/mosa`.
3. On the server, once: `sudo bash deploy/vps/scripts/bootstrap-server.sh` (Docker, firewall, automatic security updates).
4. Create the configuration, which generates every secret: `cd /opt/mosa/deploy/vps && bash scripts/make-env.sh`
5. Build and start: `bash scripts/deploy.sh`. Update later with `bash scripts/update.sh` (it takes a backup first); back up with `scripts/backup.sh`.

`deploy/vps/.env` holds secrets and is never committed. Back up `SECRETS_KEY` separately.

### Option B – separate web and API hosts, external SQL Server

Files: `deploy/docker-compose.prod.yml`, `deploy/Caddyfile`, `deploy/.env.production.example`. Reference: [docs/DEPLOY.md](docs/DEPLOY.md).

```bash
cp deploy/.env.production.example deploy/.env      # fill every value; generate secrets with openssl rand -base64 48 / 32
docker compose -f deploy/docker-compose.prod.yml --env-file deploy/.env build
docker compose -f deploy/docker-compose.prod.yml --env-file deploy/.env --profile tools run --rm migrate
docker compose -f deploy/docker-compose.prod.yml --env-file deploy/.env up -d
./scripts/smoke.sh https://api.example.com https://shop.example.com
```

`migrate` is idempotent (schema, Row-Level Security policy, administrator); run it again after every release that touches the database. The smoke script checks that the API answers on both health endpoints, that a protected endpoint refuses an anonymous call with 401 and that the login page loads.

### Changing an existing database

A new database needs no upgrade script: `setup` / `migrate` builds the current schema. For a database created by an older version, run the scripts `docs/upgrade-*.sql` that are newer than your database, oldest first (by the batch number in the file name), in SQL Server Management Studio, then run `setup` / `migrate` again.

### Backups

Nightly: `scripts/backup.sql` (edit the database name and the backup folder first) or `deploy/vps/scripts/backup.sh` on a VPS. Copy backups off the server and test a restore at least once.

## 5. Documentation

| File | Content |
| --- | --- |
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md), [docs/ERD.md](docs/ERD.md), [docs/ERD-phase2.md](docs/ERD-phase2.md), [docs/USECASE.md](docs/USECASE.md) | design notes, entity-relationship and use-case descriptions written during development |
| [docs/API.md](docs/API.md) | every endpoint |
| [docs/SECURITY.md](docs/SECURITY.md), [docs/BACKLOG.md](docs/BACKLOG.md) | pre-launch security checklist; known gaps and out-of-scope items |
| [docs/HUONG-DAN-CHAY-LAI-DEMO.md](docs/HUONG-DAN-CHAY-LAI-DEMO.md) | step-by-step guide (Vietnamese) to rebuild and run the whole demo, with checks and troubleshooting |
| [docs/DEMO.md](docs/DEMO.md) | demo script per role |
| [docs/DEVELOPMENT-NOTES.md](docs/DEVELOPMENT-NOTES.md) | the original development README (history of the phases) |

The thesis is the authoritative description of the final design; where a development note disagrees with it, follow the thesis.

## 6. Troubleshooting

| Symptom | Cause and fix |
| --- | --- |
| `Missing ...demo.env` | Copy `demo.env.example` to `demo.env` and fill it in (step 2.3). |
| `The app login cannot sign in to SQL Server` | A login with that name already exists with another password: choose a new `APP_DB_USER` and run with `-Setup` again. Or SQL authentication is off: enable mixed mode and restart the SQL Server service. |
| `Database setup failed` | The database must be empty (or already set up by this application), and SQL Server must accept your Windows login as owner. |
| `Port 3000 (or 3001) is already in use` | Close old `dotnet run` / `npm run dev` windows or run `stop-demo.ps1`. |
| `'node' is not recognized` in the web window | Open a **new** PowerShell window (a long-lived one may carry a damaged PATH) and run the script again. |
| `The API did not become healthy` | The first start can take over a minute. Read the API window or `deploy\laptop\out\api.log`, fix the error, run `stop-demo.ps1`, then start again. |
| Sign-in says `Invalid email or password` | The same message is shown for a wrong password, an unknown e-mail, and an account of the wrong kind for that page (shoppers, store staff, store owners and the platform administrator each use their own sign-in page or tab). Passwords need 12–128 characters. A used reset link cannot be used twice. |
| Too many requests (429) | Per-IP limits per minute: 10 sign-ins, 5 registrations, 10 reset requests, 30 chat messages. Wait a minute. |
| The assistant says it is unavailable | Run `.\deploy\laptop\test-ai.ps1` to see the status of each model; check `AI_API_KEY`. Without a key the assistant answers with a fall-back message and hands over to staff. Slow networks may need `AI_TIMEOUT_SECONDS=20`. |
| No e-mail arrives | `MAIL_HOST` is empty or wrong. In Production mode (the laptop script) an empty `MAIL_HOST` means the message is dropped and only a warning is logged, so the sign-up link is lost. Start smtp4dev, set the four `MAIL_*` values (see 2.6), restart the demo and request the link again. |
| `'winget' is not recognized` | The App Installer is missing: update it in the Microsoft Store, or download each tool from its own website. |
| `running scripts is disabled on this system` | Run `Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass` in the same window, then run the script again. |
| `sqlcmd` says the certificate chain is not trusted | Add `-C` to the `sqlcmd` command (as in the commands of this document). |

A fuller troubleshooting table is in section 11 of the [detailed guide](docs/HUONG-DAN-CHAY-LAI-DEMO.md) (Vietnamese).

## 7. Security notes

- Never commit `deploy/laptop/demo.env`, `deploy/.env`, `deploy/vps/.env`, `.env.local`, user-secrets, API keys or tunnel tokens. The repository's `.gitignore` excludes them; run `git status` before every commit.
- Uploaded product photos and business documents are stored under `backend/src/Ecom.Api/Storage/` while the system runs and are ignored by git.
- The sample secrets in `appsettings.Development.json` and `docker-compose.yml` are public and for development only. In Production the API refuses to start while `Jwt:Secret` still has the `dev-only` development value; generate your own `JWT_SECRET` and `SECRETS_KEY` (see 2.3).
- The public-tunnel scripts are for a short demonstration with demo data only.
- Known limitations (tokens in local storage, no Content-Security-Policy, in-memory rate-limit counters, no penetration test, Next.js 14 advisories) are listed in the thesis, section 6.3, and in `docs/BACKLOG.md`.

## 8. Licence and academic use

Written for a graduation thesis at Can Tho University. Please contact the author before reusing the code outside study and evaluation.

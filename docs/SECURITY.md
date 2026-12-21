# Security checklist (before going live)

Built in: row-level security per tenant; permissions resolved server-side on every request; least-privilege runtime SQL login;
append-only audit log; encrypted gateway secrets; rate limits on auth and chat; unknown JSON fields rejected; HSTS; fail-fast on
missing secrets/CORS/SecretsKey outside Development; read-only AI tools scoped by the server.

Before launch, confirm each item:
- [ ] `ASPNETCORE_ENVIRONMENT=Production`; the API starts (it refuses to start with dev secrets, no CORS origins or no SecretsKey).
- [ ] The API runs with `ConnectionStrings__App` (least-privilege). Verify: `SELECT USER_NAME()` is the app user and a `DROP TABLE` as that login fails.
- [ ] Row-Level Security is active: `SELECT name, is_enabled FROM sys.security_policies` shows enabled.
- [ ] SQL Server is not exposed to the internet (firewall 1433 to the app server only), TLS enabled.
- [ ] Caddy serves valid HTTPS; `http://` redirects to `https://`.
- [ ] `Proxy__TrustForwardedHeaders=true` only because the API port 8080 is NOT published to the internet (compose uses `expose`, not `ports`).
- [ ] Admin password changed from the seed value; admin has no shared mailbox.
- [ ] `JWT_SECRET` and `SECRETS_KEY` are random, stored in a password manager, not in git.
- [ ] Backups run, are copied off-server, and a restore was tested.
- [ ] Each store's gateway IPN URL is HTTPS and the signature check is exercised in the gateway sandbox.
- [ ] AI key has a spend limit at the provider; `Ai:DailyRepliesPerTenant` set to a sensible cap.
- [ ] Run `dotnet list package --vulnerable` and `npm audit` before each release.

Known limitations (accepted for now):
- Access and refresh tokens live in browser localStorage, so an XSS bug could steal them. The React app escapes output and sends no
  inline HTML, but the stronger fix is httpOnly cookies behind a backend-for-frontend; planned for later.
- No email delivery in production yet (`DevMailer` logs messages): invitations and password flows need a real SMTP/provider implementation of `IMailer`.
- Loyalty tier recalculation loops over all customer accounts; fine at small scale.

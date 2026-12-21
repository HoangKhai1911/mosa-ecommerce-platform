# Status, known gaps and out-of-scope list

Last full manual test: Nov 2026 (browser + API, all roles, including the AI assistant with Gemini).
Automated tests (30 Nov 2026): `dotnet test` = 162 total, 162 passed, 0 failed, 0 skipped, with the integration tests run against a fresh database (`ECOM_TEST_APP_CS` set to the `app_user` connection string after `setup`).

## Done and exercised in a running system
- Business onboarding: email -> single-use link (48 h, also verifies the email) -> registration form with JSON product file -> store opens Active on Trial. No admin approval.
- Product import from JSON and CSV (validation, plan quota, all-or-nothing, SKU upsert, max 2000 rows).
- Business back office: overview, products (variants, photos), inventory, branches/warehouses, coupons, orders, loyalty, reports, audit log, data export/import, staff and roles (temporary password, forced change), plan and billing, verification documents (reference only), settings.
- Public site: marketplace home with products from all active stores, a category filter in the search box and one block per category (stores' categories with the same slug are merged; products without a category go to "Other"), EN/VI language switch, store pages, product pages with photo gallery, cart, checkout (COD), one global shopper account (profile, password), per-store customer record created on first visit.
- Order flow Pending -> Packed -> Shipped -> Delivered, customer cancel with stock release, email to the customer on every status change.
- Email: verification, password reset, onboarding link, order status. Real SMTP through MailKit (`Mail:*` settings); without `Mail:Host` the API prints the message in the log (DevMailer).
- Platform admin: tenant list, suspend/reactivate, plans. Suspended stores disappear from the marketplace.
- Security: SQL Server Row-Level Security per tenant, JWT with token scopes, refresh-token rotation, permission checks on every endpoint, rate limits.

## Known gaps (small, honest)
- No customers screen in the dashboard (customers appear under VIP & points).
- COD payments are not recorded as payments; there is no cash reconciliation.
- Loyalty is off until the owner configures tiers and points.
- Product photos are stored on local disk through `FileStore`; use object storage before running more than one API instance.
- JSON catalog has no image field; photos are added per product in the dashboard.
- Marketplace categories are the stores' own categories merged by slug, so two stores that name the same thing differently ("Ao thun" / "T-shirt") appear as two categories. A platform-managed category tree is not built.
- Products have no attributes (colour, size, material) beyond variants; the AI assistant answers colour questions only from the description.
- Sidebar has no icons; layout was checked on desktop widths first.

## Out of scope for this thesis (state this in the defense)
- RMA / returns of goods and restock decisions (refund money flow exists, goods flow does not).
- Payment reconciliation job against gateway APIs (UC16) and auto-refund of unresolved payments.
- Support-access grants from owner to platform admin (UC07).
- Real subscription payment gateway for plans (plans are switched by the admin).
- AI assistant quality: it answers from the store's products and (when signed in) the shopper's orders and points, with a short timeout, a fallback model and a hand-off to staff. It runs on a free Gemini tier whose models are sometimes overloaded or renamed (set `Ai:GeminiModel` / `Ai:GeminiFallbackModel`; pin a concrete model name before the demo). Answers are checked by hand on sample questions, not by an automated evaluation. Product search matches the name, category, colours/sizes and description with diacritics ignored, English words and occasion phrases mapped to Vietnamese catalogue words (`Ai/ProductMatcher.cs`); the model is told never to invent delivery, return or size terms. Ordering through the assistant (batch 30) is cash on delivery only and two-step (draft, then the customer's own confirmation judged by `Ai/OrderConfirmation.cs`); drafts are kept in the API process's memory, so run one API instance or add sticky sessions until they move to the database. Re-run the natural-language checks after changing the prompt or the matcher.
- Online payments (MoMo, VNPay) verified only by unit tests and signed-request vectors, not against the live sandboxes.
- Tenant terminate/close flows and the email-verification link for shoppers were not exercised in the last run.

## Blockers before any public deployment
1. Upgrade Next.js: `npm audit` reports critical advisories for every 14.x release; the fix is in 16.x (React 19, breaking changes). Keep the dev server on localhost until then.
2. EF Core migrations: `setup` uses `EnsureCreated`, upgrades are manual SQL files in `docs/upgrade-*.sql`.
3. Tokens live in localStorage; move to a BFF with httpOnly cookies.
4. Production secrets: `Jwt:Secret`, `Security:SecretsKey`, `ConnectionStrings:App` (least privilege), SMTP credentials.
5. Delete test data: users `testadmin@test.local`, `platformadmin@test.local`, and the test stores (`new-shop`, `ui-shop`, `other-shop`, `kyb-shop`, `boy-fashion-store`).
6. Legal review (money flow, promotions, privacy, e-invoicing) before real operation.

## Upgrade order for an existing database
`upgrade-phase2c.sql`, `upgrade-phase4.sql`, `upgrade-batch3..9.sql` in order, then `dotnet run --project src/Ecom.Api -- setup` to refresh the RLS policy (needed after new tenant tables).

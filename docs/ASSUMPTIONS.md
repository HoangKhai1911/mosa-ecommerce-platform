# Assumptions

1. SaaS storefront rental; money flow A1 (tenants connect their own payment gateways; the platform never holds customer funds).
2. A user may belong to several tenants; an access token is bound to exactly one tenant (`tid`). Switching tenant means logging in again.
3. Customers are global users; their relationship with each store is modelled by separate tables in phase 2.
4. A Platform Admin currently holds every `platform.*` permission; this will be split into platform roles later.
5. Tax codes are format-checked only (10 or 13 digits), not verified with the tax authority.
6. Development uses `EnsureCreated`; production must use EF Core migrations.
7. The owner role is named "Owner" (data, not UI text); UI strings will be localised in the frontend.
8. Legal points (money flow, promotions/loyalty, privacy, e-invoicing) need review by a lawyer/accountant before real operation.

# API reference (current endpoints)

Base path `/api`. All endpoints need `Authorization: Bearer <accessToken>` unless marked **public**.
The tenant id is never accepted from the client on tenant endpoints; it is read from the verified token.
JSON uses camelCase; enums are camelCase strings (for example `"underReview"`, `"needsInfo"`, `"active"`); unknown JSON fields are rejected.

| Method | Path | Auth / permission | Notes |
|---|---|---|---|
| GET | `/health` | public | Database connectivity |
| POST | `/business/start` | public, 5/min/IP | Body `{email}`. Always 204. Emails a single-use registration link (48 h) |
| POST | `/business/invite/check` | public | Body `{token}` -> `{email}`; 400 if used or expired |
| POST | `/business/register` | public, 5/min/IP | Body `{token, password, phone?, businessType, legalName, brandName?, taxCode, slug}`. Creates the owner (email already verified), company profile, Owner role and an **Active** store on the Trial plan |
| POST | `/auth/login` | public, 10/min/IP | Returns `accessToken` + `refreshToken`, or `needsTenantSelection` with the tenant list |
| POST | `/auth/refresh` | public, 20/min/IP | Rotates the refresh token; reuse of a spent token revokes the whole family |
| POST | `/auth/logout` | public | Revokes the token family; always 204 |
| GET | `/tenant/me` | `company.read` | Own tenant and company profile (no sensitive fields) |
| POST | `/tenant/submit` | `company.write` | `draft -> submitted` |
| POST | `/admin/tenants/{id}/transition` | `platform.tenant.review` | Review states only; suspend/terminate arrive in phase 1C |
| GET | `/roles/permissions` | `role.manage` | Permission catalog |
| GET | `/roles` | `role.manage` | Roles with permissions and member counts |
| POST | `/roles` | `role.manage` | Cannot grant permissions the caller does not hold |
| PATCH | `/roles/{id}` | `role.manage` | System roles immutable; newly added permissions are escalation-checked |
| DELETE | `/roles/{id}` | `role.manage` | Blocked while members or pending invitations use the role |
| GET | `/staff` | `staff.manage` | Members of the tenant |
| POST | `/staff/invitations` | `staff.manage` | Owner role cannot be assigned; token is emailed, never returned |
| POST | `/staff/invitations/accept` | public, 10/min/IP | Creates the account if needed (password required) and the membership |
| PATCH | `/staff/{membershipId}` | `staff.manage` | Change `roleId` / `status` (`active`, `disabled`); cannot touch self, the owner, or members above your permissions |

### Phase 2: commerce core
Money is whole VND (integer). Staff endpoints use the staff token; customer endpoints need a customer token issued by the store's own login (it carries that store's `tid`).

| Method | Path | Auth / permission | Notes |
|---|---|---|---|
| GET/POST | `/catalog/categories` | `product.read` / `product.write` | The category list is **fixed for the whole platform** (`PlatformCategories`). POST accepts only the name or slug of a platform category (400 otherwise) and stores the platform's own slug and name; 409 if the store already has it |
| GET | `/catalog/platform-categories` | `product.read` | The fixed list `[{slug, name, group, order}]` |
| PATCH/DELETE | `/catalog/categories/{id}` | `product.write` | Delete blocked while products or children exist |
| GET | `/catalog/products?q=&status=&page=&pageSize=` | `product.read` | `q` matches name or SKU (wildcards escaped) |
| POST | `/catalog/products` | `product.write` | At least one variant; plan quota `products` enforced (402) |
| GET/PATCH | `/catalog/products/{id}` | `product.read` / `product.write` | Activating needs one active variant |
| POST | `/catalog/products/{id}/variants` | `product.write` | SKU unique per tenant |
| PATCH | `/catalog/products/{id}/variants/{variantId}` | `product.write` | Price change never alters existing orders (snapshots) |
| GET | `/inventory?q=` | `product.read` | on hand / reserved / available per variant |
| POST | `/inventory/adjust` | `product.write` | Signed delta; cannot go below reserved |
| GET | `/inventory/{variantId}/movements` | `product.read` | Last 100 stock movements |
| GET | `/coupons` | `promotion.read` or `promotion.manage` | Staff who may only view coupons (and propose changes, see batch 31) use this |
| POST | `/coupons`, `/coupons/{id}/activate`, `/coupons/{id}/deactivate` | `promotion.manage` | Percent (1-100, optional cap) or fixed; limits, dates, minimum |
| GET/PUT | `/store-settings` | `company.read` / `company.write` | Shipping fee, free-shipping threshold, reservation windows |
| GET | `/orders?status=&q=` | `order.read` | |
| GET | `/orders/{id}` | `order.read` | |
| POST | `/orders/{id}/transition` | `order.update` | Targets `packed`, `shipped`, `delivered`, `cancelled`. `paid`/`refunded` belong to the payment module (phase 2B) |
| GET | `/store/{slug}/categories` | public | Active stores only (404 otherwise) |
| GET | `/store/{slug}/products?q=&category=&page=` | public | Active products only; `inStock` flag |
| GET | `/store/{slug}/products/{productSlug}` | public | Variants with `available` quantity |
| POST | `/store/{slug}/auth/register` | public, 5/min/IP | Customer account for this store; an existing customer email must supply its current password |
| POST | `/store/{slug}/auth/login` | public, 10/min/IP | Returns tokens bound to this store |
| GET/DELETE | `/cart` | customer | |
| PUT | `/cart/items` | customer | `{variantId, quantity}`; 0 removes; prices always from the catalog |
| POST | `/checkout/quote` | customer | Totals, coupon check, `canCheckout` |
| POST | `/checkout` | customer | COD or online. One transaction: coupon claim, stock reservation, order, cart cleared. 409 if stock ran out |
| GET | `/my/orders`, `/my/orders/{id}` | customer | Other customers' orders answer 404 |
| POST | `/my/orders/{id}/cancel` | customer | Only while `pending`; releases stock and the coupon use |

Order states: `pending -> paid | packed | cancelled`, `paid -> packed`, `packed -> shipped | cancelled`, `shipped -> delivered`, `paid|delivered -> refunded`.
COD orders go `pending -> packed` directly; online orders must be `paid` first. Reserved stock is released automatically when a pending order's `reservedUntil` passes (background job, every 60 s).

Try it locally: register a tenant, then as platform admin walk it through `submitted -> underReview -> approved -> active` with
`POST /admin/tenants/{id}/transition` (storefront and customer endpoints return 403/404 until the store is `active`).

### Phase 2B: payments (MoMo, VNPay) and refunds
Money flow A1: every tenant connects its own MoMo/VNPay merchant account; the platform never receives customer money. Secrets are stored AES-256-GCM encrypted (`Security:SecretsKey`) and are never returned by any endpoint.

| Method | Path | Auth / permission | Notes |
|---|---|---|---|
| GET | `/payment-gateways` | `payment.read` | Providers, merchant code, sandbox/live, active, `hasSecret` (no secrets) |
| PUT | `/payment-gateways/{vnPay\|moMo}` | `payment.config` | `merchantCode`, `secretKey` (VNPay hash secret / MoMo secretKey), `accessKey` (MoMo), `isSandbox`, `isActive`. Omit `secretKey` to keep the stored one |
| GET | `/store/{slug}/payment-methods` | public | `{cod: true, online: ["VnPay","MoMo"]}` |
| POST | `/checkout` with `"paymentMethod":"online"` | customer | Needs an active gateway. Stock is held for `reservationMinutes` (default 30) |
| POST | `/my/orders/{id}/pay` | customer | `{provider}` -> `{paymentId, redirectUrl}`; send the browser to `redirectUrl`. Each call is a new attempt |
| GET | `/payments/vnpay/ipn/{tenantId}` | gateway (signature) | VNPay IPN. Replies `{"RspCode","Message"}` (00 ok, 02 already, 97 bad signature, 04 amount, 01 not found) |
| GET | `/payments/vnpay/return/{tenantId}` | browser (signature) | Redirects to `{Payments:FrontendUrl}/payment-result?order=&status=paid\|failed\|unverified` |
| POST | `/payments/momo/ipn/{tenantId}` | gateway (signature) | MoMo IPN. 204 on success or duplicate, 400 on a bad signature |
| GET | `/payments/momo/return/{tenantId}` | browser (signature) | As above |
| GET | `/payments?status=&needsAttention=` , `/payments/{id}` | `payment.read` | `needsAttention` = money arrived but the order could not take it |
| GET | `/payments/ledger?from=&to=` | `settlement.read` | Received, refunded, net, per provider |
| GET | `/refunds?status=` , `/refunds/{id}` | `payment.read` | |
| POST | `/refunds` | `refund.request` | `{paymentId, amountVnd, reason}`; payment must be successful and the order `paid`, `delivered` or `cancelled` |
| POST | `/refunds/{id}/approve` , `/reject` | `refund.approve` | Four-eyes: the requester cannot approve (403) |
| POST | `/refunds/{id}/execute` | `refund.execute` | Calls the gateway. `succeeded`, `failed` (retry allowed) or stays `processing` when the outcome is unknown |
| POST | `/refunds/{id}/resolve` | `refund.execute` | `{succeeded, note}` after checking the gateway portal for a `processing` refund |

Callbacks are idempotent: the IPN and the browser return can arrive in any order and any number of times; exactly one settles the payment.
A fully refunded `paid` or `delivered` order becomes `refunded` (a `paid` order also releases its reserved stock). Partial refunds leave the order status unchanged.
To cancel a paid order before shipping: request a full refund. `paid -> cancelled` is intentionally not allowed.

Gateway setup for local testing: put your sandbox merchant data in via `PUT /payment-gateways/...`, expose the API with a tunnel (for example `ngrok http 3001`)
and set `Payments:PublicApiUrl` to the tunnel URL, because VNPay/MoMo must reach `/payments/.../ipn/{tenantId}` from the internet.

## Example
```bash
curl -X POST localhost:3001/api/business/start -H 'content-type: application/json' -d '{"email":"owner@shop.test"}'
# copy the token from the link printed in the API log (DevMailer), then:
curl -X POST localhost:3001/api/business/register -H 'content-type: application/json' -d '{
  "token":"<TOKEN>","password":"a-very-long-password-1","businessType":"enterprise",
  "legalName":"Shop Co Ltd","taxCode":"0312345678","slug":"shop-co"}'
curl -X POST localhost:3001/api/auth/login -H 'content-type: application/json' \
  -d '{"email":"owner@shop.test","password":"a-very-long-password-1"}'
```


## Phase 2C - VIP tiers and loyalty points

Staff (permissions `loyalty.read`, `loyalty.manage`, `loyalty.adjust`):

| Method | Path | Purpose |
|---|---|---|
| GET / PUT | `/api/loyalty/config` | Program on/off, `earnVndPerPoint`, `pointValueVnd`, `maxRedeemPercent` |
| GET / POST | `/api/loyalty/tiers` | List / create a tier (`name`, `minSpendVnd`, `discountPercent` 0-30, `freeShipping`, `pointsMultiplierPercent` 100-500) |
| PUT / DELETE | `/api/loyalty/tiers/{id}` | Change / delete a tier (customers are re-tiered automatically) |
| GET | `/api/loyalty/customers?q=&page=&pageSize=` | Customers with tier, points and lifetime spend |
| POST | `/api/loyalty/customers/{accountId}/adjust` | Manual points change (`points` +/-, `note` required, never below 0) |

Customer:

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/my/loyalty` | Tier, perks, points, next tier progress, last 50 point entries |
| POST | `/api/checkout/quote` | Now accepts `pointsToRedeem` (clamped); returns `tierDiscountVnd`, `tierName`, `pointsToRedeem`, `pointsDiscountVnd`, `maxRedeemablePoints`, `pointsBalance` |
| POST | `/api/checkout` | Now accepts `pointsToRedeem` (strict: more than allowed is a 400) |

Rules: discounts apply in this order: coupon, VIP percentage, points, then shipping (free for tiers with free shipping, otherwise
the flat fee / free-over threshold judged after all discounts). Points are earned when an order is **delivered** on the net
merchandise value (shipping excluded) times the tier multiplier. Cancelling an order returns the redeemed points. Refunding a
delivered order takes the earned points and the spend back (the balance never goes below 0) and the tier is recalculated.
Every change is a row in `points_entries` (unique per order and kind, so nothing is booked twice).


## Phase 3 additions used by the web UI

| Method | Path | Auth | Notes |
|---|---|---|---|
| GET | `/api/me` | any signed-in user | `userId`, `email`, `userType`, `tenantId/slug/name/status`, `permissions[]` (the browser only uses it to pick menus; the server still checks every call) |
| GET | `/api/admin/tenants?status=&q=` | `platform.tenant.review` | All stores, newest first (max 200), for the platform admin console |


## Marketplace front page (public, no token)

Only `active` products of `active` stores are listed, **and only when the product sits in one of the platform's fixed categories**
(`Ecom.Domain.PlatformCategories`, 35 entries). Stores keep their own category rows, but the marketplace matches them by slug, so every
store's `ao-nam` is one category and shoppers always see the platform's name. A product with no category, or with a category outside the
list, stays in its store (staff can see and fix it) but is not listed on the marketplace. There is no `other` bucket any more.

| Method | Path | Notes |
|---|---|---|
| GET | `/api/market/platform-categories` | The fixed list `[{slug, name, group, order}]` (public: the registration page shows it) |
| GET | `/api/market/categories?q=` | `[{slug, name, productCount}]`, biggest first. `q` narrows the counts to a search |
| GET | `/api/market/sections?q=&perSection=8` | The front page: up to 12 blocks `{slug, name, total, items[]}`, newest products first (`perSection` 1-24) |
| GET | `/api/market/products?q=&category=&store=&page=&pageSize=` | Paged list (max 50). `category` is a platform category slug; each card carries `categorySlug`, `categoryName` |
| GET | `/api/market/stores` | Active stores that have at least one listable product `{slug, name, ordersSold}` |

Every marketplace card also names the seller and shows trust signals (batch 30): `snippet` (the first 140 characters of the description, cut at a word),
`brand` (the store's brand name), `legalName` (its registered business name), `storeOrdersSold` (orders the store has **delivered**: this is what the public
sees as "orders sold") and `rating` / `reviewCount` (average and number of visible reviews). They are read with one grouped query per fact, not one per card.

## Phase 4: AI customer-care assistant

Configuration: set the provider key outside source control, e.g. `dotnet user-secrets set "Ai:ApiKey" "<key>" --project src/Ecom.Api`
or the environment variable `Ai__ApiKey`. Without a key the assistant answers with the fallback message and hands the chat to staff.
Other options (`Ai:Model`, `Ai:MaxTokens`, `Ai:DailyRepliesPerTenant`, `Ai:FallbackMessage`) are in `appsettings.json`.

Storefront (public; a valid customer token is optional and unlocks order and points lookups):

| Method | Path | Notes |
|---|---|---|
| GET | `/api/store/{slug}/chat/status` | `enabled`, `assistantName`, `allowAnonymous` (the UI hides the button when disabled) |
| POST | `/api/store/{slug}/chat` | Body `{ conversationId?, message, toStaff? }`. First call returns `conversationId` and a one-time `secret` (the secret only matters for a guest; see the note below the table). With `toStaff: true` (the chat window's Staff tab) the message goes to the team and the assistant stays out of it: a new conversation starts as `needsHuman` with reason "Customer asked to talk to staff", a handed-back one goes to the team again, a closed one answers 409. Rate limited (30/min per IP) |
| GET | `/api/store/{slug}/chat/latest` | Signed-in shopper: their latest open conversation **with the assistant** (status `ai`, never handed to the team, within 7 days), or `{ thread: null }`; the assistant tab reopens it on any device |
| GET | `/api/store/{slug}/chat/staff` | Signed-in shopper: their latest 8 conversations in which the team took part or was asked to (any status), oldest first, each with its messages: the Staff tab. Guests get an empty list and reopen their conversations by id and secret |
| GET | `/api/store/{slug}/chat/{id}` | Poll for staff replies |

A conversation belongs to one identity, and only that identity can read or continue it. One a guest started opens only with its secret, sent in header `X-Chat-Secret` (only its SHA-256 hash is stored), and only while no customer is signed in. One a signed-in customer started opens only for that same account: the secret does not open it, so a browser that has signed out, or another account, gets `404` (the same answer as for an unknown id). A customer who signs in therefore starts a new conversation, and what was typed as a guest never joins the account's chats; the chat window forgets the guest's conversation when someone signs in or out.

Staff:

| Method | Path | Permission |
|---|---|---|
| GET / PUT | `/api/ai/config` | `ai.configure` (name, guidance, guests allowed; there is no on/off: the assistant is on in every store) |
| GET | `/api/chat/conversations?status=` | `chat.reply` |
| GET | `/api/chat/conversations/{id}` | `chat.reply` |
| POST | `/api/chat/conversations/{id}/reply` | `chat.reply` (assistant pauses until `resume-ai`) |
| POST | `/api/chat/conversations/{id}/close`, `/resume-ai` | `chat.reply` |

Safety: the model only has read-only tools; tenant and customer come from the server, never from the model. It cannot place,
change, cancel or refund orders. Database transactions are not held open during the model call.


### Delivery zones and complaints (batch 29; run `docs/upgrade-batch29.sql` on an existing database)

Delivery (staff). A zone matches a shipping address when one of its keywords appears in it (no diacritics, whole words); keyword `*` matches everything. Zones are tried by `sortOrder`. Orders placed from `cutoffHour` (Vietnam time) are prepared the next day.

| Method | Path | Permission |
|---|---|---|
| GET | `/api/delivery` | `company.read`: `{ cutoffHour, window, zones[] }` |
| PUT | `/api/delivery/settings` | `company.write`: body `{ cutoffHour?, window? }` |
| POST / PUT / DELETE | `/api/delivery/zones[/{id}]` | `company.write`: body `{ name, keywords, minDays, maxDays, sortOrder, isActive }` (30 zones at most) |
| GET | `/api/delivery/estimate?address=` | `company.read`: what a customer with this address would be told now |

Complaints (staff; the assistant creates them for a signed-in customer in batch 30). Statuses: `new`, `inProgress`, `resolved`, `rejected`. A closed complaint cannot be reopened, and closing needs a note, which the customer later reads.

| Method | Path | Permission |
|---|---|---|
| GET | `/api/complaints?status=&page=&pageSize=` | `chat.reply`: open ones first |
| GET | `/api/complaints/{id}` | `chat.reply`: `{ complaint, customer, phone, conversationId, orderId }` (`orderId` and `conversationId` let the dashboard link to the order and the chat) |
| POST | `/api/complaints/{id}/update` | `chat.reply`: body `{ status, note? }` |

Limits: 5 complaints per customer per 24 hours; one open complaint per order and kind.

Dashboard (batch 31): **Delivery times** (Store menu: cut-off hour, delivery window text, zones, "try an address") and **Complaints** (Customers menu: list with status filter, ticket page with Start handling / Resolve / Reject and the answer the customer reads). The chat inbox opens a conversation from `/dashboard/chat?open={conversationId}`.


### Product reviews, store profile and assistant product cards (batch 30; run `docs/upgrade-batch30-reviews.sql` on an existing database)

Tables `product_reviews` and `review_media` (both with `tenant_id`, row-level security like every other table).
A review belongs to one **delivered** order line (`order_item_id` is unique, so a line is reviewed once) and carries 1-5 stars, an optional comment of up to 2000 characters,
and either up to 6 photos (JPEG, PNG or WebP, 3 MB each) or one video (MP4 or MOV, at most 15 seconds, 25 MB). File types are decided from the first bytes and the video length from the
movie header (`mvhd`) of the file itself, never from the file name or the form (`Reviews/MediaProbe.cs`); 15.5 s is accepted because phones write 15.02 s for a 15 s clip.

| Method | Path | Notes |
|---|---|---|
| GET | `/api/store/{slug}` | Now `{slug, name, brand, legalName, ordersSold, rating, reviewCount}` |
| GET | `/api/store/{slug}/profile` | Same facts as above |
| GET | `/api/store/{slug}/products/{product}/reviews?rating=&page=&pageSize=` | Public. `{summary:{average,count,histogram[5]}, items[], page, pageSize, total}`; names are masked (`N*** An`) |
| GET | `/api/store/{slug}/reviews/media/{id}` | Public photo or video of a visible review (range requests enabled so videos can be skipped through) |
| GET | `/api/store/{slug}/products/cards?slugs=a,b` | Up to 6 product cards in the order asked plus `store` facts; used by the assistant's chat window |
| GET | `/api/my/reviews/product/{product}` | Customer token: `{reviewable[], mine[]}`: delivered order lines not yet reviewed, and the shopper's own reviews |
| POST | `/api/my/reviews` | Customer token, `multipart/form-data`: `orderItemId`, `rating`, `comment?`, `files` (repeat). 409 when the order is not delivered or the line was already reviewed; 400 for bad files. 10 per minute per IP |
| DELETE | `/api/my/reviews/{id}` | The shopper removes their own review and its files |
| GET | `/api/reviews?status=&rating=&unreplied=&page=` | `chat.reply`: the store's reviews, hidden ones included |
| POST | `/api/reviews/{id}/reply` | `chat.reply`: body `{ text }`; empty text removes the public answer |
| POST | `/api/reviews/{id}/visibility` | `product.write`: body `{ hidden }`. A hidden review leaves the product page, the averages and the public file URL |
| GET | `/api/reviews/media/{id}` | `chat.reply`: the file of any review, hidden ones included (the dashboard fetches it with the token) |

No new permission was added on purpose: new permission codes do not reach roles that already exist, so the existing `chat.reply` and `product.write` are reused.

**Assistant product cards.** `search_products` and `get_product` now also return a `seller` block (`store`, `brand`, `businessName`, `ordersDelivered`) and, when a product has reviews, `rating` and `reviewCount`; the system prompt asks the assistant to say once, in a few words, who supplies the products.
The picture, price and link are **not** written by the model: the server records which products the tools showed in the turn, keeps those whose name the reply mentions (whole name, or 70% of its words) and appends a last line `[[products:slug-a,slug-b]]` (at most 4). The chat window removes that line and draws the cards from `/products/cards`; the line is also cut from the history sent to the model, a line the model writes itself is dropped, and a slug that is not an Active product of the store gets no card.

### Assistant ordering, delivery estimates and complaints (batch 30)

No new HTTP endpoints: the assistant (`POST /api/store/{slug}/chat`) gets new tools. Guests only get `estimate_delivery`; everything else needs a signed-in shopper of that store.

| Tool | What it does |
|---|---|
| `estimate_delivery(address)` | Zone, earliest/latest date and the cut-off rule from the store's delivery zones (batch 29). `get_shipping_policy` now lists the zones; `get_order_status` adds `estimatedDelivery` for orders not yet delivered. |
| `draft_order_add_item`, `draft_order_set_delivery`, `draft_order_show`, `draft_order_cancel` | Build a draft order (kept in memory for 30 minutes, ids only). Prices, stock and VIP discount are read from the catalogue each time. |
| `place_order` | Places the draft as a cash-on-delivery order (no coupon, points or online payment), with the order note "Đặt qua trợ lý AI" and `via: assistant` in the audit log. |
| `create_complaint`, `get_my_complaints` | File a ticket (`KN...`) and read the customer's own tickets, including the team's note. |

How an order is protected (all enforced by the server, not by the prompt):
1. The server builds the order summary from catalogue prices and appends it to the assistant's reply; only after that reply is stored is the draft version marked as shown.
2. `place_order` works only if the customer was shown exactly the current version, the customer's very next message is a clear confirmation (`Ai/OrderConfirmation.cs`: short, contains "xác nhận / đặt đi / ok ..." and nothing else, no question, refusal or change request), the draft is complete, stock is still there and the limits hold.
3. Limits (configuration section `Ai`): `OrderMaxUnits` (default 10 items), `OrderMaxTotalVnd` (default 5,000,000) and `OrderMaxPerHour` (default 3 orders per customer per hour). Larger orders go through the website or the team.
4. The reply always ends with the server-built order confirmation (number, items, total, delivery estimate), so the number never depends on the model quoting it; a ticket number is added the same way when the model did not quote it.

Drafts live in the memory of one API process: after a restart (or with several API servers behind a load balancer without sticky sessions) the customer is simply asked to confirm the order again.

### Staff propose, the owner approves (batch 31; run `docs/upgrade-batch31-approvals.sql` on an existing database)

Staff roles no longer edit the catalogue, stock or coupons directly. They send a proposal; nothing changes until a person with `change.approve` (the owner role) accepts it, and then the stored payload is applied through the same service the direct edit uses (same quota, unique-SKU and stock-below-reserved rules).

| Method | Path | Permission | Notes |
|---|---|---|---|
| GET | `/changes?status=&page=&pageSize=` | `change.request` or `change.approve` | Approvers see every proposal of the store; everyone else sees only their own |
| POST | `/changes` | `change.request` | `{kind, targetId?, parentId?, reason?, payload}`. The proposer must hold the read permission of the thing (`product.read`, or `promotion.read` for coupons). The payload is validated like the direct edit (unknown fields and out-of-range values are 400), and the current values are stored beside it so the approver sees "from, to". At most 50 proposals waiting per person (409) |
| POST | `/changes/{id}/approve` | `change.approve` | `{note?}`. 409 if already decided, 403 if the approver is the proposer or lacks the write permission of that kind (`product.write` / `promotion.manage`). If applying fails (for example the SKU is taken now) the proposal goes back to waiting and the error is returned |
| POST | `/changes/{id}/reject` | `change.approve` | `{note?}`. Same four-eyes rule |
| POST | `/changes/{id}/cancel` | `change.request` | Only the proposer, only while waiting |

Kinds and payloads (the payload is the body of the direct endpoint): `product.create` (new product with variants), `product.update` (`targetId` = product), `variant.add` (`parentId` = product), `variant.update` (`parentId` = product, `targetId` = variant), `stock.adjust` (`targetId` = variant, same body as `/inventory/adjust`), `coupon.create`, `coupon.activate`, `coupon.deactivate` (`targetId` = coupon, empty payload). Audit actions: `change.requested`, `change.approved`, `change.rejected`, `change.cancelled`.

Not proposable on purpose: anything the system calculates. VIP tier and points follow the loyalty rules automatically, so staff only view them (`loyalty.read`); there is no point-adjustment proposal.

Ready-made staff roles created with every store (and by the upgrade script for existing stores): **Customer support** (chat, orders and products read-only, loyalty read), **Sales & warehouse** (orders read/update, products and coupons read, may propose), **Store manager** (the above plus chat, reports, audit trail, payments read and refund requests). The owner role implicitly holds every permission.

#### Managing the team and following what they do (batch 31)

Every write a team member makes is an audit entry carrying their user id, and the owner can read it per person.

| Method | Path | Permission | Notes |
|---|---|---|---|
| GET | `/staff` | `staff.manage` | Each member now also has `userId`, `lastSignInAt` (last `auth.login`), `lastActiveAt` (last audit entry of any kind) and `actionsLast7Days` (audit entries in the last 7 days, sign-ins not counted) |
| GET | `/staff/{membershipId}/activity?page=&pageSize=` | `staff.manage` | Everything that member did in this store, newest first (audit entries whose actor is that person); 404 for an unknown member |
| PATCH | `/staff/{membershipId}` | `staff.manage` | `{roleId?, status?}`: change the role or switch the account off/on (as before; the web app now has a role dropdown and a confirmation). A person switched off loses access at once, because permissions are read on every request |
| GET | `/audit?action=&actorId=&from=&to=` | `audit.read` | `actorId` is new: only that person's entries. `action` is a prefix (`auth`, `chat`, `change`, `order`, ...) |

Actions added to the trail in this batch: `auth.login` (a successful sign-in to a store, with the portal used), `chat.replied` (a staff reply in Customer chat, with the length only, the text stays in the conversation), and `change.requested/approved/rejected/cancelled` (proposals). Everything else a team member can change already wrote an audit entry (orders, products, variants, categories, images, inventory and transfers, warehouses, coupons, store settings, delivery, loyalty, refunds, payments, complaints, review replies and visibility, AI settings, staff and roles, imports and exports, billing). Reading is not logged, and neither are failed sign-ins (an anonymous caller could otherwise fill a store's trail by guessing an email).

## Health (Phase 5)

| Method | Path | Notes |
|---|---|---|
| GET | `/api/health/live` | Liveness, no database call |
| GET | `/api/health` | Readiness, 503 when the database is unreachable |


### Choosing the model provider (Phase 4)

`Ai:Provider` is `anthropic` (default) or `gemini`. For Gemini, create a key in Google AI Studio and set:
```
dotnet user-secrets set "Ai:Provider" "gemini" --project src/Ecom.Api
dotnet user-secrets set "Ai:ApiKey" "<your key>" --project src/Ecom.Api
dotnet user-secrets set "Ai:GeminiModel" "<model id>" --project src/Ecom.Api   # default gemini-2.5-flash; list ids: GET https://generativelanguage.googleapis.com/v1beta/models (header x-goog-api-key)
```
Restart the API after changing these. The Gemini adapter replays `thoughtSignature` with each function call, as the API requires.

## Catalog JSON import
`POST /data/import/catalog-json` (perm `data.import`), body `{json, dryRun?}`. Format:
`{"products":[{"name","description?","status?","category?","variants":[{"sku","name","priceVnd","compareAtPriceVnd?","weightGrams?","stock?"}]}]}`.
`category` is the name or slug of a platform category (accents and case ignored). The CSV import has the same optional `category` column.
A product whose category is missing or not on the platform list is still saved, but it is not listed on the marketplace; the response
carries `warnings: [{row, message}]` for those products (errors still stop the whole import).
Products default to Active; `stock` creates the first stock level in the default warehouse (existing levels are never overwritten). Same validation, quota and all-or-nothing rules as the CSV import.

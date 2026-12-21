# MOSA Frontend (Next.js 14, App Router, TypeScript)

MOSA stands for **Multi-tenant Online Store Assistant**. The shared brand mark combines a shopping bag/storefront, the letter M, and a small assistant chat bubble. Brand assets are available at `public/mosa-logo.svg` and `public/mosa-icon.svg`.


Three role-based areas on one app:

| Area | Path | Who |
|---|---|---|
| Storefront | `/s/{slug}` (+ `/cart`, `/orders`, `/account`, `/login`, `/register`) | Shoppers (a separate session per store) |
| Back office | `/dashboard/*` | Store owner and staff. Menus are built from `GET /api/me` permissions; the API still enforces every permission |
| Platform console | `/platform` | Platform administrators (approve stores) |
| Shared | `/`, `/login`, `/register` (store registration), `/payment-result` | |

## Run

```powershell
cd frontend
copy .env.example .env.local      # NEXT_PUBLIC_API_URL=http://localhost:3001/api
npm install
npm run dev                        # http://localhost:3000
```
The API must be running on port 3001 and `Cors:Origins` must contain `http://localhost:3000` (already set in `appsettings.Development.json`).

## Notes
* Money is whole VND; enums travel as camelCase strings; the API rejects unknown JSON fields, so the forms send exactly the documented fields.
* Sessions: access token (15 min) + refresh token in `localStorage`, refreshed automatically on a 401. Phase 5 moves them to httpOnly cookies behind a server-side proxy.
* Online payments redirect the browser to MoMo / VNPay; they return to `/payment-result`.

## Language selection
* The MOSA interface supports English (`EN`) and Vietnamese (`VI`). Use the language switch in the page header or sign-in card.
* The selected language is saved in `localStorage` under `ecom-language` and restored on the next visit.
* API requests include the matching `Accept-Language` header. Dates and numbers follow the selected locale; prices remain in VND.
* User-entered content such as store names, product names and descriptions is preserved as entered and is not automatically machine-translated.

## Marketplace home visual refresh
* The public marketplace homepage now follows the supplied MOSA retail reference: red search header, white category rail, campaign hero, four service highlights and denser product cards.
* `public/mosa-hero-products.png` is the isolated product-stage artwork extracted from the supplied reference image; the headline, controls, categories and products remain native frontend elements.
* The refresh is presentation-only. API clients, DTOs, authentication, tenant permissions, cart and checkout logic are unchanged.
* A project `tsconfig.json` and `next-env.d.ts` are included so the `typecheck` script has a TypeScript project configuration.

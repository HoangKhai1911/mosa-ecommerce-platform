"use client";
import { useLanguage } from "@/lib/i18n";
import Link from "next/link";
import { useParams, useRouter } from "next/navigation";
import { useCallback, useEffect, useState } from "react";
import { get, post, pub, put, type Scope } from "@/lib/api";
import { num, vnd } from "@/lib/format";
import { useSignedIn } from "@/lib/hooks";
import type { Order, PaymentMethods, QuoteView, ShopperProfile } from "@/lib/types";
import { Alert, ErrorText, Field, Loading } from "@/components/ui";

const couponMessage = (code: string) => ({
  "Coupon not found": "This coupon code was not found.",
  Inactive: "This coupon is currently inactive.",
  NotStarted: "This coupon is not valid yet.",
  Expired: "This coupon has expired.",
  UsageLimitReached: "This coupon has reached its usage limit.",
  BelowMinimum: "Your order does not meet the minimum spend for this coupon.",
} as Record<string, string>)[code] ?? code;

/** People type phone numbers with spaces, dots or dashes ("0987 654 321"); the server wants digits only. */
const cleanPhone = (value: string) => value.replace(/[\s.\-()]/g, "");
const phoneOk = (value: string) => /^(\+84|0)\d{9,10}$/.test(cleanPhone(value));

export default function CartPage() {
  const { t } = useLanguage();
  const { slug } = useParams<{ slug: string }>();
  const scope: Scope = `shop:${slug}`;
  const router = useRouter();
  const { signedIn, ready } = useSignedIn(scope);

  const [quote, setQuote] = useState<QuoteView | null>(null);
  const [methods, setMethods] = useState<PaymentMethods | null>(null);
  const [coupon, setCoupon] = useState("");
  const [appliedCoupon, setAppliedCoupon] = useState("");
  const [points, setPoints] = useState(0);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  // True while a quantity box holds a value that has not been saved yet, so "Place order" cannot use stale quantities.
  const [qtyPending, setQtyPending] = useState(false);
  // Bumped when the server refuses a quantity, so the boxes show the quantities the cart really has again.
  const [qtyReset, setQtyReset] = useState(0);
  const [ship, setShip] = useState({ shipName: "", shipPhone: "", shipAddress: "", note: "" });
  const [method, setMethod] = useState<"cod" | "online">("cod");
  const [provider, setProvider] = useState("");

  const reload = useCallback(async () => {
    try {
      const q = await post<QuoteView>(scope, "/checkout/quote", { ...(appliedCoupon ? { couponCode: appliedCoupon } : {}), pointsToRedeem: points });
      setQuote(q);
      setError(null);
    } catch (e) {
      setError(e instanceof Error ? e.message : "Unable to load your cart.");
    }
  }, [scope, appliedCoupon, points]);

  useEffect(() => { if (ready && signedIn) void reload(); }, [ready, signedIn, reload]);
  useEffect(() => {
    if (!ready || !signedIn) return;
    get<ShopperProfile>("shopper", "/market/me").then((p) => {
      setShip((s) => (s.shipName || s.shipPhone || s.shipAddress ? s : {
        ...s, shipName: p.lastShipping?.name ?? p.fullName, shipPhone: p.lastShipping?.phone ?? p.phone ?? "", shipAddress: p.lastShipping?.address ?? "",
      }));
    }).catch(() => undefined);
  }, [ready, signedIn]);
  useEffect(() => {
    pub<PaymentMethods>(`/store/${slug}/payment-methods`).then((m) => {
      setMethods(m);
      if (m.online.length > 0) setProvider(m.online[0]);
      if (!m.cod && m.online.length > 0) setMethod("online");
    }).catch(() => setMethods({ cod: true, online: [] }));
  }, [slug]);

  async function setQty(variantId: string, quantity: number) {
    setQtyPending(true);
    try {
      await put(scope, "/cart/items", { variantId, quantity });
      window.dispatchEvent(new Event("ecom-cart"));
      await reload();
    } catch (e) {
      setError(e instanceof Error ? e.message : "Unable to update your cart.");
      setQtyReset((n) => n + 1);
    } finally {
      setQtyPending(false);
    }
  }

  async function checkout() {
    setBusy(true);
    setError(null);
    try {
      const order = await post<Order>(scope, "/checkout", {
        shipName: ship.shipName, shipPhone: cleanPhone(ship.shipPhone), shipAddress: ship.shipAddress,
        ...(ship.note ? { note: ship.note } : {}), paymentMethod: method,
        ...(appliedCoupon ? { couponCode: appliedCoupon } : {}), pointsToRedeem: quote?.pointsToRedeem ?? 0,
      });
      window.dispatchEvent(new Event("ecom-cart"));
      if (method === "online" && provider) {
        const r = await post<{ paymentId: string; redirectUrl: string }>(scope, `/my/orders/${order.id}/pay`, { provider: provider.charAt(0).toLowerCase() + provider.slice(1) });
        window.location.href = r.redirectUrl;
        return;
      }
      router.push(`/s/${slug}/orders/${order.id}`);
    } catch (e) {
      setError(e instanceof Error ? e.message : "Unable to place your order.");
    } finally {
      setBusy(false);
    }
  }

  if (ready && !signedIn) {
    return <div className="cart-gate"><div className="cart-gate-icon">{t("🛍")}</div><h1>{t("Sign in to view your cart")}</h1><p className="muted">{t("Sign in to this store to manage your cart and continue checkout.")}</p><Link className="btn accent" href={`/login?next=${encodeURIComponent(`/s/${slug}/cart`)}`}>{t("Sign in")}</Link><Link href={`/s/${slug}`}>{t("Continue shopping")}</Link></div>;
  }
  if (!quote) return <div className="cart-loading"><ErrorText error={error} /><Loading loading={!error} /></div>;
  if (quote.lines.length === 0) return <div className="cart-empty"><div className="cart-empty-icon">{t("🛒")}</div><span className="detail-kicker">{t("YOUR SHOPPING CART")}</span><h1>{t("Your cart is empty")}</h1><p className="muted">{t("Explore the store and add products you love.")}</p><Link className="btn accent" href={`/s/${slug}`}>{t("Explore products")}{" "}<span aria-hidden>{t("→")}</span></Link></div>;

  const addressOk = ship.shipName.trim().length >= 2 && phoneOk(ship.shipPhone) && ship.shipAddress.trim().length >= 5;
  const totalQuantity = quote.lines.reduce((sum, line) => sum + line.quantity, 0);

  return (
    <div className="cart-page">
      <div className="cart-heading">
        <div><div className="detail-kicker"><span className="detail-kicker-dot" /> {t("SECURE CHECKOUT")}</div><h1>{t("Your shopping cart")}</h1><p className="muted">{t("Review your items and shipping details, then complete your order.")}</p></div>
        <div className="cart-progress"><span className="cart-progress-step active"><b>{t("1")}</b> {t("Cart")}</span><i /><span className="cart-progress-step active"><b>{t("2")}</b> {t("Shipping")}</span><i /><span className="cart-progress-step"><b>{t("3")}</b> {t("Complete")}</span></div>
      </div>
      <ErrorText error={error} />

      <div className="cart-layout">
        <div className="cart-main-column">
          <section className="cart-panel">
            <div className="cart-panel-heading"><div><h2>{t("Selected items")}</h2><p className="muted small">{quote.lines.length === 1 ? t("1 product ·") : `${quote.lines.length} ${t("products ·")}`}{" "}{totalQuantity === 1 ? t("1 item") : `${totalQuantity} ${t("items")}`}</p></div><Link className="text-link" href={`/s/${slug}`}>{t("＋ Add more")}</Link></div>
            <div className="cart-items">
              {quote.lines.map((line) => (
                <article className="cart-item" key={line.variantId}>
                  <div className="cart-item-art"><span aria-hidden>{t("▧")}</span></div>
                  <div className="cart-item-info">
                    <h3>{line.productName}</h3><p className="muted small">{t("Variant:")}{" "}{line.variantName}</p><p className="muted tiny">{t("SKU:")}{" "}{line.sku}</p>
                    {!line.purchasable && <span className="badge bad">{t("Product is no longer available")}</span>}
                    {line.purchasable && line.available < line.quantity && <span className="badge warn">{t("Only")}{" "}{line.available} {t("left")}</span>}
                    <div className="cart-item-mobile-price">{vnd(line.unitPriceVnd)}</div>
                  </div>
                  <div className="cart-item-unit"><span className="muted tiny">{t("Unit price")}</span><strong>{vnd(line.unitPriceVnd)}</strong></div>
                  <div className="cart-item-quantity"><span className="muted tiny">{t("Quantity")}</span><input key={`${line.variantId}-${line.quantity}-${qtyReset}`} aria-label={`Quantity for ${line.productName}`} type="number" min={1} max={99} step={1} defaultValue={line.quantity}
                    onChange={(e) => setQtyPending(Math.floor(Number(e.target.value)) !== line.quantity)}
                    onKeyDown={(e) => { if (e.key === "Enter") e.currentTarget.blur(); }}
                    onBlur={(e) => {
                      const n = Math.floor(Number(e.target.value));
                      if (n >= 1 && n !== line.quantity) void setQty(line.variantId, Math.min(99, n));
                      else { e.target.value = String(line.quantity); setQtyPending(false); }
                    }} /></div>
                  <div className="cart-item-total"><span className="muted tiny">{t("Line total")}</span><strong>{vnd(line.lineTotalVnd)}</strong><button type="button" className="cart-remove" onClick={() => void setQty(line.variantId, 0)}>{t("Remove")}</button></div>
                </article>
              ))}
            </div>
          </section>

          <section className="cart-panel">
            <div className="cart-panel-heading"><div><h2>{t("Shipping information")}</h2><p className="muted small">{t("Enter accurate details so the store can contact you about delivery.")}</p></div><span className="cart-panel-icon">{t("⌖")}</span></div>
            <div className="checkout-fields">
              <Field name={t("Recipient full name")}><input autoComplete="name" value={ship.shipName} onChange={(e) => setShip({ ...ship, shipName: e.target.value })} placeholder={t("Alex Morgan")} /></Field>
              <Field name={t("Phone number")}><input autoComplete="tel" inputMode="tel" value={ship.shipPhone} onChange={(e) => setShip({ ...ship, shipPhone: e.target.value })} placeholder={t("0901234567")} aria-invalid={ship.shipPhone !== "" && !phoneOk(ship.shipPhone)} />{ship.shipPhone !== "" && !phoneOk(ship.shipPhone) && <span className="field-error" role="alert">{t("Enter a phone number such as 0901234567 or +84901234567.")}</span>}</Field>
              <div className="checkout-field-wide"><Field name={t("Shipping address")}><input autoComplete="street-address" value={ship.shipAddress} onChange={(e) => setShip({ ...ship, shipAddress: e.target.value })} placeholder={t("Street address, ward, district, city/province")} /></Field></div>
              <div className="checkout-field-wide"><Field name={t("Note to seller (optional)")}><textarea rows={3} value={ship.note} onChange={(e) => setShip({ ...ship, note: e.target.value })} placeholder={t("e.g. Please call before delivery...")} /></Field></div>
            </div>
            {!addressOk && <p className="form-hint">{t("Enter a recipient name, a valid phone number, and a complete address.")}</p>}
          </section>

          <section className="cart-panel">
            <div className="cart-panel-heading"><div><h2>{t("Payment method")}</h2><p className="muted small">{t("Choose your preferred payment method.")}</p></div><span className="cart-panel-icon">{t("◈")}</span></div>
            <div className="payment-options">
              {methods?.cod !== false && <div className={`payment-option ${method === "cod" ? "selected" : ""}`}><label htmlFor="payment-cod"><input id="payment-cod" type="radio" name="pm" checked={method === "cod"} onChange={() => setMethod("cod")} /><span className="payment-option-icon">{t("₫")}</span><span><strong>{t("Cash on delivery")}</strong><small>{t("Pay when your order is delivered.")}</small></span><span className="payment-radio" /></label></div>}
              {(methods?.online ?? []).length > 0 && <div className={`payment-option ${method === "online" ? "selected" : ""}`}><label htmlFor="payment-online"><input id="payment-online" type="radio" name="pm" checked={method === "online"} onChange={() => setMethod("online")} /><span className="payment-option-icon blue">{t("▣")}</span><span className="payment-option-copy"><strong>{t("Online payment")}</strong><small>{t("Continue to the payment gateway after placing your order.")}</small></span><span className="payment-radio" /></label>{method === "online" && <select value={provider} onChange={(e) => setProvider(e.target.value)} aria-label={t("Payment provider")}>{methods!.online.map((p) => <option key={p} value={p}>{p}</option>)}</select>}</div>}
              {methods && !methods.cod && methods.online.length === 0 && <Alert kind="warn">{t("This store has not configured an available payment method.")}</Alert>}
            </div>
          </section>
        </div>

        <aside className="cart-side-column">
          <section className="cart-panel coupon-panel">
            <div className="cart-panel-heading"><div><h2>{t("Your offers")}</h2><p className="muted small">{t("Enter a coupon code if you have one.")}</p></div><span className="cart-panel-icon green">{t("%")}</span></div>
            <form className="coupon-form" onSubmit={(e) => { e.preventDefault(); setAppliedCoupon(coupon.trim()); }}>
              <input aria-label={t("Coupon code")} placeholder={t("Enter coupon code")} value={coupon} onChange={(e) => setCoupon(e.target.value)} />
              <button className="secondary" type="submit" disabled={!coupon.trim()}>{t("Apply")}</button>
            </form>
            {appliedCoupon && (quote.couponCode
              ? <div className="applied-coupon"><span>{t("✓ Coupon")}{" "}{appliedCoupon} {t("applied")}</span><button type="button" onClick={() => { setCoupon(""); setAppliedCoupon(""); }}>{t("Remove")}</button></div>
              : quote.couponProblem ? <div className="applied-coupon problem"><span>{t("Coupon")}{" "}{appliedCoupon} {t("is not applied")}</span><button type="button" onClick={() => { setCoupon(""); setAppliedCoupon(""); }}>{t("Remove")}</button></div> : null)}
            {quote.couponProblem && <Alert kind="warn">{t(couponMessage(quote.couponProblem))}{" "}{t("Fix this or remove the coupon to place your order.")}</Alert>}
            {quote.maxRedeemablePoints > 0 && <div className="points-field"><Field name={`Available points: ${num(quote.pointsBalance)}`}><input type="number" min={0} max={quote.maxRedeemablePoints} value={points} onChange={(e) => setPoints(Math.max(0, Math.min(quote.maxRedeemablePoints, Math.floor(Number(e.target.value) || 0))))} /></Field><button type="button" className="text-link" onClick={() => setPoints(quote.maxRedeemablePoints)}>{t("Use maximum (")}{num(quote.maxRedeemablePoints)}{t(")")}</button></div>}
          </section>

          <section className="cart-panel order-summary">
            <div className="cart-panel-heading"><div><h2>{t("Order summary")}</h2><p className="muted small">{t("Estimated cost breakdown.")}</p></div></div>
            <div className="summary-lines">
              <div><span>{t("Subtotal")}</span><strong>{vnd(quote.subtotalVnd)}</strong></div>
              {quote.discountVnd > 0 && <div><span>{t("Discount")}{" "}{quote.couponCode ? `(${quote.couponCode})` : t("")}</span><strong className="summary-discount">{t("−")}{" "}{vnd(quote.discountVnd)}</strong></div>}
              {quote.tierDiscountVnd > 0 && <div><span>{t("Member discount")}{" "}{quote.tierName ?? t("member")}</span><strong className="summary-discount">{t("−")}{" "}{vnd(quote.tierDiscountVnd)}</strong></div>}
              {quote.pointsDiscountVnd > 0 && <div><span>{num(quote.pointsToRedeem)} {t("reward points")}</span><strong className="summary-discount">{t("−")}{" "}{vnd(quote.pointsDiscountVnd)}</strong></div>}
              <div><span>{t("Shipping fee")}</span><strong>{quote.shippingFeeVnd === 0 ? <span className="free-shipping">{t("Free")}</span> : vnd(quote.shippingFeeVnd)}</strong></div>
            </div>
            <div className="summary-total"><span>{t("Total due")}</span><strong>{vnd(quote.totalVnd)}</strong></div>
            <button className="accent summary-submit" disabled={busy || qtyPending || !quote.canCheckout || !addressOk || (method === "online" && !provider) || (methods?.cod === false && !methods?.online.length)} onClick={() => void checkout()}>
              {busy ? t("Placing order…") : method === "online" ? t("Place order & pay") : t("Place order")}<span aria-hidden>{t("→")}</span>
            </button>
            <p className="summary-terms">{t("By placing your order, you confirm that your shipping information is accurate.")}</p>
            <div className="summary-security"><span>{t("◇")}</span><span>{t("Your order information will be sent to the store for processing.")}</span></div>
          </section>
          <Link className="continue-shopping" href={`/s/${slug}`}>{t("← Continue shopping")}</Link>
        </aside>
      </div>
    </div>
  );
}

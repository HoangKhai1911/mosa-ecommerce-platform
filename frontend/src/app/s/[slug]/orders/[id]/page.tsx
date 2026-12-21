"use client";
import { useLanguage } from "@/lib/i18n";
import Link from "next/link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { get, post, pub, type Scope } from "@/lib/api";
import { dt, label, num, vnd } from "@/lib/format";
import { useLoad } from "@/lib/hooks";
import type { Order, PaymentMethods } from "@/lib/types";
import { Alert, ErrorText, Loading, StatusBadge } from "@/components/ui";

export default function OrderPage() {
  const { t } = useLanguage();
  const { slug, id } = useParams<{ slug: string; id: string }>();
  const scope: Scope = `shop:${slug}`;
  const { data: o, error, loading, reload } = useLoad(() => get<Order>(scope, `/my/orders/${id}`), [scope, id]);
  const methods = useLoad(() => pub<PaymentMethods>(`/store/${slug}/payment-methods`), [slug]);
  const [err, setErr] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function cancel() {
    if (!window.confirm(t("Cancel this order?"))) return;
    setBusy(true); setErr(null);
    try { await post(scope, `/my/orders/${id}/cancel`); await reload(); window.dispatchEvent(new Event("ecom-cart")); }
    catch (e) { setErr(e instanceof Error ? e.message : "Could not cancel"); }
    finally { setBusy(false); }
  }

  async function pay(provider: string) {
    setBusy(true); setErr(null);
    try {
      const r = await post<{ redirectUrl: string }>(scope, `/my/orders/${id}/pay`, { provider: provider.charAt(0).toLowerCase() + provider.slice(1) });
      window.location.href = r.redirectUrl;
    } catch (e) { setErr(e instanceof Error ? e.message : "Could not start the payment"); setBusy(false); }
  }

  return (
    <div className="stack">
      <Link href={`/s/${slug}/orders`}>{t("← My orders")}</Link>
      <ErrorText error={error ?? err} />
      <Loading loading={loading && !o} />
      {o && (
        <>
          <div className="row between">
            <h1>{t("Order")}{" "}{o.number}</h1>
            <StatusBadge status={o.status} />
          </div>
          <p className="muted small">{t("Placed")}{" "}{dt(o.createdAt)} {t("·")}{" "}{t(label(o.paymentMethod))}</p>
          {o.status === "pending" && o.paymentMethod === "online" && o.reservedUntil && (
            <Alert kind="warn">{t("Your items are reserved until")}{" "}{dt(o.reservedUntil)}{t(". Pay before then or the order is cancelled automatically.")}</Alert>
          )}
          <div className="card tablewrap">
            <table>
              <thead><tr><th>{t("Item")}</th><th className="right">{t("Price")}</th><th className="right">{t("Qty")}</th><th className="right">{t("Total")}</th></tr></thead>
              <tbody>
                {o.items.map((i) => (
                  <tr key={i.variantId}><td>{i.productName} <span className="muted">{t("(")}{i.variantName}{t(")")}</span></td><td className="right">{vnd(i.unitPriceVnd)}</td><td className="right">{i.quantity}</td><td className="right">{vnd(i.lineTotalVnd)}</td></tr>
                ))}
              </tbody>
            </table>
          </div>
          <div className="card">
            <div className="row between"><span>{t("Subtotal")}</span><span>{vnd(o.subtotalVnd)}</span></div>
            {o.discountVnd > 0 && <div className="row between"><span>{t("Coupon")}{" "}{o.couponCode}</span><span>{t("-")}{" "}{vnd(o.discountVnd)}</span></div>}
            {o.tierDiscountVnd > 0 && <div className="row between"><span>{t("Member discount")}</span><span>{t("-")}{" "}{vnd(o.tierDiscountVnd)}</span></div>}
            {o.pointsDiscountVnd > 0 && <div className="row between"><span>{num(o.pointsRedeemed)} {t("points")}</span><span>{t("-")}{" "}{vnd(o.pointsDiscountVnd)}</span></div>}
            <div className="row between"><span>{t("Shipping")}</span><span>{o.shippingFeeVnd === 0 ? t("Free") : vnd(o.shippingFeeVnd)}</span></div>
            <div className="row between price"><span>{t("Total")}</span><span>{vnd(o.totalVnd)}</span></div>
            {o.pointsEarned > 0 && <p className="small" style={{ color: "var(--ok)" }}>{t("You earned")}{" "}{num(o.pointsEarned)} {t("points on this order.")}</p>}
          </div>
          <div className="card">
            <strong>{o.shipName}</strong> {t("·")}{" "}{o.shipPhone}<br />{o.shipAddress}
            {o.note && <p className="muted small">{t("Note:")}{" "}{o.note}</p>}
          </div>
          <div className="row">
            {o.status === "pending" && o.paymentMethod === "online" && (methods.data?.online ?? []).map((p) => (
              <button key={p} disabled={busy} onClick={() => void pay(p)}>{t("Pay with")}{" "}{p}</button>
            ))}
            {o.status === "pending" && <button className="secondary" disabled={busy} onClick={() => void cancel()}>{t("Cancel order")}</button>}
          </div>
        </>
      )}
    </div>
  );
}

"use client";
import { useLanguage } from "@/lib/i18n";
import Link from "next/link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { get, post } from "@/lib/api";
import { dt, label, num, vnd } from "@/lib/format";
import { can, useLoad } from "@/lib/hooks";
import { useStaff } from "@/components/MeContext";
import type { Order } from "@/lib/types";
import { ErrorText, Loading, StatusBadge } from "@/components/ui";

// What staff may do next (mirrors the server state machine; the server remains the authority).
const NEXT: Record<string, { to: string; text: string; cod?: boolean; online?: boolean; danger?: boolean }[]> = {
  pending: [{ to: "packed", text: "Confirm and pack (COD)", cod: true }, { to: "cancelled", text: "Cancel order", danger: true }],
  paid: [{ to: "packed", text: "Pack" }],
  packed: [{ to: "shipped", text: "Mark as shipped" }, { to: "cancelled", text: "Cancel order", danger: true }],
  shipped: [{ to: "delivered", text: "Mark as delivered" }],
};

export default function StaffOrder() {
  const { t } = useLanguage();
  const me = useStaff();
  const { id } = useParams<{ id: string }>();
  const { data: o, error, loading, reload } = useLoad(() => get<Order>("staff", `/orders/${id}`), [id]);
  const [err, setErr] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [busyTo, setBusyTo] = useState<string | null>(null);

  async function go(to: string) {
    if (to === "cancelled" && !window.confirm(t("Cancel this order? Stock and any coupon or points are released."))) return;
    setBusy(true); setBusyTo(to); setErr(null);
    try { await post("staff", `/orders/${id}/transition`, { status: to }); await reload(); }
    catch (e) { setErr(e instanceof Error ? e.message : "Could not change the status"); }
    finally { setBusy(false); setBusyTo(null); }
  }

  const actions = o ? (NEXT[o.status] ?? []).filter((a) => !(a.cod && o.paymentMethod !== "cod")) : [];
  return (
    <div className="stack">
      <Link href="/dashboard/orders">{t("← Orders")}</Link>
      <ErrorText error={error ?? err} />
      <Loading loading={loading && !o} />
      {o && (
        <>
          <div className="row between"><h1>{t("Order")}{" "}{o.number}</h1><StatusBadge status={o.status} /></div>
          <p className="muted small">{t("Placed")}{" "}{dt(o.createdAt)} {t("·")}{" "}{t(label(o.paymentMethod))}{o.couponCode ? ` · ${t("coupon")} ${o.couponCode}` : t("")}</p>
          {can(me, "order.update") && actions.length > 0 && (
            <div className="row">{actions.map((a) => <button key={a.to} className={a.danger ? "danger" : ""} disabled={busy} aria-busy={busy && busyTo === a.to} onClick={() => void go(a.to)}>{busy && busyTo === a.to ? t("Working…") : t(a.text)}</button>)}</div>
          )}
          {o.status === "pending" && o.paymentMethod === "online" && <p className="muted small">{t("Waiting for the customer's online payment. It is cancelled automatically when the hold expires.")}</p>}
          {(o.status === "paid" || o.status === "delivered") && can(me, "refund.request") && (
            <p className="small">{t("To refund this order, open")}{" "}<Link href="/dashboard/payments">{t("Payments & refunds")}</Link>{t(".")}</p>
          )}
          <div className="card tablewrap">
            <table>
              <thead><tr><th>{t("SKU")}</th><th>{t("Item")}</th><th className="right">{t("Price")}</th><th className="right">{t("Qty")}</th><th className="right">{t("Total")}</th></tr></thead>
              <tbody>{o.items.map((i) => (
                <tr key={i.variantId}><td>{i.sku}</td><td>{i.productName} <span className="muted">{t("(")}{i.variantName}{t(")")}</span></td><td className="right">{vnd(i.unitPriceVnd)}</td><td className="right">{i.quantity}</td><td className="right">{vnd(i.lineTotalVnd)}</td></tr>
              ))}</tbody>
            </table>
          </div>
          <div className="card">
            <div className="row between"><span>{t("Subtotal")}</span><span>{vnd(o.subtotalVnd)}</span></div>
            {o.discountVnd > 0 && <div className="row between"><span>{t("Coupon")}</span><span>{t("-")}{" "}{vnd(o.discountVnd)}</span></div>}
            {o.tierDiscountVnd > 0 && <div className="row between"><span>{t("VIP discount")}</span><span>{t("-")}{" "}{vnd(o.tierDiscountVnd)}</span></div>}
            {o.pointsDiscountVnd > 0 && <div className="row between"><span>{num(o.pointsRedeemed)} {t("points")}</span><span>{t("-")}{" "}{vnd(o.pointsDiscountVnd)}</span></div>}
            <div className="row between"><span>{t("Shipping")}</span><span>{vnd(o.shippingFeeVnd)}</span></div>
            <div className="row between price"><span>{t("Total")}</span><span>{vnd(o.totalVnd)}</span></div>
          </div>
          <div className="card"><strong>{o.shipName}</strong> {t("·")}{" "}{o.shipPhone}<br />{o.shipAddress}{o.note && <p className="muted small">{t("Note:")}{" "}{o.note}</p>}</div>
        </>
      )}
    </div>
  );
}

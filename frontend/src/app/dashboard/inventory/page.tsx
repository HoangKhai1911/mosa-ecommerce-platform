"use client";
import { useLanguage } from "@/lib/i18n";
import { useState } from "react";
import { get, post, qs } from "@/lib/api";
import { can, useLoad } from "@/lib/hooks";
import { useStaff } from "@/components/MeContext";
import { PROPOSAL_SENT, proposing, sendProposal } from "@/lib/proposals";
import type { Page, StockRow, Warehouse } from "@/lib/types";
import { Alert, Empty, ErrorText, Field, Loading, Pager } from "@/components/ui";

export default function InventoryPage() {
  const { t } = useLanguage();
  const me = useStaff();
  const [q, setQ] = useState("");
  const [applied, setApplied] = useState("");
  const [page, setPage] = useState(1);
  const [warehouseId, setWarehouseId] = useState("");
  const warehouses = useLoad(() => get<Warehouse[]>("staff", "/warehouses"), []);
  const { data, error, loading, reload } = useLoad(() => get<Page<StockRow>>("staff", `/inventory${qs({ q: applied, warehouseId, page, pageSize: 25 })}`), [applied, page, warehouseId]);
  const [delta, setDelta] = useState<Record<string, string>>({});
  const [err, setErr] = useState<string | null>(null);
  const [msg, setMsg] = useState<string | null>(null);
  const [reason, setReason] = useState("");
  const propose = proposing(me, "product.write");      // may ask for a stock change, but the owner decides
  const adjustable = can(me, "product.write") || propose;

  async function adjust(variantId: string) {
    const typed = Number(delta[variantId]);
    if (!delta[variantId]?.trim() || typed === 0) return;
    if (!Number.isInteger(typed)) { setErr(t("Enter a whole number, for example +10 or -2.")); return; }
    const d = typed;
    setErr(null); setMsg(null);
    try {
      const body = { variantId, delta: d, ...(warehouseId ? { warehouseId } : {}) };
      if (propose) { await sendProposal("stock.adjust", body, { targetId: variantId, reason }); setMsg(PROPOSAL_SENT); }
      else await post("staff", "/inventory/adjust", body);
      setDelta({ ...delta, [variantId]: "" });
      await reload();
    }
    catch (e) { setErr(e instanceof Error ? e.message : propose ? "Could not send the proposal" : "Could not adjust stock"); }
  }

  return (
    <div className="stack">
      <h1>{t("Inventory")}</h1>
      <form className="row" onSubmit={(e) => { e.preventDefault(); setPage(1); setApplied(q.trim()); }}>
        <input placeholder={t("Product name or SKU")} value={q} onChange={(e) => setQ(e.target.value)} style={{ maxWidth: 280 }} />
        <button className="secondary">{t("Search")}</button>
        {warehouses.data && warehouses.data.length > 1 && (
          <select value={warehouseId} onChange={(e) => { setWarehouseId(e.target.value); setPage(1); }} style={{ maxWidth: 240 }} aria-label={t("Warehouse")}>
            <option value="">{t("Default warehouse")}</option>
            {warehouses.data.filter((w) => w.isActive).map((w) => <option key={w.id} value={w.id}>{w.name}{w.isDefault ? t(" (default)") : t("")}</option>)}
          </select>
        )}
      </form>
      {propose && (
        <div className="card stack">
          <Alert kind="info">You cannot change stock yourself. Enter the amount (for example +20 for a delivery received) and press Request: the store owner approves it before the stock changes.</Alert>
          <Field name="Note for the owner (optional)"><input value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} /></Field>
        </div>
      )}
      <ErrorText error={error ?? err} />
      {msg && <Alert kind="ok">{msg}</Alert>}
      <Loading loading={loading && !data} />
      {data && data.items.length === 0 && <Empty>{t("No variants yet. Create a product first.")}</Empty>}
      {data && data.items.length > 0 && (
        <div className="card tablewrap">
          <table>
            <thead><tr><th>{t("SKU")}</th><th>{t("Product")}</th><th className="right">{t("On hand")}</th><th className="right">{t("Reserved")}</th><th className="right">{t("Available")}</th>{adjustable && <th>{t(propose ? "Request a change (+/-)" : "Adjust (+/-)")}</th>}</tr></thead>
            <tbody>
              {data.items.map((s) => (
                <tr key={s.variantId}>
                  <td>{s.sku}</td><td>{s.productName} <span className="muted">{t("(")}{s.variantName}{t(")")}</span></td>
                  <td className="right">{s.onHand}</td><td className="right">{s.reserved}</td><td className="right"><strong>{s.available}</strong></td>
                  {adjustable && (
                    <td><div className="row">
                      <input type="number" step={1} inputMode="numeric" style={{ width: 90 }} value={delta[s.variantId] ?? ""} onChange={(e) => setDelta({ ...delta, [s.variantId]: e.target.value })} placeholder={t("+10 / -2")} />
                      <button className="secondary small" onClick={() => void adjust(s.variantId)}>{t(propose ? "Request" : "Apply")}</button>
                    </div></td>
                  )}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {data && <Pager page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />}
    </div>
  );
}

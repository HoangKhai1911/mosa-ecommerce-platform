"use client";
import { useLanguage } from "@/lib/i18n";
import Link from "next/link";
import { useState } from "react";
import { get, qs } from "@/lib/api";
import { dt, label, vnd } from "@/lib/format";
import { useLoad } from "@/lib/hooks";
import type { OrderRow, Page } from "@/lib/types";
import { Empty, ErrorText, Loading, Pager, StatusBadge } from "@/components/ui";

const STATUSES = ["", "pending", "paid", "packed", "shipped", "delivered", "cancelled", "refunded"];

export default function OrdersPage() {
  const { t } = useLanguage();
  const [status, setStatus] = useState("");
  const [q, setQ] = useState("");
  const [applied, setApplied] = useState("");
  const [page, setPage] = useState(1);
  const { data, error, loading } = useLoad(() => get<Page<OrderRow>>("staff", `/orders${qs({ status, q: applied, page, pageSize: 20 })}`), [status, applied, page]);
  return (
    <div className="stack">
      <h1>{t("Orders")}</h1>
      <form className="row" onSubmit={(e) => { e.preventDefault(); setPage(1); setApplied(q.trim()); }}>
        <select value={status} onChange={(e) => { setPage(1); setStatus(e.target.value); }} style={{ width: "auto" }}>
          {STATUSES.map((s) => <option key={s} value={s}>{s ? t(label(s)) : t("All statuses")}</option>)}
        </select>
        <input placeholder={t("Order number or customer")} value={q} onChange={(e) => setQ(e.target.value)} style={{ maxWidth: 260 }} />
        <button className="secondary">{t("Search")}</button>
      </form>
      <ErrorText error={error} />
      <Loading loading={loading && !data} />
      {data && data.items.length === 0 && <Empty>{t("No orders match.")}</Empty>}
      {data && data.items.length > 0 && (
        <div className="card tablewrap">
          <table>
            <thead><tr><th>{t("Order")}</th><th>{t("Date")}</th><th>{t("Customer")}</th><th>{t("Payment")}</th><th>{t("Status")}</th><th className="right">{t("Total")}</th></tr></thead>
            <tbody>
              {data.items.map((o) => (
                <tr key={o.id}>
                  <td><Link href={`/dashboard/orders/${o.id}`}>{o.number}</Link></td><td>{dt(o.createdAt)}</td><td>{o.shipName}</td>
                  <td>{t(label(o.paymentMethod))}</td><td><StatusBadge status={o.status} /></td><td className="right">{vnd(o.totalVnd)}</td>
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

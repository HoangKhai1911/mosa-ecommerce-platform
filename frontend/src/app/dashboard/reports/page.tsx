"use client";
import { useLanguage } from "@/lib/i18n";
import { useState } from "react";
import { get } from "@/lib/api";
import { label, num, vnd } from "@/lib/format";
import { can, useLoad } from "@/lib/hooks";
import { useStaff } from "@/components/MeContext";
import type { CustomerReport, SalesReport } from "@/lib/types";
import { ErrorText, Field, Loading } from "@/components/ui";

const ymd = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
const camel = (s: string) => s.charAt(0).toLowerCase() + s.slice(1);

export default function ReportsPage() {
  const { t } = useLanguage();
  const me = useStaff();
  const today = new Date();
  const [from, setFrom] = useState(ymd(new Date(today.getFullYear(), today.getMonth(), today.getDate() - 29)));
  const [to, setTo] = useState(ymd(today));
  const [range, setRange] = useState({ from, to });

  const sales = useLoad(() => get<SalesReport>("staff", `/reports/sales?from=${range.from}&to=${range.to}`), [range.from, range.to]);
  const customers = useLoad(async () => (can(me, "customer.segment.read") ? await get<CustomerReport>("staff", "/reports/customers") : null), []);
  const s = sales.data;
  const peak = s ? Math.max(1, ...s.daily.map((d) => d.revenueVnd)) : 1;

  return (
    <div className="stack">
      <h1>{t("Reports")}</h1>
      <p className="muted small">{t("A sale is an order that is paid, packed, shipped or delivered. Cancelled and refunded orders are not counted. Dates are Vietnam time.")}</p>
      <ErrorText error={sales.error ?? customers.error} />
      <form className="card row" onSubmit={(e) => { e.preventDefault(); setRange({ from, to }); }}>
        <Field name={t("From")}><input type="date" value={from} max={to} onChange={(e) => setFrom(e.target.value)} /></Field>
        <Field name={t("To")}><input type="date" value={to} min={from} onChange={(e) => setTo(e.target.value)} /></Field>
        <div style={{ alignSelf: "end" }}><button>{t("Show report")}</button></div>
      </form>
      <Loading loading={sales.loading && !s} />
      {s && (
        <>
          <div className="kpis">
            <div className="card"><div className="muted small">{t("Revenue")}</div><div className="kpi">{vnd(s.revenueVnd)}</div></div>
            <div className="card"><div className="muted small">{t("Orders")}</div><div className="kpi">{num(s.orders)}</div></div>
            <div className="card"><div className="muted small">{t("Average order")}</div><div className="kpi">{vnd(s.averageOrderVnd)}</div></div>
            <div className="card"><div className="muted small">{t("New customers")}</div><div className="kpi">{num(s.newCustomers)}</div></div>
          </div>

          <div className="card">
            <h2 style={{ marginTop: 0 }}>{t("Revenue per day")}</h2>
            <div className="bars" role="img" aria-label={t("Revenue per day")}>
              {s.daily.map((d) => (
                <div key={d.date} className="bar" style={{ height: `${Math.max(2, (d.revenueVnd / peak) * 100)}%` }} title={`${d.date}: ${vnd(d.revenueVnd)} · ${d.orders} orders`} />
              ))}
            </div>
            <div className="row between muted small"><span>{s.from}</span><span>{s.to}</span></div>
          </div>

          <div className="grid">
            <div className="card">
              <h2 style={{ marginTop: 0 }}>{t("Orders by status")}</h2>
              {s.byStatus.length === 0 ? <p className="muted">{t("No orders in this period.")}</p> : (
                <table><tbody>{s.byStatus.map((r) => <tr key={r.status}><td>{t(label(camel(r.status)))}</td><td className="right">{num(r.count)}</td></tr>)}</tbody></table>
              )}
            </div>
            <div className="card">
              <h2 style={{ marginTop: 0 }}>{t("Payment methods")}</h2>
              {s.byMethod.length === 0 ? <p className="muted">{t("No sales in this period.")}</p> : (
                <table><tbody>{s.byMethod.map((r) => <tr key={r.method}><td>{t(label(camel(r.method)))}</td><td className="right">{num(r.orders)}</td><td className="right">{vnd(r.revenueVnd)}</td></tr>)}</tbody></table>
              )}
            </div>
          </div>

          <div className="card tablewrap">
            <h2 style={{ marginTop: 0 }}>{t("Top products")}</h2>
            {s.topProducts.length === 0 ? <p className="muted">{t("No sales in this period.")}</p> : (
              <table>
                <thead><tr><th>{t("Product")}</th><th className="right">{t("Units")}</th><th className="right">{t("Revenue")}</th></tr></thead>
                <tbody>{s.topProducts.map((p) => <tr key={p.name}><td>{p.name}</td><td className="right">{num(p.quantity)}</td><td className="right">{vnd(p.revenueVnd)}</td></tr>)}</tbody>
              </table>
            )}
          </div>
        </>
      )}

      {customers.data && (
        <>
          <h2>{t("Customers")}</h2>
          <div className="kpis">
            <div className="card"><div className="muted small">{t("Customers")}</div><div className="kpi">{num(customers.data.totalCustomers)}</div></div>
            <div className="card"><div className="muted small">{t("Points outstanding")}</div><div className="kpi">{num(customers.data.pointsOutstanding)}</div></div>
          </div>
          <div className="grid">
            <div className="card">
              <h3 style={{ marginTop: 0 }}>{t("Members per tier")}</h3>
              <div className="stack">
                {customers.data.tiers.map((tierRow) => (
                  <div key={tierRow.tier}>
                    <div className="row between small"><span>{t(tierRow.tier)}</span><span>{num(tierRow.customers)}</span></div>
                    <div className="meter"><span style={{ width: `${customers.data!.totalCustomers ? (tierRow.customers / customers.data!.totalCustomers) * 100 : 0}%` }} /></div>
                  </div>
                ))}
              </div>
            </div>
            <div className="card tablewrap">
              <h3 style={{ marginTop: 0 }}>{t("Top customers")}</h3>
              {customers.data.top.length === 0 ? <p className="muted">{t("No customers yet.")}</p> : (
                <table>
                  <thead><tr><th>{t("Name")}</th><th>{t("Tier")}</th><th className="right">{t("Lifetime spend")}</th></tr></thead>
                  <tbody>{customers.data.top.map((c) => <tr key={c.accountId}><td>{c.fullName}</td><td>{c.tierName ?? t("-")}</td><td className="right">{vnd(c.lifetimeSpendVnd)}</td></tr>)}</tbody>
                </table>
              )}
            </div>
          </div>
        </>
      )}
    </div>
  );
}

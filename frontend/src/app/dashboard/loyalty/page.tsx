"use client";
import { useLanguage } from "@/lib/i18n";
import { useEffect, useState } from "react";
import { del, get, post, put, qs } from "@/lib/api";
import { num, vnd } from "@/lib/format";
import { can, useLoad } from "@/lib/hooks";
import { useStaff } from "@/components/MeContext";
import type { LoyaltyConfig, LoyaltyCustomer, Page, Tier } from "@/lib/types";
import { Alert, Empty, ErrorText, Field, Loading, Pager } from "@/components/ui";

export default function LoyaltyPage() {
  const { t } = useLanguage();
  const me = useStaff();
  const manage = can(me, "loyalty.manage");
  const adjustOk = can(me, "loyalty.adjust");
  const cfg = useLoad(() => get<LoyaltyConfig>("staff", "/loyalty/config"), []);
  const tiers = useLoad(() => get<Tier[]>("staff", "/loyalty/tiers"), []);
  const [page, setPage] = useState(1);
  const [q, setQ] = useState("");
  const [applied, setApplied] = useState("");
  const customers = useLoad(() => get<Page<LoyaltyCustomer>>("staff", `/loyalty/customers${qs({ q: applied, page, pageSize: 20 })}`), [applied, page]);
  const [f, setF] = useState<LoyaltyConfig>({ isEnabled: false, earnVndPerPoint: 1000, pointValueVnd: 100, maxRedeemPercent: 50 });
  const [msg, setMsg] = useState<string | null>(null);
  const [err, setErr] = useState<string | null>(null);
  const [nt, setNt] = useState({ name: "", minSpend: "", discount: "0", free: false, mult: "100" });
  const [adj, setAdj] = useState<Record<string, { points: string; note: string }>>({});

  useEffect(() => { if (cfg.data) setF(cfg.data); }, [cfg.data]);

  async function run(fn: () => Promise<unknown>, ok?: string) {
    setErr(null); setMsg(null);
    try { await fn(); if (ok) setMsg(ok); } catch (e) { setErr(e instanceof Error ? e.message : "Something went wrong"); }
  }

  return (
    <div className="stack">
      <h1>{t("VIP & points")}</h1>
      <ErrorText error={cfg.error ?? tiers.error ?? customers.error ?? err} />
      {msg && <Alert kind="ok">{msg}</Alert>}

      <div className="card stack">
        <h2 style={{ marginTop: 0 }}>{t("Programme")}</h2>
        <label className="check"><input type="checkbox" disabled={!manage} checked={f.isEnabled} onChange={(e) => setF({ ...f, isEnabled: e.target.checked })} /> {t("Enable the loyalty programme")}</label>
        <div className="form-grid">
          <Field name={t("Spend (VND) that earns 1 point")}><input type="number" min={100} disabled={!manage} value={f.earnVndPerPoint} onChange={(e) => setF({ ...f, earnVndPerPoint: Number(e.target.value) })} /></Field>
          <Field name={t("1 point is worth (VND)")}><input type="number" min={1} disabled={!manage} value={f.pointValueVnd} onChange={(e) => setF({ ...f, pointValueVnd: Number(e.target.value) })} /></Field>
          <Field name={t("Max % of an order payable with points")}><input type="number" min={0} max={100} disabled={!manage} value={f.maxRedeemPercent} onChange={(e) => setF({ ...f, maxRedeemPercent: Number(e.target.value) })} /></Field>
        </div>
        <p className="muted small">{t("Points are earned when an order is delivered, on the goods value after discounts (shipping excluded), multiplied by the customer's tier. Cancelling an order returns the points used; refunding a delivered order takes them back.")}</p>
        {manage && <div><button onClick={() => void run(async () => { await put("staff", "/loyalty/config", f); await cfg.reload(); }, "Saved.")}>{t("Save")}</button></div>}
      </div>

      <div className="card stack">
        <h2 style={{ marginTop: 0 }}>{t("VIP tiers")}</h2>
        {tiers.loading && !tiers.data && <Loading loading />}
        {tiers.data && tiers.data.length === 0 && <Empty>{t("No tiers yet.")}</Empty>}
        {tiers.data && tiers.data.length > 0 && (
          <div className="tablewrap"><table>
            <thead><tr><th>{t("Tier")}</th><th className="right">{t("From lifetime spend")}</th><th className="right">{t("Discount")}</th><th>{t("Free shipping")}</th><th className="right">{t("Points ×")}</th>{manage && <th />}</tr></thead>
            <tbody>{tiers.data.map((tier) => (
              <tr key={tier.id}><td><strong>{tier.name}</strong></td><td className="right">{vnd(tier.minSpendVnd)}</td><td className="right">{tier.discountPercent}{t("%")}</td><td>{tier.freeShipping ? t("Yes") : t("No")}</td><td className="right">{tier.pointsMultiplierPercent / 100}{t("×")}</td>
                {manage && <td><button className="secondary small" onClick={() => { if (window.confirm(`${t("Delete tier")} ${tier.name}? ${t("Its members move to the next lower tier.")}`)) void run(async () => { await del("staff", `/loyalty/tiers/${tier.id}`); await tiers.reload(); await customers.reload(); }, "Tier deleted."); }}>{t("Delete")}</button></td>}
              </tr>
            ))}</tbody>
          </table></div>
        )}
        {manage && (
          <>
            <h3>{t("Add a tier")}</h3>
            <div className="form-grid">
              <Field name={t("Name")}><input value={nt.name} onChange={(e) => setNt({ ...nt, name: e.target.value })} placeholder={t("Silver")} /></Field>
              <Field name={t("From lifetime spend (VND)")}><input type="number" min={0} value={nt.minSpend} onChange={(e) => setNt({ ...nt, minSpend: e.target.value })} /></Field>
              <Field name={t("Discount % (0-30)")}><input type="number" min={0} max={30} value={nt.discount} onChange={(e) => setNt({ ...nt, discount: e.target.value })} /></Field>
              <Field name={t("Points multiplier % (100-500)")}><input type="number" min={100} max={500} value={nt.mult} onChange={(e) => setNt({ ...nt, mult: e.target.value })} /></Field>
            </div>
            <label className="check"><input type="checkbox" checked={nt.free} onChange={(e) => setNt({ ...nt, free: e.target.checked })} /> {t("Free shipping")}</label>
            <div><button disabled={!nt.name || nt.minSpend === ""} onClick={() => void run(async () => {
              await post("staff", "/loyalty/tiers", { name: nt.name, minSpendVnd: Number(nt.minSpend), discountPercent: Number(nt.discount), freeShipping: nt.free, pointsMultiplierPercent: Number(nt.mult) });
              setNt({ name: "", minSpend: "", discount: "0", free: false, mult: "100" });
              await tiers.reload(); await customers.reload();
            }, "Tier added.")}>{t("Add tier")}</button></div>
          </>
        )}
      </div>

      <div className="card stack">
        <h2 style={{ marginTop: 0 }}>{t("Customers")}</h2>
        <form className="row" onSubmit={(e) => { e.preventDefault(); setPage(1); setApplied(q.trim()); }}>
          <input placeholder={t("Name or phone")} value={q} onChange={(e) => setQ(e.target.value)} style={{ maxWidth: 260 }} /><button className="secondary">{t("Search")}</button>
        </form>
        {customers.data && customers.data.items.length === 0 && <Empty>{t("No customers yet.")}</Empty>}
        {customers.data && customers.data.items.length > 0 && (
          <div className="tablewrap"><table>
            <thead><tr><th>{t("Customer")}</th><th>{t("Tier")}</th><th className="right">{t("Points")}</th><th className="right">{t("Lifetime spend")}</th>{adjustOk && <th>{t("Adjust points")}</th>}</tr></thead>
            <tbody>{customers.data.items.map((c) => {
              const a = adj[c.accountId] ?? { points: "", note: "" };
              return (
                <tr key={c.accountId}>
                  <td>{c.fullName}<div className="muted small">{c.phone}</div></td><td>{c.tierName ?? t("-")}</td><td className="right">{num(c.pointsBalance)}</td><td className="right">{vnd(c.lifetimeSpendVnd)}</td>
                  {adjustOk && (
                    <td><div className="row">
                      <input type="number" placeholder={t("+50 / -20")} value={a.points} style={{ width: 100 }} onChange={(e) => setAdj({ ...adj, [c.accountId]: { ...a, points: e.target.value } })} />
                      <input placeholder={t("Reason (required)")} value={a.note} style={{ width: 170 }} onChange={(e) => setAdj({ ...adj, [c.accountId]: { ...a, note: e.target.value } })} />
                      <button className="secondary small" disabled={!Number(a.points) || a.note.trim().length < 3} onClick={() => void run(async () => {
                        await post("staff", `/loyalty/customers/${c.accountId}/adjust`, { points: Math.trunc(Number(a.points)), note: a.note.trim() });
                        setAdj({ ...adj, [c.accountId]: { points: "", note: "" } }); await customers.reload();
                      }, "Points adjusted.")}>{t("Apply")}</button>
                    </div></td>
                  )}
                </tr>
              );
            })}</tbody>
          </table></div>
        )}
        {customers.data && <Pager page={customers.data.page} pageSize={customers.data.pageSize} total={customers.data.total} onPage={setPage} />}
      </div>
    </div>
  );
}

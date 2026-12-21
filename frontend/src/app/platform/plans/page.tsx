"use client";
import { LanguageToggle } from "@/components/LanguageToggle";
import { BrandLogo } from "@/components/BrandLogo";
import { useLanguage } from "@/lib/i18n";
import { ThemeToggle } from "@/components/ThemeToggle";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { get, logout, post, put, qs } from "@/lib/api";
import { dt, num, vnd } from "@/lib/format";
import { useLoad, useMe } from "@/lib/hooks";
import type { AdminInvoice, PlanQuotas, PlanRow } from "@/lib/types";
import { Alert, Empty, ErrorText, Field, Loading, StatusBadge } from "@/components/ui";

const BLANK = { code: "", name: "", priceVnd: 0, quotas: { products: 100, staff: 5, aiTokensPerMonth: 500000, loyaltyTiers: 2 } as PlanQuotas };
const lc = (s: string) => s.charAt(0).toLowerCase() + s.slice(1);

export default function PlansPage() {
  const { t } = useLanguage();
  const router = useRouter();
  const { me, ready, signedIn } = useMe("staff");
  const allowed = ready && !!me && me.userType === "PlatformAdmin";
  const plans = useLoad(async () => (allowed ? await get<PlanRow[]>("staff", "/admin/plans") : []), [allowed]);
  const [invStatus, setInvStatus] = useState("Open");
  const invoices = useLoad(async () => (allowed ? await get<AdminInvoice[]>("staff", `/admin/invoices${qs({ status: invStatus })}`) : []), [allowed, invStatus]);
  const [editing, setEditing] = useState<string | null>(null); // plan id, or "new"
  const [form, setForm] = useState(BLANK);
  const [err, setErr] = useState<string | null>(null);
  const [msg, setMsg] = useState<string | null>(null);

  useEffect(() => {
    if (!ready) return;
    if (!signedIn || !me) router.replace("/platform/login");
    else if (me.userType !== "PlatformAdmin") router.replace("/dashboard");
  }, [ready, signedIn, me, router]);

  function edit(p: PlanRow | null) {
    setErr(null); setMsg(null);
    if (p) { setEditing(p.id); setForm({ code: p.code, name: p.name, priceVnd: p.priceVnd, quotas: p.quotas }); }
    else { setEditing("new"); setForm(BLANK); }
  }
  async function save() {
    setErr(null); setMsg(null);
    try {
      if (editing === "new") await post("staff", "/admin/plans", form);
      else await put("staff", `/admin/plans/${editing}`, form);
      setEditing(null); setMsg("Plan saved."); await plans.reload();
    } catch (e) { setErr(e instanceof Error ? e.message : "Could not save the plan"); }
  }
  async function act(i: AdminInvoice, what: "mark-paid" | "void") {
    const prompt = what === "mark-paid"
      ? `${t("Confirm the payment of")} ${vnd(i.amountVnd)} ${t("from")} ${i.storeName}? ${t("Their plan switches to")} ${i.planName}.`
      : `${t("Cancel this invoice for")} ${i.storeName}?`;
    if (!window.confirm(prompt)) return;
    setErr(null); setMsg(null);
    try { await post("staff", `/admin/invoices/${i.id}/${what}`); setMsg(what === "mark-paid" ? "Invoice marked paid. The plan was applied." : "Invoice cancelled."); await invoices.reload(); }
    catch (e) { setErr(e instanceof Error ? e.message : "The action failed"); }
  }
  const q = (k: keyof PlanQuotas, v: string) => setForm({ ...form, quotas: { ...form.quotas, [k]: Math.max(0, Math.trunc(Number(v) || 0)) } });

  if (!allowed) return <div className="narrow"><Loading loading /></div>;
  return (
    <>
      <div className="topbar"><div className="wrap">
        <span className="brand"><BrandLogo size="sm" variant="inverse" /><span>{t("Platform console")}</span></span>
        <Link href="/platform">{t("Stores")}</Link><Link href="/platform/plans">{t("Plans & invoices")}</Link>
        <span className="grow" /><LanguageToggle /><ThemeToggle /><span className="muted small">{me?.email}</span>
        <button className="secondary small" onClick={async () => { await logout("staff"); router.replace("/platform/login"); }}>{t("Sign out")}</button>
      </div></div>
      <div className="wrap" style={{ paddingTop: 24, paddingBottom: 48 }}>
        <div className="stack">
          <h1>{t("Plans & invoices")}</h1>
          <ErrorText error={plans.error ?? invoices.error ?? err} />
          {msg && <Alert kind="ok">{msg}</Alert>}

          <div className="card stack">
            <div className="row between"><h2>{t("Plans")}</h2><button className="small" onClick={() => edit(null)}>{t("New plan")}</button></div>
            <div className="tablewrap"><table>
              <thead><tr><th>{t("Code")}</th><th>{t("Name")}</th><th className="right">{t("Price / 30 days")}</th><th className="right">{t("Products")}</th><th className="right">{t("Staff")}</th><th className="right">{t("AI tokens")}</th><th className="right">{t("VIP tiers")}</th><th /></tr></thead>
              <tbody>{(plans.data ?? []).map((p) => (
                <tr key={p.id}><td><code>{p.code}</code></td><td>{p.name}</td><td className="right">{vnd(p.priceVnd)}</td>
                  <td className="right">{num(p.quotas.products)}</td><td className="right">{num(p.quotas.staff)}</td><td className="right">{num(p.quotas.aiTokensPerMonth)}</td><td className="right">{p.quotas.loyaltyTiers}</td>
                  <td><button className="secondary small" onClick={() => edit(p)}>{t("Edit")}</button></td></tr>
              ))}</tbody>
            </table></div>
            {editing && (
              <form className="form-grid" onSubmit={(e) => { e.preventDefault(); void save(); }}>
                <Field name={t("Code (permanent)")}><input required disabled={editing !== "new"} pattern="[a-z0-9_-]{2,50}" value={form.code} onChange={(e) => setForm({ ...form, code: e.target.value })} /></Field>
                <Field name={t("Name")}><input required maxLength={100} value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} /></Field>
                <Field name={t("Price per 30 days (VND)")}><input type="number" min={0} value={form.priceVnd} onChange={(e) => setForm({ ...form, priceVnd: Math.max(0, Math.trunc(Number(e.target.value) || 0)) })} /></Field>
                <Field name={t("Products")}><input type="number" min={0} value={form.quotas.products} onChange={(e) => q("products", e.target.value)} /></Field>
                <Field name={t("Staff accounts")}><input type="number" min={0} value={form.quotas.staff} onChange={(e) => q("staff", e.target.value)} /></Field>
                <Field name={t("AI tokens / month")}><input type="number" min={0} value={form.quotas.aiTokensPerMonth} onChange={(e) => q("aiTokensPerMonth", e.target.value)} /></Field>
                <Field name={t("VIP tiers")}><input type="number" min={0} max={50} value={form.quotas.loyaltyTiers} onChange={(e) => q("loyaltyTiers", e.target.value)} /></Field>
                <div className="row"><button>{t("Save")}</button><button type="button" className="secondary" onClick={() => setEditing(null)}>{t("Cancel")}</button></div>
              </form>
            )}
          </div>

          <div className="card stack">
            <div className="row between">
              <h2>{t("Invoices")}</h2>
              <select value={invStatus} onChange={(e) => setInvStatus(e.target.value)} style={{ width: "auto" }}>
                <option value="Open">{t("Waiting for payment")}</option><option value="Paid">{t("Paid")}</option><option value="Void">{t("Cancelled")}</option><option value="">{t("All")}</option>
              </select>
            </div>
            <Loading loading={invoices.loading && !invoices.data} />
            {invoices.data && invoices.data.length === 0 && <Empty>{t("No invoices.")}</Empty>}
            {invoices.data && invoices.data.length > 0 && (
              <div className="tablewrap"><table>
                <thead><tr><th>{t("Created")}</th><th>{t("Store")}</th><th>{t("Plan")}</th><th className="right">{t("Amount")}</th><th>{t("Status")}</th><th /></tr></thead>
                <tbody>{invoices.data.map((i) => (
                  <tr key={i.id}><td>{dt(i.createdAt)}</td><td>{i.storeName}</td><td>{i.planName}</td><td className="right">{vnd(i.amountVnd)}</td><td><StatusBadge status={lc(i.status)} /></td>
                    <td>{i.status === "Open" && <div className="row"><button className="small" onClick={() => void act(i, "mark-paid")}>{t("Mark paid")}</button><button className="secondary small" onClick={() => void act(i, "void")}>{t("Cancel")}</button></div>}</td></tr>
                ))}</tbody>
              </table></div>
            )}
          </div>
        </div>
      </div>
    </>
  );
}

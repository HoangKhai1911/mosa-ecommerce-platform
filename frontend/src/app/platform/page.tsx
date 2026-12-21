"use client";
import { LanguageToggle } from "@/components/LanguageToggle";
import { BrandLogo } from "@/components/BrandLogo";
import { useLanguage } from "@/lib/i18n";
import { ThemeToggle } from "@/components/ThemeToggle";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { download, get, logout, post, qs } from "@/lib/api";
import { dt, label } from "@/lib/format";
import { useLoad, useMe } from "@/lib/hooks";
import type { AdminTenant, KybDoc } from "@/lib/types";
import { Alert, Empty, ErrorText, Loading, StatusBadge } from "@/components/ui";

type Action = { to: string; text: string; reason?: boolean; endpoint?: string; danger?: boolean; confirm?: string };
// Keys are the tenant's status in lower camel case. Review steps use the transition endpoint; the lifecycle steps have their own endpoints and permission.
const NEXT: Record<string, Action[]> = {
  submitted: [{ to: "underReview", text: "Start review" }],
  underReview: [{ to: "approved", text: "Approve" }, { to: "needsInfo", text: "Ask for info", reason: true }, { to: "rejected", text: "Reject", reason: true, danger: true }],
  needsInfo: [{ to: "underReview", text: "Resume review" }],
  approved: [{ to: "active", text: "Activate store" }],
  active: [
    { to: "suspended", text: "Suspend", reason: true, endpoint: "suspend", danger: true },
    { to: "terminating", text: "Terminate", reason: true, endpoint: "terminate", danger: true, confirm: "Start terminating this store? It cannot be reopened afterwards." },
  ],
  suspended: [
    { to: "active", text: "Reactivate", endpoint: "reactivate" },
    { to: "terminating", text: "Terminate", reason: true, endpoint: "terminate", danger: true, confirm: "Start terminating this store? It cannot be reopened afterwards." },
  ],
  terminating: [{ to: "closed", text: "Close store", endpoint: "close", danger: true, confirm: "Close this store for good?" }],
};
const lc = (s: string) => s.charAt(0).toLowerCase() + s.slice(1);
const FILTERS = ["", "submitted", "underReview", "needsInfo", "approved", "active", "suspended", "terminating", "closed", "rejected", "draft"];

export default function PlatformPage() {
  const { t } = useLanguage();
  const router = useRouter();
  const { me, ready, signedIn } = useMe("staff");
  const [status, setStatus] = useState("");
  const [q, setQ] = useState("");
  const [applied, setApplied] = useState("");
  const [msg, setMsg] = useState<string | null>(null);
  const [err, setErr] = useState<string | null>(null);
  const allowed = ready && !!me && me.userType === "PlatformAdmin";
  const tenants = useLoad(async () => (allowed ? await get<AdminTenant[]>("staff", `/admin/tenants${qs({ status, q: applied })}`) : []), [allowed, status, applied]);

  useEffect(() => {
    if (!ready) return;
    if (!signedIn || !me) router.replace("/platform/login");
    else if (me.userType !== "PlatformAdmin") router.replace("/dashboard");
  }, [ready, signedIn, me, router]);

  const [docsOf, setDocsOf] = useState<AdminTenant | null>(null);
  const [docs, setDocs] = useState<KybDoc[] | null>(null);
  async function openDocs(tenantRow: AdminTenant) {
    setErr(null); setDocsOf(tenantRow); setDocs(null);
    try { setDocs(await get<KybDoc[]>("staff", `/admin/tenants/${tenantRow.id}/kyb`)); }
    catch (e) { setErr(e instanceof Error ? e.message : "Could not load documents"); }
  }
  async function review(tenantRow: AdminTenant, d: KybDoc, accept: boolean) {
    let note: string | undefined;
    if (!accept) {
      const r = window.prompt(t("Why is this document rejected? (the store owner will see it)"));
      if (!r || !r.trim()) return;
      note = r.trim();
    }
    setErr(null);
    try { await post("staff", `/admin/tenants/${tenantRow.id}/kyb/${d.id}/review`, { accept, ...(note ? { note } : {}) }); await openDocs(tenantRow); }
    catch (e) { setErr(e instanceof Error ? e.message : "Could not save the review"); }
  }

  async function go(tenant: AdminTenant, a: Action) {
    if (a.confirm && !window.confirm(t(a.confirm))) return;
    let reason: string | undefined;
    if (a.reason) {
      const r = window.prompt(t("Reason (recorded in the audit log):"));
      if (!r || !r.trim()) return;
      reason = r.trim();
    }
    setErr(null); setMsg(null);
    try {
      const body = reason ? { reason } : {};
      if (a.endpoint) await post("staff", `/admin/tenants/${tenant.id}/${a.endpoint}`, body);
      else await post("staff", `/admin/tenants/${tenant.id}/transition`, { to: a.to, ...body });
      setMsg(`${tenant.name}: ${t(label(a.to))}.`);
      await tenants.reload();
    } catch (e) { setErr(e instanceof Error ? e.message : "Could not change the status"); }
  }

  if (!allowed) return <div className="narrow"><Loading loading /></div>;
  return (
    <>
      <div className="topbar"><div className="wrap">
        <span className="brand"><BrandLogo size="sm" variant="inverse" /><span>{t("Platform console")}</span></span><Link href="/platform">{t("Stores")}</Link><Link href="/platform/plans">{t("Plans & invoices")}</Link><span className="grow" /><LanguageToggle /><ThemeToggle /><span className="muted small">{me?.email}</span>
        <button className="secondary small" onClick={async () => { await logout("staff"); router.replace("/platform/login"); }}>{t("Sign out")}</button>
      </div></div>
      <div className="wrap" style={{ paddingTop: 28, paddingBottom: 56 }}>
        <div className="stack">
          <h1>{t("Stores")}</h1>
          <form className="row" onSubmit={(e) => { e.preventDefault(); setApplied(q.trim()); }}>
            <select value={status} onChange={(e) => setStatus(e.target.value)} style={{ width: "auto" }}>
              {FILTERS.map((s) => <option key={s} value={s}>{s ? t(label(s)) : t("All statuses")}</option>)}
            </select>
            <input placeholder={t("Name, address or tax code")} value={q} onChange={(e) => setQ(e.target.value)} style={{ maxWidth: 280 }} />
            <button className="secondary">{t("Search")}</button>
          </form>
          <ErrorText error={tenants.error ?? err} />
          {msg && <Alert kind="ok">{msg}</Alert>}
          <Loading loading={tenants.loading && !tenants.data} />
          {tenants.data && tenants.data.length === 0 && <Empty>{t("No stores match.")}</Empty>}
          {docsOf && (
            <div className="card stack">
              <div className="row between"><h2>{t("Documents of")}{" "}{docsOf.name}</h2><button className="secondary small" onClick={() => { setDocsOf(null); setDocs(null); }}>{t("Close")}</button></div>
              <Loading loading={docs === null} />
              {docs && docs.length === 0 && <Empty>{t("This store has not uploaded any documents.")}</Empty>}
              {docs && docs.length > 0 && (
                <div className="tablewrap"><table>
                  <thead><tr><th>{t("Type")}</th><th>{t("File")}</th><th>{t("Uploaded")}</th><th>{t("Status")}</th><th /></tr></thead>
                  <tbody>{docs.map((d) => (
                    <tr key={d.id}><td>{t(label(lc(d.docType)))}</td><td>{d.fileName}</td><td>{dt(d.createdAt)}</td>
                      <td><StatusBadge status={lc(d.status)} />{d.reviewNote && <div className="muted small">{d.reviewNote}</div>}</td>
                      <td><div className="row">
                        <button className="secondary small" onClick={() => void download("staff", `/admin/tenants/${docsOf.id}/kyb/${d.id}/file`, d.fileName).catch((e) => setErr(e instanceof Error ? e.message : "Download failed"))}>{t("Open")}</button>
                        {d.status !== "Accepted" && <button className="small" onClick={() => void review(docsOf, d, true)}>{t("Accept")}</button>}
                        {d.status !== "Rejected" && <button className="danger small" onClick={() => void review(docsOf, d, false)}>{t("Reject")}</button>}
                      </div></td></tr>
                  ))}</tbody>
                </table></div>
              )}
            </div>
          )}
          {tenants.data && tenants.data.length > 0 && (
            <div className="card tablewrap"><table>
              <thead><tr><th>{t("Store")}</th><th>{t("Company")}</th><th>{t("Tax code")}</th><th>{t("Registered")}</th><th>{t("Status")}</th><th>{t("Actions")}</th></tr></thead>
              <tbody>{tenants.data.map((tenantRow) => (
                <tr key={tenantRow.id}>
                  <td><strong>{tenantRow.name}</strong><div className="muted small">{tenantRow.slug}</div></td><td>{tenantRow.legalName ?? t("-")}</td><td>{tenantRow.taxCode ?? t("-")}</td><td>{dt(tenantRow.createdAt)}</td>
                  <td><StatusBadge status={lc(tenantRow.status)} /></td>
                  <td><div className="row"><button className="secondary small" onClick={() => void openDocs(tenantRow)}>{t("Documents")}</button>{(NEXT[lc(tenantRow.status)] ?? []).map((a) => (
                    <button key={a.text} className={a.danger ? "danger small" : "small"} onClick={() => void go(tenantRow, a)}>{t(a.text)}</button>
                  ))}</div></td>
                </tr>
              ))}</tbody>
            </table></div>
          )}
        </div>
      </div>
    </>
  );
}

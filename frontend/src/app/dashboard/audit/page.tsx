"use client";
import { useLanguage } from "@/lib/i18n";
import { changeSummary } from "@/lib/proposals";
import { useState } from "react";
import { get } from "@/lib/api";
import { dt, label, prettyDetail } from "@/lib/format";
import { can, useLoad } from "@/lib/hooks";
import { useStaff } from "@/components/MeContext";
import type { AuditRow, Page, StaffMember } from "@/lib/types";
import { Empty, ErrorText, Field, Loading } from "@/components/ui";

const PREFIXES = ["", "auth", "order", "product", "variant", "category", "inventory", "warehouse", "branch", "coupon", "change", "loyalty", "refund", "payment", "complaint", "review", "delivery", "role", "staff", "settings", "ai", "tenant", "chat", "customer", "data"];

export default function AuditPage() {
  const { t } = useLanguage();
  const me = useStaff();
  const team = useLoad(() => (can(me, "staff.manage") ? get<StaffMember[]>("staff", "/staff") : Promise.resolve([] as StaffMember[])), []);
  const [actorId, setActorId] = useState("");
  const [action, setAction] = useState("");
  const [from, setFrom] = useState("");
  const [to, setTo] = useState("");
  const [page, setPage] = useState(1);
  const q = new URLSearchParams({ page: String(page), pageSize: "25", ...(action ? { action } : {}), ...(actorId ? { actorId } : {}), ...(from ? { from } : {}), ...(to ? { to } : {}) }).toString();
  const log = useLoad(() => get<Page<AuditRow>>("staff", `/audit?${q}`), [q]);
  const d = log.data;
  const pages = d ? Math.max(1, Math.ceil(d.total / d.pageSize)) : 1;

  return (
    <div className="stack">
      <h1>{t("Audit log")}</h1>
      <p className="muted small">{t("Who changed what in this store. Entries cannot be edited or deleted.")}</p>
      <ErrorText error={log.error} />
      <div className="card form-grid">
        <Field name={t("Area")}>
          <select value={action} onChange={(e) => { setAction(e.target.value); setPage(1); }}>
            {PREFIXES.map((p) => <option key={p} value={p}>{p === "" ? t("All") : p === "change" ? t("Proposals") : t(label(p))}</option>)}
          </select>
        </Field>
        {(team.data ?? []).length > 0 && (
          <Field name={t("Who")}>
            <select value={actorId} onChange={(e) => { setActorId(e.target.value); setPage(1); }}>
              <option value="">{t("Everyone")}</option>
              {(team.data ?? []).map((m) => <option key={m.userId} value={m.userId}>{m.email}</option>)}
            </select>
          </Field>
        )}
        <Field name={t("From")}><input type="date" value={from} max={to || undefined} onChange={(e) => { setFrom(e.target.value); setPage(1); }} /></Field>
        <Field name={t("To")}><input type="date" value={to} min={from || undefined} onChange={(e) => { setTo(e.target.value); setPage(1); }} /></Field>
      </div>
      <Loading loading={log.loading && !d} />
      {d && d.items.length === 0 && <Empty>{t("No entries match.")}</Empty>}
      {d && d.items.length > 0 && (
        <div className="card tablewrap">
          <table>
            <thead><tr><th>{t("When")}</th><th>{t("Who")}</th><th>{t("Action")}</th><th>{t("Details")}</th></tr></thead>
            <tbody>{d.items.map((r) => (
              <tr key={r.id}>
                <td>{dt(r.createdAt)}</td><td>{r.actor ?? <span className="muted">{t("System / customer")}</span>}</td>
                <td><strong>{t(r.action)}</strong></td><td><pre className="detail">{changeSummary(r.detail, t) ?? prettyDetail(r.detail)}</pre></td>
              </tr>
            ))}</tbody>
          </table>
        </div>
      )}
      {d && (
        <div className="row between">
          <span className="muted small">{d.total} {t("entries · page")}{" "}{d.page} {t("of")}{" "}{pages}</span>
          <span className="row">
            <button className="secondary small" disabled={page <= 1} onClick={() => setPage(page - 1)}>{t("Previous")}</button>
            <button className="secondary small" disabled={page >= pages} onClick={() => setPage(page + 1)}>{t("Next")}</button>
          </span>
        </div>
      )}
    </div>
  );
}

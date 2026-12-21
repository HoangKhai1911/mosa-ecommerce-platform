"use client";
import { useLanguage } from "@/lib/i18n";
import { useState } from "react";
import { get, post } from "@/lib/api";
import { dt, label, vnd } from "@/lib/format";
import { can, useLoad } from "@/lib/hooks";
import { useStaff } from "@/components/MeContext";
import { PROPOSAL_SENT, proposing, sendProposal } from "@/lib/proposals";
import type { Coupon } from "@/lib/types";
import { Alert, Empty, ErrorText, Field, Loading, StatusBadge } from "@/components/ui";

export default function CouponsPage() {
  const { t } = useLanguage();
  const me = useStaff();
  const propose = proposing(me, "promotion.manage");   // may ask for a coupon, but the owner decides
  const canEdit = can(me, "promotion.manage") || propose;
  const [reason, setReason] = useState("");
  const [msg, setMsg] = useState<string | null>(null);
  const { data, error, loading, reload } = useLoad(() => get<Coupon[]>("staff", "/coupons"), []);
  const [f, setF] = useState({ code: "", kind: "percent", value: "", min: "0", cap: "", limit: "", ends: "" });
  const [err, setErr] = useState<string | null>(null);

  async function create() {
    setErr(null); setMsg(null);
    try {
      const body = {
        code: f.code, kind: f.kind, value: Number(f.value), minSubtotalVnd: Number(f.min) || 0,
        ...(f.kind === "percent" && f.cap ? { maxDiscountVnd: Number(f.cap) } : {}),
        ...(f.limit ? { usageLimit: Number(f.limit) } : {}),
        ...(f.ends ? { endsAt: new Date(f.ends).toISOString() } : {}), isActive: true,
      };
      if (propose) { await sendProposal("coupon.create", body, { reason }); setMsg(PROPOSAL_SENT); }
      else await post("staff", "/coupons", body);
      setF({ code: "", kind: "percent", value: "", min: "0", cap: "", limit: "", ends: "" });
      await reload();
    } catch (e) { setErr(e instanceof Error ? e.message : propose ? "Could not send the proposal" : "Could not create the coupon"); }
  }

  async function toggle(c: Coupon) {
    setErr(null); setMsg(null);
    try {
      if (propose) { await sendProposal(c.isActive ? "coupon.deactivate" : "coupon.activate", {}, { targetId: c.id, reason }); setMsg(PROPOSAL_SENT); }
      else { await post("staff", `/coupons/${c.id}/${c.isActive ? "deactivate" : "activate"}`); await reload(); }
    }
    catch (e) { setErr(e instanceof Error ? e.message : propose ? "Could not send the proposal" : "Could not change the coupon"); }
  }

  return (
    <div className="stack">
      <h1>{t("Coupons")}</h1>
      <ErrorText error={error ?? err} />
      {msg && <Alert kind="ok">{msg}</Alert>}
      {propose && <Alert kind="info">You can view coupons and propose new ones or a switch on or off. The store owner approves a proposal before it takes effect.</Alert>}
      {canEdit && (
        <div className="card stack">
          <h2 style={{ marginTop: 0 }}>{t(propose ? "Propose a coupon" : "New coupon")}</h2>
          <div className="form-grid">
            <Field name={t("Code")}><input value={f.code} onChange={(e) => setF({ ...f, code: e.target.value })} placeholder={t("WELCOME10")} /></Field>
            <Field name={t("Type")}><select value={f.kind} onChange={(e) => setF({ ...f, kind: e.target.value })}><option value="percent">{t("Percent")}</option><option value="fixed">{t("Fixed amount (VND)")}</option></select></Field>
            <Field name={t(f.kind === "percent" ? "Percent (1-100)" : "Amount (VND)")}><input type="number" min={1} value={f.value} onChange={(e) => setF({ ...f, value: e.target.value })} /></Field>
            <Field name={t("Minimum order (VND)")}><input type="number" min={0} value={f.min} onChange={(e) => setF({ ...f, min: e.target.value })} /></Field>
            {f.kind === "percent" && <Field name={t("Maximum discount (VND, optional)")}><input type="number" min={1} value={f.cap} onChange={(e) => setF({ ...f, cap: e.target.value })} /></Field>}
            <Field name={t("Usage limit (optional)")}><input type="number" min={1} value={f.limit} onChange={(e) => setF({ ...f, limit: e.target.value })} /></Field>
            <Field name={t("Ends (optional)")}><input type="datetime-local" value={f.ends} onChange={(e) => setF({ ...f, ends: e.target.value })} /></Field>
          </div>
          {propose && <Field name="Note for the owner (optional)"><input value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} /></Field>}
          <div><button disabled={!f.code || !f.value} onClick={() => void create()}>{t(propose ? "Send proposal" : "Create coupon")}</button>{(!f.code || !f.value) && <p className="form-hint">{t("Enter a code and a value to create the coupon.")}</p>}</div>
        </div>
      )}
      <Loading loading={loading && !data} />
      {data && data.length === 0 && <Empty>{t("No coupons yet.")}</Empty>}
      {data && data.length > 0 && (
        <div className="card tablewrap">
          <table>
            <thead><tr><th>{t("Code")}</th><th>{t("Discount")}</th><th>{t("Minimum")}</th><th>{t("Used")}</th><th>{t("Ends")}</th><th>{t("Status")}</th>{canEdit && <th />}</tr></thead>
            <tbody>{data.map((c) => (
              <tr key={c.id}>
                <td><strong>{c.code}</strong></td>
                <td>{c.kind === "percent" ? `${c.value}%${c.maxDiscountVnd ? ` (${t("max")} ${vnd(c.maxDiscountVnd)})` : ""}` : vnd(c.value)} <span className="muted small">{t(label(c.kind))}</span></td>
                <td>{vnd(c.minSubtotalVnd)}</td><td>{c.usedCount}{c.usageLimit ? ` / ${c.usageLimit}` : t("")}</td><td>{dt(c.endsAt)}</td>
                <td><StatusBadge status={c.isActive ? "active" : "inactive"} /></td>
                {canEdit && <td><button className="secondary small" onClick={() => void toggle(c)}>{c.isActive ? t(propose ? "Propose to deactivate" : "Deactivate") : t(propose ? "Propose to activate" : "Activate")}</button></td>}
              </tr>
            ))}</tbody>
          </table>
        </div>
      )}
    </div>
  );
}

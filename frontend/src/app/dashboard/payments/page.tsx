"use client";
import { useLanguage } from "@/lib/i18n";
import { useEffect, useState } from "react";
import { get, post, put } from "@/lib/api";
import { dt, label, vnd } from "@/lib/format";
import { can, useLoad } from "@/lib/hooks";
import { useStaff } from "@/components/MeContext";
import type { CodSummary, Gateway, Ledger, Page, Payment, Refund } from "@/lib/types";
import { Alert, Empty, ErrorText, Field, Loading, StatusBadge } from "@/components/ui";

const PROVIDERS = [{ id: "vnPay", name: "VNPay" }, { id: "moMo", name: "MoMo" }];

export default function PaymentsPage() {
  const { t } = useLanguage();
  const me = useStaff();
  const [msg, setMsg] = useState<string | null>(null);
  const [err, setErr] = useState<string | null>(null);
  const gateways = useLoad(() => get<Gateway[]>("staff", "/payment-gateways"), []);
  const payments = useLoad(() => get<Page<Payment>>("staff", "/payments?pageSize=20"), []);
  const refunds = useLoad(() => get<Page<Refund>>("staff", "/refunds?pageSize=20"), []);
  const ledger = useLoad(async () => (can(me, "settlement.read") ? await get<Ledger>("staff", "/payments/ledger") : null), []);
  const cod = useLoad(() => get<CodSummary>("staff", "/payments/cod-summary"), []);

  async function run(fn: () => Promise<unknown>, ok: string) {
    setErr(null); setMsg(null);
    try { await fn(); setMsg(ok); await Promise.all([payments.reload(), refunds.reload(), ledger.reload()]); } catch (e) { setErr(e instanceof Error ? e.message : "Something went wrong"); }
  }

  return (
    <div className="stack">
      <h1>{t("Payments & refunds")}</h1>
      <ErrorText error={gateways.error ?? payments.error ?? refunds.error ?? err} />
      {msg && <Alert kind="ok">{msg}</Alert>}
      <Alert>{t("Customers pay your own MoMo / VNPay merchant account directly. The platform never holds your money.")}</Alert>

      {cod.data && (
        <div className="stack">
          <h2>{t("Cash on delivery")}</h2>
          <div className="grid">
            <div className="card"><div className="muted small">{t("Collected (delivered orders)")}</div><div className="kpi">{vnd(cod.data.collectedVnd)}</div><div className="muted small">{cod.data.collectedOrders} {t("orders")}</div></div>
            <div className="card"><div className="muted small">{t("Still to collect (orders on their way)")}</div><div className="kpi">{vnd(cod.data.toCollectVnd)}</div><div className="muted small">{cod.data.toCollectOrders} {t("orders")}</div></div>
          </div>
          <p className="muted small">{t("Cash on delivery is paid to the carrier, not through a gateway, so it is not in the gateway figures below.")}</p>
        </div>
      )}

      {ledger.data && (
        <div className="grid">
          <div className="card"><div className="muted small">{t("Received")}</div><div className="kpi">{vnd(ledger.data.receivedVnd)}</div></div>
          <div className="card"><div className="muted small">{t("Refunded")}</div><div className="kpi">{vnd(ledger.data.refundedVnd)}</div></div>
          <div className="card"><div className="muted small">{t("Net")}</div><div className="kpi">{vnd(ledger.data.netVnd)}</div></div>
        </div>
      )}

      {can(me, "payment.read") && (
        <div className="stack">
          <h2>{t("Gateways")}</h2>
          {PROVIDERS.map((p) => (
            <GatewayForm key={p.id} provider={p.id} name={p.name} current={gateways.data?.find((g) => g.provider.toLowerCase() === p.id.toLowerCase())}
              canConfig={can(me, "payment.config")} onSave={(body) => run(async () => { await put("staff", `/payment-gateways/${p.id}`, body); await gateways.reload(); }, `${p.name} saved.`)} />
          ))}
        </div>
      )}

      <h2>{t("Payments")}</h2>
      <Loading loading={payments.loading && !payments.data} />
      {payments.data && payments.data.items.length === 0 && <Empty>{t("No payments yet.")}</Empty>}
      {payments.data && payments.data.items.length > 0 && (
        <div className="card tablewrap"><table>
          <thead><tr><th>{t("Date")}</th><th>{t("Provider")}</th><th>{t("Status")}</th><th className="right">{t("Amount")}</th><th className="right">{t("Refunded")}</th><th>{t("Reference")}</th><th /></tr></thead>
          <tbody>{payments.data.items.map((p) => (
            <RefundableRow key={p.id} p={p} canRequest={can(me, "refund.request")}
              onRefund={(amount, reason) => run(async () => { await post("staff", "/refunds", { paymentId: p.id, amountVnd: amount, reason }); }, "Refund requested. Another person must approve it.")} />
          ))}</tbody>
        </table></div>
      )}

      <h2>{t("Refunds")}</h2>
      {refunds.data && refunds.data.items.length === 0 && <Empty>{t("No refunds.")}</Empty>}
      {refunds.data && refunds.data.items.length > 0 && (
        <div className="card tablewrap"><table>
          <thead><tr><th>{t("Date")}</th><th>{t("Status")}</th><th className="right">{t("Amount")}</th><th>{t("Reason")}</th><th>{t("Actions")}</th></tr></thead>
          <tbody>{refunds.data.items.map((r) => (
            <tr key={r.id}>
              <td>{dt(r.createdAt)}</td><td><StatusBadge status={r.status} /></td><td className="right">{vnd(r.amountVnd)}</td>
              <td>{r.reason}{r.errorMessage && <div className="small" style={{ color: "var(--bad)" }}>{r.errorMessage}</div>}</td>
              <td><div className="row">
                {r.status === "requested" && can(me, "refund.approve") && <>
                  <button className="small" onClick={() => void run(() => post("staff", `/refunds/${r.id}/approve`, {}), "Approved.")}>{t("Approve")}</button>
                  <button className="secondary small" onClick={() => void run(() => post("staff", `/refunds/${r.id}/reject`, {}), "Rejected.")}>{t("Reject")}</button></>}
                {(r.status === "approved" || r.status === "failed") && can(me, "refund.execute") && <button className="small" onClick={() => { if (window.confirm(`${t("Send a")} ${vnd(r.amountVnd)} ${t("refund to the payment provider now?")}`)) void run(() => post("staff", `/refunds/${r.id}/execute`), "Refund sent. Check its status."); }}>{t("Execute")}</button>}
                {r.status === "processing" && can(me, "refund.execute") && <>
                  <button className="small" title={t("Use after checking the provider portal")} onClick={() => void run(() => post("staff", `/refunds/${r.id}/resolve`, { succeeded: true }), "Marked as succeeded.")}>{t("Confirmed paid out")}</button>
                  <button className="secondary small" onClick={() => void run(() => post("staff", `/refunds/${r.id}/resolve`, { succeeded: false }), "Marked as failed.")}>{t("Did not go through")}</button></>}
              </div></td>
            </tr>
          ))}</tbody>
        </table></div>
      )}
    </div>
  );
}

function RefundableRow({ p, canRequest, onRefund }: { p: Payment; canRequest: boolean; onRefund: (amount: number, reason: string) => Promise<void> }) {
  const { t } = useLanguage();
  const [open, setOpen] = useState(false);
  const [amount, setAmount] = useState("");
  const [reason, setReason] = useState("");
  const left = p.amountVnd - p.refundedVnd;
  return (
    <>
      <tr>
        <td>{dt(p.createdAt)}</td><td>{t(label(p.provider))}</td>
        <td><StatusBadge status={p.status} />{p.needsAttention && <> <span className="badge bad">{t("Needs attention")}</span></>}</td>
        <td className="right">{vnd(p.amountVnd)}</td><td className="right">{vnd(p.refundedVnd)}</td><td className="small muted">{p.txnRef}</td>
        <td>{canRequest && p.status === "succeeded" && left > 0 && <button className="secondary small" onClick={() => { setOpen(!open); setAmount(String(left)); }}>{t("Refund")}</button>}</td>
      </tr>
      {open && (
        <tr><td colSpan={7}><div className="row">
          <input type="number" min={1} max={left} value={amount} onChange={(e) => setAmount(e.target.value)} style={{ width: 150 }} />
          <input placeholder={t("Reason")} value={reason} onChange={(e) => setReason(e.target.value)} style={{ width: 280 }} />
          <button className="small" disabled={!Number(amount) || reason.trim().length < 3} onClick={async () => { await onRefund(Number(amount), reason.trim()); setOpen(false); setReason(""); }}>{t("Request refund")}</button>
        </div>{p.note && <p className="small muted">{p.note}</p>}</td></tr>
      )}
    </>
  );
}

function GatewayForm({ provider, name, current, canConfig, onSave }: {
  provider: string; name: string; current?: Gateway; canConfig: boolean; onSave: (body: unknown) => Promise<void>;
}) {
  const { t } = useLanguage();
  const [merchantCode, setMerchantCode] = useState("");
  const [accessKey, setAccessKey] = useState("");
  const [secretKey, setSecretKey] = useState("");
  const [isSandbox, setIsSandbox] = useState(true);
  const [isActive, setIsActive] = useState(false);
  useEffect(() => { if (current) { setMerchantCode(current.merchantCode); setIsSandbox(current.isSandbox); setIsActive(current.isActive); } }, [current]);
  return (
    <div className="card stack">
      <div className="row between"><strong>{name}</strong><span>{current ? <StatusBadge status={current.isActive ? "active" : "draft"} /> : <span className="muted small">{t("Not configured")}</span>}</span></div>
      <div className="form-grid">
        <Field name={provider === "vnPay" ? "TMN code" : "Partner code"}><input disabled={!canConfig} value={merchantCode} onChange={(e) => setMerchantCode(e.target.value)} /></Field>
        {provider === "moMo" && <Field name={t("Access key")}><input disabled={!canConfig} value={accessKey} onChange={(e) => setAccessKey(e.target.value)} /></Field>}
        <Field name={provider === "vnPay" ? "Hash secret" : "Secret key"}><input type="password" disabled={!canConfig} value={secretKey} onChange={(e) => setSecretKey(e.target.value)} placeholder={current?.hasSecret ? "Stored (leave empty to keep)" : ""} autoComplete="off" /></Field>
      </div>
      <div className="row">
        <label className="check"><input type="checkbox" disabled={!canConfig} checked={isSandbox} onChange={(e) => setIsSandbox(e.target.checked)} /> {t("Sandbox (test mode)")}</label>
        <label className="check"><input type="checkbox" disabled={!canConfig} checked={isActive} onChange={(e) => setIsActive(e.target.checked)} /> {t("Offer to customers")}</label>
      </div>
      {canConfig && <div><button disabled={!merchantCode || (provider === "moMo" && !accessKey && !current?.hasSecret)} onClick={() => void onSave({
        merchantCode, ...(provider === "moMo" && accessKey ? { accessKey } : {}), ...(secretKey ? { secretKey } : {}), isSandbox, isActive,
      }).then(() => setSecretKey(""))}>{t("Save")}{" "}{name}</button></div>}
    </div>
  );
}

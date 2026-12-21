"use client";
import Link from "next/link";
import { useEffect, useState } from "react";
import { get, put } from "@/lib/api";
import { useLoad } from "@/lib/hooks";
import { useLanguage } from "@/lib/i18n";
import type { AiConfig } from "@/lib/types";
import { Alert, ErrorText, Field } from "@/components/ui";

export default function AssistantPage() {
  const { t } = useLanguage();
  const cfg = useLoad(() => get<AiConfig>("staff", "/ai/config"), []);
  const [f, setF] = useState({ assistantName: "MOSA AI", instructions: "", allowAnonymous: true });
  const [msg, setMsg] = useState<string | null>(null);
  const [err, setErr] = useState<string | null>(null);

  useEffect(() => {
    const c = cfg.data;
    if (c) setF({ assistantName: c.assistantName, instructions: c.instructions ?? "", allowAnonymous: c.allowAnonymous });
  }, [cfg.data]);

  async function save() {
    setErr(null); setMsg(null);
    try {
      await put("staff", "/ai/config", { assistantName: f.assistantName, ...(f.instructions.trim() ? { instructions: f.instructions } : {}), allowAnonymous: f.allowAnonymous });
      setMsg("Saved."); await cfg.reload();
    } catch (e) { setErr(e instanceof Error ? e.message : "Could not save"); }
  }

  return (
    <div className="stack">
      <h1>{t("AI assistant")}</h1>
      <ErrorText error={cfg.error ?? err} />
      {msg && <Alert kind="ok">{msg}</Alert>}
      {cfg.data && !cfg.data.providerConfigured && <Alert kind="warn">{t("The platform has no AI provider key configured yet, so the assistant will hand every chat to your team. Ask the platform operator to set")} <code>Ai:ApiKey</code>.</Alert>}
      <div className="card stack">
        <p className="small" style={{ margin: 0 }}>{t("The assistant serves shoppers in every store of the platform, so it cannot be switched off. Here you choose its name, add your own guidance and decide whether visitors must sign in.")}</p>
        <label className="check"><input type="checkbox" checked={f.allowAnonymous} onChange={(e) => setF({ ...f, allowAnonymous: e.target.checked })} /> {t("Allow visitors who are not signed in (they cannot look up orders)")}</label>
        <Field name="Assistant name">
          <input value={f.assistantName} maxLength={60} onChange={(e) => setF({ ...f, assistantName: e.target.value })} style={{ maxWidth: 280 }} />
          <span className="muted small" style={{ display: "block", marginTop: 4 }}>{t("Shoppers see this name next to an AI badge. Choose a name that is clearly a helper, not a person, for example “Trợ lý” followed by your store name.")}</span>
        </Field>
        <Field name="Extra guidance (tone, store policies, opening hours). Up to 2000 characters.">
          <textarea rows={6} maxLength={2000} value={f.instructions} onChange={(e) => setF({ ...f, instructions: e.target.value })} />
        </Field>
        <div><button disabled={!f.assistantName.trim()} onClick={() => void save()}>{t("Save")}</button></div>
      </div>
      <div className="card stack">
        <h2 style={{ marginTop: 0 }}>{t("What the assistant can and cannot do")}</h2>
        <p className="small" style={{ margin: 0 }}>
          {t("It can search your products, show prices and availability, explain shipping and payment options, and give delivery dates from your")} <Link href="/dashboard/delivery">{t("delivery times")}</Link>. {t("For signed-in customers it can also look up their own orders and points.")}
        </p>
        <p className="small" style={{ margin: 0 }}>
          <strong>{t("Orders:")}</strong> {t("a signed-in customer can ask it to place a cash-on-delivery order. It shows an order summary with the total and delivery date and places the order only after the customer confirms in their next message. It cannot apply coupons or points or take online payment, and it limits the size and number of orders it places. These orders appear under")} <Link href="/dashboard/orders">{t("Orders")}</Link> {t("with the note")} &ldquo;Đặt qua trợ lý AI&rdquo;.
        </p>
        <p className="small" style={{ margin: 0 }}>
          <strong>{t("Complaints:")}</strong> {t("a signed-in customer can report a defective, wrong, missing or late item. The assistant files a ticket you handle under")} <Link href="/dashboard/complaints">{t("Complaints")}</Link> {t("and never promises a refund, exchange or compensation.")}
        </p>
        <p className="small" style={{ margin: 0 }}>
          {t("It never changes, cancels or refunds an existing order and never moves money. For those, or when the customer asks for a person, it hands the chat to your team under")} <Link href="/dashboard/chat">{t("Customer chat")}</Link>.
        </p>
      </div>
    </div>
  );
}

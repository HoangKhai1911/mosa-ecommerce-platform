"use client";
import { useLanguage } from "@/lib/i18n";
import { useEffect, useState } from "react";
import { get, put } from "@/lib/api";
import { can, useLoad } from "@/lib/hooks";
import { useStaff } from "@/components/MeContext";
import type { StoreSettings, TenantMe } from "@/lib/types";
import { Alert, ErrorText, Field } from "@/components/ui";

export default function SettingsPage() {
  const { t } = useLanguage();
  const me = useStaff();
  const tenant = useLoad(() => get<TenantMe>("staff", "/tenant/me"), []);
  const settings = useLoad(() => get<StoreSettings>("staff", "/store-settings"), []);
  const [f, setF] = useState({ shippingFlatFeeVnd: 0, freeShippingThresholdVnd: "", reservationMinutes: 30, codHoldHours: 48 });
  const [msg, setMsg] = useState<string | null>(null);
  const [err, setErr] = useState<string | null>(null);
  const writable = can(me, "company.write");

  useEffect(() => {
    const s = settings.data;
    if (s) setF({ shippingFlatFeeVnd: s.shippingFlatFeeVnd, freeShippingThresholdVnd: s.freeShippingThresholdVnd?.toString() ?? "", reservationMinutes: s.reservationMinutes, codHoldHours: s.codHoldHours });
  }, [settings.data]);

  async function save() {
    setErr(null); setMsg(null);
    try {
      await put("staff", "/store-settings", {
        shippingFlatFeeVnd: f.shippingFlatFeeVnd,
        ...(f.freeShippingThresholdVnd !== "" ? { freeShippingThresholdVnd: Number(f.freeShippingThresholdVnd) } : {}),
        reservationMinutes: f.reservationMinutes, codHoldHours: f.codHoldHours,
      });
      setMsg("Saved.");
    } catch (e) { setErr(e instanceof Error ? e.message : "Could not save"); }
  }

  const tenantInfo = tenant.data;
  return (
    <div className="stack">
      <h1>{t("Store settings")}</h1>
      <ErrorText error={tenant.error ?? settings.error ?? err} />
      {tenantInfo && (
        <div className="card">
          <h2 style={{ marginTop: 0 }}>{t("Company")}</h2>
          <p><strong>{tenantInfo.companyProfile?.legalName ?? tenantInfo.name}</strong>{tenantInfo.companyProfile?.brandName ? ` (${tenantInfo.companyProfile.brandName})` : t("")}</p>
          <p className="muted small">{t("Tax code")}{" "}{tenantInfo.companyProfile?.taxCode} {t("· store address")}{" "}<code>{tenantInfo.slug}</code> {t("· status")}{" "}{tenantInfo.status}</p>
        </div>
      )}
      <div className="card stack">
        <h2 style={{ marginTop: 0 }}>{t("Shipping and stock holds")}</h2>
        {msg && <Alert kind="ok">{msg}</Alert>}
        <div className="form-grid">
          <Field name={t("Flat shipping fee (VND)")}><input type="number" min={0} disabled={!writable} value={f.shippingFlatFeeVnd} onChange={(e) => setF({ ...f, shippingFlatFeeVnd: Number(e.target.value) })} /></Field>
          <Field name={t("Free shipping from (VND, empty = never)")}><input type="number" min={0} disabled={!writable} value={f.freeShippingThresholdVnd} onChange={(e) => setF({ ...f, freeShippingThresholdVnd: e.target.value })} /></Field>
          <Field name={t("Hold stock for unpaid online orders (minutes)")}><input type="number" min={5} max={1440} disabled={!writable} value={f.reservationMinutes} onChange={(e) => setF({ ...f, reservationMinutes: Number(e.target.value) })} /></Field>
          <Field name={t("Hold stock for COD orders (hours)")}><input type="number" min={1} max={336} disabled={!writable} value={f.codHoldHours} onChange={(e) => setF({ ...f, codHoldHours: Number(e.target.value) })} /></Field>
        </div>
        {writable && <div><button onClick={() => void save()}>{t("Save")}</button></div>}
      </div>
    </div>
  );
}

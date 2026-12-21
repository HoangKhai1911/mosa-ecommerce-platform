"use client";
import { useEffect, useState } from "react";
import { del, get, post, put, qs } from "@/lib/api";
import { can, useLoad } from "@/lib/hooks";
import { useStaff } from "@/components/MeContext";
import { useLanguage } from "@/lib/i18n";
import type { DeliveryConfig, DeliveryEstimate, DeliveryZone } from "@/lib/types";
import { Alert, Empty, ErrorText, Field, Loading } from "@/components/ui";

/** "2026-12-03" -> "03/12/2026" (a plain date, so no time zone shifting). */
const dateText = (iso: string | null) => {
  if (!iso) return "-";
  const [y, m, d] = iso.split("-");
  return `${d}/${m}/${y}`;
};

type ZoneForm = { name: string; keywords: string; minDays: string; maxDays: string; sortOrder: string; isActive: boolean };
const EMPTY: ZoneForm = { name: "", keywords: "", minDays: "1", maxDays: "2", sortOrder: "10", isActive: true };
const toForm = (z: DeliveryZone): ZoneForm => ({
  name: z.name, keywords: z.keywords, minDays: String(z.minDays), maxDays: String(z.maxDays), sortOrder: String(z.sortOrder), isActive: z.isActive,
});

const whole = (s: string) => (/^\d+$/.test(s.trim()) ? Number(s.trim()) : NaN);

/** The request body for a zone, or the reason the form cannot be sent yet. */
function zoneBody(f: ZoneForm): { body: object } | { problem: string } {
  const minDays = whole(f.minDays);
  const maxDays = whole(f.maxDays);
  const sortOrder = whole(f.sortOrder);
  if (!f.name.trim()) return { problem: "Give the zone a name, for example Inner city HCMC." };
  if (!f.keywords.trim()) return { problem: "Add at least one place name, or * for everywhere." };
  if (!(minDays >= 0 && minDays <= 60) || !(maxDays >= 0 && maxDays <= 60)) return { problem: "Delivery days must be whole numbers from 0 to 60." };
  if (maxDays < minDays) return { problem: "The longest delivery time cannot be shorter than the fastest." };
  if (!(sortOrder >= 0 && sortOrder <= 1000)) return { problem: "Priority must be a whole number from 0 to 1000." };
  return { body: { name: f.name.trim(), keywords: f.keywords.trim(), minDays, maxDays, sortOrder, isActive: f.isActive } };
}

export default function DeliveryPage() {
  const { t } = useLanguage();
  const me = useStaff();
  const canEdit = can(me, "company.write");
  const cfg = useLoad(() => get<DeliveryConfig>("staff", "/delivery"), []);

  const [cutoff, setCutoff] = useState("");
  const [windowText, setWindowText] = useState("");
  const [err, setErr] = useState<string | null>(null);
  const [ok, setOk] = useState<string | null>(null);
  const [formErr, setFormErr] = useState<string | null>(null);   // shown inside the zone form, next to the button that was pressed
  const [editing, setEditing] = useState<string | null>(null); // a zone id, "new" or nothing
  const [form, setForm] = useState<ZoneForm>(EMPTY);
  const [confirmDelete, setConfirmDelete] = useState<string | null>(null);
  const [address, setAddress] = useState("");
  const [estimate, setEstimate] = useState<DeliveryEstimate | null>(null);

  useEffect(() => {
    if (!cfg.data) return;
    setCutoff(cfg.data.cutoffHour === null ? "" : String(cfg.data.cutoffHour));
    setWindowText(cfg.data.window ?? "");
  }, [cfg.data]);

  async function run(action: () => Promise<unknown>, message: string, inForm = false) {
    setErr(null); setOk(null); setFormErr(null);
    try { await action(); setOk(message); await cfg.reload(); return true; }
    catch (e) {
      const text = e instanceof Error ? e.message : "The action failed";
      if (inForm) setFormErr(text); else setErr(text);
      return false;
    }
  }

  const saveSettings = () =>
    run(() => put("staff", "/delivery/settings", { cutoffHour: cutoff === "" ? null : Number(cutoff), window: windowText.trim() || null }), "Delivery settings saved.");

  async function saveZone() {
    const r = zoneBody(form);
    if ("problem" in r) { setFormErr(r.problem); setOk(null); return; }
    const saved = await run(
      () => (editing === "new" ? post("staff", "/delivery/zones", r.body) : put("staff", `/delivery/zones/${editing}`, r.body)),
      editing === "new" ? "Zone added." : "Zone saved.",
      true,
    );
    if (saved) setEditing(null);
  }

  async function test() {
    setErr(null); setEstimate(null);
    try { setEstimate(await get<DeliveryEstimate>("staff", `/delivery/estimate${qs({ address: address.trim() })}`)); }
    catch (e) { setErr(e instanceof Error ? e.message : "Could not check the address"); }
  }

  const zones = cfg.data?.zones ?? [];

  return (
    <div className="stack">
      <h1>{t("Delivery times")}</h1>
      <p className="muted">{t("The AI assistant and the order summary use these zones to tell customers when an order should arrive. Dates are an estimate, not a promise.")}</p>
      <ErrorText error={cfg.error ?? err} />
      {ok && <Alert kind="ok">{ok}</Alert>}
      {!canEdit && <Alert kind="warn">You can view these settings but your role cannot change them.</Alert>}
      <Loading loading={cfg.loading && !cfg.data} />

      {cfg.data && (
        <>
          <div className="card stack">
            <h2 style={{ marginTop: 0 }}>{t("Daily cut-off and delivery window")}</h2>
            <div className="form-grid">
              <Field name="Cut-off hour (Vietnam time)">
                <select value={cutoff} disabled={!canEdit} onChange={(e) => setCutoff(e.target.value)}>
                  <option value="">{t("No cut-off")}</option>
                  {Array.from({ length: 24 }, (_, h) => <option key={h} value={h}>{String(h).padStart(2, "0")}:00</option>)}
                </select>
              </Field>
              <Field name="Delivery hours shown to customers">
                <input value={windowText} maxLength={200} disabled={!canEdit} placeholder={t("Deliveries from 8:00 to 20:00 every day")} onChange={(e) => setWindowText(e.target.value)} />
              </Field>
            </div>
            <p className="muted small" style={{ margin: 0 }}>{t("Orders placed from the cut-off hour on are processed the next day, and the estimate starts one day later. Leave it empty if you process orders any time.")}</p>
            {canEdit && <div><button onClick={() => void saveSettings()}>{t("Save settings")}</button></div>}
          </div>

          <div className="card stack">
            <div className="row between">
              <h2 style={{ margin: 0 }}>{t("Delivery zones")}</h2>
              {canEdit && editing === null && <button onClick={() => { setForm({ ...EMPTY, sortOrder: String((zones[zones.length - 1]?.sortOrder ?? 0) + 10) }); setEditing("new"); setErr(null); setFormErr(null); setOk(null); }}>{t("Add zone")}</button>}
            </div>
            <p className="muted small" style={{ margin: 0 }}>
              {t("Zones are checked from the smallest priority number. The first zone whose place name appears in the customer's address is used. Write a catch-all zone with")} <code>*</code> {t("and give it the largest number.")}{" "}
              {t("If no zone matches, the assistant says the store does not deliver there. If you add no zone at all, delivery dates are not shown.")}
            </p>

            {editing !== null && (
              <div className="card stack" style={{ marginBottom: 0 }}>
                <h2 style={{ marginTop: 0 }}>{editing === "new" ? t("New zone") : t("Edit zone")}</h2>
                <div className="form-grid">
                  <Field name="Zone name"><input value={form.name} maxLength={80} onChange={(e) => setForm({ ...form, name: e.target.value })} placeholder={t("Inner city HCMC")} /></Field>
                  <Field name="Place names, separated by commas">
                    <input value={form.keywords} maxLength={500} onChange={(e) => setForm({ ...form, keywords: e.target.value })} placeholder="Hồ Chí Minh, HCM, Sài Gòn" />
                  </Field>
                  <Field name="Fastest (days)"><input inputMode="numeric" value={form.minDays} onChange={(e) => setForm({ ...form, minDays: e.target.value })} /></Field>
                  <Field name="Slowest (days)"><input inputMode="numeric" value={form.maxDays} onChange={(e) => setForm({ ...form, maxDays: e.target.value })} /></Field>
                  <Field name="Priority (smaller is checked first)"><input inputMode="numeric" value={form.sortOrder} onChange={(e) => setForm({ ...form, sortOrder: e.target.value })} /></Field>
                </div>
                <ErrorText error={formErr} />
                <label className="check"><input type="checkbox" checked={form.isActive} onChange={(e) => setForm({ ...form, isActive: e.target.checked })} /> {t("Active (customers are told about this zone)")}</label>
                <div className="row">
                  <button onClick={() => void saveZone()}>{editing === "new" ? t("Add zone") : t("Save zone")}</button>
                  <button className="secondary" onClick={() => { setEditing(null); setFormErr(null); }}>{t("Cancel")}</button>
                </div>
              </div>
            )}

            {zones.length === 0 && editing === null && <Empty>No zones yet. Add one so the assistant can give delivery dates.</Empty>}
            {zones.length > 0 && (
              <div className="tablewrap">
                <table>
                  <thead><tr><th>{t("Priority")}</th><th>{t("Zone")}</th><th>{t("Place names")}</th><th>{t("Days")}</th><th>{t("Status")}</th>{canEdit && <th />}</tr></thead>
                  <tbody>
                    {zones.map((z) => (
                      <tr key={z.id}>
                        <td>{z.sortOrder}</td>
                        <td>{z.name}</td>
                        <td>{z.keywords}</td>
                        <td>{z.minDays === z.maxDays ? z.minDays : `${z.minDays}–${z.maxDays}`}</td>
                        <td><span className={`badge ${z.isActive ? "ok" : ""}`}>{z.isActive ? t("Active") : t("Off")}</span></td>
                        {canEdit && (
                          <td className="right">
                            <div className="row" style={{ justifyContent: "flex-end" }}>
                              <button className="secondary small" onClick={() => { setForm(toForm(z)); setEditing(z.id); setErr(null); setFormErr(null); setOk(null); }}>{t("Edit")}</button>
                              {confirmDelete === z.id ? (
                                <>
                                  <button className="danger small" onClick={() => { setConfirmDelete(null); void run(() => del("staff", `/delivery/zones/${z.id}`), "Zone deleted."); }}>{t("Delete zone")}</button>
                                  <button className="secondary small" onClick={() => setConfirmDelete(null)}>{t("Keep")}</button>
                                </>
                              ) : (
                                <button className="secondary small" onClick={() => setConfirmDelete(z.id)}>{t("Delete")}</button>
                              )}
                            </div>
                          </td>
                        )}
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>

          <div className="card stack">
            <h2 style={{ marginTop: 0 }}>{t("Try an address")}</h2>
            <p className="muted small" style={{ margin: 0 }}>{t("See what a customer with this address would be told if they ordered right now.")}</p>
            <form className="row" onSubmit={(e) => { e.preventDefault(); if (address.trim()) void test(); }}>
              <input value={address} onChange={(e) => setAddress(e.target.value)} placeholder="12 Lê Lợi, Quận 1, TP.HCM" style={{ maxWidth: 420 }} />
              <button className="secondary" disabled={!address.trim()}>{t("Check")}</button>
            </form>
            {estimate && !estimate.configured && <Alert kind="warn">No active zone yet, so customers get no delivery dates.</Alert>}
            {estimate && estimate.configured && !estimate.serviceable && <Alert kind="warn">No zone matches this address. The assistant would say the store does not deliver there and offer to ask a team member.</Alert>}
            {estimate && estimate.serviceable && (
              <Alert kind="ok">
                {t("Zone")} <strong>{estimate.zone}</strong>: {t("expected delivery")} {dateText(estimate.earliest)}
                {estimate.earliest !== estimate.latest && <> {t("to")} {dateText(estimate.latest)}</>}.
                {estimate.afterCutoff && estimate.cutoffHour !== null && <> {t("It is past the")} {String(estimate.cutoffHour).padStart(2, "0")}:00 {t("cut-off, so processing starts tomorrow.")}</>}
                {estimate.window && <> {estimate.window}</>}
              </Alert>
            )}
          </div>
        </>
      )}
    </div>
  );
}

"use client";
import { useLanguage } from "@/lib/i18n";
import { useState } from "react";
import { get, patch, post } from "@/lib/api";
import { can, useLoad } from "@/lib/hooks";
import { useStaff } from "@/components/MeContext";
import type { Branch, Page, StockRow, Warehouse } from "@/lib/types";
import { Alert, ErrorText, Field, Loading } from "@/components/ui";

export default function LocationsPage() {
  const { t } = useLanguage();
  const me = useStaff();
  const canBranches = can(me, "branch.manage");
  const branches = useLoad(() => (canBranches ? get<Branch[]>("staff", "/branches") : Promise.resolve([] as Branch[])), []);
  const warehouses = useLoad(() => get<Warehouse[]>("staff", "/warehouses"), []);
  const [err, setErr] = useState<string | null>(null);
  const [ok, setOk] = useState<string | null>(null);

  const [bName, setBName] = useState("");
  const [bAddress, setBAddress] = useState("");
  const [bPhone, setBPhone] = useState("");
  const bPhoneOk = bPhone.trim() === "" || /^(\+84|0)\d{9,10}$/.test(bPhone.replace(/[\s.\-()]/g, ""));
  const [wName, setWName] = useState("");
  const [wBranch, setWBranch] = useState("");

  async function run(action: () => Promise<unknown>, message: string) {
    setErr(null); setOk(null);
    try { await action(); setOk(message); await Promise.all([branches.reload(), warehouses.reload()]); }
    catch (e) { setErr(e instanceof Error ? e.message : "The action failed"); }
  }

  // ----- transfer -----
  const [tFrom, setTFrom] = useState("");
  const [tTo, setTTo] = useState("");
  const [tQuery, setTQuery] = useState("");
  const [tHits, setTHits] = useState<StockRow[]>([]);
  const [tVariant, setTVariant] = useState("");
  const [tQty, setTQty] = useState("1");

  async function searchVariants() {
    setErr(null);
    try {
      const r = await get<Page<StockRow>>("staff", `/inventory?q=${encodeURIComponent(tQuery)}&pageSize=20${tFrom ? `&warehouseId=${tFrom}` : ""}`);
      setTHits(r.items);
      setTVariant(r.items[0]?.variantId ?? "");
    } catch (e) { setErr(e instanceof Error ? e.message : "Search failed"); }
  }

  const list = warehouses.data ?? [];
  const activeBranches = (branches.data ?? []).filter((b) => b.isActive);

  return (
    <div className="stack">
      <h1>{t("Branches & warehouses")}</h1>
      <p className="muted small">
        {t("Customers' orders always reserve stock from the")}{" "}<strong>{t("default")}</strong> {t("warehouse. Stock held in other warehouses becomes sellable once you transfer it to the default one.")}{" "}</p>
      <ErrorText error={err ?? branches.error ?? warehouses.error} />
      {ok && <Alert kind="ok">{ok}</Alert>}

      {canBranches && (
        <section className="card stack">
          <h2>{t("Branches")}</h2>
          <Loading loading={branches.loading && !branches.data} />
          {branches.data && branches.data.length === 0 && <p className="muted">{t("No branches yet.")}</p>}
          {branches.data && branches.data.length > 0 && (
            <div className="tablewrap"><table>
              <thead><tr><th>{t("Name")}</th><th>{t("Address")}</th><th>{t("Phone")}</th><th className="right">{t("Warehouses")}</th><th>{t("Status")}</th><th /></tr></thead>
              <tbody>
                {branches.data.map((b) => (
                  <tr key={b.id}>
                    <td>{b.name}</td><td>{b.address ?? t("-")}</td><td>{b.phone ?? t("-")}</td><td className="right">{b.warehouses}</td>
                    <td>{b.isActive ? t("Active") : t("Inactive")}</td>
                    <td><button className="secondary small" onClick={() => void run(() => patch("staff", `/branches/${b.id}`, { isActive: !b.isActive }), b.isActive ? "Branch deactivated." : "Branch reactivated.")}>{b.isActive ? t("Deactivate") : t("Reactivate")}</button></td>
                  </tr>
                ))}
              </tbody>
            </table></div>
          )}
          <form className="form-grid" onSubmit={(e) => { e.preventDefault(); void run(async () => { await post("staff", "/branches", { name: bName, address: bAddress || null, phone: bPhone || null }); setBName(""); setBAddress(""); setBPhone(""); }, "Branch added."); }}>
            <Field name={t("Name")}><input required maxLength={120} value={bName} onChange={(e) => setBName(e.target.value)} /></Field>
            <Field name={t("Address")}><input maxLength={300} value={bAddress} onChange={(e) => setBAddress(e.target.value)} /></Field>
            <Field name={t("Phone")}><input inputMode="tel" maxLength={30} value={bPhone} onChange={(e) => setBPhone(e.target.value)} placeholder={t("0901234567")} aria-invalid={!bPhoneOk} />{!bPhoneOk && <span className="field-error" role="alert">{t("Enter a phone number such as 0901234567 or +84901234567.")}</span>}</Field>
            <div><button disabled={!bPhoneOk}>{t("Add branch")}</button></div>
          </form>
        </section>
      )}

      <section className="card stack">
        <h2>{t("Warehouses")}</h2>
        <Loading loading={warehouses.loading && !warehouses.data} />
        {list.length > 0 && (
          <div className="tablewrap"><table>
            <thead><tr><th>{t("Name")}</th><th>{t("Branch")}</th><th className="right">{t("On hand")}</th><th className="right">{t("Reserved")}</th><th>{t("Status")}</th><th /></tr></thead>
            <tbody>
              {list.map((w) => (
                <tr key={w.id}>
                  <td>{w.name} {w.isDefault && <span className="badge ok">{t("default")}</span>}</td>
                  <td>{w.branchName ?? t("-")}</td><td className="right">{w.onHand}</td><td className="right">{w.reserved}</td>
                  <td>{w.isActive ? t("Active") : t("Inactive")}</td>
                  <td><div className="row">
                    {!w.isDefault && w.isActive && <button className="secondary small" onClick={() => void run(() => post("staff", `/warehouses/${w.id}/make-default`), "Default warehouse changed.")}>{t("Make default")}</button>}
                    {!w.isDefault && <button className="secondary small" onClick={() => void run(() => patch("staff", `/warehouses/${w.id}`, { isActive: !w.isActive }), w.isActive ? "Warehouse deactivated." : "Warehouse reactivated.")}>{w.isActive ? t("Deactivate") : t("Reactivate")}</button>}
                  </div></td>
                </tr>
              ))}
            </tbody>
          </table></div>
        )}
        <form className="form-grid" onSubmit={(e) => { e.preventDefault(); void run(async () => { await post("staff", "/warehouses", { name: wName, ...(wBranch ? { branchId: wBranch } : {}) }); setWName(""); setWBranch(""); }, "Warehouse added."); }}>
          <Field name={t("Name")}><input required maxLength={120} value={wName} onChange={(e) => setWName(e.target.value)} /></Field>
          {canBranches && (
            <Field name={t("Branch (optional)")}>
              <select value={wBranch} onChange={(e) => setWBranch(e.target.value)}>
                <option value="">{t("None")}</option>
                {activeBranches.map((b) => <option key={b.id} value={b.id}>{b.name}</option>)}
              </select>
            </Field>
          )}
          <div><button>{t("Add warehouse")}</button></div>
        </form>
      </section>

      {list.filter((w) => w.isActive).length > 1 && (
        <section className="card stack">
          <h2>{t("Transfer stock")}</h2>
          <div className="form-grid">
            <Field name={t("From")}>
              <select value={tFrom} onChange={(e) => { setTFrom(e.target.value); setTHits([]); setTVariant(""); }}>
                <option value="">{t("Choose…")}</option>
                {list.filter((w) => w.isActive).map((w) => <option key={w.id} value={w.id}>{w.name}</option>)}
              </select>
            </Field>
            <Field name={t("To")}>
              <select value={tTo} onChange={(e) => setTTo(e.target.value)}>
                <option value="">{t("Choose…")}</option>
                {list.filter((w) => w.isActive && w.id !== tFrom).map((w) => <option key={w.id} value={w.id}>{w.name}</option>)}
              </select>
            </Field>
          </div>
          <form className="row" onSubmit={(e) => { e.preventDefault(); void searchVariants(); }}>
            <input placeholder={t("Find product or SKU")} value={tQuery} onChange={(e) => setTQuery(e.target.value)} style={{ maxWidth: 260 }} />
            <button className="secondary" disabled={!tFrom}>{t("Search")}</button>
          </form>
          {tHits.length > 0 && (
            <div className="form-grid">
              <Field name={t("Item")}>
                <select value={tVariant} onChange={(e) => setTVariant(e.target.value)}>
                  {tHits.map((s) => <option key={s.variantId} value={s.variantId}>{s.sku} {t("-")}{" "}{s.productName} {t("(")}{s.variantName}{t(") · free")}{" "}{s.available}</option>)}
                </select>
              </Field>
              <Field name={t("Quantity")}><input type="number" min={1} value={tQty} onChange={(e) => setTQty(e.target.value)} /></Field>
              <div>
                <button disabled={!tFrom || !tTo || !tVariant || !(Number(tQty) >= 1)}
                  onClick={() => void run(() => post("staff", "/warehouses/transfer", { variantId: tVariant, fromWarehouseId: tFrom, toWarehouseId: tTo, quantity: Math.trunc(Number(tQty)) }), "Stock transferred.")}>
                  {t("Transfer")}{" "}</button>
              </div>
            </div>
          )}
        </section>
      )}
    </div>
  );
}

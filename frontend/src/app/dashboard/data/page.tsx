"use client";
import { useLanguage } from "@/lib/i18n";
import { useState } from "react";
import { download, post } from "@/lib/api";
import { can } from "@/lib/hooks";
import { useStaff } from "@/components/MeContext";
import type { ImportResult } from "@/lib/types";
import { Alert, ErrorText } from "@/components/ui";
import { checkCatalog, downloadCatalogSample } from "@/lib/catalogSample";

const EXPORTS = [
  { kind: "products", title: "Products and variants", text: "Every variant with its product, price and status. The same layout can be edited and imported back." },
  { kind: "inventory", title: "Stock levels", text: "On hand, reserved and available per warehouse and SKU." },
  { kind: "customers", title: "Customers", text: "Accounts with email, spend and points balance." },
  { kind: "orders", title: "Orders", text: "The latest 50,000 orders with totals, discounts and shipping details." },
];

const TEMPLATE = "product_name,description,status,sku,variant_name,price_vnd,compare_at_price_vnd,weight_grams,category\r\nCotton T-shirt,Soft everyday tee,Active,TEE-S-WHT,White / S,199000,249000,180,Áo nam\r\nCotton T-shirt,,Active,TEE-M-WHT,White / M,199000,249000,190,Áo nam\r\n";

export default function DataPage() {
  const { t } = useLanguage();
  const me = useStaff();
  const [err, setErr] = useState<string | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const [text, setText] = useState("");
  const [fileName, setFileName] = useState("");
  const [result, setResult] = useState<ImportResult | null>(null);
  const [dry, setDry] = useState(false);
  const isJson = fileName.toLowerCase().endsWith(".json");

  async function exportKind(kind: string) {
    setErr(null); setBusy(kind);
    try { await download("staff", `/data/export/${kind}`, `${kind}.csv`); }
    catch (e) { setErr(e instanceof Error ? e.message : "Export failed"); }
    finally { setBusy(null); }
  }

  async function run(dryRun: boolean) {
    setErr(null); setResult(null); setBusy("import");
    try {
      if (isJson) {
        const bad = checkCatalog(text);
        if (bad) { setErr(bad); return; }
      }
      setDry(dryRun);
      setResult(isJson
        ? await post<ImportResult>("staff", "/data/import/catalog-json", { json: text, dryRun })
        : await post<ImportResult>("staff", "/data/import/products", { csv: text, dryRun }));
    }
    catch (e) { setErr(e instanceof Error ? e.message : "Import failed"); }
    finally { setBusy(null); }
  }

  function pick(f: File | undefined) {
    setResult(null); setText(""); setFileName("");
    if (!f) return;
    if (f.size > 1_500_000) { setErr("The file is larger than 1.5 MB. Split it into smaller files."); return; }
    setErr(null);
    void f.text().then((t) => { setText(t); setFileName(f.name); });
  }

  function template() {
    const url = URL.createObjectURL(new Blob(["﻿" + TEMPLATE], { type: "text/csv" }));
    const a = document.createElement("a");
    a.href = url; a.download = "products-template.csv"; document.body.appendChild(a); a.click(); a.remove(); URL.revokeObjectURL(url);
  }

  return (
    <div className="stack">
      <h1>{t("Data export & import")}</h1>
      <ErrorText error={err} />

      {can(me, "data.export") && (
        <section className="card stack">
          <h2>{t("Export")}</h2>
          <p className="muted small">{t("Files are CSV and open in Excel or Google Sheets. Each export is recorded in the audit log.")}</p>
          <div className="grid">
            {EXPORTS.map((x) => (
              <div key={x.kind} className="card stack">
                <strong>{t(x.title)}</strong>
                <span className="muted small">{t(x.text)}</span>
                <div><button className="secondary" disabled={busy !== null} onClick={() => void exportKind(x.kind)}>{busy === x.kind ? t("Preparing…") : t("Download CSV")}</button></div>
              </div>
            ))}
          </div>
        </section>
      )}

      {can(me, "data.import") && (
        <section className="card stack">
          <h2>{t("Import products")}</h2>
          <p className="muted small">
            {t("One row per variant. Rows with a known SKU update that variant (name, price, weight); new SKUs are added to the product with the same name, or create a new product. Required columns:")}{" "}<code>{t("product_name, sku, variant_name, price_vnd")}</code>{t(". Optional:")}{" "}<code>{t("description, status, compare_at_price_vnd, weight_grams")}</code>{t(". If any row has a problem, nothing is imported. CSV files do not carry stock; use Inventory. You can also upload a JSON catalog (products with variants and optional stock). Its products go on sale as Active, and stock is added only for variants that have none yet.")}{" "}</p>
          <div className="row">
            <button type="button" className="secondary small" onClick={template}>{t("CSV template")}</button>
            <button type="button" className="secondary small" onClick={downloadCatalogSample}>{t("JSON sample")}</button>
            <input type="file" accept=".csv,.json,text/csv,application/json" onChange={(e) => pick(e.target.files?.[0])} />
          </div>
          {fileName && (
            <div className="row">
              <span className="muted small">{fileName}</span>
              <button className="secondary" disabled={busy !== null} onClick={() => void run(true)}>{t("Check file")}</button>
              <button disabled={busy !== null} onClick={() => void run(false)}>{busy === "import" ? t("Working…") : t("Import")}</button>
            </div>
          )}
          {result && result.errors.length > 0 && (
            <Alert kind="bad">
              <strong>{t("Nothing was imported. Fix these rows and try again:")}</strong>
              <ul>{result.errors.map((e, i) => <li key={i}>{isJson ? `${t("Item")} ${Math.max(1, e.row - 1)}` : `${t("Row")} ${e.row}`}{t(":")}{" "}{t(e.message)}</li>)}</ul>
            </Alert>
          )}
          <p className="muted small">{t("Category: use the name or slug of one of the platform categories, for example Áo nam or ao-nam. A product without a valid category is saved but not listed on the marketplace.")}</p>
          {result && result.errors.length === 0 && (
            <Alert kind="ok">
              {dry ? t("The file is valid. If you import it: ") : result.applied ? t("Imported: ") : t("")}
              {result.productsCreated} {t("new product(s),")}{" "}{result.variantsCreated} {t("new variant(s),")}{" "}{result.variantsUpdated} {t("variant(s) updated.")}{" "}</Alert>
          )}
          {result && result.errors.length === 0 && (result.warnings?.length ?? 0) > 0 && (
            <Alert kind="warn">
              <strong>{dry ? t("These products would be saved but not listed on the marketplace:") : t("Saved, but these products are not listed on the marketplace:")}</strong>
              <ul>{result.warnings!.map((w, i) => <li key={i}>{t(w.message)}</li>)}</ul>
              <span>{t("Give each one a platform category in the file, or open the product and choose a category.")}</span>
            </Alert>
          )}
        </section>
      )}
    </div>
  );
}

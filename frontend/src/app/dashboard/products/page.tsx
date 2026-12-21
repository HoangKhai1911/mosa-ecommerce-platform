"use client";
import { useLanguage } from "@/lib/i18n";
import Link from "next/link";
import { useState } from "react";
import { get, post, qs } from "@/lib/api";
import { label, vnd } from "@/lib/format";
import { can, useLoad } from "@/lib/hooks";
import { useStaff } from "@/components/MeContext";
import { PROPOSAL_SENT, proposing, sendProposal } from "@/lib/proposals";
import type { CategoryDto, Page, ProductRow } from "@/lib/types";
import { Alert, Empty, ErrorText, Field, Loading, Pager, StatusBadge } from "@/components/ui";
import { CategorySelect, categoryIdFor, usePlatformCategories } from "@/components/CategorySelect";

export default function ProductsPage() {
  const { t } = useLanguage();
  const me = useStaff();
  const [q, setQ] = useState("");
  const [applied, setApplied] = useState("");
  const [status, setStatus] = useState("");
  const [page, setPage] = useState(1);
  const [creating, setCreating] = useState(false);
  const [sent, setSent] = useState<string | null>(null);
  const propose = proposing(me, "product.write");   // may ask for a new product, but the owner decides
  const { data, error, loading, reload } = useLoad(() => get<Page<ProductRow>>("staff", `/catalog/products${qs({ q: applied, status, page, pageSize: 20 })}`), [applied, status, page]);
  const cats = useLoad(() => get<CategoryDto[]>("staff", "/catalog/categories"), []);

  return (
    <div className="stack">
      <div className="row between"><h1>{t("Products")}</h1>{(can(me, "product.write") || propose) && <button onClick={() => { setCreating(!creating); setSent(null); }}>{creating ? t("Close") : t(propose ? "Propose a new product" : "New product")}</button>}</div>
      {sent && <Alert kind="ok">{sent}</Alert>}
      {creating && <NewProduct propose={propose} categories={cats.data ?? []} onDone={() => { setCreating(false); if (propose) setSent(PROPOSAL_SENT); void reload(); void cats.reload(); }} />}
      <form className="row" onSubmit={(e) => { e.preventDefault(); setPage(1); setApplied(q.trim()); }}>
        <input placeholder={t("Name or SKU")} value={q} onChange={(e) => setQ(e.target.value)} style={{ maxWidth: 260 }} />
        <select value={status} onChange={(e) => { setPage(1); setStatus(e.target.value); }} style={{ width: "auto" }}>
          <option value="">{t("All statuses")}</option><option value="draft">{t("Draft")}</option><option value="active">{t("Active")}</option><option value="archived">{t("Archived")}</option>
        </select>
        <button className="secondary">{t("Search")}</button>
      </form>
      <ErrorText error={error} />
      <Loading loading={loading && !data} />
      {data && data.items.length === 0 && <Empty>{t("No products yet.")}</Empty>}
      {data && data.items.length > 0 && (
        <div className="card tablewrap">
          <table>
            <thead><tr><th>{t("Name")}</th><th>{t("Status")}</th><th>{t("Variants")}</th><th className="right">{t("From")}</th></tr></thead>
            <tbody>{data.items.map((p) => (
              <tr key={p.id}><td><Link href={`/dashboard/products/${p.id}`}>{p.name}</Link></td><td><StatusBadge status={p.status} /></td><td>{p.variantCount}</td><td className="right">{vnd(p.minPriceVnd)}</td></tr>
            ))}</tbody>
          </table>
        </div>
      )}
      {data && <Pager page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />}
    </div>
  );
}

function NewProduct({ categories, onDone, propose }: { categories: CategoryDto[]; onDone: () => void; propose: boolean }) {
  const { t } = useLanguage();
  const [f, setF] = useState({ name: "", description: "", categorySlug: "", status: "draft", sku: "", variantName: "Default", price: "", compareAt: "", weight: "0" });
  const [err, setErr] = useState<string | null>(null);
  const platform = usePlatformCategories();
  const [tried, setTried] = useState(false);
  const [reason, setReason] = useState("");
  // A person who can only propose cannot create a store category, so they pick among the ones the store already uses.
  const choices = propose ? (platform.data ?? []).filter((c) => categories.some((m) => m.slug === c.slug)) : (platform.data ?? []);

  // One message per field; they show once the owner presses Create so the button never just sits there disabled.
  const problems: Partial<Record<"name" | "sku" | "variantName" | "price" | "compareAt" | "weight", string>> = {};
  if (!f.name.trim()) problems.name = "Enter the product name.";
  if (!f.sku.trim()) problems.sku = "Enter a SKU.";
  else if (!/^[A-Za-z0-9._-]{1,64}$/.test(f.sku)) problems.sku = "Use letters, digits, . _ - only (up to 64 characters).";
  if (!f.variantName.trim()) problems.variantName = "Enter the variant name.";
  if (f.price === "") problems.price = "Enter the price.";
  else if (!Number.isInteger(Number(f.price)) || Number(f.price) < 0) problems.price = "The price must be a whole number of VND, 0 or more.";
  if (f.compareAt !== "") {
    if (!Number.isInteger(Number(f.compareAt)) || Number(f.compareAt) < 0) problems.compareAt = "The compare-at price must be a whole number of VND.";
    else if (Number(f.compareAt) > 0 && f.price !== "" && Number(f.compareAt) <= Number(f.price)) problems.compareAt = "The compare-at price must be higher than the price, or left empty.";
  }
  if (f.weight !== "" && (!Number.isInteger(Number(f.weight)) || Number(f.weight) < 0)) problems.weight = "The weight must be a whole number of grams.";
  const invalid = Object.keys(problems).length > 0;
  const show = (k: keyof typeof problems) => (tried && problems[k] ? <span className="field-error" role="alert">{t(problems[k]!)}</span> : null);

  async function save() {
    setErr(null);
    setTried(true);
    if (invalid) return;
    try {
      // The category comes from the platform's fixed list; the store's own copy of it is created on first use.
      const categoryId = f.categorySlug
        ? propose ? (categories.find((c) => c.slug === f.categorySlug)?.id ?? "") : (await categoryIdFor(f.categorySlug, categories, platform.data ?? [])).id
        : "";
      const body = {
        name: f.name, ...(f.description ? { description: f.description } : {}), ...(categoryId ? { categoryId } : {}), status: f.status,
        variants: [{ sku: f.sku, name: f.variantName, priceVnd: Number(f.price), ...(f.compareAt ? { compareAtPriceVnd: Number(f.compareAt) } : {}), weightGrams: Number(f.weight) || 0 }],
      };
      if (propose) await sendProposal("product.create", body, { reason });
      else await post("staff", "/catalog/products", body);
      onDone();
    } catch (e) { setErr(e instanceof Error ? e.message : propose ? "Could not send the proposal" : "Could not create the product"); }
  }

  return (
    <div className="card stack">
      <h2 style={{ marginTop: 0 }}>{t(propose ? "Propose a new product" : "New product")}</h2>
      {propose && <Alert kind="info">The product is created only after the store owner approves your proposal.</Alert>}
      <ErrorText error={err} />
      <div className="form-grid">
        <Field name={t("Name")}><input value={f.name} maxLength={200} aria-invalid={tried && !!problems.name} onChange={(e) => setF({ ...f, name: e.target.value })} />{show("name")}</Field>
        <Field name={t("Status")}><select value={f.status} onChange={(e) => setF({ ...f, status: e.target.value })}><option value="draft">{t("Draft (hidden)")}</option><option value="active">{t("Active (visible)")}</option></select></Field>
        <Field name={t("Category")}>
          <CategorySelect value={f.categorySlug} categories={choices} onChange={(slug) => setF({ ...f, categorySlug: slug })} />
        </Field>
      </div>
      {!f.categorySlug
        ? <Alert kind="warn">{t("Without a category the product is not listed on the marketplace. Choose one of the platform categories.")}</Alert>
        : <p className="muted small">{t("The category list is the same for every store.")}</p>}
      <Field name={t("Description")}><textarea rows={3} value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} /></Field>
      <h3>{t("First variant")}</h3>
      <div className="form-grid">
        <Field name={t("SKU (letters, digits, . _ -)")}><input value={f.sku} maxLength={64} aria-invalid={tried && !!problems.sku} onChange={(e) => setF({ ...f, sku: e.target.value })} />{show("sku")}</Field>
        <Field name={t("Variant name (for example size M)")}><input value={f.variantName} aria-invalid={tried && !!problems.variantName} onChange={(e) => setF({ ...f, variantName: e.target.value })} />{show("variantName")}</Field>
        <Field name={t("Price (VND)")}><input type="number" min={0} step={1} value={f.price} aria-invalid={tried && !!problems.price} onChange={(e) => setF({ ...f, price: e.target.value })} />{show("price")}</Field>
        <Field name={t("Compare-at price (optional)")}><input type="number" min={0} step={1} value={f.compareAt} aria-invalid={tried && !!problems.compareAt} onChange={(e) => setF({ ...f, compareAt: e.target.value })} />{show("compareAt")}</Field>
        <Field name={t("Weight (grams)")}><input type="number" min={0} step={1} value={f.weight} aria-invalid={tried && !!problems.weight} onChange={(e) => setF({ ...f, weight: e.target.value })} />{show("weight")}</Field>
      </div>
      {propose && <Field name="Note for the owner (optional)"><input value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} /></Field>}
      <div><button onClick={() => void save()}>{t(propose ? "Send proposal" : "Create product")}</button>{tried && invalid && <span className="field-error" role="alert">{t("Fix the highlighted fields to continue.")}</span>}</div>
      <p className="muted small">{t("After creating it, add stock under Inventory. A product needs at least one active variant before it can be set to")}{" "}{label(t("active"))}{t(".")}</p>
    </div>
  );
}

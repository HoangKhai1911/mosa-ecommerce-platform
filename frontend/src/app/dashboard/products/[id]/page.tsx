"use client";
import { useLanguage } from "@/lib/i18n";
import Link from "next/link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { get, patch, post } from "@/lib/api";
import { vnd } from "@/lib/format";
import { can, useLoad } from "@/lib/hooks";
import { useStaff } from "@/components/MeContext";
import { PROPOSAL_SENT, proposing, sendProposal, type ChangeKind } from "@/lib/proposals";
import type { CategoryDto, ProductDto, VariantDto } from "@/lib/types";
import { CategorySelect, categoryIdFor, usePlatformCategories } from "@/components/CategorySelect";
import { Alert, ErrorText, Field, Loading, StatusBadge } from "@/components/ui";
import { ProductPhotos } from "@/components/ProductPhotos";

export default function ProductDetailPage() {
  const { t } = useLanguage();
  const me = useStaff();
  const { id } = useParams<{ id: string }>();
  const { data: p, error, loading, reload } = useLoad(() => get<ProductDto>("staff", `/catalog/products/${id}`), [id]);
  const [err, setErr] = useState<string | null>(null);
  const [msg, setMsg] = useState<string | null>(null);
  const propose = proposing(me, "product.write");   // may ask for changes, but the owner decides
  const writable = can(me, "product.write") || propose;
  const [reason, setReason] = useState("");
  const [nv, setNv] = useState({ sku: "", name: "", price: "" });

  async function run(fn: () => Promise<unknown>, ok: string) {
    setErr(null); setMsg(null);
    try { await fn(); setMsg(propose ? PROPOSAL_SENT : ok); await reload(); } catch (e) { setErr(e instanceof Error ? e.message : "Something went wrong"); }
  }
  /** Makes the change directly, or sends it to the owner as a proposal when the person may only propose. */
  const edit = (kind: ChangeKind, body: unknown, direct: () => Promise<unknown>, ids: { targetId?: string; parentId?: string } = {}) =>
    propose ? sendProposal(kind, body, { ...ids, reason }) : direct();
  const patchProduct = (body: Record<string, unknown>) => edit("product.update", body, () => patch("staff", `/catalog/products/${id}`, body), { targetId: id });

  return (
    <div className="stack">
      <Link href="/dashboard/products">{t("← Products")}</Link>
      <ErrorText error={error ?? err} />
      {msg && <Alert kind="ok">{msg}</Alert>}
      {propose && (
        <div className="card stack">
          <Alert kind="info">You can propose changes to this product. Each change takes effect only after the store owner approves it.</Alert>
          <Field name="Note for the owner (optional)"><input value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} /></Field>
        </div>
      )}
      <Loading loading={loading && !p} />
      {p && (
        <>
          <div className="row between"><h1>{p.name}</h1><StatusBadge status={p.status} /></div>
          {p.description && <p style={{ whiteSpace: "pre-wrap" }}>{p.description}</p>}
          {writable && (
            <div className="row">
              {p.status !== "active" && <button onClick={() => void run(() => patchProduct({ status: "active" }), "The product is now visible in the store.")}>{t("Publish")}</button>}
              {p.status === "active" && <button className="secondary" onClick={() => void run(() => patchProduct({ status: "draft" }), "The product is hidden.")}>{t("Unpublish")}</button>}
              {p.status !== "archived" && <button className="secondary" onClick={() => void run(() => patchProduct({ status: "archived" }), "Archived.")}>{t("Archive")}</button>}
            </div>
          )}
          <CategoryCard categoryId={p.categoryId} writable={writable} propose={propose} patchProduct={patchProduct} run={run} />
          <ProductPhotos productId={id} writable={writable && !propose} />
          <h2>{t("Variants")}</h2>
          <div className="card tablewrap">
            <table>
              <thead><tr><th>{t("SKU")}</th><th>{t("Name")}</th><th className="right">{t("Price")}</th><th>{t("Active")}</th>{writable && <th />}</tr></thead>
              <tbody>{p.variants.map((v) => <VariantRow key={v.id} v={v} productId={id} writable={writable} propose={propose} edit={edit} run={run} />)}</tbody>
            </table>
          </div>
          {writable && (
            <div className="card stack">
              <h3 style={{ marginTop: 0 }}>{t(propose ? "Propose a variant" : "Add a variant")}</h3>
              <div className="form-grid">
                <Field name={t("SKU")}><input value={nv.sku} onChange={(e) => setNv({ ...nv, sku: e.target.value })} /></Field>
                <Field name={t("Name")}><input value={nv.name} onChange={(e) => setNv({ ...nv, name: e.target.value })} /></Field>
                <Field name={t("Price (VND)")}><input type="number" min={0} value={nv.price} onChange={(e) => setNv({ ...nv, price: e.target.value })} /></Field>
              </div>
              <div><button disabled={!nv.sku || !nv.name || nv.price === ""} onClick={() => void run(async () => {
                const body = { sku: nv.sku, name: nv.name, priceVnd: Number(nv.price), weightGrams: 0 };
                await edit("variant.add", body, () => post("staff", `/catalog/products/${id}/variants`, body), { parentId: id });
                setNv({ sku: "", name: "", price: "" });
              }, "Variant added. Add stock under Inventory.")}>{t(propose ? "Send proposal" : "Add variant")}</button></div>
            </div>
          )}
        </>
      )}
    </div>
  );
}

/** A product is listed on the marketplace only when it is in one of the platform's fixed categories. */
function CategoryCard({ categoryId, writable, propose, patchProduct, run }: {
  categoryId: string | null; writable: boolean; propose: boolean;
  patchProduct: (body: Record<string, unknown>) => Promise<unknown>; run: (fn: () => Promise<unknown>, ok: string) => Promise<void>;
}) {
  const { t } = useLanguage();
  const mine = useLoad(() => get<CategoryDto[]>("staff", "/catalog/categories"), []);
  const platform = usePlatformCategories();
  const [picked, setPicked] = useState<string | null>(null);   // null = not changed yet
  const currentSlug = mine.data?.find((c) => c.id === categoryId)?.slug ?? "";
  // A person who can only propose cannot create a store category, so they choose among the ones the store already uses.
  const list = propose ? (platform.data ?? []).filter((c) => (mine.data ?? []).some((m) => m.slug === c.slug)) : (platform.data ?? []);
  const listed = (platform.data ?? []).some((c) => c.slug === currentSlug);
  const value = picked ?? (listed ? currentSlug : "");
  const loaded = !!mine.data && !!platform.data;
  return (
    <div className="card stack">
      <h3 style={{ marginTop: 0 }}>{t("Category")}</h3>
      {loaded && !listed && <Alert kind="warn">{t("This product is not in a platform category, so it is not listed on the marketplace. Choose one below.")}</Alert>}
      {writable ? (
        <div className="row">
          <CategorySelect value={value} categories={list} disabled={!loaded} onChange={setPicked} />
          <button disabled={!loaded || !picked || picked === currentSlug} onClick={() => void run(async () => {
            const id = propose ? (mine.data ?? []).find((c) => c.slug === picked)?.id : (await categoryIdFor(picked!, mine.data ?? [], list)).id;
            await patchProduct({ categoryId: id });
            setPicked(null); await mine.reload();
          }, "Category saved.")}>{t(propose ? "Propose category" : "Save category")}</button>
        </div>
      ) : <span>{list.find((c) => c.slug === currentSlug)?.name ?? t("None (not listed on the marketplace)")}</span>}
    </div>
  );
}

function VariantRow({ v, productId, writable, propose, edit, run }: {
  v: VariantDto; productId: string; writable: boolean; propose: boolean;
  edit: (kind: ChangeKind, body: unknown, direct: () => Promise<unknown>, ids?: { targetId?: string; parentId?: string }) => Promise<unknown>;
  run: (fn: () => Promise<unknown>, ok: string) => Promise<void>;
}) {
  const change = (body: Record<string, unknown>) => edit("variant.update", body, () => patch("staff", `/catalog/products/${productId}/variants/${v.id}`, body), { targetId: v.id, parentId: productId });
  const { t } = useLanguage();
  const [price, setPrice] = useState(String(v.priceVnd));
  return (
    <tr>
      <td>{v.sku}</td><td>{v.name}</td>
      <td className="right">{writable ? <input type="number" min={0} value={price} onChange={(e) => setPrice(e.target.value)} style={{ width: 130, textAlign: "right" }} /> : vnd(v.priceVnd)}</td>
      <td>{v.isActive ? t("Yes") : t("No")}</td>
      {writable && (
        <td><div className="row">
          <button className="secondary small" disabled={price === String(v.priceVnd) || price === ""}
            onClick={() => void run(async () => { await change({ priceVnd: Number(price) }); if (propose) setPrice(String(v.priceVnd)); }, "Price updated. Existing orders keep their old price.")}>{t(propose ? "Propose price" : "Save price")}</button>
          <button className="secondary small" onClick={() => void run(() => change({ isActive: !v.isActive }), v.isActive ? "Variant disabled." : "Variant enabled.")}>{v.isActive ? t(propose ? "Propose to disable" : "Disable") : t(propose ? "Propose to enable" : "Enable")}</button>
        </div></td>
      )}
    </tr>
  );
}

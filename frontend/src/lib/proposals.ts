import { post } from "@/lib/api";
import { dt, label, vnd } from "@/lib/format";
import { can } from "@/lib/hooks";
import type { ChangeRow, Me } from "@/lib/types";

export type ChangeKind =
  | "product.create" | "product.update" | "variant.add" | "variant.update" | "stock.adjust"
  | "coupon.create" | "coupon.activate" | "coupon.deactivate";

/** True when the person may not make this kind of edit directly but may propose it (the owner then decides). */
export const proposing = (me: Me | null, writePermission: string) => !!me && !can(me, writePermission) && can(me, "change.request");

export const PROPOSAL_SENT = "Proposal sent. It takes effect only after the store owner approves it.";

export function sendProposal(kind: ChangeKind, payload: unknown, opts: { targetId?: string; parentId?: string; reason?: string } = {}) {
  const reason = opts.reason?.trim();
  return post<ChangeRow>("staff", "/changes", {
    kind,
    ...(opts.targetId ? { targetId: opts.targetId } : {}),
    ...(opts.parentId ? { parentId: opts.parentId } : {}),
    ...(reason ? { reason } : {}),
    payload,
  });
}

export const KIND_LABEL: Record<string, string> = {
  "product.create": "New product",
  "product.update": "Change a product",
  "variant.add": "Add a variant",
  "variant.update": "Change a variant",
  "stock.adjust": "Stock change",
  "coupon.create": "New coupon",
  "coupon.activate": "Switch a coupon on",
  "coupon.deactivate": "Switch a coupon off",
};

export type DetailRow = { label: string; before?: string; after: string };

type Bag = Record<string, unknown>;
const text = (v: unknown) => (v === null || v === undefined || v === "" ? "-" : String(v));
const money = (v: unknown) => (typeof v === "number" ? vnd(v) : "-");
const yesNo = (v: unknown) => (v ? "Yes" : "No");
const status = (v: unknown) => (typeof v === "string" ? label(v) : "-");
const has = (o: Bag, k: string) => o[k] !== undefined && o[k] !== null;
const signed = (n: number) => (n > 0 ? `+${n}` : String(n));

/** What the change is, as label / now / proposed rows. Labels and fixed words are English source text for the translator. */
export function detailRows(row: ChangeRow): DetailRow[] {
  const p = (row.payload ?? {}) as Bag;
  const s = (row.snapshot ?? {}) as Bag;
  const rows: DetailRow[] = [];
  const change = (key: string, name: string, fmt: (v: unknown) => string) => {
    if (has(p, key)) rows.push({ label: name, before: has(s, key) ? fmt(s[key]) : "-", after: fmt(p[key]) });
  };

  switch (row.kind) {
    case "product.create": {
      rows.push({ label: "Name", after: text(p.name) });
      rows.push({ label: "Status", after: status(p.status ?? "draft") });
      if (has(s, "newCategoryName")) rows.push({ label: "Category", after: text(s.newCategoryName) });
      if (has(p, "description")) rows.push({ label: "Description", after: text(p.description) });
      const variants = Array.isArray(p.variants) ? (p.variants as Bag[]) : [];
      for (const v of variants) rows.push({ label: "Variant", after: `${text(v.sku)} · ${text(v.name)} · ${money(v.priceVnd)}` });
      break;
    }
    case "product.update": {
      change("name", "Name", text);
      change("description", "Description", text);
      change("status", "Status", status);
      if (has(p, "categoryId")) rows.push({ label: "Category", before: text(s.categoryName), after: text(s.newCategoryName) });
      break;
    }
    case "variant.add": {
      rows.push({ label: "SKU", after: text(p.sku) });
      rows.push({ label: "Variant name", after: text(p.name) });
      rows.push({ label: "Price", after: money(p.priceVnd) });
      if (has(p, "compareAtPriceVnd")) rows.push({ label: "Compare-at price", after: money(p.compareAtPriceVnd) });
      if (has(p, "weightGrams")) rows.push({ label: "Weight (grams)", after: text(p.weightGrams) });
      break;
    }
    case "variant.update": {
      change("name", "Variant name", text);
      change("priceVnd", "Price", money);
      change("compareAtPriceVnd", "Compare-at price", money);
      change("weightGrams", "Weight (grams)", text);
      change("isActive", "Active", yesNo);
      break;
    }
    case "stock.adjust": {
      const delta = typeof p.delta === "number" ? p.delta : 0;
      const onHand = typeof s.onHand === "number" ? s.onHand : 0;
      rows.push({ label: "On hand", before: String(onHand), after: String(onHand + delta) });
      if (typeof s.reserved === "number") rows.push({ label: "Reserved by open orders", before: String(s.reserved), after: String(s.reserved) });
      rows.push({ label: "Change", after: signed(delta) });
      if (has(p, "note")) rows.push({ label: "Note", after: text(p.note) });
      break;
    }
    case "coupon.create": {
      rows.push({ label: "Code", after: text(p.code).toUpperCase() });
      rows.push({ label: "Type", after: p.kind === "percent" ? "Percent" : "Fixed amount (VND)" });
      rows.push({ label: "Discount", after: p.kind === "percent" ? `${text(p.value)}%` : money(p.value) });
      rows.push({ label: "Minimum order (VND)", after: money(p.minSubtotalVnd ?? 0) });
      if (has(p, "maxDiscountVnd")) rows.push({ label: "Maximum discount (VND, optional)", after: money(p.maxDiscountVnd) });
      if (has(p, "usageLimit")) rows.push({ label: "Usage limit (optional)", after: text(p.usageLimit) });
      if (typeof p.endsAt === "string") rows.push({ label: "Ends (optional)", after: dt(p.endsAt) });
      break;
    }
    case "coupon.activate":
      rows.push({ label: "Status", before: "Inactive", after: "Active" });
      break;
    case "coupon.deactivate":
      rows.push({ label: "Status", before: "Active", after: "Inactive" });
      break;
  }
  return rows;
}

/** One readable line for the audit entry of a proposal ("Switch a coupon off: UITEST10"); null for any other entry. */
export function changeSummary(detail: string, t: (s: string) => string): string | null {
  try {
    const d = JSON.parse(detail) as Bag;
    const kind = typeof d.kind === "string" ? d.kind : "";
    if (!KIND_LABEL[kind]) return null;
    const title = (typeof d.title === "string" ? d.title : typeof d.Title === "string" ? d.Title : "").trim();
    const by = typeof d.requestedBy === "string" && d.requestedBy ? `\n${t("Proposed by")} ${d.requestedBy}` : "";
    return `${t(KIND_LABEL[kind])}${title ? `: ${title}` : ""}${by}`;
  } catch { return null; }
}

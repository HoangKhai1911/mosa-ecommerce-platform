import type { CSSProperties } from "react";
import { API_URL } from "@/lib/api";
export const vnd = (n: number | null | undefined) =>
  n === null || n === undefined ? "-" : `${new Intl.NumberFormat("vi-VN").format(n)} ₫`;
export const num = (n: number) => new Intl.NumberFormat("vi-VN").format(n);
/** The API sends UTC times without a "Z" (SQL Server datetime2). Without it the browser would read them as local time, 7 hours early in Vietnam. */
const asUtc = (s: string) => (s.includes("T") && !/(Z|[+-]\d{2}:?\d{2})$/i.test(s) ? `${s}Z` : s);
export const dt = (s: string | null | undefined) =>
  s ? new Date(asUtc(s)).toLocaleString("vi-VN", { dateStyle: "short", timeStyle: "short" }) : "-";
/** camelCase enum string -> readable label ("underReview" -> "Under review"). */
export const label = (s: string) => {
  if (s === "cod") return "Cash on delivery";
  const t = s.replace(/([A-Z])/g, " $1").trim().toLowerCase();
  return t.charAt(0).toUpperCase() + t.slice(1);
};

/** Readable text for the coupon rejection codes the quote endpoint returns. Unknown values are shown as they come. */
export const couponProblemText = (code: string) =>
  ({
    Inactive: "This coupon is not active.",
    NotStarted: "This coupon is not valid yet.",
    Expired: "This coupon has expired.",
    UsageLimitReached: "This coupon has reached its usage limit.",
    BelowMinimum: "Your order is below the minimum amount for this coupon.",
  } as Record<string, string>)[code] ?? code;

/** Soft background/ink pair for a product tile, derived from the name so each product keeps its own colour. */
const TINTS: [string, string][] = [
  ["#dcedfb", "#0a4f8c"], ["#ffe8d6", "#9a3d05"], ["#e3f4f8", "#0b5d73"], ["#fff1cf", "#7a4c00"], ["#e6ecfa", "#2b4a86"], ["#ffe3dc", "#a1371a"],
];
export const tint = (name: string) => {
  let h = 0;
  for (const c of name) h = (h * 31 + c.codePointAt(0)!) >>> 0;
  const [bg, fg] = TINTS[h % TINTS.length];
  return { "--tint-bg": bg, "--tint-fg": fg } as CSSProperties;
};
/** Public address of a product photo. */
export const imageUrl = (store: string, id: string) => `${API_URL}/store/${store}/images/${id}`;
export const initial = (name: string) => (name.trim().charAt(0) || "?").toUpperCase();
/** Public address of a review's photo or video. */
export const reviewMediaUrl = (store: string, id: string) => `${API_URL}/store/${store}/reviews/media/${id}`;
/** "1.2K" style count for the number of orders a store has delivered (small numbers stay exact). */
export const compactCount = (n: number) => (n >= 10000 ? `${Math.round(n / 1000)}K` : n >= 1000 ? `${(n / 1000).toFixed(1).replace(/\.0$/, "")}K` : String(n));

/** Shows the JSON detail of an audit entry as plain "key: value" lines. */
export function prettyDetail(detail: string) {
  try { return JSON.stringify(JSON.parse(detail), null, 1).replace(/^{\n?|\n?}$/g, "").trim(); } catch { return detail; }
}

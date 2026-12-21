"use client";
import Link from "next/link";
import { useEffect, useState } from "react";
import { pub, qs } from "@/lib/api";
import { compactCount, vnd } from "@/lib/format";
import { useLoad } from "@/lib/hooks";
import { pageParam, readParams, writeParams } from "@/lib/urlState";
import { useLanguage } from "@/lib/i18n";
import { ProductArt } from "@/components/ProductArt";
import { RatingLine } from "@/components/Reviews";
import { Empty, ErrorText, Loading, Pager } from "@/components/ui";
import type { MarketCard, Page } from "@/lib/types";
import "./market-catalog.css";

export type MarketCardX = MarketCard & { categorySlug: string | null; categoryName: string | null };
export type MarketCategory = { slug: string; name: string | null; productCount: number };
type MarketSection = { slug: string; name: string | null; total: number; items: MarketCardX[] };
type View = { kind: "sections"; sections: MarketSection[] } | { kind: "page"; page: Page<MarketCardX> };

/** The marketplace bucket for products without a category has the slug "other". */
export const OTHER = "other";

/** Category name for display. `other` is translated by the caller (it has no name of its own). */
export function useCategoryLabel() {
  const { language } = useLanguage();
  return (slug: string, name: string | null) => (slug === OTHER ? (language === "vi" ? "Khác" : "Other") : name ?? slug);
}

function Card({ p }: { p: MarketCardX }) {
  const { t } = useLanguage();
  return (
    <Link href={`/s/${p.storeSlug}/p/${p.slug}`} className="tile product-card">
      <ProductArt store={p.storeSlug} name={p.name} imageId={p.imageId}>{!p.inStock && <span className="badge bad">{t("Out of stock")}</span>}</ProductArt>
      <div className="product-card-body">
        <div className="tile-name">{p.name}</div>
        <div className="card-rating"><RatingLine rating={p.rating} count={p.reviewCount} /></div>
        {p.snippet && <p className="card-snippet">{p.snippet}</p>}
        <div className="product-card-bottom"><div className="tile-price">{vnd(p.minPriceVnd)}</div><span className="product-arrow" aria-hidden>↗</span></div>
        <div className="card-seller" title={[p.brand ?? p.storeName, p.legalName].filter(Boolean).join(" · ")}>
          {t("Sold by")} <b>{p.brand || p.storeName}</b>
          {p.legalName && <span className="legal">{p.legalName}</span>}
          {!!p.storeOrdersSold && <span className="orders">{compactCount(p.storeOrdersSold)} {t("orders delivered")}</span>}
        </div>
      </div>
    </Link>
  );
}

/**
 * The product area of the marketplace front page.
 * - no category chosen: one block per category (newest products first, "Xem tất cả" opens the category)
 * - a category chosen: that category's products, paged
 * Give it key={`${q}|${category}`} so paging restarts whenever the search changes.
 */
export function MarketCatalog({ q, category, categories, onCategory }: { q: string; category: string; categories: MarketCategory[]; onCategory: (slug: string) => void }) {
  const { t, language } = useLanguage();
  const label = useCategoryLabel();
  // Strings the shared dictionary does not have yet (English first, Vietnamese second).
  const L = (en: string, vi: string) => (language === "vi" ? vi : en);
  const count = (n: number) => (n === 1 && language === "en" ? "1 product" : t(`${n} products`));
  const [page, setPage] = useState(1);
  // A category page opened from a link (?category=tops&page=2) starts on that page.
  useEffect(() => { if (category) setPage(pageParam(readParams())); }, []); // eslint-disable-line react-hooks/exhaustive-deps
  const goToPage = (p: number) => { writeParams({ page: p }); setPage(p); };
  const view = useLoad<View>(async () => category
    ? { kind: "page", page: await pub<Page<MarketCardX>>(`/market/products${qs({ q, category, page, pageSize: 24 })}`) }
    : { kind: "sections", sections: await pub<MarketSection[]>(`/market/sections${qs({ q, perSection: 11 })}`) }, [q, category, page]);

  const current = categories.find((c) => c.slug === category);
  const title = category ? label(category, current?.name ?? null) : q ? t("Search results") : t("Today's Deals");
  const data = view.data;
  const total = data?.kind === "page" ? data.page.total : data?.kind === "sections" ? data.sections.reduce((n, s) => n + s.total, 0) : null;
  const empty = data !== null && (data.kind === "page" ? data.page.items.length === 0 : data.sections.length === 0);

  return (
    <section className="catalog-section" id="products">
      <div className={`section-heading${!category && !q ? " mosa-deals-heading" : ""}`}>
        {!category && !q ? <span className="mosa-deals-bolt" aria-hidden="true">⚡</span> : null}
        <div>
          {category
            ? <button type="button" className="cat-back" onClick={() => onCategory("")}>← {t("All categories")}</button>
            : !q && <span className="eyebrow">{t("DAILY DEALS")}</span>}
          <h2>{title}</h2>
          <p className="muted">{category ? L("Products in this category, from every store.", "Sản phẩm trong danh mục này, từ tất cả cửa hàng.") : t("Handpicked products from stores across MOSA.")}</p>
        </div>
        <span className="catalog-count">{total !== null ? count(total) : t("Loading…")}</span>
      </div>
      <ErrorText error={view.error} />
      <Loading loading={view.loading && !data} />
      {empty && <Empty>{q || category ? t("No matching products found. Try another search term or clear the category filter.") : t("No products have been listed yet. Please check back later.")}</Empty>}

      {data?.kind === "page" && (
        <>
          <div className="products">{data.page.items.map((p) => <Card key={`${p.storeSlug}/${p.id}`} p={p} />)}</div>
          <Pager page={data.page.page} pageSize={data.page.pageSize} total={data.page.total} onPage={goToPage} />
        </>
      )}

      {data?.kind === "sections" && data.sections.map((s, i) => {
        // Only one block and it is "other": nobody has set up categories yet, so skip the redundant block title.
        const bare = data.sections.length === 1 && s.slug === OTHER;
        return (
          <div className="cat-block" key={s.slug} style={i === 0 ? { marginTop: 0 } : undefined}>
            {!bare && (
              <div className="cat-head">
                <h3>{label(s.slug, s.name)}</h3>
                <span className="muted small">{count(s.total)}</span>
                <span className="grow" />
                <button type="button" className="cat-more" onClick={() => onCategory(s.slug)}>{L("View all", "Xem tất cả")}{s.total > s.items.length ? ` (${s.total})` : ""}</button>
              </div>
            )}
            {/* 11 cards + the "See more" tile = 12 cells (2 full rows of 6); the stylesheet shows 9, 7 or 5 cards on narrower screens so the tile always closes the last row */}
            <div className="products cat-grid">
              {s.items.map((p) => <Card key={`${p.storeSlug}/${p.id}`} p={p} />)}
              {!bare && s.total > 5 && (
                <button type="button" className="more-tile" onClick={() => onCategory(s.slug)} aria-label={`${L("See more", "Xem thêm")} ${label(s.slug, s.name)}`}>
                  <span className="more-arrow" aria-hidden>→</span>
                  <span className="more-text">{L("See more", "Xem thêm")}</span>
                  <span className="more-count">{count(s.total)}</span>
                </button>
              )}
            </div>
          </div>
        );
      })}
    </section>
  );
}

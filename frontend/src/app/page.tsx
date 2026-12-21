"use client";
import Link from "next/link";
import { useEffect, useRef, useState } from "react";
import { pub } from "@/lib/api";
import { useLoad } from "@/lib/hooks";
import { readParams, writeParams } from "@/lib/urlState";
import { useLanguage } from "@/lib/i18n";
import { sellerLogin } from "@/lib/site";
import { SiteHeader } from "@/components/SiteHeader";
import { BrandLogo } from "@/components/BrandLogo";
import { HeroCarousel } from "@/components/HeroCarousel";
import { MarketCatalog, useCategoryLabel, type MarketCategory } from "@/components/MarketCatalog";

function categoryGlyph(name: string | null) {
  const value = (name ?? "").toLocaleLowerCase();
  if (/phone|mobile|tablet|điện thoại|máy tính bảng/.test(value)) return "▯";
  if (/laptop|computer|máy tính/.test(value)) return "▱";
  if (/accessor|phụ kiện|linh kiện/.test(value)) return "⌘";
  if (/audio|sound|headphone|earphone|âm thanh|tai nghe/.test(value)) return "◉";
  if (/appliance|điện gia dụng|gia dụng/.test(value)) return "▣";
  if (/home|nhà cửa|nội thất/.test(value)) return "⌂";
  if (/fashion|clothing|thời trang|quần áo/.test(value)) return "♧";
  if (/beauty|health|mỹ phẩm|sức khỏe|làm đẹp/.test(value)) return "✿";
  return "▦";
}

/** Most categories the rail can show; how many really fit depends on the width. The rest are reached through "All categories". */
const RAIL_SIZE = 10;

function Chevron() {
  return <svg className="mosa-category-chevron" viewBox="0 0 24 24" aria-hidden="true"><path d="m6 9 6 6 6-6" /></svg>;
}

export default function Home() {
  const { t, language } = useLanguage();
  const label = useCategoryLabel();
  const [panelOpen, setPanelOpen] = useState(false);
  const toggleRef = useRef<HTMLButtonElement>(null);
  const navRef = useRef<HTMLElement>(null);
  const railWidths = useRef<number[]>([]);
  const [fit, setFit] = useState(RAIL_SIZE);
  const panelRef = useRef<HTMLDivElement>(null);
  const [q, setQ] = useState("");
  const [applied, setApplied] = useState("");
  const [category, setCategory] = useState("");
  const categories = useLoad(() => pub<MarketCategory[]>("/market/categories"), []);
  const cats = categories.data ?? [];
  // The rail shows the first categories. A category picked from the expanded list takes the last slot so it stays visible and highlighted.
  const railCats = (() => {
    const first = cats.slice(0, RAIL_SIZE);
    const picked = category && !first.some((c) => c.slug === category) ? cats.find((c) => c.slug === category) : undefined;
    return picked ? [...first.slice(0, RAIL_SIZE - 1), picked] : first;
  })();
  // Show only the rail items that fit completely (no half-cut item at the edge); "All categories" is the single way to the rest.
  const railKey = language + "|" + railCats.map((c) => `${c.slug}:${label(c.slug, c.name)}`).join("|");
  useEffect(() => {
    const nav = navRef.current;
    if (!nav) return;
    const measure = () => {
      const items = Array.from(nav.querySelectorAll<HTMLElement>(".mosa-category-item"));
      if (items.length === 0) return;
      items.forEach((el, i) => { if (el.offsetWidth) railWidths.current[i] = el.offsetWidth; });
      if (window.innerWidth < 760) { setFit(items.length); return; }   // on a phone the rail scrolls sideways
      if (items.some((_, i) => !railWidths.current[i])) return;       // a width is not known yet: wait for the next measure
      const gap = 12;
      let used = nav.querySelector<HTMLElement>(".mosa-all-categories")?.offsetWidth ?? 0;
      let n = 0;
      for (let i = 0; i < items.length; i++) {
        const w = railWidths.current[i];
        if (used + gap + w > nav.clientWidth) break;
        used += gap + w;
        n++;
      }
      setFit(n);
    };
    // The categories (or their language) changed: show them all first so every width can be measured, then keep those that fit.
    railWidths.current = [];
    setFit(RAIL_SIZE);
    const frame = window.requestAnimationFrame(measure);
    const ro = new ResizeObserver(measure);
    ro.observe(nav);
    return () => { window.cancelAnimationFrame(frame); ro.disconnect(); };
  }, [railKey]);
  const totalProducts = cats.reduce((sum, c) => sum + c.productCount, 0);
  const countText = (n: number) => (n === 1 && language === "en" ? "1 product" : t(`${n} products`));

  // Close the expanded list with Escape (focus goes back to the arrow) or with a click outside it.
  useEffect(() => {
    if (!panelOpen) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== "Escape") return;
      setPanelOpen(false);
      toggleRef.current?.focus();
    };
    const onPointer = (e: PointerEvent) => {
      const el = e.target as Node;
      if (panelRef.current?.contains(el) || toggleRef.current?.contains(el)) return;
      setPanelOpen(false);
    };
    document.addEventListener("keydown", onKey);
    document.addEventListener("pointerdown", onPointer);
    return () => { document.removeEventListener("keydown", onKey); document.removeEventListener("pointerdown", onPointer); };
  }, [panelOpen]);

  useEffect(() => {
    const sp = readParams();
    const initialQuery = sp.get("q")?.trim() ?? "";
    if (initialQuery) {
      setQ(initialQuery);
      setApplied(initialQuery);
    }
    const initialCategory = sp.get("category") ?? "";
    if (initialCategory) setCategory(initialCategory);
  }, []);

  const pick = (slug: string) => {
    setPanelOpen(false);
    writeParams({ category: slug, page: null });
    setCategory(slug);
    document.getElementById("products")?.scrollIntoView({ behavior: "smooth", block: "start" });
  };

  return <>
    <SiteHeader
      searchValue={q}
      onSearchChange={setQ}
      onSearchSubmit={() => {
        writeParams({ q: q.trim(), category: null, page: null });
        setApplied(q.trim());
        setCategory("");
        window.setTimeout(() => document.getElementById("products")?.scrollIntoView({ behavior: "smooth", block: "start" }), 0);
      }}
    >
      <nav ref={navRef} className="market-category-nav mosa-category-nav" aria-label={t("Categories")}>
        <button
          type="button"
          ref={toggleRef}
          className={`mosa-all-categories${panelOpen ? " active open" : ""}`}
          aria-expanded={panelOpen}
          aria-controls="mosa-category-panel"
          onClick={() => setPanelOpen((v) => !v)}
        >
          <svg className="mosa-menu-icon" viewBox="0 0 24 24" aria-hidden="true"><path d="M4 6h16M4 12h16M4 18h16" /></svg>
          <span>{t("All categories")}</span>
          <Chevron />
        </button>
        {railCats.map((c, i) => (
          <button type="button" key={c.slug} hidden={i >= fit} className={`mosa-category-item${category === c.slug ? " active" : ""}`} aria-current={category === c.slug ? "true" : undefined} onClick={() => pick(c.slug)}>
            <span className="mosa-category-glyph" aria-hidden="true">{categoryGlyph(c.name)}</span>
            <span>{label(c.slug, c.name)}</span>
          </button>
        ))}
      </nav>
      <div id="mosa-category-panel" ref={panelRef} className="mosa-category-panel" role="region" aria-label={t("Browse all categories")} hidden={!panelOpen}>
        <div className="mosa-category-panel-head">
          <strong>{t("Browse all categories")}</strong>
          <button type="button" className="mosa-category-panel-close" aria-label={t("Close")} onClick={() => { setPanelOpen(false); toggleRef.current?.focus(); }}>×</button>
        </div>
        <ul className="mosa-category-grid">
          <li>
            <button type="button" className={!category ? "active" : ""} aria-current={!category ? "true" : undefined} onClick={() => pick("")}>
              <span className="mosa-category-glyph" aria-hidden="true">▦</span>
              <span className="mosa-category-grid-name">{t("All categories")}</span>
              <small>{countText(totalProducts)}</small>
            </button>
          </li>
          {cats.map((c) => (
            <li key={c.slug}>
              <button type="button" className={category === c.slug ? "active" : ""} aria-current={category === c.slug ? "true" : undefined} onClick={() => pick(c.slug)}>
                <span className="mosa-category-glyph" aria-hidden="true">{categoryGlyph(c.name)}</span>
                <span className="mosa-category-grid-name">{label(c.slug, c.name)}</span>
                <small>{countText(c.productCount)}</small>
              </button>
            </li>
          ))}
        </ul>
      </div>
    </SiteHeader>

    <main className="marketplace wrap mosa-marketplace">
      <HeroCarousel categories={cats} />

      <MarketCatalog key={`${applied}|${category}`} q={applied} category={category} categories={cats} onCategory={pick} />
    </main>
    <footer className="footer marketplace-footer">
      <div className="wrap footer-inner">
        <div><Link href="/" className="mosa-footer-brand" aria-label="MOSA home"><BrandLogo size="md" tagline /></Link><p>{t("A multi-store marketplace connecting shoppers and sellers.")}</p></div>
        <div className="footer-links"><a href={sellerLogin}>{t("Seller Centre")}</a><Link href="/account">{t("Account")}</Link><Link href="/login">{t("Sign in")}</Link></div>
        <small>© {new Date().getFullYear()} {t("MOSA. All rights reserved.")}</small>
      </div>
    </footer>
  </>;
}

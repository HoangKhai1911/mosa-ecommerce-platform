"use client";
import Link from "next/link";
import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode, type TouchEvent as ReactTouchEvent } from "react";
import { pub, qs } from "@/lib/api";
import { imageUrl, vnd } from "@/lib/format";
import { useLoad } from "@/lib/hooks";
import { useLanguage } from "@/lib/i18n";
import { BrandLogo } from "@/components/BrandLogo";
import { SellerDialog } from "@/components/SellerDialog";
import type { MarketCardX, MarketCategory } from "@/components/MarketCatalog";
import type { Page, PlatformCategoryDto } from "@/lib/types";

/** Time each slide stays on screen. */
export const SLIDE_MS = 2000;
/** How long the slide-in animation takes (keep it well under SLIDE_MS). */
const MOVE_MS = 450;

type Slide = { id: string; tone: string; label: string; body: (clone: boolean) => ReactNode };
type Featured = { cat: MarketCategory; items: MarketCardX[] };

const icon = {
  store: "M4 13 7 5h18l3 8M4 13h24v13H4zM10 26v-8h12v8M4 13c0 4 5 4 5 0 0 4 5 4 5 0 0 4 5 4 5 0 0 4 5 4 5 0",
  cod: "M4 9h24v14H4zM4 14h24M9 19h5M20 21a3 3 0 1 0 0-6 3 3 0 0 0 0 6Z",
  truck: "M3 8h18v16H3zM21 13h5l4 5v6h-9M8 27a3 3 0 1 0 0-6 3 3 0 0 0 0 6ZM25 27a3 3 0 1 0 0-6 3 3 0 0 0 0 6Z",
  help: "M5 18v-3a11 11 0 0 1 22 0v3M5 17H3v7h5v-7zM27 17h2v7h-5v-7zM24 24c-1 3-4 4-8 4h-2",
};

/**
 * The marketplace banner: a few campaign slides that scroll by themselves every two seconds.
 * It stops while the pointer or keyboard focus is on it, when the visitor presses Pause, and always
 * when the system asks for reduced motion (the arrows and dots still work).
 */
export function HeroCarousel({ categories }: { categories: MarketCategory[] }) {
  const { t, language } = useLanguage();
  const L = (en: string, vi: string) => (language === "vi" ? vi : en);
  const [sell, setSell] = useState(false);

  // One product strip per product group (beauty, books, home...), so the ads are not all the same shelf.
  const slugKey = categories.map((c) => c.slug).join(",");
  const featured = useLoad<Featured[]>(async () => {
    const withStock = categories.filter((c) => c.productCount >= 4);
    if (!withStock.length) return [];
    let groups = new Map<string, string>();
    try {
      for (const p of await pub<PlatformCategoryDto[]>("/market/platform-categories")) groups.set(p.slug, p.group);
    } catch { groups = new Map(); }
    const seen = new Set<string>();
    const picks: MarketCategory[] = [];
    for (const c of withStock) {
      const g = groups.get(c.slug) ?? c.slug;
      if (seen.has(g)) continue;
      seen.add(g);
      picks.push(c);
      if (picks.length === 3) break;
    }
    const rows = await Promise.all(picks.map(async (cat) => {
      const page = await pub<Page<MarketCardX>>(`/market/products${qs({ category: cat.slug, pageSize: 8 })}`);
      return { cat, items: page.items.filter((p) => p.imageId).slice(0, 4) };
    }));
    return rows.filter((r) => r.items.length >= 3);
  }, [slugKey]); // eslint-disable-line react-hooks/exhaustive-deps

  const slides: Slide[] = useMemo(() => {
    const list: Slide[] = [];
    list.push({
      id: "intro", tone: "red", label: L("Welcome to MOSA", "Chào mừng đến MOSA"),
      body: (clone) => (
        <>
          <div className="mosa-home-hero-copy">
            <BrandLogo size="sm" variant="inverse" />
            {clone ? <p className="hc-title">{t("The Multi-tenant E-commerce Platform")}</p> : <h1>{t("The Multi-tenant E-commerce Platform")}</h1>}
            <p>{t("Build, manage and grow your online store easily on MOSA.")}</p>
            <Link className="mosa-hero-cta" href="#products">{t("Explore Now")} <span aria-hidden>›</span></Link>
          </div>
          <div className="mosa-hero-visual" aria-hidden="true">
            {/* Product artwork is cropped from the user-provided MOSA visual reference. */}
            <img className="mosa-hero-products" src="/mosa-hero-products.png" alt="" />
          </div>
        </>
      ),
    });
    list.push({
      id: "benefits", tone: "wine", label: L("Why shop on MOSA", "Vì sao mua sắm trên MOSA"),
      body: () => (
        <>
          <div className="mosa-home-hero-copy">
            <h2 className="hc-title">{L("Shop with peace of mind", "Mua sắm an tâm trên MOSA")}</h2>
            <p>{L("Many stores in one place. Pay when your order arrives.", "Nhiều cửa hàng trong một nơi. Nhận hàng rồi mới thanh toán.")}</p>
            <Link className="mosa-hero-cta" href="#products">{L("Browse products", "Xem sản phẩm")} <span aria-hidden>›</span></Link>
          </div>
          <ul className="hc-benefits">
            {([
              ["store", L("Multiple stores", "Nhiều cửa hàng"), L("Compare shops on one marketplace", "So sánh nhiều shop trên một sàn")],
              ["cod", L("Pay on delivery", "Thanh toán khi nhận hàng"), L("No bank card needed", "Không cần thẻ ngân hàng")],
              ["truck", L("Nationwide shipping", "Giao hàng toàn quốc"), L("Delivery time shown before you order", "Xem thời gian giao trước khi đặt")],
              ["help", L("Dedicated support", "Hỗ trợ tận tâm"), L("Chat with the shop or the assistant", "Chat với cửa hàng hoặc trợ lý ảo")],
            ] as const).map(([k, title, sub]) => (
              <li key={k}>
                <svg viewBox="0 0 32 32" aria-hidden="true"><path d={icon[k]} /></svg>
                <span><strong>{title}</strong><small>{sub}</small></span>
              </li>
            ))}
          </ul>
        </>
      ),
    });
    const tones = ["plum", "teal", "amber"];
    (featured.data ?? []).forEach((f, i) => {
      const name = f.cat.name ?? f.cat.slug;
      list.push({
        id: `cat-${f.cat.slug}`, tone: tones[i % tones.length], label: name,
        body: () => (
          <>
            <div className="mosa-home-hero-copy">
              <h2 className="hc-title">{L(`Discover ${name}`, `Khám phá ${name}`)}</h2>
              <p>{L(`${f.cat.productCount} products from shops across MOSA.`, `${f.cat.productCount} sản phẩm từ các cửa hàng trên MOSA.`)}</p>
              <Link className="mosa-hero-cta" href={`/?category=${encodeURIComponent(f.cat.slug)}#products`}>{L("See all", "Xem tất cả")} <span aria-hidden>›</span></Link>
            </div>
            <ul className="hc-photos">
              {f.items.map((p) => (
                <li key={`${p.storeSlug}/${p.id}`}>
                  <Link href={`/s/${p.storeSlug}/p/${p.slug}`}>
                    {/* eslint-disable-next-line @next/next/no-img-element */}
                    <img src={imageUrl(p.storeSlug, p.imageId as string)} alt="" loading="lazy" />
                    <span className="hc-photo-name">{p.name}</span>
                    <span className="hc-photo-price">{vnd(p.minPriceVnd)}</span>
                  </Link>
                </li>
              ))}
            </ul>
          </>
        ),
      });
    });
    list.push({
      id: "sell", tone: "navy", label: L("Sell on MOSA", "Bán hàng cùng MOSA"),
      body: () => (
        <>
          <div className="mosa-home-hero-copy">
            <h2 className="hc-title">{L("Open your store on MOSA", "Mở cửa hàng của bạn trên MOSA")}</h2>
            <p>{L("Manage products, stock, orders and customers in one place.", "Quản lý sản phẩm, tồn kho, đơn hàng và khách hàng ở một nơi.")}</p>
            <button type="button" className="mosa-hero-cta" onClick={() => setSell(true)}>{t("Sell on MOSA")} <span aria-hidden>›</span></button>
          </div>
          <div className="hc-store-art" aria-hidden="true"><svg viewBox="0 0 32 32"><path d={icon.store} /></svg></div>
        </>
      ),
    });
    return list;
  }, [featured.data, language]); // eslint-disable-line react-hooks/exhaustive-deps

  const n = slides.length;
  // `pos` can reach n: that is a copy of slide 0 placed after the last slide, so the loop keeps moving forward.
  const [pos, setPos] = useState(0);
  const [animate, setAnimate] = useState(true);
  const [held, setHeld] = useState(false);       // pointer or keyboard focus is on the banner
  const [stopped, setStopped] = useState(false); // the visitor pressed Pause
  const [reduced, setReduced] = useState(false);
  const rootRef = useRef<HTMLElement>(null);
  const afterJump = useRef(false); // the move onto the copy of slide 0 already used part of its two seconds
  const active = n ? pos % n : 0;
  const running = !held && !stopped && !reduced && n > 1;

  useEffect(() => {
    const mq = window.matchMedia("(prefers-reduced-motion: reduce)");
    const apply = () => setReduced(mq.matches);
    apply();
    mq.addEventListener("change", apply);
    return () => mq.removeEventListener("change", apply);
  }, []);

  // The slide list can shrink when the marketplace changes: stay inside it.
  useEffect(() => { if (n && pos > n) { setAnimate(false); setPos(0); } }, [n, pos]);

  const go = useCallback((target: number) => {
    setAnimate(!reduced);
    setPos(target);
  }, [reduced]);
  const next = useCallback(() => { if (n) go(reduced && pos >= n - 1 ? 0 : pos + 1); }, [n, pos, reduced, go]);
  const prev = () => {
    if (!n) return;
    if (pos > 0) { go(pos - 1); return; }
    setAnimate(false);
    setPos(n);
    window.requestAnimationFrame(() => window.requestAnimationFrame(() => { setAnimate(!reduced); setPos(n - 1); }));
  };

  // Auto-advance. The timer restarts after every move, so a click on an arrow or dot gets a full slide of time too.
  useEffect(() => {
    if (!running || pos >= n) return;
    const wait = afterJump.current ? Math.max(0, SLIDE_MS - MOVE_MS - 30) : SLIDE_MS;
    afterJump.current = false;
    const id = window.setTimeout(next, wait);
    return () => window.clearTimeout(id);
  }, [running, pos, n, next]);

  // After the move onto the copy of slide 0, jump back to the real slide 0 without animation.
  useEffect(() => {
    if (!n || pos !== n) return;
    const id = window.setTimeout(() => { afterJump.current = true; setAnimate(false); setPos(0); }, reduced ? 0 : MOVE_MS + 30);
    return () => window.clearTimeout(id);
  }, [pos, n, reduced]);
  useEffect(() => {
    if (animate || reduced) return;
    const id = window.requestAnimationFrame(() => window.requestAnimationFrame(() => setAnimate(true)));
    return () => window.cancelAnimationFrame(id);
  }, [animate, reduced, pos]);

  // Touch screens: a horizontal swipe moves one slide.
  const touchX = useRef<number | null>(null);
  const onTouchStart = (e: ReactTouchEvent) => { touchX.current = e.touches[0]?.clientX ?? null; };
  const onTouchEnd = (e: ReactTouchEvent) => {
    const from = touchX.current;
    touchX.current = null;
    const to = e.changedTouches[0]?.clientX;
    if (from === null || to === undefined || Math.abs(to - from) < 45) return;
    if (to < from) next(); else prev();
  };

  const hold = () => setHeld(true);
  const release = () => setHeld(false);

  return (
    <>
      <section
        ref={rootRef}
        className="hc"
        aria-roledescription="carousel"
        aria-label={t("MOSA marketplace introduction")}
        onPointerEnter={hold}
        onPointerLeave={release}
        onFocus={(e) => { if (e.target.matches(":focus-visible")) hold(); }}
        onBlur={(e) => { if (!rootRef.current?.contains(e.relatedTarget as Node | null)) release(); }}
      >
        <div className="hc-viewport" onTouchStart={onTouchStart} onTouchEnd={onTouchEnd}>
          <div
            className="hc-track"
            style={{ transform: `translateX(-${pos * 100}%)`, transitionDuration: animate && !reduced ? `${MOVE_MS}ms` : "0ms" }}
            aria-live={running ? "off" : "polite"}
          >
            {[...slides, ...(slides[0] ? [{ ...slides[0], id: "intro-copy" }] : [])].map((s, i) => {
              const clone = i === n;
              const current = i === active && !clone;
              return (
                <div
                  key={s.id}
                  className={`mosa-home-hero hc-slide hc-${s.tone}`}
                  role="group"
                  aria-roledescription="slide"
                  aria-label={`${i + 1 > n ? 1 : i + 1} / ${n}: ${s.label}`}
                  aria-hidden={current ? undefined : true}
                  ref={(el) => { if (el) { if (current) el.removeAttribute("inert"); else el.setAttribute("inert", ""); } }}
                >
                  {s.body(clone)}
                </div>
              );
            })}
          </div>
        </div>
        {n > 1 && (
          <>
            <button type="button" className="hc-arrow hc-prev" aria-label={t("Previous")} onClick={prev}><svg viewBox="0 0 24 24" aria-hidden="true"><path d="m15 5-7 7 7 7" /></svg></button>
            <button type="button" className="hc-arrow hc-next" aria-label={t("Next")} onClick={next}><svg viewBox="0 0 24 24" aria-hidden="true"><path d="m9 5 7 7-7 7" /></svg></button>
            <button type="button" className="hc-pause" aria-pressed={stopped} aria-label={stopped ? L("Play slideshow", "Chạy lại banner") : L("Pause slideshow", "Tạm dừng banner")} onClick={() => setStopped((v) => !v)}>
              {stopped
                ? <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M8 5v14l11-7z" /></svg>
                : <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M8 5v14M16 5v14" /></svg>}
            </button>
          </>
        )}
      </section>
      <div className="hc-dots" role="group" aria-label={L("Choose a slide", "Chọn slide")}>
        {slides.map((s, i) => (
          <button key={s.id} type="button" className={i === active ? "active" : ""} aria-label={`${i + 1} / ${n}: ${s.label}`} aria-current={i === active ? "true" : undefined} onClick={() => go(i)} />
        ))}
      </div>
      <SellerDialog open={sell} onClose={() => setSell(false)} />
    </>
  );
}
